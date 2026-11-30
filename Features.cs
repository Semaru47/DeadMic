// DeadMic — ek özellikler: kısayollar, profiller, mini mod, bildirimler, kurulum, tanılama
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Media;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

namespace RodeMikrofon
{
    // ───────────────────────── Ekran üstü kısa bildirim (gain, profil, kilit) ─────────────────────────
    class Osd : Window
    {
        readonly TextBlock text;
        readonly Border box;
        readonly DispatcherTimer hideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1300) };
        readonly TranslateTransform tt = new TranslateTransform();

        public Osd()
        {
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            Topmost = true; ShowInTaskbar = false; ShowActivated = false; Focusable = false;
            ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.WidthAndHeight;
            text = new TextBlock { Foreground = new SolidColorBrush(Color.FromRgb(0xED, 0xED, 0xED)), FontSize = 13, FontFamily = new FontFamily("Bahnschrift SemiBold, Bahnschrift, Segoe UI"), VerticalAlignment = VerticalAlignment.Center };
            box = new Border
            {
                Margin = new Thickness(18), CornerRadius = new CornerRadius(6), Padding = new Thickness(16, 9, 16, 9),
                Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x1C, 0x1C, 0x1E)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3D)), BorderThickness = new Thickness(1),
                Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Opacity = 0.5 }, Child = text, Opacity = 0, RenderTransform = tt
            };
            Content = box;
            hideTimer.Tick += delegate { hideTimer.Stop(); var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(150)); a.Completed += delegate { if (!hideTimer.IsEnabled) Hide(); }; box.BeginAnimation(OpacityProperty, a); };
            SourceInitialized += delegate
            {
                var h = new WindowInteropHelper(this).Handle;
                Native.SetWindowLong(h, -20, Native.GetWindowLong(h, -20) | 0x20 | 0x80 | 0x08000000);
            };
        }

        public void Flash(string msg, Color accent)
        {
            text.Inlines.Clear();
            text.Inlines.Add(new System.Windows.Documents.Run("● ") { Foreground = new SolidColorBrush(accent) });
            text.Inlines.Add(new System.Windows.Documents.Run(msg));
            bool wasHidden = !IsVisible;
            Show(); UpdateLayout();
            var r = Native.ActiveWorkArea();
            var src = PresentationSource.FromVisual(this);
            Rect wa = SystemParameters.WorkArea;
            if (src != null) { var m = src.CompositionTarget.TransformFromDevice; wa = new Rect(m.Transform(new Point(r.Left, r.Top)), m.Transform(new Point(r.Right, r.Bottom))); }
            Left = wa.Left + (wa.Width - ActualWidth) / 2;
            Top = wa.Bottom - ActualHeight - 40;
            box.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(wasHidden ? 140 : 0)));
            if (wasHidden) tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(180)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
            hideTimer.Stop(); hideTimer.Start();
        }
    }

    // ───────────────────────── Mini mod: her zaman üstte ince şerit ─────────────────────────
    class MiniWindow : Window
    {
        public Action OnToggle, OnOpenPanel, OnCloseMini;
        readonly Ellipse led = new Ellipse { Width = 9, Height = 9, VerticalAlignment = VerticalAlignment.Center };
        readonly Rectangle bar = new Rectangle { Height = 6, HorizontalAlignment = HorizontalAlignment.Left, RadiusX = 3, RadiusY = 3, Width = 0 };
        readonly Rectangle peak = new Rectangle { Width = 2, Height = 10, HorizontalAlignment = HorizontalAlignment.Left, Fill = Brushes.White, Opacity = 0 };
        readonly TextBlock state = new TextBlock(), gainT = new TextBlock();
        readonly Grid barHost = new Grid { Width = 120, Height = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 0) };
        bool conn, mut; Point down; double barW = 120;

        public MiniWindow()
        {
            Title = Brand.Name + " mini";
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true;
            SizeToContent = SizeToContent.WidthAndHeight; Background = new SolidColorBrush(Color.FromRgb(0x16, 0x16, 0x17));
            System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(0), GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0) });
            var ff = new FontFamily("Bahnschrift SemiCondensed, Bahnschrift, Segoe UI");
            state.FontFamily = ff; state.FontSize = 12; state.Foreground = new SolidColorBrush(Color.FromRgb(0xE6, 0xE6, 0xE6)); state.VerticalAlignment = VerticalAlignment.Center; state.Margin = new Thickness(8, 0, 0, 0); state.Width = 58;
            gainT.FontFamily = new FontFamily("Consolas"); gainT.FontSize = 11.5; gainT.Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0x9A)); gainT.VerticalAlignment = VerticalAlignment.Center; gainT.MinWidth = 64;
            var track = new Rectangle { Height = 6, RadiusX = 3, RadiusY = 3, Fill = new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x2D)) };
            barHost.Children.Add(track); barHost.Children.Add(bar); barHost.Children.Add(peak);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 8, 12, 8) };
            row.Children.Add(led); row.Children.Add(state); row.Children.Add(barHost); row.Children.Add(gainT);
            var border = new Border { Child = row, BorderBrush = new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x35)), BorderThickness = new Thickness(1), Cursor = Cursors.Hand };
            Content = border;
            SetAccent(Ui.Accent);
            SetState(false, false);

            var menu = new ContextMenu();
            mi1 = new MenuItem(); mi1.Click += delegate { if (OnOpenPanel != null) OnOpenPanel(); };
            mi2 = new MenuItem(); mi2.Click += delegate { if (OnCloseMini != null) OnCloseMini(); };
            menu.Items.Add(mi1); menu.Items.Add(mi2);
            ContextMenu = menu;
            SetTexts();

            MouseLeftButtonDown += (s, e) =>
            {
                if (e.ClickCount == 2) { if (OnOpenPanel != null) OnOpenPanel(); return; }
                down = PointToScreen(e.GetPosition(this));
                try { DragMove(); } catch { }
                var up = PointToScreen(Mouse.GetPosition(this));
                if (Math.Abs(up.X - down.X) < 4 && Math.Abs(up.Y - down.Y) < 4) { if (OnToggle != null) OnToggle(); }
            };
            SourceInitialized += delegate
            {
                var h = new WindowInteropHelper(this).Handle;
                Native.SetWindowLong(h, -20, Native.GetWindowLong(h, -20) | 0x80 | 0x08000000); // araç penceresi, odak çalmaz
                int round = 2, dark = 1, brd = 0x00353333;
                Native.DwmSetWindowAttribute(h, 33, ref round, 4);
                Native.DwmSetWindowAttribute(h, 20, ref dark, 4);
                Native.DwmSetWindowAttribute(h, 34, ref brd, 4);
            };
        }

        public void SetAccent(Color c) { bar.Fill = new SolidColorBrush(c); }

        MenuItem mi1, mi2;
        public void SetTexts()
        {
            ToolTip = Lang.T("Tıkla: sustur / aç · Çift tıkla: paneli aç · Sürükle: taşı · Sağ tık: menü");
            mi1.Header = Lang.T("Paneli aç"); mi2.Header = Lang.T("Mini modu kapat");
            SetState(conn, mut);
        }

        public void SetState(bool connected, bool muted)
        {
            conn = connected; mut = muted;
            state.Text = Lang.T(!connected ? "BAĞLI DEĞİL" : muted ? "KAPALI" : "CANLI");
            var col = !connected ? Color.FromRgb(0x55, 0x55, 0x55) : muted ? Ui.Red : Ui.Green;
            led.Fill = new SolidColorBrush(col);
            led.Effect = connected ? new DropShadowEffect { ShadowDepth = 0, BlurRadius = 8, Color = col, Opacity = 0.8 } : null;
            bar.Opacity = muted ? 0.25 : 1;
        }

        public void SetLevel(double peakDb, double holdDb, string gainText)
        {
            Func<double, double> pos = db => Math.Max(0, Math.Min(1, (db + 60) / 60));
            bar.Width = conn ? pos(peakDb) * barW : 0;
            peak.Margin = new Thickness(Math.Max(0, pos(holdDb) * barW - 2), 0, 0, 0);
            peak.Opacity = conn && !mut && holdDb > -60 ? 0.85 : 0;
            gainT.Text = gainText;
        }
    }

    partial class MainWindow
    {
        public static readonly string[] ProfileNames = { "OYUN", "YAYIN", "GECE" };
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\DeadMic";

        InputHook hook;
        DeviceNotifier notifier;
        MiniWindow mini;
        Osd osd;
        readonly PlosiveDetector plosive = new PlosiveDetector();
        int plosiveCount, recSeconds = 5, deviceTickN, autoPrevProfile = -1;
        bool recForReport, pttLatch, lockMuted, autoApplied, timerHiRes, connInit;
        DateTime lastGuard, lastClipAlert;
        readonly Queue<DateTime> clipTimes = new Queue<DateTime>();
        string lastForeign;
        DispatcherTimer notifyDebounce, posSave;
        TextBlock UsersText, ProfileText;
        Button MiniBtn, ReportBtn;
        ReportResult lastReport;
        double miniHold = -90;

        bool LiveNeeded { get { return IsVisible || (mini != null && mini.IsVisible) || (cfg.Get("canliSimge", false) && connected); } }

        static string InstallDir { get { return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", Brand.Name); } }
        static string InstalledExe { get { return System.IO.Path.Combine(InstallDir, Brand.Name + ".exe"); } }
        static string ExePath { get { return System.Windows.Forms.Application.ExecutablePath; } }
        static bool IsInstalled { get { return string.Equals(System.IO.Path.GetFullPath(ExePath), System.IO.Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase); } }

        // ───────── kurulum ─────────
        void InitFeatures()
        {
            UsersText = E<TextBlock>("UsersText"); ProfileText = E<TextBlock>("ProfileText");
            MiniBtn = E<Button>("MiniBtn"); ReportBtn = E<Button>("ReportBtn");

            hook = new InputHook();
            hook.OnAction = a => Dispatcher.BeginInvoke((Action)(() => OnHotkey(a)));
            hook.Start();
            RegisterToggleHotkey();

            notifyDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            notifyDebounce.Tick += delegate { notifyDebounce.Stop(); CheckDevice(); UpdateDefault(); };
            notifier = new DeviceNotifier();
            notifier.Changed = def => Dispatcher.BeginInvoke((Action)(() => { notifyDebounce.Stop(); notifyDebounce.Start(); }));
            notifier.Start();

            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.SessionEnding += OnSessionEnding;
            AppDomain.CurrentDomain.ProcessExit += delegate { RestoreMicForExit(); };
            AppDomain.CurrentDomain.UnhandledException += delegate { RestoreMicForExit(); };

            osd = new Osd();
            mini = new MiniWindow();
            mini.OnToggle = () => OnHotkey(HookAction.ToggleMute);
            mini.OnOpenPanel = () => ShowPanel();
            mini.OnCloseMini = () => ToggleMini();
            mini.LocationChanged += delegate { if (mini.IsVisible) { cfg.Set("miniX", (int)mini.Left); cfg.Set("miniY", (int)mini.Top); } };
            mini.IsVisibleChanged += delegate { UpdateLive(); };

            RestoreWindowPosition();
            posSave = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            posSave.Tick += delegate { posSave.Stop(); if (WindowState == WindowState.Normal && IsVisible) { cfg.Set("pencereX", (int)Left); cfg.Set("pencereY", (int)Top); } };
            LocationChanged += delegate { posSave.Stop(); posSave.Start(); };

            MiniBtn.Click += delegate { ToggleMini(); };
            ReportBtn.Click += delegate { OpenSettings(); ShowPage(PageReport); StartReport(); };

            SeedProfiles();
            LoadStats();
            UpdateProfileUi();
            UpdateMicUsers();
            if (cfg.Get("mini", false)) Dispatcher.BeginInvoke((Action)(() => ShowMini()), DispatcherPriority.Background);
            if (IsInstalled) WriteUninstallEntry();
            if (Program.AfterInstall) Dispatcher.BeginInvoke((Action)(() => Say("KURULUM TAMAM — BAŞLAT MENÜSÜNDE 'DeadMic'", 8)), DispatcherPriority.Background);
        }

        void ShutdownFeatures()
        {
            RestoreMicForExit();
            SaveStats();
            obs.Close();
            try { SystemEvents.SessionSwitch -= OnSessionSwitch; SystemEvents.SessionEnding -= OnSessionEnding; } catch { }
            if (hook != null) hook.Dispose();
            if (notifier != null) notifier.Stop();
            if (WindowState == WindowState.Normal && IsVisible) { cfg.Set("pencereX", (int)Left); cfg.Set("pencereY", (int)Top); }
            if (mini != null) mini.Close();
            if (osd != null) osd.Close();
            if (timerHiRes) { Native.timeEndPeriod(1); timerHiRes = false; }
        }

        // Bas-konuş/bas-sustur modunda program kapanınca mikrofon Windows'ta kapalı kalmasın
        void RestoreMicForExit()
        {
            try
            {
                if (vol != null && muted && (Mode != 0 || lockMuted)) vol.SetMute(false, ref ctx);
            }
            catch { }
        }

        void OnSessionEnding(object s, SessionEndingEventArgs e) { RestoreMicForExit(); }

        // ───────── canlı ölçüm sadece gerektiğinde ─────────
        void UpdateLive()
        {
            if (frameTimer == null) return;
            if (LiveNeeded)
            {
                // panel açıkken ayarlanan kare hızı; sadece mini mod 30, sadece tepsi simgesi 10 kare/sn
                if (IsVisible) ApplyFps();
                else frameTimer.Interval = TimeSpan.FromMilliseconds(mini != null && mini.IsVisible ? 33 : 100);
                if (!frameTimer.IsEnabled) frameTimer.Start();
                if (!timerHiRes) { Native.timeBeginPeriod(1); timerHiRes = true; }
                if (connected && !cap.IsOpen) OpenCapture();
            }
            else
            {
                frameTimer.Stop();
                cap.Close();
                if (timerHiRes) { Native.timeEndPeriod(1); timerHiRes = false; } // tepside güç tüketimi normale döner
            }
        }

        void DeviceTick()
        {
            deviceTickN++;
            if (LiveNeeded || deviceTickN % 3 == 0) SyncFromDevice(); // dışarıdan susturma/gain değişimini yakala
            if (deviceTickN % 15 == 0) CheckDevice();                // bildirim kaçarsa yedek tarama
            if (deviceTickN % 2 == 0) { UpdateMicUsers(); AutoProfileTick(); }
            ExtrasTick();
            if (deviceTickN % 5 == 0 && LiveNeeded != (frameTimer.IsEnabled)) UpdateLive();
        }

        // ───────── kısayollar ─────────
        void OnHotkey(HookAction a)
        {
            switch (a)
            {
                case HookAction.ToggleMute:
                    if (vol == null) { Flash("MİKROFON BAĞLI DEĞİL", Ui.Red); return; }
                    if (Mode == 0) { ToggleMute(); if (!IsActive) Flash(muted ? "MİKROFON KAPALI" : "MİKROFON AÇIK", muted ? Ui.Red : Ui.Green); }
                    else
                    {
                        // bas-konuş modunda kısayol = kilit: tuşa basılı tutmadan açık (bas-konuş) / kapalı (bas-sustur) kalır
                        pttLatch = !pttLatch; pttHeld = false;
                        bool m = Mode == 1 ? !pttLatch : pttLatch;
                        SetMuted(m, cfg.Get("bip", true));
                        UpdateModeUi(); ApplyMute(false);
                        string t = pttLatch ? (Mode == 1 ? "BAS-KONUŞ KİLİTLİ: MİKROFON AÇIK" : "BAS-SUSTUR KİLİTLİ: MİKROFON KAPALI") : "KİLİT KALKTI";
                        Say(t, 3); Flash(t, m ? Ui.Red : Ui.Green);
                    }
                    break;
                case HookAction.GainUp:
                case HookAction.GainDown:
                    if (vol == null) return;
                    ApplyGain(gain + (a == HookAction.GainUp ? 2 : -2));
                    Flash("GAIN " + GainText.Text + "  ·  %" + Math.Round(gain), Ui.Accent);
                    break;
                case HookAction.Profile1: ApplyProfile(0, true); break;
                case HookAction.Profile2: ApplyProfile(1, true); break;
                case HookAction.Profile3: ApplyProfile(2, true); break;
                case HookAction.PttDown: OnPtt(true); break;
                case HookAction.PttUp: OnPtt(false); break;
                case HookAction.Report:
                    ShowPanel(); OpenSettings(); ShowPage(PageReport); StartReport();
                    break;
                case HookAction.Test:
                    ShowPanel(); if (settingsOpen) CloseSettings(); StartTest();
                    if (recording) Flash("TEST KAYDI: " + TestSeconds + " SANİYE KONUŞ", Ui.Red);
                    break;
            }
        }

        void Flash(string msg, Color c) { if (osd != null && cfg.Get("osd", true)) osd.Flash(Lang.Tx(msg), c); }

        // ───────── kilit ekranı ─────────
        void OnSessionSwitch(object s, SessionSwitchEventArgs e)
        {
            Dispatcher.BeginInvoke((Action)(() =>
            {
                if (!cfg.Get("kilitSustur", true) || vol == null) return;
                if (e.Reason == SessionSwitchReason.SessionLock || e.Reason == SessionSwitchReason.RemoteDisconnect || e.Reason == SessionSwitchReason.ConsoleDisconnect)
                {
                    if (!muted) { SetMuted(true, false); lockMuted = true; }
                }
                else if (e.Reason == SessionSwitchReason.SessionUnlock || e.Reason == SessionSwitchReason.ConsoleConnect || e.Reason == SessionSwitchReason.RemoteConnect)
                {
                    if (lockMuted)
                    {
                        lockMuted = false;
                        bool shouldBeMuted = Mode == 1 ? !pttLatch : Mode == 2 && pttLatch;
                        if (!shouldBeMuted) SetMuted(false, false);
                        Say("KİLİT AÇILDI — MİKROFON ESKİ HALİNE DÖNDÜ", 4);
                    }
                }
            }));
        }

        // ───────── varsayılan cihaz koruması ─────────
        string BroadcastId()
        {
            string id, name;
            try { var d = CoreAudio.FindCapture("NVIDIA Broadcast", out id, out name); if (d != null) Marshal_Release(d); return id; }
            catch { return null; }
        }
        static void Marshal_Release(object o) { try { System.Runtime.InteropServices.Marshal.ReleaseComObject(o); } catch { } }

        /// <summary>"Varsayılan" LED'inin ve korumanın hedefi: RODE ya da NVIDIA Broadcast mikrofonu.</summary>
        string DefaultTargetId() { return cfg.GetInt("korunan", 0) == 1 ? (BroadcastId() ?? devId) : devId; }

        void GuardDefault()
        {
            if (!cfg.Get("varsayilanKoru", false) || booting) return;
            if ((DateTime.Now - lastGuard).TotalSeconds < 3) return;
            string target = DefaultTargetId();
            if (target == null) return;
            string n1, n2;
            string c = CoreAudio.DefaultCaptureId(0, out n1), m = CoreAudio.DefaultCaptureId(2, out n2);
            if (c == target && m == target) return;
            lastGuard = DateTime.Now;
            try
            {
                CoreAudio.SetDefault(target);
                string from = c != target ? n1 : n2;
                string msg = "Windows varsayılan mikrofonu " + (from ?? "başka cihaz") + " yapmıştı, geri alındı.";
                Say("VARSAYILAN MİKROFON GERİ ALINDI", 5);
                if (!IsVisible) tray.ShowBalloonTip(3000, Lang.T("Varsayılan mikrofon korundu"), Lang.Tx(msg), System.Windows.Forms.ToolTipIcon.Info);
            }
            catch { }
        }

        // ───────── kablo takıldı / çıktı ─────────
        void OnConnectionChanged(bool on)
        {
            if (!connInit) { connInit = true; return; }
            if (!cfg.Get("kabloUyari", true)) return;
            if (on)
            {
                Flash("MİKROFON TEKRAR BAĞLANDI", Ui.Green);
                if (Mode == 1) SetMuted(true, false);
            }
            else
            {
                try { SystemSounds.Exclamation.Play(); } catch { }
                Flash("MİKROFON BAĞLANTISI KOPTU", Ui.Red);
                tray.ShowBalloonTip(4000, Lang.T("Mikrofon bağlantısı koptu"), Lang.T("Mikrofon çıkarıldı ya da USB kablosu gevşedi."), System.Windows.Forms.ToolTipIcon.Warning);
            }
        }

        // ───────── tekrarlayan patlama uyarısı ─────────
        void OnClipEvent()
        {
            var now = DateTime.Now;
            clipTimes.Enqueue(now);
            while (clipTimes.Count > 0 && (now - clipTimes.Peek()).TotalSeconds > 10) clipTimes.Dequeue();
            if (clipTimes.Count < 3 || !cfg.Get("patlamaUyari", true) || (now - lastClipAlert).TotalSeconds < 60) return;
            lastClipAlert = now;
            Say("SESİN ÜST ÜSTE PATLIYOR — GAIN'İ DÜŞÜR YA DA BİRAZ UZAKLAŞ", 7, Ui.Red);
            if (!IsActive) Flash("SESİN PATLIYOR — GAIN'İ DÜŞÜR", Ui.Red);
        }

        // ───────── mikrofonu kullanan programlar ─────────
        // Seçili mikrofondan ses alan programlar. NVIDIA Broadcast mikrofonu alıp sanal mikrofon olarak sunduğu için
        // onun üzerinden dinleyenler de zincir olarak gösterilir: "NVIDIA Broadcast → Discord".
        // (Windows'un gizlilik kaydı bunu göremiyor: Broadcast servis üzerinden açıyor, Discord kaydedilmiyor.)
        public List<string> MicUsers()
        {
            var res = new List<string>();
            if (devId == null) return res;
            foreach (var a in CoreAudio.ActiveCaptureAppsById(devId))
            {
                if (a.IndexOf("Broadcast", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var b = CoreAudio.ActiveCaptureApps("NVIDIA Broadcast");
                    res.Add(b.Count > 0 ? "NVIDIA Broadcast → " + string.Join(", ", b.ToArray()) : "NVIDIA Broadcast");
                }
                else res.Add(a);
            }
            return res;
        }

        void UpdateMicUsers()
        {
            var u = MicUsers();
            string t = u.Count == 0 ? "MİKROFONU KULLANAN: yok" : "MİKROFONU KULLANAN: " + string.Join("  ·  ", u.ToArray());
            t = Lang.Tx(t);
            if (UsersText != null && UsersText.Text != t)
            {
                UsersText.Text = t;
                UsersText.Foreground = new SolidColorBrush(u.Count == 0 ? Ui.C("#6A6A6A") : Ui.C("#A8A8A8"));
                UsersText.ToolTip = Lang.T(u.Count == 0 ? "Şu an hiçbir program bu mikrofondan ses almıyor (bu panel hariç)."
                    : "Şu an bu mikrofondan ses alan programlar. 'Broadcast → X': X, NVIDIA Broadcast'in temizlediği sesi kullanıyor.");
            }
            if (tray != null && connected) tray.Text = Trim63(Lang.T(muted ? "Mikrofon: SUSTURULDU" : "Mikrofon: açık") + (u.Count > 0 ? " · " + string.Join(", ", u.ToArray()) : ""));
        }

        static string Trim63(string s) { return s.Length > 63 ? s.Substring(0, 62) + "…" : s; } // tepsi ipucu sınırı

        // ───────── profiller ─────────
        void SeedProfiles()
        {
            for (int i = 0; i < 3; i++)
            {
                if (cfg.Get("p" + i + "_var", false)) continue;
                cfg.SetStr("p" + i + "_gain", (gain > 0 ? gain : 75).ToString("0.0", CultureInfo.InvariantCulture));
                cfg.Set("p" + i + "_mod", i == 0 ? 0 : 0);
                cfg.Set("p" + i + "_yazi", i != 1);   // YAYIN: ekran uyarısı kapalı (yayına girmesin)
                cfg.Set("p" + i + "_bip", i != 2);    // GECE: bip kapalı
                cfg.Set("p" + i + "_var", true);
            }
        }

        void SaveProfile(int i)
        {
            cfg.SetStr("p" + i + "_gain", gain.ToString("0.0", CultureInfo.InvariantCulture));
            cfg.Set("p" + i + "_mod", Mode);
            cfg.Set("p" + i + "_yazi", cfg.Get("yazi", true));
            cfg.Set("p" + i + "_bip", cfg.Get("bip", true));
            cfg.Set("p" + i + "_var", true);
            Say(ProfileNames[i] + " PROFİLİNE KAYDEDİLDİ", 3);
        }

        string ProfileSummary(int i)
        {
            if (!cfg.Get("p" + i + "_var", false)) return Lang.T("kaydedilmedi");
            double g; double.TryParse(cfg.GetStr("p" + i + "_gain", "75"), NumberStyles.Float, CultureInfo.InvariantCulture, out g);
            int m = cfg.GetInt("p" + i + "_mod", 0);
            return string.Format(Lang.T("Gain %{0:0} · {1} · uyarı {2} · bip {3}"), g, Lang.T(m == 0 ? "aç/kapa" : m == 1 ? "bas-konuş" : "bas-sustur"),
                Lang.T(cfg.Get("p" + i + "_yazi", true) ? "açık" : "kapalı"), Lang.T(cfg.Get("p" + i + "_bip", true) ? "açık" : "kapalı"));
        }

        void ApplyProfile(int i, bool announce)
        {
            if (!cfg.Get("p" + i + "_var", false)) { Say(ProfileNames[i] + " PROFİLİ KAYITLI DEĞİL — AYARLAR › PROFİLLER", 4); return; }
            double g; double.TryParse(cfg.GetStr("p" + i + "_gain", "75"), NumberStyles.Float, CultureInfo.InvariantCulture, out g);
            cfg.Set("yazi", cfg.Get("p" + i + "_yazi", true));
            cfg.Set("bip", cfg.Get("p" + i + "_bip", true));
            cfg.Set("mod", cfg.GetInt("p" + i + "_mod", 0));
            ApplyBeep();
            ApplyMode();
            if (vol != null) AnimateGainTo(g);
            cfg.Set("profil", i);
            UpdateProfileUi();
            if (announce) { Say("PROFİL: " + ProfileNames[i] + "  ·  " + ProfileSummary(i).ToUpperInvariant(), 4); Flash("PROFİL: " + ProfileNames[i], Ui.Accent); }
            if (settingsOpen && page == PageProfiles) ShowPage(PageProfiles, true);
        }

        void UpdateProfileUi()
        {
            int p = cfg.GetInt("profil", -1);
            if (ProfileText != null) ProfileText.Text = Lang.Tx("PROFİL: " + (p >= 0 && p < 3 ? ProfileNames[p] : "—") + (autoApplied ? " (OTO)" : ""));
        }

        Dictionary<string, int> Rules()
        {
            var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in cfg.GetStr("kurallar", "").Split(';'))
            {
                int eq = part.IndexOf('='); int v;
                if (eq > 0 && int.TryParse(part.Substring(eq + 1), out v) && v >= 0 && v < 3) d[part.Substring(0, eq).Trim()] = v;
            }
            return d;
        }

        void SaveRules(Dictionary<string, int> d)
        {
            cfg.SetStr("kurallar", string.Join(";", d.Select(kv => kv.Key + "=" + kv.Value).ToArray()));
        }

        // ön plandaki oyuna göre profil değiştir
        void AutoProfileTick()
        {
            string fg = Native.ForegroundProcessName();
            if (fg == null) return;
            string me = Process.GetCurrentProcess().ProcessName;
            if (fg.Equals(me, StringComparison.OrdinalIgnoreCase)) return;
            if (!fg.Equals("explorer", StringComparison.OrdinalIgnoreCase) && !fg.Equals("ShellExperienceHost", StringComparison.OrdinalIgnoreCase)
                && !fg.Equals("SearchHost", StringComparison.OrdinalIgnoreCase) && !fg.Equals("StartMenuExperienceHost", StringComparison.OrdinalIgnoreCase))
                lastForeign = fg;
            if (!cfg.Get("otoProfil", false)) return;
            int target;
            if (Rules().TryGetValue(fg, out target))
            {
                if (cfg.GetInt("profil", -1) != target || !autoApplied)
                {
                    if (!autoApplied) autoPrevProfile = cfg.GetInt("profil", -1);
                    autoApplied = true;
                    ApplyProfile(target, true);
                }
            }
            else if (autoApplied)
            {
                autoApplied = false;
                if (autoPrevProfile >= 0) ApplyProfile(autoPrevProfile, true); else UpdateProfileUi();
            }
        }

        // ───────── mini mod ─────────
        void ToggleMini()
        {
            if (mini.IsVisible) { mini.Hide(); cfg.Set("mini", false); }
            else { ShowMini(); cfg.Set("mini", true); }
        }

        void ShowMini()
        {
            int x = cfg.GetInt("miniX", int.MinValue), y = cfg.GetInt("miniY", int.MinValue);
            var vs = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            if (x != int.MinValue && vs.Contains(new Point(x + 20, y + 10))) { mini.Left = x; mini.Top = y; }
            else { mini.Left = SystemParameters.WorkArea.Right - 330; mini.Top = SystemParameters.WorkArea.Bottom - 70; }
            mini.SetAccent(Ui.Accent);
            mini.SetState(connected, muted);
            mini.Show();
            UpdateLive();
        }

        void UpdateMini(double dt)
        {
            if (mini == null || !mini.IsVisible) return;
            if (framePeak >= miniHold) miniHold = framePeak; else miniHold -= 18 * dt;
            mini.SetLevel(muted ? -90 : shownPeak, miniHold, vol != null ? GainText.Text : "—");
        }

        // ───────── pencere konumu ─────────
        void RestoreWindowPosition()
        {
            int x = cfg.GetInt("pencereX", int.MinValue), y = cfg.GetInt("pencereY", int.MinValue);
            if (x == int.MinValue) return;
            var vs = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            if (!vs.Contains(new Point(x + 60, y + 20))) return; // monitör çıkarılmışsa ortada aç
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = x; Top = y;
        }

        // ───────── kurulum / kaldırma ─────────
        void Install()
        {
            try
            {
                string src = ExePath;
                // çalışan kurulu kopya varsa önce kapanmasını iste
                Directory.CreateDirectory(InstallDir);
                File.Copy(src, InstalledExe, true);
                CreateShortcut(StartMenuLink(), InstalledExe);
                WriteUninstallEntry();
                if (StartupEnabled()) SetStartupPath(InstalledExe);
                Say("KURULUYOR… YENİ KOPYA AÇILIYOR", 3);
                Process.Start(new ProcessStartInfo(InstalledExe, "--wait --after-install") { UseShellExecute = true });
                exiting = true;
                Close();
            }
            catch (Exception ex) { Say("KURULAMADI: " + ex.Message, 8, Ui.Red); }
        }

        static string StartMenuLink()
        {
            return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Brand.Name + ".lnk");
        }

        static void CreateShortcut(string lnkPath, string target)
        {
            var t = Type.GetTypeFromProgID("WScript.Shell");
            object sh = Activator.CreateInstance(t);
            object lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { lnkPath });
            var lt = lnk.GetType();
            lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { target });
            lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { System.IO.Path.GetDirectoryName(target) });
            lt.InvokeMember("Description", BindingFlags.SetProperty, null, lnk, new object[] { "DeadMic — RØDE NT-USB için kontrol paneli" });
            lt.InvokeMember("IconLocation", BindingFlags.SetProperty, null, lnk, new object[] { target + ",0" });
            lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
            System.Runtime.InteropServices.Marshal.ReleaseComObject(lnk);
            System.Runtime.InteropServices.Marshal.ReleaseComObject(sh);
        }

        static void WriteUninstallEntry()
        {
            try
            {
                var v = Assembly.GetExecutingAssembly().GetName().Version;
                using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
                {
                    k.SetValue("DisplayName", Brand.Name);
                    k.SetValue("DisplayVersion", v.Major + "." + v.Minor + "." + v.Build);
                    k.SetValue("Publisher", Brand.Author + " · " + Brand.Group); k.SetValue("URLInfoAbout", Brand.Site);
                    k.SetValue("InstallLocation", InstallDir);
                    k.SetValue("DisplayIcon", InstalledExe + ",0");
                    k.SetValue("UninstallString", "\"" + InstalledExe + "\" --uninstall");
                    k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                    k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                    long kb = File.Exists(InstalledExe) ? new FileInfo(InstalledExe).Length / 1024 : 0;
                    k.SetValue("EstimatedSize", (int)kb, RegistryValueKind.DWord);
                    k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                }
            }
            catch { }
        }

        static void SetStartupPath(string exe)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) k.SetValue(RunName, "\"" + exe + "\" --tray");
        }

        /// <summary>"Uygulamalar" listesinden kaldır'a basınca çalışır (--uninstall).</summary>
        public static void Uninstall()
        {
            try { Lang.Cur = new Settings().GetInt("dil", Lang.Detect()); } catch { }
            var r = MessageBox.Show(Lang.T("DeadMic kaldırılsın mı?\n\nAyarların da silinsin mi?\nEvet = programı ve ayarları sil\nHayır = sadece programı sil"), Brand.Name, MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (r == MessageBoxResult.Cancel) return;
            // çalışan kopyaları düzgünce kapat (mikrofonu açık bırakarak)
            int quit = Native.RegisterWindowMessage("NTUSB_MikrofonPaneli_Cik");
            Native.PostMessage((IntPtr)0xffff, quit, IntPtr.Zero, IntPtr.Zero);
            System.Threading.Thread.Sleep(1500);
            foreach (var p in Process.GetProcessesByName(Brand.Name))
                if (p.Id != Process.GetCurrentProcess().Id) try { p.Kill(); } catch { }
            try { using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true)) if (k != null) k.DeleteValue(RunName, false); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }
            try { File.Delete(StartMenuLink()); } catch { }
            try { File.Delete(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Brand.Name + ".lnk")); } catch { } // kurulum programının eklediği
            string extra = r == MessageBoxResult.Yes ? " & rmdir /s /q \"" + Program.DataDir + "\"" : "";
            Process.Start(new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1 -n 3 > nul & rmdir /s /q \"" + InstallDir + "\"" + extra) { CreateNoWindow = true, UseShellExecute = false });
            MessageBox.Show(Lang.T("Kaldırıldı."), Brand.Name);
        }

        // ───────── tanılama raporu ─────────
        string ExportDiagnostics(string folder)
        {
            var sb = new StringBuilder();
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            sb.AppendLine(Brand.Name + " — tanılama raporu");
            sb.AppendLine("Tarih: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("Sürüm: " + v + (IsInstalled ? " (kurulu)" : " (taşınabilir: " + ExePath + ")"));
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                    sb.AppendLine("Windows: " + k.GetValue("ProductName") + " " + k.GetValue("DisplayVersion") + " (build " + k.GetValue("CurrentBuild") + "." + k.GetValue("UBR") + ")");
            }
            catch { }
            sb.AppendLine();
            sb.AppendLine("[Cihaz]");
            sb.AppendLine("Bağlı: " + connected + "  Ad: " + devName);
            sb.AppendLine("Kimlik: " + devId);
            sb.AppendLine("Sessiz: " + muted + "  Gain: %" + gain.ToString("0.0") + " (" + GainText.Text + ")");
            if (vol != null)
            {
                try
                {
                    float mn, mx, inc; vol.GetVolumeRange(out mn, out mx, out inc); uint hw; vol.QueryHardwareSupport(out hw);
                    sb.AppendLine("Gain aralığı: " + mn + " … " + mx + " dB, adım " + inc + "  Donanım desteği: 0x" + hw.ToString("X"));
                }
                catch { }
            }
            string n1, n2;
            CoreAudio.DefaultCaptureId(0, out n1); CoreAudio.DefaultCaptureId(2, out n2);
            sb.AppendLine("Windows varsayılanı: " + n1 + "   İletişim: " + n2);
            sb.AppendLine("NVIDIA Broadcast mikrofonu: " + (BroadcastId() != null ? "var" : "yok") + "   Çalışıyor: " + (Process.GetProcessesByName("NVIDIA Broadcast").Length > 0));
            sb.AppendLine("Mikrofonu kullanan: " + string.Join(", ", MicUsers().ToArray()));
            sb.AppendLine("Ses kanalı açık: " + cap.IsOpen + "  waveIn indeksi: " + WaveCapture.FindByEndpoint(devId, devName));
            sb.AppendLine();
            sb.AppendLine("[Kısayollar]");
            sb.AppendLine("Dinleyici kurulu: " + (hook != null && hook.Installed) + (hook != null && hook.LastError != 0 ? " (hata " + hook.LastError + ")" : ""));
            sb.AppendLine("Sustur: " + Ui.KeyName(cfg.GetInt("hkMods", 3), cfg.GetInt("hkKey", 0x4D)) + "   Mod: " + Mode + "   Bas-konuş tuşu: " + Ui.KeyName(0, cfg.GetInt("pttKey", 0x05)) + "   Kilit: " + pttLatch);
            sb.AppendLine();
            sb.AppendLine("[Ayarlar]");
            try { sb.AppendLine(File.ReadAllText(System.IO.Path.Combine(Program.DataDir, "ayarlar.ini"))); } catch { sb.AppendLine("(okunamadı)"); }
            sb.AppendLine("[Son hatalar]");
            try
            {
                string log = System.IO.Path.Combine(Program.DataDir, "hata.log");
                if (File.Exists(log)) { var lines = File.ReadAllLines(log); foreach (var l in lines.Skip(Math.Max(0, lines.Length - 60))) sb.AppendLine(l); }
                else sb.AppendLine("yok");
            }
            catch { }
            Directory.CreateDirectory(folder);
            string path = System.IO.Path.Combine(folder, "NT-USB tanılama " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss") + ".txt");
            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            return path;
        }

        // ───────── ses kontrolü raporu ─────────
        void StartReport()
        {
            if (recording || playing || measuring) return;
            if (!connected || !cap.IsOpen) { Say("MİKROFON BAĞLI DEĞİL", 3, Ui.Red); RenderReportState("Mikrofon bağlı değil."); return; }
            if (muted) { Say("MİKROFON SUSTURULMUŞ — ÖNCE SESİ AÇ", 3, Ui.Red); RenderReportState("Mikrofon susturulmuş. Önce sesi aç, sonra tekrar dene."); return; }
            rec.Clear();
            recSeconds = 10; recForReport = true;
            recording = true;
            recStart = DateTime.Now;
            SetBusy(true);
            RenderReportState(null);
        }

        void FinishReport(short[] pcm)
        {
            try { lastReport = Analyzer.Analyze(pcm, WaveCapture.Rate); }
            catch (Exception ex) { Program.Log(ex); lastReport = null; }
            if (lastReport != null) Say(string.Format(Lang.T("SES RAPORU HAZIR — PUAN {0}/100"), lastReport.Score), 6);
            if (settingsOpen && page == PageReport) ShowPage(PageReport, true);
        }
    }
}
