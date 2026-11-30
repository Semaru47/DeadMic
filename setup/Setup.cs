// DeadMic — kurulum programı (Semaru · Dead Community). Resmi bir RØDE yazılımı değildir.
// Panel exe'si bu dosyanın içine gömülüdür (kaynak: "app.exe"). Yönetici izni istemez; kullanıcının
// %LOCALAPPDATA%\Programs klasörüne kurar, Başlat menüsü (+ isteğe bağlı masaüstü) kısayolu ve
// "Uygulamalar" listesindeki kaldırma kaydını yazar. Kaldırma işini panelin kendisi yapar (--uninstall).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Path = System.Windows.Shapes.Path;

[assembly: AssemblyTitle("DeadMic Kurulum")]
[assembly: AssemblyProduct("DeadMic")]
[assembly: AssemblyCompany("Dead Community")]
[assembly: AssemblyCopyright("© 2026 Semaru · Dead Community")]
[assembly: AssemblyDescription("DeadMic kurulum programı")]
[assembly: AssemblyVersion("4.5.0.0")]
[assembly: AssemblyFileVersion("4.5.0.0")]

namespace RodeKurulum
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            var app = new Application();
            app.DispatcherUnhandledException += (s, e) => { MessageBox.Show(e.Exception.Message, "DeadMic"); e.Handled = true; };
            app.Run(new SetupWindow());
        }
    }

    static class Native
    {
        [DllImport("user32.dll")] public static extern int RegisterWindowMessage(string s);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    }

    class SetupWindow : Window
    {
        // ── sabitler (panelle aynı) ──
        const string AppName = "DeadMic";
        const string OldName = "NT-USB Mikrofon Paneli"; // eski ad: varsa temizlenir
        const string ExeName = "DeadMic.exe";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\DeadMic";
        const string OldUninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\NTUSBMikrofonPaneli";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        static string InstallDir { get { return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName); } }
        static string InstalledExe { get { return System.IO.Path.Combine(InstallDir, ExeName); } }
        static string StartMenuLink { get { return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk"); } }
        static string DesktopLink { get { return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), AppName + ".lnk"); } }

        // ── renkler ──
        static readonly Color Ink = Color.FromRgb(0xEC, 0xEC, 0xEC);
        static readonly Color Amber = Color.FromRgb(0xF0, 0xA8, 0x41);
        static readonly Color Green = Color.FromRgb(0x5C, 0xD6, 0x4A);
        static readonly Color Red = Color.FromRgb(0xE5, 0x48, 0x3E);
        static readonly Color Muted = Color.FromRgb(0x8A, 0x8A, 0x8E);
        static readonly FontFamily UiFont = new FontFamily("Bahnschrift SemiCondensed, Bahnschrift, Segoe UI");
        static readonly FontFamily UiBold = new FontFamily("Bahnschrift SemiBold, Bahnschrift, Segoe UI");
        static readonly FontFamily Mono = new FontFamily("Consolas");

        // ── dil: Türkçe ya da İngilizce ──
        static readonly bool Tr = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr";
        static string L(string tr, string en) { return Tr ? tr : en; }

        readonly Version version = Assembly.GetExecutingAssembly().GetName().Version;
        string installedVersion;
        Grid stage;
        StackPanel optionsPanel, progressPanel, donePanel;
        Border bar; Grid barTrack;
        TextBlock status, title2;
        Button mainBtn, cancelBtn;
        readonly Dictionary<string, bool> opts = new Dictionary<string, bool>();
        bool busy, done, silent;

        public SetupWindow()
        {
            Title = AppName + " " + L("Kurulum", "Setup");
            Width = 600; Height = 506;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterScreen;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            try { Icon = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location).Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions()); } catch { }

            installedVersion = ReadInstalledVersion();
            opts["desktop"] = true;
            opts["startup"] = StartupWasEnabled();
            opts["launch"] = true;

            // dış kasa: gölge + yuvarlak köşe + koyu metal
            var shell = new Border
            {
                Margin = new Thickness(16), CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1),
                BorderBrush = new LinearGradientBrush(Color.FromRgb(0x48, 0x48, 0x4C), Color.FromRgb(0x16, 0x16, 0x17), 90),
                Background = new LinearGradientBrush(Color.FromRgb(0x22, 0x22, 0x24), Color.FromRgb(0x12, 0x12, 0x13), 90),
                Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 4, Opacity = 0.55, Direction = 270 }
            };
            Content = shell;
            stage = new Grid { ClipToBounds = true };
            shell.Child = stage;
            stage.MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) try { DragMove(); } catch { } };

            // köşe vidaları (paneldeki gibi)
            foreach (var a in new[] { new[] { 0, 0 }, new[] { 1, 0 }, new[] { 0, 1 }, new[] { 1, 1 } })
                stage.Children.Add(Screw(a[0] == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right, a[1] == 0 ? VerticalAlignment.Top : VerticalAlignment.Bottom));

            // kapat düğmesi
            var close = new Button { Content = "✕", Width = 30, Height = 26, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 12, 14, 0), Style = FlatStyle(), FontSize = 13, Foreground = new SolidColorBrush(Muted), Cursor = Cursors.Hand };
            close.Click += delegate { TryClose(); };
            stage.Children.Add(close);

            var col = new StackPanel { Margin = new Thickness(44, 34, 44, 44) };
            stage.Children.Add(col);

            // logo
            var logoRow = BuildLogo();
            col.Children.Add(logoRow);
            title2 = new TextBlock { Text = L("RØDE NT-USB İÇİN KONTROL PANELİ", "CONTROL PANEL FOR RØDE NT-USB"), FontFamily = UiBold, FontSize = 12.5, Foreground = new SolidColorBrush(Muted), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0), Opacity = 0 };
            title2.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Center);
            col.Children.Add(title2);
            var verLine = new TextBlock
            {
                Text = installedVersion == null ? "v" + V(version)
                     : installedVersion == V(version) ? "v" + V(version) + L("  ·  ZATEN KURULU", "  ·  ALREADY INSTALLED")
                     : (L("KURULU v", "INSTALLED v") + installedVersion + "  →  v" + V(version)),
                FontFamily = Mono, FontSize = 11, Foreground = new SolidColorBrush(Color.FromRgb(0x5E, 0x5E, 0x62)), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0), Opacity = 0
            };
            col.Children.Add(verLine);

            col.Children.Add(new Border { Height = 1, Margin = new Thickness(0, 22, 0, 18), Background = new LinearGradientBrush(Color.FromArgb(0, 0x50, 0x50, 0x54), Color.FromArgb(0, 0x50, 0x50, 0x54), 0) { GradientStops = { new GradientStop(Color.FromArgb(0, 0x50, 0x50, 0x54), 0), new GradientStop(Color.FromRgb(0x3C, 0x3C, 0x40), 0.5), new GradientStop(Color.FromArgb(0, 0x50, 0x50, 0x54), 1) } } });

            // ── seçenekler ──
            var body = new Grid { Height = 150 };
            col.Children.Add(body);
            optionsPanel = new StackPanel { Opacity = 0 };
            optionsPanel.Children.Add(Option("desktop", L("Masaüstüne kısayol", "Desktop shortcut"), L("Başlat menüsü kısayolu her zaman eklenir.", "A Start menu shortcut is always added.")));
            optionsPanel.Children.Add(Option("startup", L("Windows ile başlat", "Start with Windows"), L("Açılışta saat yanındaki tepside sessizce bekler.", "Waits quietly in the tray at sign-in.")));
            optionsPanel.Children.Add(Option("launch", L("Kurulumdan sonra aç", "Open after installing"), null));
            // kullanıcı adını göstermeden: C:\Users\<ad>\AppData\Local → %LOCALAPPDATA%
            string shownDir = @"%LOCALAPPDATA%\Programs\" + AppName;
            var path = new TextBlock { Text = shownDir, FontFamily = Mono, FontSize = 10.5, Foreground = new SolidColorBrush(Color.FromRgb(0x5E, 0x5E, 0x62)), Margin = new Thickness(2, 10, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = shownDir };
            optionsPanel.Children.Add(path);
            body.Children.Add(optionsPanel);

            // ── ilerleme ──
            progressPanel = new StackPanel { Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
            barTrack = new Grid { Height = 14 };
            barTrack.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Color.FromRgb(0x0C, 0x0C, 0x0D)), BorderBrush = new SolidColorBrush(Color.FromRgb(0x2E, 0x2E, 0x31)), BorderThickness = new Thickness(1) });
            bar = new Border { CornerRadius = new CornerRadius(2), Margin = new Thickness(3), Background = new SolidColorBrush(Amber), RenderTransform = new ScaleTransform(0, 1), Effect = new DropShadowEffect { Color = Amber, BlurRadius = 8, ShadowDepth = 0, Opacity = 0.5 } };
            barTrack.Children.Add(bar);
            progressPanel.Children.Add(barTrack);
            status = new TextBlock { FontFamily = Mono, FontSize = 12.5, Foreground = new SolidColorBrush(Amber), Margin = new Thickness(2, 14, 0, 0), Text = "" };
            progressPanel.Children.Add(status);
            body.Children.Add(progressPanel);

            // ── bitti ──
            donePanel = new StackPanel { Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            body.Children.Add(donePanel);

            // ── düğmeler ──
            var btns = new Grid { Margin = new Thickness(0, 14, 0, 0) };
            cancelBtn = HwButton(L("İPTAL", "CANCEL"), false);
            cancelBtn.HorizontalAlignment = HorizontalAlignment.Left;
            cancelBtn.Click += delegate { TryClose(); };
            mainBtn = HwButton(installedVersion == null ? L("KUR", "INSTALL") : installedVersion == V(version) ? L("YENİDEN KUR", "REINSTALL") : L("GÜNCELLE", "UPDATE"), true);
            mainBtn.HorizontalAlignment = HorizontalAlignment.Right;
            mainBtn.Click += delegate { if (done) Finish(); else if (!busy) StartInstall(); };
            btns.Children.Add(cancelBtn); btns.Children.Add(mainBtn);
            btns.Opacity = 0;
            col.Children.Add(btns);

            // alt bilgi: yapımcı + resmi olmadığı
            var foot = new TextBlock
            {
                Text = L("Semaru · Dead Community  ·  ücretsiz fan yapımı, resmi RØDE yazılımı değildir", "Semaru · Dead Community  ·  free fan-made, not official RØDE software"),
                FontFamily = UiFont, FontSize = 10.5, Foreground = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x59)),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 12), Opacity = 0
            };
            stage.Children.Add(foot);

            Loaded += delegate
            {
                PlayLogo(logoRow);
                Fade(title2, 1450); Fade(verLine, 1550); Fade(optionsPanel, 1650); Fade(btns, 1750); Fade(foot, 1850);
                mainBtn.Focus();
                var a = Environment.GetCommandLineArgs();
                int ri = Array.IndexOf(a, "--resim");
                if (ri >= 0 && a.Length > ri + 1) RenderStates(a[ri + 1]);
                if (Array.IndexOf(a, "--sessiz") >= 0) { silent = true; opts["launch"] = false; StartInstall(); }
            };
            KeyDown += (s, e) => { if (e.Key == Key.Escape) TryClose(); };
        }

        /// <summary>Teşhis: yalnız bu pencerenin görüntülerini PNG'ye yazar (kurulum yapmaz).</summary>
        void RenderStates(string dir)
        {
            Directory.CreateDirectory(dir);
            Action<string> shot = name =>
            {
                var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(this);
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                using (var f = File.Create(System.IO.Path.Combine(dir, name + ".png"))) enc.Save(f);
            };
            var plan = new List<KeyValuePair<int, Action>>
            {
                new KeyValuePair<int, Action>(700, () => shot("1_logo")), new KeyValuePair<int, Action>(650, () => shot("1b_lamba")),
                new KeyValuePair<int, Action>(1300, () => shot("2_hos_geldin")),
                new KeyValuePair<int, Action>(100, () => { optionsPanel.Visibility = Visibility.Collapsed; progressPanel.Visibility = Visibility.Visible; progressPanel.BeginAnimation(OpacityProperty, null); progressPanel.Opacity = 1; status.Text = L("DOSYALAR KOPYALANIYOR…", "COPYING FILES…"); mainBtn.IsEnabled = false; cancelBtn.IsEnabled = false; SetBar(0.55); }),
                new KeyValuePair<int, Action>(500, () => shot("3_kuruluyor")),
                new KeyValuePair<int, Action>(50, () => ShowDone()),
                new KeyValuePair<int, Action>(700, () => { shot("4_bitti"); Close(); }),
            };
            int i = 0;
            var t = new DispatcherTimer();
            t.Tick += delegate { t.Stop(); plan[i].Value(); i++; if (i < plan.Count) { t.Interval = TimeSpan.FromMilliseconds(plan[i].Key); t.Start(); } };
            t.Interval = TimeSpan.FromMilliseconds(plan[0].Key); t.Start();
        }

        static string V(Version v) { return v.Major + "." + v.Minor + "." + v.Build; }

        // ───────── logo ─────────
        // panelle aynı logo: Yellowtail el yazısı "DeadMic" (Apache 2.0, gömülü). Önce kalemle yazılır, sonra amfi lambası gibi yanar.
        static readonly Color LogoInk = Color.FromRgb(0xF3, 0xEF, 0xE6), LogoGlow = Color.FromRgb(0xFF, 0xC9, 0x7A);
        Path logoFill, logoShadow, logoGlowFx;
        readonly List<Path> strokes = new List<Path>();
        readonly List<double> units = new List<double>(), starts = new List<double>();

        static FontFamily ScriptFont()
        {
            try
            {
                string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "DeadMicSetup"), file = System.IO.Path.Combine(dir, "Yellowtail-Regular.ttf");
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Yellowtail-Regular.ttf"))
                    if (s != null && (!File.Exists(file) || new FileInfo(file).Length != s.Length))
                    {
                        Directory.CreateDirectory(dir);
                        using (var f = File.Create(file)) s.CopyTo(f);
                    }
                if (File.Exists(file)) return new FontFamily(new Uri(file), "./#Yellowtail");
            }
            catch { }
            return new FontFamily("Segoe Script, Segoe UI");
        }

        Grid BuildLogo()
        {
            const double size = 78;
            var tf = new Typeface(ScriptFont(), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
#pragma warning disable 618
            var ft = new FormattedText("DeadMic", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, size, Brushes.White);
#pragma warning restore 618
            Geometry raw = ft.BuildGeometry(new Point(0, 0));
            Rect b = raw.Bounds;
            double pad = Math.Ceiling(size * 0.08);
            var outline = raw.GetOutlinedPathGeometry();
            outline.Transform = new TranslateTransform(-b.Left + pad, -b.Top + pad);
            outline = outline.GetOutlinedPathGeometry(); outline.Freeze();
            var g = new Grid { Width = Math.Ceiling(b.Width + pad * 2), Height = Math.Ceiling(b.Height + pad * 2), HorizontalAlignment = HorizontalAlignment.Center };
            logoShadow = new Path { Data = outline, Fill = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), RenderTransform = new TranslateTransform(size * 0.025, size * 0.04), Opacity = 0 };
            logoGlowFx = new Path { Data = outline, Fill = new SolidColorBrush(LogoGlow), Stroke = new SolidColorBrush(LogoGlow), StrokeThickness = size * 0.06, Effect = new BlurEffect { Radius = size * 0.22, KernelType = KernelType.Gaussian }, Opacity = 0 };
            logoFill = new Path { Data = outline, Fill = new SolidColorBrush(LogoInk), Opacity = 0 };
            g.Children.Add(logoShadow); g.Children.Add(logoGlowFx); g.Children.Add(logoFill);
            double th = size * 0.032;
            var flat = outline.GetFlattenedPathGeometry(0.25, ToleranceType.Absolute);
            foreach (var fig in flat.Figures.OrderBy(f => new PathGeometry(new[] { f.Clone() }).Bounds.Left))
            {
                double len = 0; Point prev = fig.StartPoint;
                foreach (var seg in fig.Segments)
                {
                    var pl = seg as PolyLineSegment; var ls = seg as LineSegment;
                    IEnumerable<Point> pts = pl != null ? (IEnumerable<Point>)pl.Points : ls != null ? new[] { ls.Point } : new Point[0];
                    foreach (var p in pts) { len += (p - prev).Length; prev = p; }
                }
                if (fig.IsClosed) len += (fig.StartPoint - prev).Length;
                if (len < size * 0.05) continue;
                double u = len / th;
                var pg = new PathGeometry(new[] { fig.Clone() }); pg.Freeze();
                var path = new Path { Data = pg, Stroke = new SolidColorBrush(LogoInk), StrokeThickness = th, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeDashArray = new DoubleCollection { u, u * 3 }, StrokeDashOffset = u };
                strokes.Add(path); units.Add(u); starts.Add(Math.Max(0, Math.Min(1, (pg.Bounds.Left - pad) / Math.Max(1, g.Width - pad * 2))));
                g.Children.Add(path);
            }
            return g;
        }

        void PlayLogo(Grid logo)
        {
            Func<double, TimeSpan> ms = v => TimeSpan.FromMilliseconds(v);
            // 1) kalemle yazılır
            var e = new QuadraticEase { EasingMode = EasingMode.EaseInOut };
            for (int i = 0; i < strokes.Count; i++)
                strokes[i].BeginAnimation(Shape.StrokeDashOffsetProperty, new DoubleAnimation(units[i], 0, ms(420)) { BeginTime = ms(80 + starts[i] * 800), EasingFunction = e });
            // 2) amfi lambası gibi kıpırdayıp yanar, parıltı yavaşça söner
            const double at = 1150;
            var fill = new DoubleAnimationUsingKeyFrames { BeginTime = ms(at) };
            var glow = new DoubleAnimationUsingKeyFrames { BeginTime = ms(at) };
            foreach (var k in new[] { new[] { 0, 0.0, 0.0 }, new[] { 70, 0.45, 0.5 }, new[] { 120, 0.08, 0.1 }, new[] { 190, 0.7, 0.8 }, new[] { 240, 0.25, 0.3 }, new[] { 330, 0.95, 1.0 }, new[] { 380, 0.6, 0.6 }, new[] { 470, 1.0, 1.0 }, new[] { 1600, 1.0, 0.15 } })
            {
                fill.KeyFrames.Add(new LinearDoubleKeyFrame(k[1], KeyTime.FromTimeSpan(ms(k[0]))));
                glow.KeyFrames.Add(new LinearDoubleKeyFrame(k[2], KeyTime.FromTimeSpan(ms(k[0]))));
            }
            logoFill.BeginAnimation(OpacityProperty, fill);
            logoGlowFx.BeginAnimation(OpacityProperty, glow);
            logoShadow.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, ms(400)) { BeginTime = ms(at + 200) });
            foreach (var p in strokes) p.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, ms(300)) { BeginTime = ms(at + 420) });
        }

        static void Fade(UIElement el, double at)
        {
            el.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(380)) { BeginTime = TimeSpan.FromMilliseconds(at), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            var t = new TranslateTransform(0, 6);
            el.RenderTransform = t;
            t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(6, 0, TimeSpan.FromMilliseconds(420)) { BeginTime = TimeSpan.FromMilliseconds(at), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }

        // ───────── parçalar ─────────
        static FrameworkElement Screw(HorizontalAlignment h, VerticalAlignment v)
        {
            var g = new Grid { Width = 9, Height = 9, HorizontalAlignment = h, VerticalAlignment = v, Margin = new Thickness(9) };
            g.Children.Add(new Ellipse { Fill = new LinearGradientBrush(Color.FromRgb(0x3A, 0x3A, 0x3D), Color.FromRgb(0x16, 0x16, 0x17), 90), Stroke = new SolidColorBrush(Color.FromRgb(0x0C, 0x0C, 0x0D)), StrokeThickness = 1 });
            g.Children.Add(new Line { X1 = 2.2, Y1 = 6.8, X2 = 6.8, Y2 = 2.2, Stroke = new SolidColorBrush(Color.FromRgb(0x0E, 0x0E, 0x0F)), StrokeThickness = 1.1 });
            return g;
        }

        static Ellipse LedDot(Color c, bool on)
        {
            var e = new Ellipse { Width = 9, Height = 9 };
            SetLed(e, c, on);
            return e;
        }

        static void SetLed(Ellipse e, Color c, bool on)
        {
            if (on)
            {
                e.Fill = new RadialGradientBrush(Color.FromRgb((byte)Math.Min(255, c.R + 60), (byte)Math.Min(255, c.G + 60), (byte)Math.Min(255, c.B + 60)), c) { GradientOrigin = new Point(0.35, 0.3) };
                e.Effect = new DropShadowEffect { Color = c, BlurRadius = 9, ShadowDepth = 0, Opacity = 0.85 };
            }
            else
            {
                e.Fill = new SolidColorBrush(Color.FromRgb((byte)(c.R * 0.3), (byte)(c.G * 0.3), (byte)(c.B * 0.3)));
                e.Effect = null;
            }
            e.Stroke = new SolidColorBrush(Color.FromRgb(0x08, 0x08, 0x09)); e.StrokeThickness = 1;
        }

        FrameworkElement Option(string key, string label, string hint)
        {
            var b = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 0, 6), Background = Brushes.Transparent, Cursor = Cursors.Hand, Focusable = true };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            var led = LedDot(Amber, opts[key]);
            led.VerticalAlignment = VerticalAlignment.Center; led.HorizontalAlignment = HorizontalAlignment.Left;
            g.Children.Add(led);
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(sp, 1);
            var name = new TextBlock { Text = label.ToUpper(Tr ? new CultureInfo("tr-TR") : CultureInfo.InvariantCulture), FontFamily = UiBold, FontSize = 13, Foreground = new SolidColorBrush(opts[key] ? Ink : Muted) };
            sp.Children.Add(name);
            if (hint != null) sp.Children.Add(new TextBlock { Text = "   " + hint, FontFamily = UiFont, FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0x62, 0x62, 0x66)), VerticalAlignment = VerticalAlignment.Center });
            g.Children.Add(sp);
            b.Child = g;
            Action toggle = () =>
            {
                opts[key] = !opts[key];
                SetLed(led, Amber, opts[key]);
                name.Foreground = new SolidColorBrush(opts[key] ? Ink : Muted);
            };
            b.MouseEnter += delegate { b.Background = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF)); };
            b.MouseLeave += delegate { b.Background = Brushes.Transparent; };
            b.MouseLeftButtonUp += (s, e) => { toggle(); e.Handled = true; };
            b.MouseLeftButtonDown += (s, e) => e.Handled = true; // sürüklemeyi başlatmasın
            b.KeyDown += (s, e) => { if (e.Key == Key.Space) { toggle(); e.Handled = true; } };
            return b;
        }

        static Style FlatStyle()
        {
            var st = new Style(typeof(Button));
            var tpl = new ControlTemplate(typeof(Button));
            var bd = new FrameworkElementFactory(typeof(Border), "bd");
            bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(0x30, 0xE5, 0x48, 0x3E)), "bd"));
            tpl.Triggers.Add(hover);
            st.Setters.Add(new Setter(Control.TemplateProperty, tpl));
            st.Setters.Add(new Setter(FrameworkElement.FocusVisualStyleProperty, null));
            return st;
        }

        /// <summary>Paneldeki fiziksel düğme görünümü: koyu metal, ince kenar, basınca içe göçer. Ana düğmede kehribar LED.</summary>
        Button HwButton(string text, bool primary)
        {
            var btn = new Button { MinWidth = primary ? 150 : 110, Height = 40, Cursor = Cursors.Hand };
            var tpl = new ControlTemplate(typeof(Button));
            var bd = new FrameworkElementFactory(typeof(Border), "bd");
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            bd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            bd.SetValue(Border.BorderBrushProperty, new LinearGradientBrush(Color.FromRgb(0x50, 0x50, 0x54), Color.FromRgb(0x10, 0x10, 0x11), 90));
            bd.SetValue(Border.BackgroundProperty, new LinearGradientBrush(Color.FromRgb(0x30, 0x30, 0x33), Color.FromRgb(0x1C, 0x1C, 0x1E), 90));
            bd.SetValue(Border.PaddingProperty, new Thickness(18, 0, 18, 0));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, new LinearGradientBrush(Color.FromRgb(0x38, 0x38, 0x3C), Color.FromRgb(0x22, 0x22, 0x25), 90), "bd"));
            tpl.Triggers.Add(hover);
            var press = new Trigger { Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Value = true };
            press.Setters.Add(new Setter(Border.BackgroundProperty, new LinearGradientBrush(Color.FromRgb(0x17, 0x17, 0x18), Color.FromRgb(0x24, 0x24, 0x26), 90), "bd"));
            press.Setters.Add(new Setter(UIElement.RenderTransformProperty, new TranslateTransform(0, 1), "bd"));
            tpl.Triggers.Add(press);
            var dis = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            dis.Setters.Add(new Setter(UIElement.OpacityProperty, 0.4, "bd"));
            tpl.Triggers.Add(dis);
            btn.Template = tpl;
            btn.FocusVisualStyle = null;
            SetButtonText(btn, text, primary);
            return btn;
        }

        static void SetButtonText(Button btn, string text, bool primary)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            if (primary) { var led = LedDot(Amber, true); led.Margin = new Thickness(0, 0, 10, 0); led.VerticalAlignment = VerticalAlignment.Center; sp.Children.Add(led); }
            sp.Children.Add(new TextBlock { Text = text, FontFamily = UiBold, FontSize = 14, Foreground = new SolidColorBrush(primary ? Ink : Muted), VerticalAlignment = VerticalAlignment.Center });
            btn.Content = sp;
        }

        // ───────── kurulum ─────────
        void StartInstall()
        {
            busy = true;
            mainBtn.IsEnabled = false; cancelBtn.IsEnabled = false;
            optionsPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(200)));
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
            t.Tick += delegate { t.Stop(); optionsPanel.Visibility = Visibility.Collapsed; progressPanel.Visibility = Visibility.Visible; Fade(progressPanel, 0); RunSteps(); };
            t.Start();
        }

        void RunSteps()
        {
            bool desktop = opts["desktop"], startup = opts["startup"];
            var steps = new List<KeyValuePair<string, Action>>
            {
                new KeyValuePair<string, Action>(L("ÇALIŞAN PANEL KAPATILIYOR…", "CLOSING RUNNING PANEL…"), CloseRunning),
                new KeyValuePair<string, Action>(L("DOSYALAR KOPYALANIYOR…", "COPYING FILES…"), CopyFiles),
                new KeyValuePair<string, Action>(L("KISAYOLLAR OLUŞTURULUYOR…", "CREATING SHORTCUTS…"), () =>
                {
                    CreateShortcut(StartMenuLink, InstalledExe);
                    if (desktop) CreateShortcut(DesktopLink, InstalledExe);
                    else try { if (File.Exists(DesktopLink)) File.Delete(DesktopLink); } catch { }
                }),
                new KeyValuePair<string, Action>(L("WINDOWS'A KAYDEDİLİYOR…", "REGISTERING WITH WINDOWS…"), () => { WriteUninstallEntry(); SetStartup(startup); RemoveLegacy(); }),
            };
            int i = 0;
            Action next = null;
            next = () =>
            {
                if (i >= steps.Count) { SetBar(1); Dispatcher.BeginInvoke((Action)ShowDone); return; }
                var st = steps[i];
                status.Text = st.Key;
                SetBar((i + 0.35) / steps.Count);
                var th = new Thread(() =>
                {
                    Exception err = null;
                    long t0 = Environment.TickCount;
                    try { st.Value(); } catch (Exception ex) { err = ex; }
                    int left = 420 - (int)(Environment.TickCount - t0); // her adım okunabilsin
                    if (left > 0) Thread.Sleep(left);
                    Dispatcher.BeginInvoke((Action)(() =>
                    {
                        if (err != null) { ShowError(err); return; }
                        i++; SetBar((double)i / steps.Count); next();
                    }));
                });
                th.SetApartmentState(ApartmentState.STA); // WScript.Shell için
                th.IsBackground = true;
                th.Start();
            };
            next();
        }

        void SetBar(double f)
        {
            ((ScaleTransform)bar.RenderTransform).BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(f, TimeSpan.FromMilliseconds(320)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }

        void ShowError(Exception ex)
        {
            if (silent) Environment.ExitCode = 1;
            busy = false;
            status.Foreground = new SolidColorBrush(Red);
            status.Text = L("KURULAMADI: ", "INSTALL FAILED: ") + ex.Message;
            status.TextWrapping = TextWrapping.Wrap;
            bar.Background = new SolidColorBrush(Red);
            cancelBtn.IsEnabled = true;
            SetButtonText(cancelBtn, L("KAPAT", "CLOSE"), false);
            mainBtn.IsEnabled = true;
            SetButtonText(mainBtn, L("TEKRAR DENE", "RETRY"), true);
            status.Foreground = new SolidColorBrush(Red);
        }

        void ShowDone()
        {
            busy = false; done = true;
            progressPanel.Visibility = Visibility.Collapsed;
            donePanel.Children.Clear();
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            var led = LedDot(Green, true); led.Width = led.Height = 12; led.Margin = new Thickness(0, 0, 12, 0); led.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(led);
            row.Children.Add(new TextBlock { Text = installedVersion == null || installedVersion == V(version) ? L("KURULDU", "INSTALLED") : L("GÜNCELLENDİ", "UPDATED"), FontFamily = UiBold, FontSize = 22, Foreground = new SolidColorBrush(Ink) });
            donePanel.Children.Add(row);
            donePanel.Children.Add(new TextBlock
            {
                Text = L("Başlat menüsünde \"" + AppName + "\" olarak bulabilirsin.\nKaldırmak için: Ayarlar › Uygulamalar.", "Find it in the Start menu as \"" + AppName + "\".\nTo remove it: Settings › Apps."),
                FontFamily = UiFont, FontSize = 13, Foreground = new SolidColorBrush(Muted), TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Center
            });
            donePanel.Visibility = Visibility.Visible;
            Fade(donePanel, 0);
            SetButtonText(mainBtn, opts["launch"] ? L("PANELİ AÇ", "OPEN PANEL") : L("BİTİR", "FINISH"), true);
            mainBtn.IsEnabled = true; mainBtn.Focus();
            cancelBtn.Visibility = Visibility.Hidden;
            // LED bir kez yanıp sönsün
            led.BeginAnimation(OpacityProperty, new DoubleAnimation(0.3, 1, TimeSpan.FromMilliseconds(260)) { AutoReverse = false, RepeatBehavior = new RepeatBehavior(2) });
            if (silent) { var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) }; t.Tick += delegate { t.Stop(); Close(); }; t.Start(); }
        }

        void Finish()
        {
            if (opts["launch"]) try { Process.Start(new ProcessStartInfo(InstalledExe, "--wait --after-install") { UseShellExecute = true, WorkingDirectory = InstallDir }); } catch { }
            Close();
        }

        void TryClose() { if (!busy) Close(); }

        // ── adımlar ──
        static void CloseRunning()
        {
            var list = new List<Process>(Process.GetProcessesByName(AppName));
            list.AddRange(Process.GetProcessesByName(OldName)); // eski adlı sürüm
            var procs = list.ToArray();
            if (procs.Length == 0) return;
            // panel kendini düzgünce kapatsın (bas-konuş modundaysa mikrofonu açık bırakır)
            Native.PostMessage((IntPtr)0xffff, Native.RegisterWindowMessage("NTUSB_MikrofonPaneli_Cik"), IntPtr.Zero, IntPtr.Zero);
            foreach (var p in procs)
            {
                try { if (!p.WaitForExit(4000)) { p.Kill(); p.WaitForExit(2000); } } catch { }
            }
            Thread.Sleep(300);
        }

        static void CopyFiles()
        {
            Directory.CreateDirectory(InstallDir);
            string tmp = InstalledExe + ".yeni";
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.exe"))
            {
                if (s == null) throw new InvalidOperationException("app.exe kaynağı bulunamadı");
                using (var f = File.Create(tmp)) s.CopyTo(f);
            }
            for (int tries = 0; ; tries++)
            {
                try
                {
                    if (File.Exists(InstalledExe)) File.Delete(InstalledExe);
                    File.Move(tmp, InstalledExe);
                    break;
                }
                catch (IOException) { if (tries >= 10) throw; Thread.Sleep(300); }
                catch (UnauthorizedAccessException) { if (tries >= 10) throw; Thread.Sleep(300); }
            }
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
            Marshal.ReleaseComObject(lnk);
            Marshal.ReleaseComObject(sh);
        }

        void WriteUninstallEntry()
        {
            using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", AppName);
                k.SetValue("DisplayVersion", V(version));
                k.SetValue("Publisher", "Semaru · Dead Community"); k.SetValue("URLInfoAbout", "https://deadcommunity.com");
                k.SetValue("InstallLocation", InstallDir);
                k.SetValue("DisplayIcon", InstalledExe + ",0");
                k.SetValue("UninstallString", "\"" + InstalledExe + "\" --uninstall");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("EstimatedSize", (int)(new FileInfo(InstalledExe).Length / 1024), RegistryValueKind.DWord);
                k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            }
        }

        static void SetStartup(bool on)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) k.SetValue(AppName, "\"" + InstalledExe + "\" --tray");
                else k.DeleteValue(AppName, false);
            }
        }

        static bool StartupWasEnabled()
        {
            try { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && (k.GetValue(AppName) != null || k.GetValue(OldName) != null); } catch { return false; }
        }

        static string OldInstallDir { get { return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", OldName); } }
        static string OldExe { get { return System.IO.Path.Combine(OldInstallDir, OldName + ".exe"); } }

        /// <summary>Eski adla ("NT-USB Mikrofon Paneli") yapılmış kurulumun izlerini siler. Ayarlar silinmez: panel ilk açılışta taşır.</summary>
        static void RemoveLegacy()
        {
            try { using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true)) if (k != null) k.DeleteValue(OldName, false); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(OldUninstallKey, false); } catch { }
            foreach (var lnk in new[] { System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), OldName + ".lnk"), System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), OldName + ".lnk") })
                try { if (File.Exists(lnk)) File.Delete(lnk); } catch { }
            try { if (Directory.Exists(OldInstallDir)) Directory.Delete(OldInstallDir, true); } catch { }
        }

        static string ReadInstalledVersion()
        {
            try
            {
                string exe = File.Exists(InstalledExe) ? InstalledExe : File.Exists(OldExe) ? OldExe : null;
                if (exe == null) return null;
                var v = FileVersionInfo.GetVersionInfo(exe);
                return v.FileMajorPart + "." + v.FileMinorPart + "." + v.FileBuildPart;
            }
            catch { return null; }
        }
    }
}
