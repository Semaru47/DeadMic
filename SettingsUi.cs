// DeadMic — Ayarlar ekranı
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Media;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace RodeMikrofon
{
    partial class MainWindow
    {
        static readonly string[] PageNames = { "GENEL", "KISAYOLLAR", "PROFİLLER", "BİLDİRİMLER", "ÖLÇÜM", "SES RAPORU", "İSTATİSTİK", "OBS", "KAYIT", "GÖRÜNÜM", "CİHAZ", "HAKKINDA" };
        static readonly string[] PageSubs =
        {
            "Başlangıç, tepsi, kilit ekranı ve varsayılan cihaz koruması",
            "Susturma kısayolu, bas-konuş modu, gain / rapor / test kısayolları",
            "Oyun / yayın / gece ayarları; oyuna ve saate göre otomatik geçiş",
            "Susturunca ekranda uyarı, ses tipi ve uyarılar",
            "VU metre, analizör ve otomatik gain",
            "10 saniye konuş: ses yüksekliği, gürültü, patlama ve tavsiyeler",
            "Son 30 dakikanın seviye grafiği ve günlük kullanım",
            "Susturunca OBS'teki mikrofonu da sustur",
            "Test kaydı süresi ve kayıt klasörü",
            "Renk, kadran, animasyon, mini mod ve canlı tepsi simgesi",
            "Mikrofon seçimi, NVIDIA Broadcast ve Windows ses ayarları",
            "Sürüm, kurulum, yedek, tanılama ve ayar dosyası"
        };
        const int PageProfiles = 2, PageReport = 5, PageStats = 6, PageObs = 7, PageDevice_ = 10, PageAbout_ = 11;

        int page;
        readonly TranslateTransform navT = new TranslateTransform();
        int captureTarget; // 0 yok, 1 susturma kısayolu, 2 bas-konuş tuşu
        Border captureBox;
        ScaleTransform reportBar; TextBlock reportCountdown;

        void BuildNav()
        {
            NavList.Children.Clear();
            for (int i = 0; i < PageNames.Length; i++)
            {
                int idx = i;
                var tb = new TextBlock { Text = Lang.T(PageNames[i]), FontSize = 12.5, Foreground = new SolidColorBrush(Ui.C("#8A8A8A")), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 6, 0), TextTrimming = TextTrimming.CharacterEllipsis };
                var item = new Grid { Height = 32, Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = Lang.T(PageSubs[i]) };
                item.Children.Add(tb);
                item.MouseEnter += delegate { if (page != idx) tb.Foreground = new SolidColorBrush(Ui.C("#D0D0D0")); };
                item.MouseLeave += delegate { if (page != idx) tb.Foreground = new SolidColorBrush(Ui.C("#8A8A8A")); };
                item.MouseLeftButtonUp += delegate { ShowPage(idx); };
                NavList.Children.Add(item);
            }
        }

        /// <summary>Dili anında değiştir: XAML yazıları, menüler, durum satırı, açık sayfa, mini mod.</summary>
        void ApplyLanguage(int i)
        {
            Lang.Cur = Math.Max(0, Math.Min(Lang.Codes.Length - 1, i));
            cfg.Set("dil", Lang.Cur);
            Lang.TranslateTree(root);
            BuildNav();
            if (tray != null) tray.ContextMenuStrip = BuildTrayMenu();
            RegisterToggleHotkey();
            UpdateModeUi(); UpdateProfileUi();
            PowerText.Text = Lang.T(connected ? "BAĞLI" : "BAĞLI DEĞİL");
            TestLabel.Text = Lang.T("TEST " + TestSeconds + " SN");
            if (UsersText != null) UsersText.Text = "";
            UpdateMicUsers();
            ApplyMute(false);
            if (mini != null) mini.SetTexts();
            if (connected) UpdateDefault();
            LayoutSpecGrid();
            statusUntil = DateTime.MinValue; IdleStatus();
            if (settingsOpen) ShowPage(page, true);
        }

        void BuildSettings()
        {
            NavBar.RenderTransform = navT;
            BuildNav();
            KeyDown += (s, e) =>
            {
                if (captureTarget != 0) return;
                if (e.Key == Key.OemComma && Keyboard.Modifiers == ModifierKeys.Control) { if (settingsOpen) CloseSettings(); else OpenSettings(); e.Handled = true; }
                else if (e.Key == Key.Escape && settingsOpen) { CloseSettings(); e.Handled = true; }
                else if (e.Key == Key.W && Keyboard.Modifiers == ModifierKeys.Control) { Close(); e.Handled = true; }
            };
        }

        void OpenSettings()
        {
            if (settingsOpen) return;
            settingsOpen = true;
            SettingsView.Height = PanelView.ActualHeight;
            SettingsView.Visibility = Visibility.Visible;
            double w = Body.ActualWidth;
            Ui.Slide(SettingsView, w * 0.35, 0, 0, 1, 380, null);
            Ui.Slide(PanelView, 0, -w * 0.12, 1, 0, 300, delegate { if (settingsOpen) PanelView.Visibility = Visibility.Hidden; });
            ShowPage(page, true);
        }

        void CloseSettings()
        {
            if (!settingsOpen) return;
            settingsOpen = false;
            EndCapture();
            double w = Body.ActualWidth;
            PanelView.Visibility = Visibility.Visible;
            Ui.Slide(PanelView, -w * 0.12, 0, 0, 1, 360, null);
            Ui.Slide(SettingsView, 0, w * 0.35, 1, 0, 280, delegate { if (!settingsOpen) SettingsView.Visibility = Visibility.Collapsed; });
        }

        void ShowPage(int idx, bool instant = false)
        {
            EndCapture();
            page = idx;
            reportBar = null; reportCountdown = null;
            for (int i = 0; i < NavList.Children.Count; i++)
            {
                var tb = (TextBlock)((Grid)NavList.Children[i]).Children[0];
                if (i == idx) { tb.SetResourceReference(TextBlock.ForegroundProperty, "Accent"); tb.FontFamily = new FontFamily("Bahnschrift SemiBold, Bahnschrift, Segoe UI"); }
                else { tb.Foreground = new SolidColorBrush(Ui.C("#8A8A8A")); tb.FontFamily = new FontFamily("Bahnschrift SemiCondensed, Bahnschrift, Segoe UI"); }
            }
            navT.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(idx * 32 + 1, TimeSpan.FromMilliseconds(instant ? 0 : 260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });

            PageTitle.Text = Lang.T(PageNames[idx]);
            PageSub.Text = Lang.T(PageSubs[idx]);
            PageBody.Children.Clear();
            switch (idx)
            {
                case 0: PageGeneral(); break;
                case 1: PageHotkeys(); break;
                case 2: PageProfilesUi(); break;
                case 3: PageNotify(); break;
                case 4: PageMeter(); break;
                case 5: PageReportUi(); break;
                case 6: PageStatsUi(); break;
                case 7: PageObsUi(); break;
                case 8: PageRecord(); break;
                case 9: PageLook(); break;
                case 10: PageDevice(); break;
                case 11: PageAbout(); break;
            }
            if (!instant) Ui.Slide(PageBody, 16, 0, 0, 1, 260, null);
        }

        // ───────── sayfalar ─────────
        void PageGeneral()
        {
            Row("Dil / Language", "Arayüz dili. Anında değişir.", SegWrap(Lang.Names, Lang.Cur, i => ApplyLanguage(i), 300));
            Row("Windows açılınca başlat", "Oturum açınca tepside sessizce başlar; kısayol hemen çalışır.",
                Toggle(StartupEnabled(), v => SetStartup(v)));
            Row("Kapatınca tepsiye gizle", "× düğmesi programı kapatmaz; saatin yanındaki simgede çalışmaya devam eder.",
                Toggle(cfg.Get("tepsi", true), v => cfg.Set("tepsi", v)));
            Row("Tepsi simgesine tıklayınca", "Sol tık ne yapsın?",
                Seg(new[] { "PANELİ AÇ", "SUSTUR / AÇ" }, cfg.GetInt("tepsiTik", 0), i => cfg.Set("tepsiTik", i)));
            Row("Bilgisayar kilitlenince sustur", "Win+L ile kilitleyince mikrofon kapanır, kilidi açınca eski haline döner.",
                Toggle(cfg.Get("kilitSustur", true), v => cfg.Set("kilitSustur", v)));
            Row("Varsayılan mikrofonu koru", "Kulaklık takınca Windows varsayılan mikrofonu değiştirirse otomatik geri alır.",
                Toggle(cfg.Get("varsayilanKoru", false), v => { cfg.Set("varsayilanKoru", v); if (v) GuardDefault(); }));
            Row("Korunan cihaz", "Windows'un varsayılan mikrofonu olur; tüm programlar bunu kullanır.",
                Seg(new[] { "SEÇİLİ MİKROFON", "NVIDIA BROADCAST" }, cfg.GetInt("korunan", 0), i => { cfg.Set("korunan", i); UpdateDefault(); GuardDefault(); }));
            Row("Pencere hep üstte", "Panel diğer pencerelerin üstünde kalır (yayın yaparken kullanışlı).",
                Toggle(cfg.Get("ustte", false), v => { cfg.Set("ustte", v); Topmost = v; }));
        }

        void PageHotkeys()
        {
            Row("Sustur / aç kısayolu", "Her programda, oyunun içinde bile çalışır. Başka program (SteelSeries, NVIDIA) aynı tuşları almışsa bile önce bu çalışır. Değiştirmek için kutuya tıkla.",
                KeyBox(1, Ui.KeyName(cfg.GetInt("hkMods", 3), cfg.GetInt("hkKey", 0x4D))));
            Row("Çalışma modu", "Aç/kapa: kısayol susturur. Bas-konuş: tuş basılıyken açık. Bas-sustur: tuş basılıyken kapalı. Bas-konuş modunda sustur kısayolu \"kilit\" olur.",
                Seg(new[] { "AÇ / KAPA", "BAS-KONUŞ", "BAS-SUSTUR" }, Mode, i => { cfg.Set("mod", i); ApplyMode(); if (i == 0) SetMuted(false, false); }));
            Row("Bas-konuş tuşu", "Klavye tuşu ya da farenin yan / orta tuşu. Kutuya tıkla, sonra tuşa bas.",
                KeyBox(2, Ui.KeyName(0, cfg.GetInt("pttKey", 0x05))));
            Row("Bas-konuş tuşu oyuna gitmesin", "Açıkken tuş sadece mikrofonu açar; oyun ya da sohbet o tuşu görmez (ör. V tuşu yazı yazmaz).",
                Toggle(cfg.Get("pttYut", false), v => { cfg.Set("pttYut", v); ApplyMode(); }));
            Row("Bas-konuş sesi", "Bas-konuş modunda tuşa basıp bırakınca kısa bip çalsın.",
                Toggle(cfg.Get("pttBip", false), v => cfg.Set("pttBip", v)));
            Info("Gain artır / azalt", "CTRL + ALT + ↑ / ↓   (%2 adım)");
            Info("Profil değiştir", "CTRL + ALT + 1 / 2 / 3");
            Info("Ses raporu / test kaydı", "CTRL + ALT + R  /  CTRL + ALT + T");
            Info("AltGr", "AltGr ile yazılan # £ ₺ @ > etkilenmez");
            Info("Panel kısayolları", "CTRL + ,  ayarlar  ·  ESC  geri  ·  CTRL + W  gizle");
            Info("Kısayol dinleyici", hook != null && hook.Installed ? "ÇALIŞIYOR" : "KURULAMADI (hata " + (hook != null ? hook.LastError : 0) + ")");
        }

        void PageProfilesUi()
        {
            int cur = cfg.GetInt("profil", -1);
            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                var btns = new StackPanel { Orientation = Orientation.Horizontal };
                btns.Children.Add(Act(cur == i ? "AKTİF" : "UYGULA", () => ApplyProfile(idx, true)));
                btns.Children.Add(Act("ŞU ANKİNİ KAYDET", () => { SaveProfile(idx); ShowPage(PageProfiles, true); }, 8));
                Row((i + 1) + " · " + ProfileNames[i] + (cur == i ? "   ●" : ""), ProfileSummary(i) + "   ·   Ctrl+Alt+" + (i + 1), btns);
            }
            Row("Oyuna göre otomatik profil", "Aşağıdaki programlardan biri öne gelince o profile geçer, çıkınca önceki profile döner.",
                Toggle(cfg.Get("otoProfil", false), v => { cfg.Set("otoProfil", v); if (!v && autoApplied) { autoApplied = false; UpdateProfileUi(); } }));
            var rules = Rules();
            foreach (var kv in rules.ToList())
            {
                string exe = kv.Key;
                var line = new StackPanel { Orientation = Orientation.Horizontal };
                line.Children.Add(Seg(ProfileNames, kv.Value, i => { var r = Rules(); r[exe] = i; SaveRules(r); }));
                line.Children.Add(Act("SİL", () => { var r = Rules(); r.Remove(exe); SaveRules(r); ShowPage(PageProfiles, true); }, 8));
                Row(exe + ".exe", "Bu program öndeyken:", line);
            }
            string cand = lastForeign ?? "";
            int pick = 0;
            var add = new StackPanel { Orientation = Orientation.Horizontal };
            add.Children.Add(Seg(ProfileNames, 0, i => pick = i));
            add.Children.Add(Act("EKLE", () =>
            {
                if (string.IsNullOrEmpty(cand)) { Say("ÖNCE OYUNU BİR KEZ ÖNE GETİR, SONRA BURAYA DÖN", 4); return; }
                var r = Rules(); r[cand] = pick; SaveRules(r); ShowPage(PageProfiles, true);
            }, 8));
            Row("Kural ekle: " + (cand.Length > 0 ? cand + ".exe" : "—"), "En son öne gelen program. Oyunu açıp bir kez öne getir, sonra bu sayfaya dön.", add);

            Row("Saate göre profil", "Gece saatlerinde bir profile, gündüz diğerine kendiliğinden geçer. Sadece geçiş anında uygular; arada elle seçtiğin profili ezmez. Oyun kuralı önceliklidir.",
                Toggle(cfg.Get("saatProfil", false), v => { cfg.Set("saatProfil", v); schedState = -1; if (v) ScheduleTick(); ShowPage(PageProfiles, true); }));
            Row("Gece başlangıcı", "", Seg(new[] { "21:00", "22:00", "23:00", "00:00" }, cfg.GetInt("geceBas", 2), i => { cfg.Set("geceBas", i); schedState = -1; ScheduleTick(); }));
            Row("Gece bitişi", "", Seg(new[] { "06:00", "07:00", "08:00", "09:00" }, cfg.GetInt("geceBit", 2), i => { cfg.Set("geceBit", i); schedState = -1; ScheduleTick(); }));
            Row("Gece profili", "", Seg(ProfileNames, cfg.GetInt("geceProfil", 2), i => { cfg.Set("geceProfil", i); schedState = -1; ScheduleTick(); }));
            Row("Gündüz profili", "", Seg(ProfileNames, cfg.GetInt("gunduzProfil", 0), i => { cfg.Set("gunduzProfil", i); schedState = -1; ScheduleTick(); }));
        }

        void PageStatsUi()
        {
            var cap = new TextBlock { Text = Lang.T("SON 30 DAKİKA"), FontSize = 11, Foreground = new SolidColorBrush(Ui.C("#7A7A7A")), Margin = new Thickness(0, 4, 0, 0) };
            PageBody.Children.Add(cap);
            PageBody.Children.Add(HistoryGraph());
            if (!LiveNeeded || history.Count < 5)
                PageBody.Children.Add(new TextBlock { Text = Lang.T("Grafik, panel / mini mod / canlı tepsi simgesi açıkken ölçülür."), FontSize = 11, Foreground = new SolidColorBrush(Ui.C("#6A6A6A")), Margin = new Thickness(0, 4, 0, 0) });
            string d = Today;
            Info("Bugün mikrofon açık", Dur(StatGet(d, "acik")));
            Info("Bugün konuşma (ölçülen)", Dur(StatGet(d, "konusma")));
            Info("Bugün susturma", StatGet(d, "sustur") + " kez");
            Info("Bugün patlama · P", StatGet(d, "clip") + " · " + StatGet(d, "p"));
            var head = new TextBlock { Text = Lang.T("SON 7 GÜN"), FontSize = 11, Foreground = new SolidColorBrush(Ui.C("#7A7A7A")), Margin = new Thickness(0, 14, 0, 4) };
            PageBody.Children.Add(head);
            var grid = new Grid();
            for (int c = 0; c < 5; c++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = c == 0 ? new GridLength(110) : new GridLength(1, GridUnitType.Star) });
            string[] hdr = { Lang.T("GÜN"), Lang.T("AÇIK"), Lang.T("KONUŞMA"), Lang.T("SUSTURMA"), Lang.T("PATLAMA · P") };
            Action<int, int, string, bool> cell = (r, c, t, h) =>
            {
                var tb = new TextBlock { Text = t, FontSize = h ? 10.5 : 12, FontFamily = h ? new FontFamily("Bahnschrift SemiCondensed, Bahnschrift, Segoe UI") : new FontFamily("Consolas"), Foreground = new SolidColorBrush(h ? Ui.C("#6E6E6E") : Ui.C("#D8D8D8")), Margin = new Thickness(0, 3, 0, 3), TextAlignment = c == 0 ? TextAlignment.Left : TextAlignment.Right };
                Grid.SetRow(tb, r); Grid.SetColumn(tb, c); grid.Children.Add(tb);
            };
            grid.RowDefinitions.Add(new RowDefinition());
            for (int c = 0; c < 5; c++) cell(0, c, hdr[c], true);
            var culture = Lang.Culture;
            for (int i = 0; i < 7; i++)
            {
                var day = DateTime.Now.AddDays(-i); string k = day.ToString("yyyy-MM-dd");
                grid.RowDefinitions.Add(new RowDefinition());
                cell(i + 1, 0, i == 0 ? Lang.T("Bugün") : i == 1 ? Lang.T("Dün") : day.ToString("d MMM ddd", culture), false);
                cell(i + 1, 1, Dur(StatGet(k, "acik")), false);
                cell(i + 1, 2, Dur(StatGet(k, "konusma")), false);
                cell(i + 1, 3, StatGet(k, "sustur").ToString(), false);
                cell(i + 1, 4, StatGet(k, "clip") + " · " + StatGet(k, "p"), false);
            }
            PageBody.Children.Add(grid);
            var b = Act("İSTATİSTİKLERİ SIFIRLA", () => { stats.Clear(); SaveStats(); ShowPage(PageStats, true); });
            b.Margin = new Thickness(0, 10, 0, 0); b.HorizontalAlignment = HorizontalAlignment.Left;
            PageBody.Children.Add(b);
        }

        void PageObsUi()
        {
            Row("OBS ile eşitle", "Panelden susturunca OBS'teki mikrofon kaynağı da susar, açınca açılır (bas-konuş dahil). OBS 28+ › Araçlar › WebSocket Sunucu Ayarları'ndan sunucuyu aç.",
                Toggle(cfg.Get("obs", false), v => { cfg.Set("obs", v); obsSynced = -1; if (v) ObsTestConnect(); else obs.Close(); }));
            Info("Durum", obs.Status);
            var port = new TextBox { Text = cfg.GetInt("obsPort", 4455).ToString(), Width = 80, FontFamily = new FontFamily("Consolas"), Background = new SolidColorBrush(Ui.C("#080808")), Foreground = new SolidColorBrush(Ui.C("#E6E6E6")), BorderBrush = new SolidColorBrush(Ui.C("#29292B")), Padding = new Thickness(6, 4, 6, 4), CaretBrush = Brushes.White };
            port.LostFocus += delegate { int p; if (int.TryParse(port.Text, out p) && p > 0 && p < 65536) { cfg.Set("obsPort", p); obs.Close(); } else port.Text = cfg.GetInt("obsPort", 4455).ToString(); };
            Row("Port", "OBS'teki 'Sunucu Portu' (varsayılan 4455).", port);
            var pw = new PasswordBox { Width = 200, Background = new SolidColorBrush(Ui.C("#080808")), Foreground = new SolidColorBrush(Ui.C("#E6E6E6")), BorderBrush = new SolidColorBrush(Ui.C("#29292B")), Padding = new Thickness(6, 4, 6, 4), CaretBrush = Brushes.White };
            pw.Password = ObsPassword;
            pw.LostFocus += delegate { ObsPassword = pw.Password; obs.Close(); obsRetryAfter = DateTime.MinValue; };
            Row("Şifre", "OBS'teki 'Sunucu Şifresi'. Windows'un şifreleme kasasıyla (DPAPI) bu kullanıcıya bağlı saklanır.", pw);
            var name = new TextBox { Text = cfg.GetStr("obsKaynak", "Mic/Aux"), Width = 200, Background = new SolidColorBrush(Ui.C("#080808")), Foreground = new SolidColorBrush(Ui.C("#E6E6E6")), BorderBrush = new SolidColorBrush(Ui.C("#29292B")), Padding = new Thickness(6, 4, 6, 4), CaretBrush = Brushes.White };
            name.LostFocus += delegate { cfg.SetStr("obsKaynak", name.Text.Trim()); };
            Row("OBS'teki mikrofon kaynağı", "Ses Mikseri'ndeki adı. Bilmiyorsan aşağıdan 'KAYNAKLARI GETİR'e bas.", name);
            var list = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            var btns = new WrapPanel();
            btns.Children.Add(Act("BAĞLAN / DENE", () => ObsTestConnect()));
            btns.Children.Add(Act("KAYNAKLARI GETİR", async () =>
            {
                ObsPassword = pw.Password; obsRetryAfter = DateTime.MinValue;
                if (!await ObsEnsure()) { ShowPage(PageObs, true); return; }
                var inputs = await obs.AudioInputs();
                list.Children.Clear();
                foreach (var n in inputs) { string nn = n; list.Children.Add(Act(nn, () => { cfg.SetStr("obsKaynak", nn); name.Text = nn; Say("OBS KAYNAĞI: " + nn.ToUpperInvariant(), 3); }, list.Children.Count > 0 ? 6 : 0)); }
                if (inputs.Count == 0) list.Children.Add(new TextBlock { Text = Lang.T("OBS'te ses girişi bulunamadı."), Foreground = new SolidColorBrush(Ui.C("#8A8A8A")) });
            }, 8));
            btns.Children.Add(Act("OBS'TE SUSTUR / AÇ DENE", async () =>
            {
                cfg.SetStr("obsKaynak", name.Text.Trim());
                if (!await ObsEnsure()) { ShowPage(PageObs, true); return; }
                bool ok = await obs.SetMute(cfg.GetStr("obsKaynak", "Mic/Aux"), true);
                await System.Threading.Tasks.Task.Delay(700);
                if (ok) await obs.SetMute(cfg.GetStr("obsKaynak", "Mic/Aux"), muted);
                Say(ok ? "OBS'TE SUSTURUP GERİ AÇILDI — ÇALIŞIYOR" : "OBS: " + Lang.Tx(obs.Status), 5, ok ? (Color?)null : Ui.Red);
            }, 8));
            Row("", "", btns);
            PageBody.Children.Add(list);
        }

        async void ObsTestConnect()
        {
            obsRetryAfter = DateTime.MinValue;
            bool ok = await obs.Connect(cfg.GetInt("obsPort", 4455), ObsPassword);
            Say(ok ? "OBS'E BAĞLANILDI" : "OBS: " + Lang.Tx(obs.Status), 5, ok ? (Color?)null : Ui.Red);
            if (ok) { obsSynced = -1; ApplyMute(false); }
            if (settingsOpen && page == PageObs) ShowPage(PageObs, true);
        }

        void PageNotify()
        {
            Row("Ekran uyarısı", "Susturunca ekranın kenarında 'MİKROFON KAPALI' etiketi çıkar (bas-konuş modunda yalnızca kilitliyken).",
                Toggle(cfg.Get("yazi", true), v => { cfg.Set("yazi", v); ApplyMute(false); }));
            Row("Uyarı konumu", "Etiketin ekranda duracağı yer.",
                Seg(new[] { "ÜST ORTA", "SAĞ ÜST", "SOL ÜST", "ALT ORTA" }, cfg.GetInt("uyariKonum", 0), i =>
                {
                    cfg.Set("uyariKonum", i);
                    PreviewPill();
                }));
            Row("Uyarının çıkacağı ekran", "Oyunun ekranı: o an önde olan pencerenin monitörü. Birden çok monitörde işe yarar.",
                Seg(new[] { "OYUNUN EKRANI", "ANA EKRAN" }, cfg.GetInt("uyariEkran", 0), i => { cfg.Set("uyariEkran", i); PreviewPill(); }));
            Row("Kısa bildirimler", "Gain, profil ya da kilit değişince ekranın altında 1 saniyelik bilgi.",
                Toggle(cfg.Get("osd", true), v => { cfg.Set("osd", v); if (v) Flash("ÖRNEK BİLDİRİM", Ui.Accent); }));
            Row("Susturma sesi", "Susturunca ve açınca kısa bir ses çalar.",
                Toggle(cfg.Get("bip", true), v => cfg.Set("bip", v)));
            Row("Ses tipi", "Seçince susturma ve açma seslerini art arda çalar.",
                Seg(Dsp.CueNames, cfg.GetInt("bipTip", 0), i =>
                {
                    cfg.Set("bipTip", i); ApplyBeep();
                    try
                    {
                        var both = new List<short>(Dsp.Cue(i, true, new[] { 0.08, 0.18, 0.32 }[cfg.GetInt("bipSeviye", 1)]));
                        both.AddRange(new short[9600]);
                        both.AddRange(Dsp.Cue(i, false, new[] { 0.08, 0.18, 0.32 }[cfg.GetInt("bipSeviye", 1)]));
                        new SoundPlayer(new MemoryStream(Dsp.Wav(both.ToArray(), 48000))).Play();
                    }
                    catch { }
                }));
            Row("Ses seviyesi", "Tonların yüksekliği. Seçince örnek çalar.",
                Seg(new[] { "KISIK", "ORTA", "YÜKSEK" }, cfg.GetInt("bipSeviye", 1), i =>
                {
                    cfg.Set("bipSeviye", i); ApplyBeep();
                    try { new SoundPlayer(new MemoryStream(muteWav)).Play(); } catch { }
                }));
            Row("Kablo uyarısı", "USB çıkarsa ya da gevşerse ses ve bildirimle haber verir.",
                Toggle(cfg.Get("kabloUyari", true), v => cfg.Set("kabloUyari", v)));
            Row("Patlama uyarısı", "10 saniyede 3 kez patlarsa (clip) uyarır; en fazla dakikada bir.",
                Toggle(cfg.Get("patlamaUyari", true), v => cfg.Set("patlamaUyari", v)));
        }

        void PreviewPill()
        {
            overlay.HidePill();
            overlay.ShowPill(cfg.GetInt("uyariKonum", 0), cfg.GetInt("uyariEkran", 0) == 0);
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
            t.Tick += delegate { t.Stop(); ApplyMute(false); };
            t.Start();
        }

        void PageMeter()
        {
            Row("VU referansı", "0 VU'nun kaç dBFS'e denk geldiği. Yayın standardı -18; konuşmada -20 iğneyi daha canlı gösterir.",
                Seg(new[] { "-14 dBFS", "-18 dBFS", "-20 dBFS" }, cfg.GetInt("vuRef", 2), i => { cfg.Set("vuRef", i); LayoutVu(); }));
            Row("Analizör eğimi", "Yüksek frekanslar doğal olarak zayıf görünür; eğim tizleri okunur hale getirir.",
                Seg(new[] { "DÜZ", "3 dB/OKT", "4.5 dB/OKT" }, cfg.GetInt("egim", 1), i => cfg.Set("egim", i)));
            Row("Analizör hızı", "Eğrinin ne kadar çabuk tepki verip söneceği.",
                Seg(new[] { "YAVAŞ", "ORTA", "HIZLI" }, cfg.GetInt("hiz", 1), i => cfg.Set("hiz", i)));
            Row("Tepe çizgisi", "Analizörde yavaşça düşen gri tepe izi.",
                Toggle(cfg.Get("tepeCizgi", true), v => { cfg.Set("tepeCizgi", v); SpecPeak.Visibility = v ? Visibility.Visible : Visibility.Collapsed; }));
            Row("Oto gain hedefi", "OTO GAIN'in konuşma tepelerini getireceği seviye. -9 dengeli; -6 daha yüksek ama patlamaya yakın.",
                Seg(new[] { "-12 dBFS", "-9 dBFS", "-6 dBFS" }, cfg.GetInt("hedef", 1), i => cfg.Set("hedef", i)));
        }

        void PageReportUi()
        {
            var intro = new TextBlock
            {
                Text = Lang.T("Butona bas ve 10 saniye boyunca oyunda / Discord'da konuştuğun gibi, her zamanki mesafeden konuş. Program sesini ölçer ve ne yapman gerektiğini söyler."),
                TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = new SolidColorBrush(Ui.C("#9A9A9A")), Margin = new Thickness(0, 4, 0, 10)
            };
            PageBody.Children.Add(intro);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var start = Act(recForReport ? "KAYDEDİLİYOR…" : (lastReport == null ? "10 SANİYE TEST ET" : "TEKRAR TEST ET"), () => StartReport());
            start.IsEnabled = !recording && !playing && !measuring;
            row.Children.Add(start);
            if (lastRec != null && lastReport != null)
                row.Children.Add(Act("KAYDI DİNLE", () => { try { new SoundPlayer(new MemoryStream(Dsp.Wav(lastRec, WaveCapture.Rate))).Play(); } catch { } }, 8));
            PageBody.Children.Add(row);

            var track = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Ui.C("#1E1E20")), Margin = new Thickness(0, 12, 0, 4) };
            var fill = new Border { Height = 4, CornerRadius = new CornerRadius(2) };
            fill.SetResourceReference(Border.BackgroundProperty, "Accent");
            reportBar = new ScaleTransform(recForReport ? 0 : (lastReport != null ? 1 : 0), 1);
            fill.RenderTransform = reportBar;
            var g = new Grid(); g.Children.Add(track); g.Children.Add(fill); fill.Margin = track.Margin;
            PageBody.Children.Add(g);
            reportCountdown = new TextBlock { FontFamily = new FontFamily("Consolas"), FontSize = 12, Foreground = new SolidColorBrush(Ui.C("#8A8A8A")) };
            reportCountdown.Text = recForReport ? Lang.T("KONUŞ…") : (lastReport == null ? Lang.T("Henüz test yapılmadı.") : Lang.Tx("Son test: " + lastReport.Seconds.ToString("0") + " sn kayıt"));
            PageBody.Children.Add(reportCountdown);

            var r = lastReport;
            if (r == null || recForReport) return;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var score = new TextBlock { FontFamily = new FontFamily("Bahnschrift SemiBold, Bahnschrift, Segoe UI"), FontSize = 26, Margin = new Thickness(0, 14, 0, 2) };
            score.Inlines.Add(new System.Windows.Documents.Run(r.Score.ToString()) { Foreground = new SolidColorBrush(r.Score >= 80 ? Ui.Green : r.Score >= 55 ? Ui.C("#E8B04A") : Ui.Red) });
            score.Inlines.Add(new System.Windows.Documents.Run(" / 100") { Foreground = new SolidColorBrush(Ui.C("#6E6E6E")), FontSize = 15 });
            PageBody.Children.Add(score);
            foreach (var a in r.Advice)
            {
                var col = a[0] == "iyi" ? Ui.Green : a[0] == "uyari" ? Ui.C("#E8B04A") : Ui.Red;
                var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
                sp.Children.Add(new Ellipse { Width = 7, Height = 7, Fill = new SolidColorBrush(col), Margin = new Thickness(0, 5, 10, 0), VerticalAlignment = VerticalAlignment.Top });
                sp.Children.Add(new TextBlock { Text = a[1], TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Foreground = new SolidColorBrush(Ui.C("#E0E0E0")), MaxWidth = 470 });
                PageBody.Children.Add(sp);
            }
            if (Math.Abs(r.SuggestGainDb) >= 1 && vol != null)
            {
                var b = Act(string.Format(inv, Lang.T("ÖNERİLEN GAIN DEĞİŞİMİNİ UYGULA ({0:+0;-0} dB)"), r.SuggestGainDb), () =>
                {
                    float cur, mn, mx, inc; vol.GetMasterVolumeLevel(out cur); vol.GetVolumeRange(out mn, out mx, out inc);
                    float nw = Math.Max(mn, Math.Min(mx, cur + (float)r.SuggestGainDb));
                    vol.SetMasterVolumeLevel(nw, ref ctx);
                    float s; vol.GetMasterVolumeLevelScalar(out s);
                    AnimateGainVisual(s * 100);
                    r.SuggestGainDb = 0;
                    Say("GAIN AYARLANDI — İSTERSEN TEKRAR TEST ET", 5);
                    ShowPage(PageReport, true);
                });
                b.Margin = new Thickness(0, 12, 0, 0);
                b.HorizontalAlignment = HorizontalAlignment.Left;
                PageBody.Children.Add(b);
            }
            Info("Ses yüksekliği", r.Lufs > -99 ? string.Format(inv, Lang.T("{0:0.0} LUFS  (hedef {1})"), r.Lufs, Analyzer.TargetLufs) : "—");
            Info("Tepe seviyesi", string.Format(inv, "{0:0.0} dBFS", r.PeakDb));
            Info("Patlama (clip)", r.Clips.ToString());
            Info("Oda gürültüsü", string.Format(inv, "{0:0} dB", r.NoiseDb));
            Info("Konuşma / gürültü farkı", string.Format(inv, "{0:0} dB", r.Snr));
            Info("\"P\" patlaması", r.Plosives.ToString());
            Info("\"S\" keskinliği", string.Format(inv, "%{0:0}", r.SibilancePct));
            Info("Konuşma oranı", string.Format(inv, "%{0:0}", r.SpeechPct));
        }

        // kayıt sırasında rapor sayfasındaki ilerleme çubuğu
        void ReportProgress(double p)
        {
            if (reportBar != null) reportBar.ScaleX = Math.Max(0, Math.Min(1, p));
            if (reportCountdown != null) reportCountdown.Text = string.Format(Lang.T("KONUŞ…  {0} sn"), Math.Max(0, (int)Math.Ceiling(recSeconds * (1 - p))));
        }

        void RenderReportState(string msg)
        {
            if (!(settingsOpen && page == PageReport)) return;
            ShowPage(PageReport, true);
            if (msg != null && reportCountdown != null) { reportCountdown.Text = Lang.T(msg); reportCountdown.Foreground = new SolidColorBrush(Ui.Red); }
        }

        void PageRecord()
        {
            Row("Test süresi", "TEST düğmesinin kaç saniye kaydedip geri çalacağı.",
                Seg(new[] { "3 SN", "5 SN", "10 SN" }, cfg.GetInt("testSure", 1), i => { cfg.Set("testSure", i); TestLabel.Text = "TEST " + TestSeconds + " SN"; }));
            var path = new TextBlock { Text = RecDir, FontFamily = new FontFamily("Consolas"), FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 300 };
            path.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            Row("Kayıt klasörü", "KAYDI SAKLA ile WAV dosyaları buraya gider (48 kHz, 16 bit, mono).", path);
            var btns = new StackPanel { Orientation = Orientation.Horizontal };
            btns.Children.Add(Act("DEĞİŞTİR", () =>
            {
                using (var d = new System.Windows.Forms.FolderBrowserDialog { Description = Lang.T("Kayıt klasörünü seç"), SelectedPath = RecDir, ShowNewFolderButton = true })
                    if (d.ShowDialog() == System.Windows.Forms.DialogResult.OK) { cfg.SetStr("klasor", d.SelectedPath); path.Text = d.SelectedPath; }
            }));
            btns.Children.Add(Act("KLASÖRÜ AÇ", () => { Directory.CreateDirectory(RecDir); Process.Start("explorer.exe", "\"" + RecDir + "\""); }, 8));
            btns.Children.Add(Act("VARSAYILAN", () => { cfg.SetStr("klasor", ""); path.Text = RecDir; }, 8));
            Row("", "", btns);
        }

        void PageLook()
        {
            var sw = new StackPanel { Orientation = Orientation.Horizontal };
            int cur = cfg.GetInt("vurgu", 0);
            for (int i = 0; i < Ui.Accents.Length; i++)
            {
                int idx = i;
                var g = new Grid { Width = 30, Height = 30, Margin = new Thickness(i == 0 ? 0 : 8, 0, 0, 0), Cursor = Cursors.Hand, Background = Brushes.Transparent, ToolTip = Lang.T(Ui.AccentNames[i]) };
                var ring = new Ellipse { Width = 28, Height = 28, Stroke = new SolidColorBrush(i == cur ? Ui.C("#F0F0F0") : Ui.C("#2A2A2C")), StrokeThickness = 1.5 };
                var dot = new Ellipse { Width = 18, Height = 18, Fill = new SolidColorBrush(Ui.Accents[i]) };
                g.Children.Add(ring); g.Children.Add(dot);
                g.MouseLeftButtonUp += delegate
                {
                    cfg.Set("vurgu", idx); ApplyAccent();
                    foreach (Grid o in sw.Children) ((Ellipse)o.Children[0]).Stroke = new SolidColorBrush(Ui.C("#2A2A2C"));
                    ring.Stroke = new SolidColorBrush(Ui.C("#F0F0F0"));
                    var s = new ScaleTransform(1, 1, 9, 9); dot.RenderTransform = s;
                    var a = new DoubleAnimation(0.6, 1, TimeSpan.FromMilliseconds(320)) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.6 } };
                    s.BeginAnimation(ScaleTransform.ScaleXProperty, a); s.BeginAnimation(ScaleTransform.ScaleYProperty, a);
                };
                sw.Children.Add(g);
            }
            Row("Vurgu rengi", "LCD rakamları, analizör eğrisi, düğme yayı ve LED'lerin rengi.", sw);
            Row("VU kadranı", "Klasik: arkadan aydınlatmalı krem kadran. Siyah: stüdyo tarzı koyu kadran, beyaz yazı.",
                Seg(new[] { "KLASİK KREM", "SİYAH" }, cfg.GetInt("kadran", 0), i => { cfg.Set("kadran", i); LayoutVu(); }));
            Row("Mini mod", "Ekranın kenarında her zaman üstte duran ince şerit: durum, seviye ve gain. Tıkla = sustur, çift tıkla = panel.",
                Toggle(mini != null && mini.IsVisible, v => { if (v != (mini != null && mini.IsVisible)) ToggleMini(); }));
            Row("Canlı tepsi simgesi", "Saatin yanındaki mikrofon simgesi konuştukça dolar; paneli açmadan sesin gittiğini görürsün. Açıkken mikrofon sürekli ölçüldüğü için Windows'un 'mikrofon kullanılıyor' simgesi de sürekli görünür.",
                Toggle(cfg.Get("canliSimge", false), v => { cfg.Set("canliSimge", v); UpdateLive(); if (!v) { trayLevel = -1; ApplyMute(false); } }));
            Row("Açılış animasyonu", "Program açılınca cihaz gibi: kadran ışığı titreyerek yanar, iğne taranır, LED ve LCD testi.",
                Toggle(cfg.Get("acilis", true), v => cfg.Set("acilis", v)));
            Row("", "", Act("AÇILIŞ TESTİNİ ŞİMDİ OYNAT", () => { CloseSettings(); var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(420) }; t.Tick += delegate { t.Stop(); StartBoot(); }; t.Start(); }));
            Row("Kare hızı", "Göstergelerin saniyede kaç kez çizileceği. 30 daha az işlemci kullanır.",
                Seg(new[] { "30 FPS", "60 FPS" }, cfg.GetInt("fps", 1), i => { cfg.Set("fps", i); ApplyFps(); }));
        }

        void PageDevice()
        {
            // mikrofon seçimi: Otomatik + takılı tüm mikrofonlar (ayarda seçili olan takılı değilse de listede kalır)
            var mics = CoreAudio.ActiveCaptures();
            string selId = cfg.GetStr("mikrofon", "");
            var names = new List<string> { Lang.T("OTOMATİK") };
            var ids = new List<string> { "" };
            foreach (var m in mics) { names.Add(CoreAudio.ShortName(m[0]).ToUpperInvariant()); ids.Add(m[1]); }
            if (selId.Length > 0 && !ids.Contains(selId)) { names.Add(Lang.T("SEÇİLİ (TAKILI DEĞİL)")); ids.Add(selId); }
            Row("Mikrofon", "Panelin kontrol ettiği mikrofon. Otomatik: RØDE NT-USB takılıysa onu, değilse Windows'un varsayılan mikrofonunu kullanır.",
                SegWrap(names.ToArray(), Math.Max(0, ids.IndexOf(selId)), i =>
                {
                    cfg.SetStr("mikrofon", ids[i]);
                    SwitchDevice();
                    Say(connected ? DevShort + " · " + Lang.T("SEÇİLDİ") : Lang.T("MİKROFON BULUNAMADI — KABLOYU YA DA AYARLAR › CİHAZ SEÇİMİNİ KONTROL ET"), 4);
                    ShowPage(PageDevice_, true);
                }, 330));
            Info("Cihaz", connected ? devName : "Bağlı değil");
            if (IsNtUsb) Info("USB kimliği", "VID 19F7 · PID 0003 (RODE NT-USB, ilk model)");
            Info("Ölçüm formatı", "48 kHz · 16 bit · mono");
            string range = "—", hw = "—";
            if (vol != null)
            {
                try
                {
                    float mn, mx, inc; vol.GetVolumeRange(out mn, out mx, out inc);
                    range = string.Format(System.Globalization.CultureInfo.InvariantCulture, Lang.T("{0:0.0} … {1:+0.0} dB  (adım {2:0.00} dB)"), mn, mx, inc);
                    uint mask; vol.QueryHardwareSupport(out mask);
                    hw = (mask & 2) != 0 ? "Donanımda (mikrofonun kendi devresi)" : "Yazılımda (Windows)";
                }
                catch { }
            }
            Info("Gain aralığı", range);
            Info("Gain nerede uygulanıyor", hw);
            Info("Windows kimliği", devId == null ? "—" : (devId.Length > 46 ? devId.Substring(0, 46) + "…" : devId));

            string bId = BroadcastId();
            bool bRun = Process.GetProcessesByName("NVIDIA Broadcast").Length > 0;
            string n2; string comm = CoreAudio.DefaultCaptureId(2, out n2);
            Info("NVIDIA Broadcast mikrofonu", bId != null ? "VAR" + (bRun ? " · ÇALIŞIYOR" : " · KAPALI") : "YOK (kurulu değil ya da kapalı)");
            Info("Discord / iletişim mikrofonu", n2 ?? "—");
            if (bId != null)
            {
                var tip = new TextBlock
                {
                    Text = Lang.T(comm == bId
                        ? "Gürültü engelleme yolu kullanılıyor: Mikrofon → NVIDIA Broadcast → Discord. Broadcast'te Noise Removal açık olmalı."
                        : "Discord ve oyunlar şu an Broadcast'i kullanmıyor; gürültü engelleme devrede değil. Discord'da giriş aygıtını \"Mikrofon (NVIDIA Broadcast)\" yap ya da aşağıdan iletişim varsayılanı yap."),
                    TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Foreground = new SolidColorBrush(comm == bId ? Ui.Green : Ui.C("#E8B04A")), Margin = new Thickness(0, 8, 0, 0)
                };
                PageBody.Children.Add(tip);
            }
            var bb = new WrapPanel();
            string bExe = @"C:\Program Files\NVIDIA Corporation\NVIDIA Broadcast\NVIDIA Broadcast.exe";
            if (File.Exists(bExe)) bb.Children.Add(Act("BROADCAST'İ AÇ", () => Process.Start(bExe)));
            if (bId != null) bb.Children.Add(Act("BROADCAST'İ VARSAYILAN YAP", () => { CoreAudio.SetDefault(bId); cfg.Set("korunan", 1); UpdateDefault(); Say("NVIDIA BROADCAST VARSAYILAN MİKROFON OLDU", 4); ShowPage(PageDevice_, true); }, bb.Children.Count > 0 ? 8 : 0));
            if (bb.Children.Count > 0) Row("", "", bb);

            var btns = new WrapPanel();
            btns.Children.Add(Act("WINDOWS SES AYARLARI", () => Process.Start("ms-settings:sound")));
            btns.Children.Add(Act("KLASİK SES PANELİ", () => Process.Start("control", "mmsys.cpl,,1"), 8));
            btns.Children.Add(Act("MİKROFON İZİNLERİ", () => Process.Start("ms-settings:privacy-microphone"), 8));
            Row("", "", btns);
            if (!IsNtUsb) return;
            var tip2 = new TextBlock
            {
                Text = Lang.T("İpucu: NT-USB'nin üstündeki iki düğme donanımsaldır. MIX, kulaklıkta kendi sesinle bilgisayar sesinin dengesini (gecikmesiz) ayarlar; diğeri kulaklık sesidir. Mikrofona 15–20 cm mesafeden, pop filtresinin arkasından konuş."),
                TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Foreground = new SolidColorBrush(Ui.C("#707070")), Margin = new Thickness(0, 14, 0, 0)
            };
            PageBody.Children.Add(tip2);
        }

        void PageAbout()
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            Info("Program", Brand.Name + " " + v.Major + "." + v.Minor + "  ·  " + Lang.T("ücretsiz · fan yapımı · resmi değil"));
            Info("Yapımcı", Brand.Author + "  ·  " + Brand.Group);
            Info("Uyumlu cihaz", "Tüm mikrofonlar · RØDE NT-USB için tasarlandı");
            Row("deadcommunity.com", "", Act("SİTEYİ AÇ", () => { try { Process.Start(Brand.Site); } catch { } }));
            Info("Yapım", "C# · WPF · Windows Core Audio");
            Info("Kurulum", IsInstalled ? "KURULU · Başlat menüsü + Uygulamalar listesi" : "TAŞINABİLİR · " + ExePath);
            if (!IsInstalled)
                Row("Bilgisayara kur", "Program AppData\\Local\\Programs'a kopyalanır, Başlat menüsüne eklenir ve Windows 'Uygulamalar' listesinden kaldırılabilir. Disk harfi değişse de otomatik başlatma bozulmaz.",
                    Act("KUR", () => Install()));
            Info("Ayar dosyası", System.IO.Path.Combine(Program.DataDir, "ayarlar.ini"));
            var btns = new WrapPanel();
            var bk = new WrapPanel();
            bk.Children.Add(Act("AYARLARI YEDEKLE", () => BackupSettings()));
            bk.Children.Add(Act("YEDEKTEN GERİ YÜKLE", () => { RestoreSettings(); ShowPage(PageAbout_, true); }, 8));
            Row("Ayar yedeği", "Tüm ayarları ve profilleri tek dosyaya kaydeder ya da geri yükler (OBS şifresi bu bilgisayara bağlıdır, yedeğe girmez).", bk);
            btns.Children.Add(Act("AYAR KLASÖRÜNÜ AÇ", () => Process.Start("explorer.exe", "\"" + Program.DataDir + "\"")));
            btns.Children.Add(Act("TANILAMA RAPORU OLUŞTUR", () =>
            {
                string p = ExportDiagnostics(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
                Say("TANILAMA RAPORU MASAÜSTÜNE KAYDEDİLDİ", 5);
                Process.Start("explorer.exe", "/select,\"" + p + "\"");
            }, 8));
            btns.Children.Add(Act("TÜM AYARLARI SIFIRLA", () =>
            {
                cfg.Clear();
                SeedProfiles();
                ApplyAll(); ApplyMode(); UpdateProfileUi();
                ShowPage(PageAbout_);
                Say("TÜM AYARLAR VARSAYILANA DÖNDÜ", 4);
            }, 8));
            Row("", "", btns);
            var note = new TextBlock
            {
                Text = Lang.T("Bağımsız ve ücretsiz bir hayran (fan) yapımıdır. RØDE Microphones ile bir bağlantısı yoktur; RØDE tarafından yapılmamış, onaylanmamış ve desteklenmemektedir. RØDE ve NT-USB, RØDE Microphones'un ticari markalarıdır; burada yalnızca uyumlu cihazı belirtmek için geçer."),
                TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = new SolidColorBrush(Ui.C("#5A5A5A")), Margin = new Thickness(0, 16, 0, 0)
            };
            PageBody.Children.Add(note);
        }

        // ───────── satır ve kontrol yapıcıları ─────────
        void Row(string title, string desc, UIElement control)
        {
            var g = new Grid { Margin = new Thickness(0, title.Length > 0 ? 12 : 4, 0, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (title.Length > 0)
            {
                var left = new StackPanel { Margin = new Thickness(0, 0, 18, 0) };
                left.Children.Add(new TextBlock { Text = Lang.Tx(title), FontSize = 13.5, Foreground = new SolidColorBrush(Ui.C("#E8E8E8")), FontFamily = new FontFamily("Bahnschrift, Segoe UI"), TextWrapping = TextWrapping.Wrap });
                if (desc.Length > 0) left.Children.Add(new TextBlock { Text = Lang.Tx(desc), FontSize = 11.5, Foreground = new SolidColorBrush(Ui.C("#7A7A7A")), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
                g.Children.Add(left);
                Grid.SetColumn((UIElement)control, 1);
                ((FrameworkElement)control).VerticalAlignment = VerticalAlignment.Center;
                g.Children.Add(control);
            }
            else
            {
                Grid.SetColumnSpan((UIElement)control, 2);
                g.Children.Add(control);
            }
            PageBody.Children.Add(g);
            PageBody.Children.Add(new Rectangle { Height = 1, Fill = new SolidColorBrush(Ui.C("#1C1C1E")), Margin = new Thickness(0, 12, 0, 0) });
        }

        void Info(string title, string value)
        {
            var t = new TextBlock { Text = value == null ? "—" : Lang.Tx(value), FontFamily = new FontFamily("Consolas"), FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 330, TextAlignment = TextAlignment.Right, ToolTip = value == null ? null : Lang.Tx(value) };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            Row(title, "", t);
        }

        CheckBox Toggle(bool val, Action<bool> changed)
        {
            var c = new CheckBox { Style = (Style)root.FindResource("Rocker"), IsChecked = val };
            c.Click += delegate { changed(c.IsChecked == true); };
            return c;
        }

        Button Act(string text, Action click, double leftMargin = 0)
        {
            var b = new Button { Style = (Style)root.FindResource("Hw"), Height = 30, Margin = new Thickness(leftMargin, 0, 0, 0), FontSize = 11 };
            b.Content = new TextBlock { Text = Lang.Tx(text), Margin = new Thickness(14, 0, 14, 0) };
            b.Click += delegate { try { click(); } catch (Exception ex) { Say("HATA: " + ex.Message, 5, Ui.Red); Program.Log(ex); } };
            return b;
        }

        // seçmeli düğme grubu
        Border Seg(string[] opts, int sel, Action<int> changed) { return SegCore(opts, sel, changed, new StackPanel { Orientation = Orientation.Horizontal }, true); }

        // uzun listeler (dil) için: sığmazsa alt satıra geçer; seçenekler çevrilmez (dil adları kendi dilinde)
        Border SegWrap(string[] opts, int sel, Action<int> changed, double maxWidth)
        {
            var b = SegCore(opts, sel, changed, new WrapPanel(), false);
            b.MaxWidth = maxWidth;
            return b;
        }

        Border SegCore(string[] opts, int sel, Action<int> changed, Panel sp, bool translate)
        {
            var outer = new Border { CornerRadius = new CornerRadius(5), Background = new SolidColorBrush(Ui.C("#060606")), BorderBrush = new SolidColorBrush(Ui.C("#29292B")), BorderThickness = new Thickness(1), Padding = new Thickness(2) };
            outer.Child = sp;
            Action<int> paint = s =>
            {
                for (int i = 0; i < sp.Children.Count; i++)
                {
                    var b = (Border)sp.Children[i]; var t = (TextBlock)b.Child;
                    if (i == s) { b.SetResourceReference(Border.BackgroundProperty, "AccentDim"); t.SetResourceReference(TextBlock.ForegroundProperty, "Accent"); }
                    else { b.Background = Brushes.Transparent; t.Foreground = new SolidColorBrush(Ui.C("#8A8A8A")); }
                }
            };
            for (int i = 0; i < opts.Length; i++)
            {
                int idx = i;
                var b = new Border { CornerRadius = new CornerRadius(3), Padding = new Thickness(11, 5, 11, 5), Cursor = Cursors.Hand, Background = Brushes.Transparent };
                b.Child = new TextBlock { Text = translate ? Lang.Tx(opts[i]) : opts[i], FontSize = 11.5 };
                b.MouseLeftButtonUp += delegate { paint(idx); changed(idx); };
                sp.Children.Add(b);
            }
            paint(sel);
            return outer;
        }

        // tuş yakalama kutusu
        Border KeyBox(int target, string text)
        {
            var box = new Border { CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Ui.C("#080808")), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Ui.C("#29292B")), Padding = new Thickness(12, 6, 12, 6), MinWidth = 200, Cursor = Cursors.Hand, Tag = target };
            var t = new TextBlock { Text = Lang.Tx(text), FontFamily = new FontFamily("Consolas"), FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Center };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            box.Child = t;
            box.MouseLeftButtonUp += (s, e) => { BeginCapture(box); e.Handled = true; };
            return box;
        }

        void BeginCapture(Border box)
        {
            EndCapture();
            captureTarget = (int)box.Tag;
            captureBox = box;
            if (hook != null) hook.Capturing = true; // yakalarken mevcut kısayol mikrofonu susturmasın
            box.SetResourceReference(Border.BorderBrushProperty, "Accent");
            ((TextBlock)box.Child).Text = Lang.T(captureTarget == 1 ? "KOMBİNASYONA BAS…  (ESC İPTAL)" : "TUŞA / FARE YAN TUŞUNA BAS…");
            var blink = new DoubleAnimation(1, 0.35, TimeSpan.FromMilliseconds(500)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
            box.Child.BeginAnimation(OpacityProperty, blink);
            Focus();
        }

        void EndCapture()
        {
            if (hook != null) hook.Capturing = false;
            if (captureBox == null) return;
            captureBox.Child.BeginAnimation(OpacityProperty, null);
            captureBox.BorderBrush = new SolidColorBrush(Ui.C("#29292B"));
            ((TextBlock)captureBox.Child).Text = Lang.Tx(captureTarget == 1 ? Ui.KeyName(cfg.GetInt("hkMods", 3), cfg.GetInt("hkKey", 0x4D)) : Ui.KeyName(0, cfg.GetInt("pttKey", 0x05)));
            captureBox = null;
            captureTarget = 0;
        }

        void OnCaptureKey(object sender, KeyEventArgs e)
        {
            if (captureTarget == 0) return;
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape) { EndCapture(); return; }
            if (key == Key.LeftCtrl || key == Key.RightCtrl || key == Key.LeftAlt || key == Key.RightAlt || key == Key.LeftShift || key == Key.RightShift || key == Key.LWin || key == Key.RWin)
            {
                if (captureTarget == 2) { SavePtt(KeyInterop.VirtualKeyFromKey(key)); }
                return; // kısayol için asıl tuşu bekle
            }
            int vk = KeyInterop.VirtualKeyFromKey(key);
            if (captureTarget == 1)
            {
                int mods = 0;
                var m = Keyboard.Modifiers;
                if ((m & ModifierKeys.Alt) != 0) mods |= 1;
                if ((m & ModifierKeys.Control) != 0) mods |= 2;
                if ((m & ModifierKeys.Shift) != 0) mods |= 4;
                if ((m & ModifierKeys.Windows) != 0) mods |= 8;
                bool fkey = vk >= 0x70 && vk <= 0x87;
                if (mods == 0 && !fkey) { ((TextBlock)captureBox.Child).Text = Lang.T("EN AZ BİR CTRL/ALT/SHIFT EKLE"); return; }
                if (mods == 3 && (vk == 0x26 || vk == 0x28 || (vk >= 0x31 && vk <= 0x33))) { ((TextBlock)captureBox.Child).Text = Lang.T("BU, GAIN/PROFİL KISAYOLU — BAŞKA SEÇ"); return; }
                cfg.Set("hkMods", mods); cfg.Set("hkKey", vk);
                RegisterToggleHotkey();
                EndCapture();
                Say("YENİ KISAYOL: " + Ui.KeyName(mods, vk), 4);
            }
            else SavePtt(vk);
        }

        void OnCaptureMouse(object sender, MouseButtonEventArgs e)
        {
            if (captureTarget != 2) return;
            int vk = e.ChangedButton == MouseButton.XButton1 ? 0x05 : e.ChangedButton == MouseButton.XButton2 ? 0x06 : e.ChangedButton == MouseButton.Middle ? 0x04 : 0;
            if (vk == 0) return;
            e.Handled = true;
            SavePtt(vk);
        }

        void SavePtt(int vk)
        {
            cfg.Set("pttKey", vk);
            EndCapture();
            ApplyMode();
            Say("BAS-KONUŞ TUŞU: " + Ui.KeyName(0, vk), 4);
        }
    }
}
