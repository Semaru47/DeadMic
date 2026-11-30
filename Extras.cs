// DeadMic — v4.1 eklentileri: saate göre profil, canlı tepsi simgesi, istatistik,
// seviye geçmişi, OBS bağlantısı, ayar yedeği, ses tipleri
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace RodeMikrofon
{
    // ───────────────────────── OBS WebSocket (v5) istemcisi ─────────────────────────
    class ObsClient
    {
        ClientWebSocket ws;
        int reqId;
        readonly JavaScriptSerializer json = new JavaScriptSerializer();
        readonly SemaphoreSlim gate = new SemaphoreSlim(1, 1);
        public bool Identified { get; private set; }
        public string Status = "bağlı değil";
        public string ObsVersion;

        public static string Auth(string password, string salt, string challenge)
        {
            using (var sha = SHA256.Create())
            {
                string secret = Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(password + salt)));
                return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(secret + challenge)));
            }
        }

        public void Close()
        {
            Identified = false;
            try { if (ws != null) ws.Abort(); } catch { }
            try { if (ws != null) ws.Dispose(); } catch { }
            ws = null;
        }

        async Task Send(object msg, CancellationToken ct)
        {
            var bytes = Encoding.UTF8.GetBytes(json.Serialize(msg));
            await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct);
        }

        async Task<Dictionary<string, object>> Receive(CancellationToken ct)
        {
            var buf = new byte[16384];
            var ms = new MemoryStream();
            WebSocketReceiveResult r;
            do
            {
                r = await ws.ReceiveAsync(new ArraySegment<byte>(buf), ct);
                if (r.MessageType == WebSocketMessageType.Close) throw new Exception("OBS bağlantıyı kapattı");
                ms.Write(buf, 0, r.Count);
            } while (!r.EndOfMessage);
            return json.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(ms.ToArray()));
        }

        public async Task<bool> Connect(int port, string password)
        {
            Close();
            using (var cts = new CancellationTokenSource(4000))
            {
                try
                {
                    ws = new ClientWebSocket();
                    await ws.ConnectAsync(new Uri("ws://127.0.0.1:" + port), cts.Token);
                    var hello = await Receive(cts.Token);
                    var d = (Dictionary<string, object>)hello["d"];
                    if (d.ContainsKey("obsWebSocketVersion")) ObsVersion = Convert.ToString(d["obsWebSocketVersion"]);
                    var ident = new Dictionary<string, object> { { "rpcVersion", 1 }, { "eventSubscriptions", 0 } };
                    if (d.ContainsKey("authentication"))
                    {
                        var a = (Dictionary<string, object>)d["authentication"];
                        ident["authentication"] = Auth(password ?? "", (string)a["salt"], (string)a["challenge"]);
                    }
                    await Send(new Dictionary<string, object> { { "op", 1 }, { "d", ident } }, cts.Token);
                    var res = await Receive(cts.Token);
                    Identified = Convert.ToInt32(res["op"]) == 2;
                    Status = Identified ? "BAĞLI (obs-websocket " + ObsVersion + ")" : "kimlik doğrulanamadı";
                    return Identified;
                }
                catch (WebSocketException) { Status = "OBS'e ulaşılamadı (OBS kapalı ya da WebSocket sunucusu kapalı)"; }
                catch (OperationCanceledException) { Status = "OBS cevap vermedi"; }
                catch (Exception ex) { Status = ex.Message.Contains("4009") || ex.Message.Contains("kapattı") ? "şifre yanlış" : ex.Message; }
                Close();
                return false;
            }
        }

        public async Task<Dictionary<string, object>> Request(string type, Dictionary<string, object> data)
        {
            if (!Identified) return null;
            await gate.WaitAsync();
            try
            {
                using (var cts = new CancellationTokenSource(4000))
                {
                    string id = "r" + (++reqId);
                    var d = new Dictionary<string, object> { { "requestType", type }, { "requestId", id } };
                    if (data != null) d["requestData"] = data;
                    await Send(new Dictionary<string, object> { { "op", 6 }, { "d", d } }, cts.Token);
                    for (int i = 0; i < 20; i++)
                    {
                        var m = await Receive(cts.Token);
                        if (Convert.ToInt32(m["op"]) != 7) continue;
                        var rd = (Dictionary<string, object>)m["d"];
                        if ((string)rd["requestId"] == id) return rd;
                    }
                    return null;
                }
            }
            catch (Exception ex) { Status = "bağlantı koptu: " + ex.Message; Close(); return null; }
            finally { gate.Release(); }
        }

        public async Task<bool> SetMute(string input, bool muted)
        {
            var r = await Request("SetInputMute", new Dictionary<string, object> { { "inputName", input }, { "inputMuted", muted } });
            if (r == null) return false;
            var st = (Dictionary<string, object>)r["requestStatus"];
            bool ok = st.ContainsKey("result") && (bool)st["result"];
            if (!ok) Status = "OBS'te '" + input + "' kaynağı bulunamadı";
            return ok;
        }

        public async Task<List<string>> AudioInputs()
        {
            var list = new List<string>();
            var r = await Request("GetInputList", null);
            if (r == null || !r.ContainsKey("responseData")) return list;
            var rd = (Dictionary<string, object>)r["responseData"];
            foreach (var o in (System.Collections.ArrayList)rd["inputs"])
            {
                var inp = (Dictionary<string, object>)o;
                string kind = Convert.ToString(inp.ContainsKey("inputKind") ? inp["inputKind"] : inp.ContainsKey("unversionedInputKind") ? inp["unversionedInputKind"] : "");
                if (kind.Contains("input_capture") || kind.Contains("audio")) list.Add((string)inp["inputName"]);
            }
            return list;
        }
    }

    partial class MainWindow
    {
        // istatistik ve geçmiş
        readonly Dictionary<string, int> stats = new Dictionary<string, int>();
        string StatsPath { get { return System.IO.Path.Combine(Program.DataDir, "istatistik.ini"); } }
        double secPeak = -90, secSq; int secN;
        public struct HistPoint { public float Peak, Rms; public bool Muted, Gap; }
        readonly List<HistPoint> history = new List<HistPoint>();
        const int HistMax = 1800; // 30 dk, saniyede bir nokta

        // canlı tepsi simgesi
        System.Drawing.Icon[] levelIcons;
        int trayLevel = -1;
        DateTime lastTrayUpdate;

        // saate göre profil
        int schedState = -1;

        // OBS
        readonly ObsClient obs = new ObsClient();
        DateTime obsRetryAfter;
        bool obsBusy;
        int obsSynced = -1;

        // ───────── istatistik ─────────
        static string Today { get { return DateTime.Now.ToString("yyyy-MM-dd"); } }

        void LoadStats()
        {
            stats.Clear();
            try
            {
                if (File.Exists(StatsPath))
                    foreach (var l in File.ReadAllLines(StatsPath))
                    {
                        int i = l.IndexOf('='); int v;
                        if (i > 0 && int.TryParse(l.Substring(i + 1), out v)) stats[l.Substring(0, i)] = v;
                    }
                // 60 günden eskiyi at
                string limit = DateTime.Now.AddDays(-60).ToString("yyyy-MM-dd");
                foreach (var k in stats.Keys.Where(k => string.CompareOrdinal(k.Split('|')[0], limit) < 0).ToList()) stats.Remove(k);
            }
            catch { }
        }

        void SaveStats()
        {
            try { File.WriteAllLines(StatsPath, stats.Select(kv => kv.Key + "=" + kv.Value).ToArray()); } catch { }
        }

        void Stat(string key, int add = 1)
        {
            string k = Today + "|" + key; int v;
            stats.TryGetValue(k, out v);
            stats[k] = v + add;
        }

        int StatGet(string day, string key) { int v; stats.TryGetValue(day + "|" + key, out v); return v; }

        static string Dur(int sec)
        {
            if (sec < 60) return sec + Lang.Tx(" sn");
            if (sec < 3600) return (sec / 60) + Lang.Tx(" dk");
            return (sec / 3600) + Lang.Tx(" sa ") + (sec % 3600 / 60) + Lang.Tx(" dk");
        }

        // saniyede bir (DeviceTick içinden): istatistik, geçmiş, saat profili, tepsi
        void ExtrasTick()
        {
            if (connected && !muted) Stat("acik");
            bool hadData = secN > 0;
            float rms = hadData ? Dsp.ToDb((float)Math.Sqrt(secSq / secN)) : -90;
            if (hadData && !muted && rms > Math.Max(-48, (float.IsNaN(noiseFloorNow) ? -60 : noiseFloorNow) + 12)) Stat("konusma");
            history.Add(new HistPoint { Peak = hadData ? (float)secPeak : -90, Rms = rms, Muted = muted, Gap = !hadData && !muted });
            if (history.Count > HistMax) history.RemoveAt(0);
            secPeak = -90; secSq = 0; secN = 0;
            if (deviceTickN % 30 == 0) SaveStats();
            ScheduleTick();
            if (!cfg.Get("canliSimge", false) && trayLevel != -1) { trayLevel = -1; ApplyMute(false); }
        }

        float noiseFloorNow
        {
            get
            {
                if (rmsHist.Count < 200) return float.NaN;
                var a = rmsHist.ToArray(); Array.Sort(a); return a[a.Length / 10];
            }
        }

        // OnAudio'dan: saniyelik toplama
        void ExtrasAudio(float peakDb, double sumSq, int n)
        {
            if (peakDb > secPeak) secPeak = peakDb;
            secSq += sumSq; secN += n;
        }

        // ───────── saate göre profil ─────────
        static readonly int[] NightStarts = { 21, 22, 23, 0 }, NightEnds = { 6, 7, 8, 9 };

        public static bool InNight(int hour, int start, int end)
        {
            return start <= end ? hour >= start && hour < end : hour >= start || hour < end;
        }

        void ScheduleTick()
        {
            if (!cfg.Get("saatProfil", false) || autoApplied) { if (!cfg.Get("saatProfil", false)) schedState = -1; return; }
            int s = NightStarts[cfg.GetInt("geceBas", 2)], e = NightEnds[cfg.GetInt("geceBit", 2)];
            int st = InNight(DateTime.Now.Hour, s, e) ? 1 : 0;
            if (st == schedState) return; // sadece geçişte uygula; elle seçilen profili ezme
            schedState = st;
            int prof = st == 1 ? cfg.GetInt("geceProfil", 2) : cfg.GetInt("gunduzProfil", 0);
            if (cfg.GetInt("profil", -1) != prof) ApplyProfile(prof, true);
        }

        // ───────── canlı tepsi simgesi ─────────
        void BuildLevelIcons()
        {
            if (levelIcons != null) foreach (var i in levelIcons) { Native.DestroyIcon(i.Handle); i.Dispose(); }
            var c = System.Drawing.Color.FromArgb(Ui.Accent.R, Ui.Accent.G, Ui.Accent.B);
            levelIcons = new System.Drawing.Icon[6];
            for (int i = 0; i < 6; i++) levelIcons[i] = Dsp.MicIcon(c, false, i / 5.0);
            trayLevel = -1;
        }

        void TrayLevelTick()
        {
            if (!cfg.Get("canliSimge", false) || !connected || muted || tray == null) return;
            if ((DateTime.Now - lastTrayUpdate).TotalMilliseconds < 100) return;
            lastTrayUpdate = DateTime.Now;
            if (levelIcons == null) BuildLevelIcons();
            int lvl = (int)Math.Round(Math.Max(0, Math.Min(1, (shownPeak + 54) / 48)) * 5);
            if (lvl == trayLevel) return;
            trayLevel = lvl;
            tray.Icon = levelIcons[lvl];
        }

        // ───────── OBS ─────────
        string ObsPassword
        {
            get
            {
                string s = cfg.GetStr("obsSifre", "");
                if (s.Length == 0) return "";
                try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(s), null, DataProtectionScope.CurrentUser)); }
                catch { return ""; }
            }
            set
            {
                cfg.SetStr("obsSifre", string.IsNullOrEmpty(value) ? "" :
                    Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser)));
            }
        }

        async Task<bool> ObsEnsure()
        {
            if (obs.Identified) return true;
            if (DateTime.Now < obsRetryAfter) return false;
            bool ok = await obs.Connect(cfg.GetInt("obsPort", 4455), ObsPassword);
            if (!ok) obsRetryAfter = DateTime.Now.AddSeconds(10);
            return ok;
        }

        // susturma durumu değişince OBS'teki mikrofon kaynağını da aynı yap
        async void ObsSync(bool m)
        {
            if (!cfg.Get("obs", false) || obsBusy) return;
            obsBusy = true;
            try
            {
                if (await ObsEnsure()) await obs.SetMute(cfg.GetStr("obsKaynak", "Mic/Aux"), m);
            }
            catch { }
            finally { obsBusy = false; }
        }

        // ───────── ayar yedeği ─────────
        void BackupSettings()
        {
            using (var d = new System.Windows.Forms.SaveFileDialog { Title = Lang.T("Ayarları yedekle"), FileName = "NT-USB ayarlar yedek " + DateTime.Now.ToString("yyyy-MM-dd") + ".ini", Filter = "Ayar yedeği (*.ini)|*.ini", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) })
            {
                if (d.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                ExportSettingsTo(d.FileName);
                Say("AYARLAR YEDEKLENDİ: " + System.IO.Path.GetFileName(d.FileName).ToUpperInvariant(), 5);
            }
        }

        void ExportSettingsTo(string file)
        {
            var lines = cfg.All().Where(kv => kv.Key != "obsSifre").Select(kv => kv.Key + "=" + kv.Value).ToList(); // şifre bu bilgisayara bağlı, yedeğe girmez
            lines.Insert(0, "# NT-USB Mikrofon Paneli ayar yedeği " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
            File.WriteAllLines(file, lines.ToArray());
        }

        void RestoreSettings()
        {
            using (var d = new System.Windows.Forms.OpenFileDialog { Title = Lang.T("Yedekten geri yükle"), Filter = "Ayar yedeği (*.ini)|*.ini|Tüm dosyalar|*.*", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) })
            {
                if (d.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                RestoreSettingsFrom(d.FileName);
            }
        }

        bool RestoreSettingsFrom(string file)
        {
            var lines = File.ReadAllLines(file).Where(l => !l.StartsWith("#") && l.IndexOf('=') > 0).ToList();
            if (lines.Count == 0) { Say("BU DOSYA BİR AYAR YEDEĞİ DEĞİL", 5, Ui.Red); return false; }
            string pass = cfg.GetStr("obsSifre", "");
            File.WriteAllLines(cfg.FilePath, lines.ToArray());
            cfg.Reload();
            if (pass.Length > 0) cfg.SetStr("obsSifre", pass);
            ApplyAll(); ApplyMode(); UpdateProfileUi(); RegisterToggleHotkey();
            Say("AYARLAR YEDEKTEN GERİ YÜKLENDİ", 5);
            return true;
        }

        // ───────── istatistik sayfası: geçmiş grafiği ─────────
        FrameworkElement HistoryGraph()
        {
            const double W = 520, H = 120;
            var c = new Canvas { Width = W, Height = H + 16, ClipToBounds = true, Background = new SolidColorBrush(Ui.C("#080808")) };
            Func<double, double> Y = db => (1 - Math.Max(0, Math.Min(1, (db + 60) / 60))) * H;
            foreach (int db in new[] { 0, -12, -24, -36, -48 })
            {
                c.Children.Add(new Line { X1 = 0, X2 = W, Y1 = Y(db), Y2 = Y(db), Stroke = new SolidColorBrush(Ui.C("#1A1A1C")), StrokeThickness = 1 });
                var tb = new TextBlock { Text = db.ToString(), FontSize = 9, Foreground = new SolidColorBrush(Ui.C("#4E4E4E")) };
                Canvas.SetLeft(tb, 3); Canvas.SetTop(tb, Y(db) + 1); c.Children.Add(tb);
            }
            int n = history.Count;
            double step = W / HistMax, x0 = W - n * step;
            var muteBrush = new SolidColorBrush(Color.FromArgb(60, Ui.Red.R, Ui.Red.G, Ui.Red.B));
            var rmsFig = new PathFigure(); var pkFig = new PathFigure();
            var rmsGeo = new PathGeometry(); var pkGeo = new PathGeometry();
            bool inRun = false; PathFigure rf = null, pf = null; double lastX = 0;
            for (int i = 0; i < n; i++)
            {
                var p = history[i]; double x = x0 + i * step;
                if (p.Muted) { c.Children.Add(new Rectangle { Width = Math.Max(1, step), Height = 4, Fill = muteBrush, Margin = new Thickness(x, H - 4, 0, 0) }); }
                bool valid = !p.Gap && !p.Muted && p.Rms > -89;
                if (valid)
                {
                    if (!inRun)
                    {
                        rf = new PathFigure { StartPoint = new Point(x, H), IsClosed = true, IsFilled = true };
                        pf = new PathFigure { StartPoint = new Point(x, Y(p.Peak)), IsFilled = false };
                        rmsGeo.Figures.Add(rf); pkGeo.Figures.Add(pf); inRun = true;
                    }
                    else pf.Segments.Add(new LineSegment(new Point(x, Y(p.Peak)), true));
                    rf.Segments.Add(new LineSegment(new Point(x, Y(p.Rms)), true));
                    lastX = x;
                }
                else if (inRun) { rf.Segments.Add(new LineSegment(new Point(lastX, H), true)); inRun = false; }
            }
            if (inRun) rf.Segments.Add(new LineSegment(new Point(lastX, H), true));
            var fill = new System.Windows.Shapes.Path { Data = rmsGeo }; fill.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "AccentDim");
            var line = new System.Windows.Shapes.Path { Data = pkGeo, StrokeThickness = 1 }; line.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Accent");
            c.Children.Add(fill); c.Children.Add(line);
            var l1 = new TextBlock { Text = Lang.T("30 dk önce"), FontSize = 9.5, Foreground = new SolidColorBrush(Ui.C("#5A5A5A")) }; Canvas.SetLeft(l1, 4); Canvas.SetTop(l1, H + 2); c.Children.Add(l1);
            var l2 = new TextBlock { Text = Lang.T("şimdi"), FontSize = 9.5, Foreground = new SolidColorBrush(Ui.C("#5A5A5A")) };
            l2.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); Canvas.SetLeft(l2, W - l2.DesiredSize.Width - 4); Canvas.SetTop(l2, H + 2); c.Children.Add(l2);
            var border = new Border { Child = c, BorderBrush = new SolidColorBrush(Ui.C("#29292B")), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0),
                ToolTip = Lang.T("Turuncu çizgi: saniyelik tepe · dolgu: ortalama · alttaki kırmızı şerit: susturulmuş anlar · boşluk: panel kapalıyken ölçüm yok") };
            return border;
        }
    }
}
