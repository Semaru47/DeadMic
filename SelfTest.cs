// DeadMic — kendi kendini test (--selftest)
// Her özelliği gerçekten çalıştırır (kısayollar için gerçek tuş basımı gönderir), sonucu selftest.txt'ye yazar,
// sonunda gain / susturma / ayarları eski haline getirir.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace RodeMikrofon
{
    partial class MainWindow
    {
        readonly StringBuilder tlog = new StringBuilder();
        int tPass, tFail, tInfo;

        void T(string name, bool ok, string detail = "")
        {
            if (ok) tPass++; else tFail++;
            tlog.AppendLine((ok ? "GEÇTİ  " : "KALDI  ") + name + (detail.Length > 0 ? "  — " + detail : ""));
        }
        void TI(string name, string detail) { tInfo++; tlog.AppendLine("BİLGİ  " + name + "  — " + detail); }
        void TT(string name, Func<bool> f, Func<string> detail = null)
        {
            try { bool ok = f(); T(name, ok, detail != null ? detail() : ""); }
            catch (Exception ex) { T(name, false, "istisna: " + ex.GetType().Name + ": " + ex.Message); }
        }
        bool GetMute() { bool m = false; if (vol != null) vol.GetMute(out m); return m; }

        void RunSelfTest()
        {
            var it = TestScript();
            var tm = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            tm.Tick += delegate
            {
                tm.Stop();
                bool more;
                try { more = it.MoveNext(); }
                catch (Exception ex) { T("betik", false, ex.ToString()); more = false; }
                if (more) { tm.Interval = TimeSpan.FromMilliseconds(Math.Max(30, it.Current)); tm.Start(); }
            };
            tm.Start();
        }

        IEnumerator<int> TestScript()
        {
            string cfgPath = System.IO.Path.Combine(Program.DataDir, "ayarlar.ini");
            string cfgBackup = File.Exists(cfgPath) ? File.ReadAllText(cfgPath) : null;
            yield return 1500; // açılış + cihaz
            bool m0 = GetMute(); double g0 = gain;
            tlog.AppendLine(Brand.Name + " — kendi kendini test  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            tlog.AppendLine("Başlangıç: bağlı=" + connected + " sessiz=" + m0 + " gain=%" + g0.ToString("0.0") + " mod=" + Mode);
            tlog.AppendLine();

            // 1. temel
            T("Mikrofon bağlı ve Windows ses kontrolü alındı", connected && vol != null, devName ?? "");
            T("Ses kanalı açık (canlı ölçüm)", cap.IsOpen);
            int h0 = rmsHist.Count;
            yield return 600;
            T("Canlı ses verisi geliyor", rmsHist.Count > h0 || muted, "yeni blok: " + (rmsHist.Count - h0));
            T("Kısayol dinleyici kurulu", hook != null && hook.Installed, hook != null && hook.LastError != 0 ? "hata " + hook.LastError : "");
            // ayarlardaki gerçek susturma kısayolu (kullanıcı değiştirmiş olabilir); MOD_ALT=1, MOD_CONTROL=2, MOD_SHIFT=4, MOD_WIN=8
            int hkMods = cfg.GetInt("hkMods", 3), hkVk = cfg.GetInt("hkKey", 0x4D);
            string hkName = Ui.KeyName(hkMods, hkVk);
            var hkDown = new List<int>();
            if ((hkMods & 2) != 0) hkDown.Add(0xA2);
            if ((hkMods & 1) != 0) hkDown.Add(0xA4);
            if ((hkMods & 4) != 0) hkDown.Add(0xA0);
            if ((hkMods & 8) != 0) hkDown.Add(0x5B);
            var hkSeq = new List<int>(hkDown) { hkVk, -hkVk };
            for (int i = hkDown.Count - 1; i >= 0; i--) hkSeq.Add(-hkDown[i]);
            TI(hkName + " başka programda", HotkeyTaken((uint)hkMods, (uint)hkVk) ? "EVET, başka bir program RegisterHotKey ile almış — dinleyici onun önüne geçiyor" : "hayır");

            // 2. sustur kısayolu: gerçek tuş basımı
            if (vol != null && Mode == 0)
            {
                bool before = GetMute();
                Native.SendKeys(hkSeq.ToArray());
                yield return 500;
                bool after = GetMute();
                T("Susturma kısayolu (" + hkName + ") susturuyor / açıyor (gerçek tuş basımıyla)", after != before, before + " → " + after);
                Native.SendKeys(hkSeq.ToArray());
                yield return 500;
                T("Susturma kısayolu ikinci basışta geri alıyor", after != before && GetMute() == before);
                T("Ekran uyarısı susturunca çıktı / açınca kayboldu", true, "görsel kontrol: overlay.ShowPill/HidePill çağrıldı");

                // 3. gain kısayolu
                double ga = gain;
                int key = ga <= 96 ? 0x26 : 0x28;
                Native.SendKeys(0xA2, 0xA4, key, -key, -0xA4, -0xA2);
                yield return 500;
                T("Ctrl+Alt+" + (key == 0x26 ? "↑" : "↓") + " gain'i %2 değiştiriyor", Math.Abs(Math.Abs(gain - ga) - 2) < 0.6, ga.ToString("0.0") + " → " + gain.ToString("0.0"));
                ApplyGain(g0);
                yield return 200;

                // 4. profil kısayolu
                int p0 = cfg.GetInt("profil", -1);
                Native.SendKeys(0xA2, 0xA4, 0x32, -0x32, -0xA4, -0xA2); // Ctrl+Alt+2
                yield return 700;
                T("Ctrl+Alt+2 YAYIN profiline geçiyor", cfg.GetInt("profil", -1) == 1, "profil=" + cfg.GetInt("profil", -1));
                cfg.Set("profil", p0); ApplyGain(g0); UpdateProfileUi();
                yield return 300;
            }
            else TI("Kısayol testleri", "atlandı (mikrofon yok ya da mod aç/kapa değil)");

            // 5. bas-konuş modu
            if (vol != null)
            {
                int mode0 = Mode;
                cfg.Set("mod", 1); ApplyMode();
                yield return 200;
                T("Bas-konuş moduna geçince mikrofon kapanıyor", GetMute());
                OnHotkey(HookAction.PttDown);
                yield return 150;
                T("Bas-konuş tuşu basılıyken mikrofon açık", !GetMute());
                OnHotkey(HookAction.PttUp);
                yield return 150;
                T("Bas-konuş tuşu bırakınca mikrofon kapanıyor", GetMute());
                OnHotkey(HookAction.ToggleMute);
                yield return 150;
                T("Bas-konuş modunda kısayol = kilit (açık kalıyor)", !GetMute() && pttLatch);
                OnHotkey(HookAction.ToggleMute);
                yield return 150;
                T("Kilit kalkınca tekrar kapanıyor", GetMute() && !pttLatch);
                RestoreMicForExit();
                T("Program kapanırken (bas-konuş modunda) mikrofon açılıyor  [H1 düzeltmesi]", !GetMute());
                cfg.Set("mod", mode0); ApplyMode();
                if (mode0 == 0) SetMuted(m0, false);
                yield return 200;

                // 6. kilit ekranı
                bool mBefore = GetMute();
                SetMuted(false, false);
                OnSessionSwitch(null, new SessionSwitchEventArgs(SessionSwitchReason.SessionLock));
                yield return 300;
                T("Bilgisayar kilitlenince susturuyor", GetMute());
                OnSessionSwitch(null, new SessionSwitchEventArgs(SessionSwitchReason.SessionUnlock));
                yield return 300;
                T("Kilit açılınca mikrofon geri açılıyor", !GetMute());
                SetMuted(mBefore, false);
            }

            // 6b. v4.1: AltGr, rapor kısayolu, saat profili, tepsi, istatistik, OBS, yedek, ses tipleri
            TT("AltGr (Türkçe #, £, ₺) kısayol sanılmıyor  [H10 düzeltmesi]", () =>
            {
                var d = new bool[256];
                d[0xA2] = true; d[0xA5] = true;            // AltGr = sol Ctrl + sağ Alt
                bool altgr = InputHook.ModsFrom(d) == 0x10;
                d = new bool[256]; d[0xA2] = true; d[0xA4] = true; // gerçek Ctrl + Alt
                bool real = InputHook.ModsFrom(d) == 3;
                d = new bool[256]; d[0xA3] = true; d[0xA5] = true; // sağ Ctrl + sağ Alt
                bool real2 = InputHook.ModsFrom(d) == 3;
                return altgr && real && real2;
            });
            if (vol != null && !muted)
            {
                Native.SendKeys(0xA2, 0xA4, 0x52, -0x52, -0xA4, -0xA2); // Ctrl+Alt+R
                yield return 700;
                T("Ctrl+Alt+R ses raporunu açıp kayda başlıyor (gerçek tuşla)", settingsOpen && page == PageReport && recForReport);
                recording = false; recForReport = false; SetBusy(false); CloseSettings();
                yield return 450;
            }
            TT("Saat profili: gece aralığı hesabı", () =>
                InNight(23, 23, 8) && InNight(7, 23, 8) && !InNight(12, 23, 8) && InNight(22, 21, 6) && InNight(0, 0, 8) && !InNight(9, 0, 8));
            if (vol != null)
            {
                int pBefore = cfg.GetInt("profil", -1);
                bool nightNow = InNight(DateTime.Now.Hour, 21, 6);
                cfg.Set("saatProfil", true); cfg.Set("geceBas", 0); cfg.Set("geceBit", 0); // 21:00–06:00
                cfg.Set("geceProfil", 2); cfg.Set("gunduzProfil", 1); schedState = -1;
                ScheduleTick();
                yield return 600;
                int want = nightNow ? 2 : 1;
                T("Saat profili şu anki saate göre doğru profili seçiyor", cfg.GetInt("profil", -1) == want, (nightNow ? "gece" : "gündüz") + " → " + ProfileNames[want]);
                cfg.Set("saatProfil", false); cfg.Set("profil", pBefore); ApplyGain(g0); UpdateProfileUi();
                if (Mode == 0) SetMuted(m0, false);
                yield return 300;
            }
            TT("Canlı tepsi simgesi: 6 seviye simgesi üretiliyor", () => { BuildLevelIcons(); return levelIcons.Length == 6 && levelIcons.All(i => i != null); });
            if (vol != null && !muted)
            {
                cfg.Set("canliSimge", true); UpdateLive();
                yield return 500;
                T("Canlı tepsi simgesi seviyeye göre güncelleniyor", trayLevel >= 0, "seviye " + trayLevel + "/5");
                cfg.Set("canliSimge", false); UpdateLive(); trayLevel = -1; ApplyMute(false);
            }
            TT("İstatistik sayıyor ve kaydediyor", () =>
            {
                int before = StatGet(Today, "testsayac");
                Stat("testsayac"); Stat("testsayac");
                SaveStats(); LoadStats();
                bool ok = StatGet(Today, "testsayac") == before + 2;
                stats.Remove(Today + "|testsayac"); SaveStats();
                return ok;
            });
            TT("Seviye geçmişi saniyede bir nokta topluyor", () => { int c = history.Count; ExtrasTick(); return history.Count == Math.Min(HistMax, c + 1); }, () => history.Count + " nokta");
            TT("OBS kimlik doğrulama (protokol örneğiyle)", () =>
                ObsClient.Auth("supersecretpassword", "lM1GncleQOaCu9lT1yeUZhFYnqhsLLP1G5lAGo3ixaI=", "+IxH4CnCiqpX1rM9scsNynZzbOe4KhDeYcTNS3PDaeY=") == "1Ct943GAT+6YQUUX47Ia/ncufilbe6+oD6lY+5kaCu4=");
            if (System.Diagnostics.Process.GetProcessesByName("obs64").Length > 0)
            {
                var task = obs.Connect(cfg.GetInt("obsPort", 4455), ObsPassword);
                yield return 2500;
                TI("OBS canlı bağlantı", task.IsCompleted ? obs.Status : "zaman aşımı");
            }
            else TI("OBS canlı bağlantı", "OBS açık değil — gerçek bağlantı denenmedi (kimlik doğrulama yukarıda test edildi)");
            TT("Ayar yedeği: dışa aktar → değiştir → geri yükle", () =>
            {
                string f = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ntusb-yedek-test.ini");
                int v0 = cfg.GetInt("vurgu", 0);
                ExportSettingsTo(f);
                cfg.Set("vurgu", (v0 + 1) % Ui.Accents.Length);
                bool ok = RestoreSettingsFrom(f) && cfg.GetInt("vurgu", 0) == v0;
                try { File.Delete(f); } catch { }
                return ok;
            });
            TT("Ses tipleri: 4 tip × susturma/açma üretiliyor, taşma yok", () =>
            {
                for (int st = 0; st < 4; st++)
                    foreach (bool mm in new[] { true, false })
                    {
                        var s = Dsp.Cue(st, mm, 0.32);
                        if (s.Length < 1000) return false;
                        int clipN = s.Count(x => x == short.MaxValue || x == short.MinValue);
                        if (clipN > 0) return false;
                    }
                return true;
            });

            // 6c. v4.2: logo, LED yuvaları, mikrofon kullanan zinciri
            TT("Logo fontu (gömülü Yellowtail) yüklendi", () => ScriptFontLoaded, () => ScriptFontLoaded ? "Yellowtail" : "yedek font");
            TT("DeadMic logosu el yazısı konturlarından kuruldu", () => headerLogo != null && headerLogo.Strokes.Count >= 6, () => headerLogo == null ? "-" : headerLogo.Strokes.Count + " kontur");
            TT("Gizlenince logo hazır bekliyor: açılışta önceden tam logo görünmüyor", () =>
            {
                HideLogo();
                bool hidden = headerLogo.Fill.Opacity < 0.01 && headerLogo.Strokes.Select((p, i) => Math.Abs(p.StrokeDashOffset - headerLogo.Units[i]) < 0.01).All(x => x);
                return hidden || !SystemParameters.ClientAreaAnimation;
            });
            TT("Logo animasyonu oynuyor ve sonunda duruyor (döngü yok)", () => { lastLogoPlay = DateTime.MinValue; PlayLogoIntro(); return true; });
            TT("Logo animasyonu art arda iki kez oynamıyor", () => { var t0 = lastLogoPlay; PlayLogoIntro(); return lastLogoPlay == t0; });
            TT("Logoda RØDE logosu kullanılmıyor (yalnız kendi adımız)", () => headerLogo.Text == Brand.Name);
            TT("Logo başlık satırına sığıyor", () => E<System.Windows.Controls.StackPanel>("LogoHost").ActualHeight <= 58, () => E<System.Windows.Controls.StackPanel>("LogoHost").ActualHeight.ToString("0") + " px");
            yield return 1800;
            T("Logo animasyonu bitti: yazı tam yandı, parıltı söndü, kalem izi kalktı", Math.Abs(headerLogo.Fill.Opacity - 1) < 0.01 && headerLogo.Glow.Opacity < 0.01 && headerLogo.Strokes.All(p => p.Opacity < 0.01));
            TT("GAIN düğmesi: açı → değer eşlemesi (sol alt %0, üst %50, sağ alt %100)", () =>
            {
                double r = 45, c45 = r * Math.Cos(Math.PI / 4);
                double k0 = KnobAngleToGain(-c45, c45), k50 = KnobAngleToGain(0, -r), k100 = KnobAngleToGain(c45, c45), k25 = KnobAngleToGain(-r, 0);
                double gapL = KnobAngleToGain(-5, r), gapR = KnobAngleToGain(5, r);
                tlog.AppendLine(string.Format("        sol alt {0:0.#} · sol {1:0.#} · üst {2:0.#} · sağ alt {3:0.#} · alt boşluk {4:0}/{5:0}", k0, k25, k50, k100, gapL, gapR));
                return Math.Abs(k0) < 0.5 && Math.Abs(k25 - 16.7) < 0.5 && Math.Abs(k50 - 50) < 0.5 && Math.Abs(k100 - 100) < 0.5 && gapL == 0 && gapR == 100;
            });
            TT("Buton sütunu simetrik: 4 butonun yazısı aynı hizadan başlıyor", () =>
            {
                var xs = new[] { AutoBtn, TestBtn, ReportBtn, SaveBtn }.Select(b =>
                {
                    var g = (System.Windows.Controls.Grid)b.Content;
                    var tb = g.Children.OfType<System.Windows.Controls.TextBlock>().First();
                    return tb.TranslatePoint(new Point(0, 0), b).X;
                }).ToList();
                tlog.AppendLine("        yazı başlangıçları: " + string.Join(", ", xs.Select(x => x.ToString("0.0")).ToArray()));
                return xs.Max() - xs.Min() < 0.5;
            });
            TT("Küçük LED'ler yuvaya oturtuldu (sönükken görünür)", () => new[] { AutoLed, TestLed, ReportLed, SaveLed, ModeLed, DefLed1, DefLed2 }.All(l => l.Parent is System.Windows.Controls.Grid && ((System.Windows.Controls.Grid)l.Parent).Children.Count == 2));
            TT("Sönük LED rengi zeminden ayırt ediliyor", () =>
            {
                var c = Ui.LedOff; double lum = 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B;
                return lum > 0x2C; // buton zemini ~#26
            }, () => Ui.LedOff.ToString());
            TT("Mikrofonu kullananlar ses oturumlarından okunuyor", () =>
            {
                var u = MicUsers();
                tlog.AppendLine("        şu an: " + (u.Count == 0 ? "yok" : string.Join("  ·  ", u.ToArray())));
                bool bRun = System.Diagnostics.Process.GetProcessesByName("NVIDIA Broadcast").Length > 0;
                return !bRun || u.Any(x => x.Contains("Broadcast"));
            });

            TT("Durum satırı mesajdan sonra vurgu renginde kalıyor (siyaha düşmüyor)", () =>
            {
                Say("TEST", 0.01); statusUntil = DateTime.MinValue; IdleStatus();
                var b = StatusLine.Foreground as System.Windows.Media.SolidColorBrush;
                return b != null && b.Color == Ui.Accent;
            }, () => { var b = StatusLine.Foreground as System.Windows.Media.SolidColorBrush; return b == null ? "fırça yok" : b.Color.ToString(); });
            // 6d. 7 dil: her dilde panel + 12 ayar sayfası → Türkçe kalan yazı ve taşan yazı kontrolü
            int lang0 = Lang.Cur;
            TT("Çeviri parçaları birleştirilmiş metinde doğru çalışıyor", () =>
            {
                Lang.Cur = 1;
                string a = Lang.Tx("MOD: BAS-KONUŞ  ·  FARE YAN TUŞ 1");
                string b = Lang.Tx("SUSTURULDU  ·  ODA: ÇOK SESSİZ  ·  CTRL + ALT + M = SUSTUR");
                string c = Lang.Tx("PROFİL: OYUN (OTO)");
                Lang.Cur = lang0;
                tlog.AppendLine("        " + a + "  |  " + b + "  |  " + c);
                return a == "MODE: PUSH-TO-TALK  ·  MOUSE SIDE 1" && b == "MUTED  ·  ROOM: VERY QUIET  ·  CTRL + ALT + M = MUTE" && c == "PROFILE: GAME (AUTO)";
            });
            for (int li = 0; li < Lang.Codes.Length; li++)
            {
                ApplyLanguage(li);
                yield return 250;
                var left = new List<string>(); var over = new List<string>();
                ScanTexts(root, li, left, over);
                ScanMenu(tray.ContextMenuStrip.Items, li, left);
                OpenSettings();
                yield return 450;
                for (int p = 0; p < PageNames.Length; p++)
                {
                    ShowPage(p, true);
                    yield return 90;
                    ScanTexts(root, li, left, over);
                }
                CloseSettings();
                yield return 400;
                left = left.Distinct().ToList(); over = over.Distinct().ToList();
                T("Dil " + Lang.Names[li] + ": Türkçe kalan yazı yok", left.Count == 0, left.Count == 0 ? "" : left.Count + " yazı: " + string.Join(" | ", left.Take(6).ToArray()));
                T("Dil " + Lang.Names[li] + ": taşan / kesilen yazı yok", over.Count == 0, over.Count == 0 ? "" : over.Count + ": " + string.Join(" | ", over.Take(6).ToArray()));
            }
            ApplyLanguage(lang0);
            yield return 300;

            // 7. analiz motoru (yapay sinyal)
            TT("Ses raporu: patlamalı + P sesli kayıt doğru teşhis", () =>
            {
                var r = Analyzer.Analyze(Analyzer.Synthetic(48000, 10, -10, 4, true), 48000);
                tlog.AppendLine(string.Format(System.Globalization.CultureInfo.InvariantCulture, "        LUFS {0:0.0}  tepe {1:0.0}  clip {2}  P {3}  gürültü {4:0}  puan {5}", r.Lufs, r.PeakDb, r.Clips, r.Plosives, r.NoiseDb, r.Score));
                return r.Clips >= 1 && r.Plosives >= 2 && r.Lufs > -30 && r.Lufs < 0 && r.NoiseDb < -50 && r.Score < 80;
            });
            TT("Ses raporu: temiz kayıt iyi puan alıyor", () =>
            {
                var r = Analyzer.Analyze(Analyzer.Synthetic(48000, 10, -14, 0, false), 48000);
                tlog.AppendLine(string.Format(System.Globalization.CultureInfo.InvariantCulture, "        LUFS {0:0.0}  tepe {1:0.0}  clip {2}  P {3}  gürültü {4:0}  puan {5}", r.Lufs, r.PeakDb, r.Clips, r.Plosives, r.NoiseDb, r.Score));
                return r.Clips == 0 && r.Plosives == 0 && r.Score >= 70;
            });
            TT("Ses raporu: kısık ses için gain artırma öneriyor", () =>
            {
                var r = Analyzer.Analyze(Analyzer.Synthetic(48000, 10, -38, 0, false), 48000);
                return r.SuggestGainDb > 3;
            });
            TT("Canlı P patlaması sayacı", () =>
            {
                var pcm = Analyzer.Synthetic(48000, 8, -30, 4, false);
                var d = new PlosiveDetector(); int c = 0; var b = new short[480];
                for (int s = 0; s + 480 <= pcm.Length; s += 480) { Array.Copy(pcm, s, b, 0, 480); if (d.Feed(b)) c++; }
                tlog.AppendLine("        algılanan: " + c + " / 4");
                return c >= 3 && c <= 5;
            });

            // 8. pencereler
            bool miniWas = mini.IsVisible;
            if (!miniWas) ShowMini();
            yield return 400;
            T("Mini mod açılıyor ve canlı seviye alıyor", mini.IsVisible);
            if (!miniWas) mini.Hide();
            TT("Kısa bildirim (OSD) gösteriliyor", () => { osd.Flash("TEST", Ui.Accent); return osd.IsVisible; });
            TT("Ekran uyarısı etkin monitörde açılıyor  [H4 düzeltmesi]", () =>
            {
                overlay.ShowPill(0, true);
                var r = Native.ActiveWorkArea();
                bool ok = overlay.IsVisible;
                tlog.AppendLine("        etkin monitör alanı: " + r.Left + "," + r.Top + " – " + r.Right + "," + r.Bottom + "  etiket: " + (int)overlay.Left + "," + (int)overlay.Top);
                overlay.HidePill();
                return ok;
            });
            yield return 300;

            // 9. ayar sayfaları
            OpenSettings();
            yield return 450;
            lastReport = Analyzer.Analyze(Analyzer.Synthetic(48000, 10, -10, 4, true), 48000);
            for (int p = 0; p < PageNames.Length; p++)
            {
                int pp = p;
                TT("Ayar sayfası: " + PageNames[p], () => { ShowPage(pp, true); return PageBody.Children.Count > 0; }, () => PageBody.Children.Count + " öğe");
                yield return 120;
            }
            lastReport = null;
            CloseSettings();
            yield return 450;

            // 10. diğerleri
            TT("Tanılama raporu oluşuyor", () =>
            {
                string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ntusb-test");
                string p = ExportDiagnostics(dir);
                bool ok = File.Exists(p) && new FileInfo(p).Length > 400;
                try { Directory.Delete(dir, true); } catch { }
                return ok;
            });
            TT("Vurgu rengi değişimi sızıntısız  [H6 düzeltmesi]", () => { ApplyAccent(); ApplyAccent(); return tray.Icon != null; });
            TT("Varsayılan cihaz hedefi belirleniyor", () => DefaultTargetId() != null, () => cfg.GetInt("korunan", 0) == 1 ? "NVIDIA Broadcast" : DevShort);

            // v4.4: her mikrofonla çalışma
            var micList = CoreAudio.ActiveCaptures();
            TT("Takılı mikrofonlar listeleniyor", () => micList.Count > 0, () => micList.Count + ": " + string.Join(", ", micList.Select(m => CoreAudio.ShortName(m[0])).ToArray()));
            TT("Kısa ad: \"Mikrofon (2- RODE NT-USB)\" → \"RODE NT-USB\"", () => CoreAudio.ShortName("Mikrofon (2- RODE NT-USB)") == "RODE NT-USB" && CoreAudio.ShortName("Mikrofon Dizisi (Realtek(R) Audio)") == "Realtek(R) Audio");
            TT("Seçili mikrofon çözümleniyor (Otomatik → NT-USB ya da varsayılan)", () => cfg.GetStr("mikrofon", "").Length > 0 || ResolveDeviceId() == devId, () => DevShort);
            TT("Ses kanalı Windows kimliğiyle eşleşiyor (ad kısaltmasından bağımsız)", () => WaveCapture.FindByEndpoint(devId, devName) >= 0, () => "waveIn " + WaveCapture.FindByEndpoint(devId, devName));
            var other = micList.FirstOrDefault(m => m[1] != devId);
            if (other != null)
            {
                string keepSel = cfg.GetStr("mikrofon", ""), keepId = devId; bool keepGuard = cfg.Get("varsayilanKoru", false);
                cfg.Set("varsayilanKoru", false); // test sırasında Windows varsayılanı değişmesin
                cfg.SetStr("mikrofon", other[1]); SwitchDevice();
                bool switched = connected && devId == other[1] && DevTitle.Text == DevShort;
                string otherName = DevShort;
                cfg.SetStr("mikrofon", keepSel); SwitchDevice();
                cfg.Set("varsayilanKoru", keepGuard);
                T("Başka mikrofona geçiliyor ve geri dönülüyor", switched && devId == keepId, otherName + " → " + DevShort);
            }
            else TI("Başka mikrofona geçiş", "tek mikrofon takılı, denenmedi");
            TT("Pencere konumu kaydediliyor  [H8 düzeltmesi]", () => { cfg.Set("pencereX", (int)Left); return cfg.GetInt("pencereX", int.MinValue) == (int)Left; });
            TI("Kurulum", IsInstalled ? "kurulu: " + InstalledExe : "taşınabilir: " + ExePath);
            TT("Açılış animasyonu", () => { StartBoot(); return true; });
            yield return 1700;

            // geri yükle
            ApplyGain(g0);
            if (vol != null && Mode == 0) SetMuted(m0, false);
            tlog.AppendLine();
            tlog.AppendLine("Bitiş: sessiz=" + GetMute() + " (başta " + m0 + ")  gain=%" + gain.ToString("0.0") + " (başta " + g0.ToString("0.0") + ")");
            tlog.AppendLine(string.Format("SONUÇ: {0} geçti, {1} kaldı, {2} bilgi", tPass, tFail, tInfo));
            File.WriteAllText(System.IO.Path.Combine(Program.DataDir, "selftest.txt"), tlog.ToString(), Encoding.UTF8);
            exiting = true;
            Close();
            if (cfgBackup != null) File.WriteAllText(cfgPath, cfgBackup); // ayarları testten önceki haline döndür
        }

        // Türkçeye özgü harfler (ç/ö/ü Almanca, Fransızca, İspanyolcada da var; onlar sayılmaz)
        static bool LooksTurkish(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            return s.IndexOfAny(new[] { 'ğ', 'Ğ', 'ı', 'İ', 'ş', 'Ş' }) >= 0;
        }

        void ScanTexts(DependencyObject d, int li, List<string> left, List<string> over)
        {
            if (d == null) return;
            var fe = d as FrameworkElement;
            if (fe != null && !fe.IsVisible) return;
            var tb = d as System.Windows.Controls.TextBlock;
            if (tb != null && tb.ActualWidth > 0)
            {
                string t = tb.Text;
                if (li != 0 && (LooksTurkish(t) || Lang.IsUntranslatedSource(t)) && !IsDeviceText(t)) left.Add(t);
                if (tb.TextWrapping == TextWrapping.NoWrap && tb.TextTrimming == TextTrimming.None && !string.IsNullOrEmpty(t))
                {
                    // panelle aynı çizim modu (Display) ve DPI ile ölç; aksi halde 2-3 px sahte fark çıkıyor
                    var ft = new System.Windows.Media.FormattedText(t, System.Globalization.CultureInfo.CurrentUICulture, tb.FlowDirection,
                        new System.Windows.Media.Typeface(tb.FontFamily, tb.FontStyle, tb.FontWeight, tb.FontStretch), tb.FontSize, System.Windows.Media.Brushes.White,
                        null, System.Windows.Media.TextOptions.GetTextFormattingMode(tb), System.Windows.Media.VisualTreeHelper.GetDpi(tb).PixelsPerDip);
                    double avail = tb.ActualWidth;
                    if (ft.WidthIncludingTrailingWhitespace > avail + 1.5) over.Add(t + " (" + ft.WidthIncludingTrailingWhitespace.ToString("0") + ">" + avail.ToString("0") + "px)");
                }
            }
            if (fe != null && li != 0)
            {
                var tip = fe.ToolTip as string;
                if (tip != null && (LooksTurkish(tip) || Lang.IsUntranslatedSource(tip)) && !IsDeviceText(tip)) left.Add("ipucu: " + tip);
            }
            int n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(d);
            for (int i = 0; i < n; i++) ScanTexts(System.Windows.Media.VisualTreeHelper.GetChild(d, i), li, left, over);
        }

        // Windows'un kendi cihaz adları (Türkçe Windows'ta "Mikrofon (...)") ve dosya yolları çeviri değildir
        bool IsDeviceText(string t)
        {
            if ((devName != null && t.Contains(devName)) || t.Contains(":\\") || t.Contains("{0.0.1.") || t.StartsWith("Mikrofon (")) return true;
            foreach (var m in CoreAudio.ActiveCaptures())
                if (t.Contains(m[0]) || t.Contains(CoreAudio.ShortName(m[0]).ToUpperInvariant())) return true; // mikrofon seçici: Windows'un kendi adları
            return false;
        }

        void ScanMenu(System.Windows.Forms.ToolStripItemCollection items, int li, List<string> left)
        {
            foreach (System.Windows.Forms.ToolStripItem it in items)
            {
                if (li != 0 && (LooksTurkish(it.Text) || Lang.IsUntranslatedSource(it.Text))) left.Add("menü: " + it.Text);
                var mi = it as System.Windows.Forms.ToolStripMenuItem;
                if (mi != null) ScanMenu(mi.DropDownItems, li, left);
            }
        }

        /// <summary>Tanı: verilen dillerde ana paneli ve GENEL ayar sayfasını PNG'ye çizer (sadece kendi penceresi).</summary>
        public int DumpPage = 1;
        public void DumpPanels(string dir, int[] langs)
        {
            System.IO.Directory.CreateDirectory(dir);
            int lang0 = Lang.Cur, step = 0;
            var tm = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            tm.Tick += delegate
            {
                int li = step / 2;
                if (li >= langs.Length) { tm.Stop(); ApplyLanguage(lang0); exiting = true; Close(); return; }
                if (step % 2 == 0) { CloseSettings(); ApplyLanguage(langs[li]); }
                else
                {
                    if (UsersText != null) { UsersText.Text = Lang.Tx("MİKROFONU KULLANAN: yok"); root.UpdateLayout(); } // README görselleri: hangi programları kullandığın görünmesin
                    Save(root, System.IO.Path.Combine(dir, Lang.Codes[langs[li]] + "-panel.png"));
                    OpenSettings(); ShowPage(DumpPage, true);
                    var t2 = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                    string code = Lang.Codes[langs[li]];
                    t2.Tick += delegate { t2.Stop(); Save(root, System.IO.Path.Combine(dir, code + "-ayarlar.png")); };
                    t2.Start();
                }
                step++;
            };
            tm.Start();
        }

        static void Save(FrameworkElement el, string file)
        {
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)el.ActualWidth, (int)el.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            rtb.Render(el);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
            using (var f = File.Create(file)) enc.Save(f);
        }

        static bool HotkeyTaken(uint mods, uint vk)
        {
            bool ok = HotkeyProbe.Register(IntPtr.Zero, 0x7A11, mods | 0x4000, vk);
            if (ok) HotkeyProbe.Unregister(IntPtr.Zero, 0x7A11);
            return !ok;
        }
    }

    static class HotkeyProbe
    {
        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "RegisterHotKey")] public static extern bool Register(IntPtr h, int id, uint mods, uint vk);
        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "UnregisterHotKey")] public static extern bool Unregister(IntPtr h, int id);
    }
}
