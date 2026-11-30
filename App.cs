// DeadMic — RØDE NT-USB için bağımsız kontrol paneli (Semaru · Dead Community)
// WPF arayüz katmanı (analog ön panel). Resmi bir RØDE yazılımı değildir.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Media;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using SPath = System.Windows.Shapes.Path;

[assembly: AssemblyTitle("DeadMic")]
[assembly: AssemblyProduct("DeadMic")]
[assembly: AssemblyDescription("DeadMic — RØDE NT-USB için bağımsız kontrol paneli. Resmi RØDE yazılımı değildir.")]
[assembly: AssemblyCompany("Dead Community")]
[assembly: AssemblyCopyright("© 2026 Semaru · Dead Community")]
[assembly: AssemblyVersion("4.5.0.0")]
[assembly: AssemblyFileVersion("4.5.0.0")]

namespace RodeMikrofon
{
    /// <summary>Programın kimliği: tek yerde. Eski ad ("NT-USB Mikrofon Paneli") yalnız taşıma için tutulur.</summary>
    static class Brand
    {
        public const string Name = "DeadMic";
        public const string Author = "Semaru";
        public const string Group = "Dead Community";
        public const string Site = "https://deadcommunity.com";
        public const string OldName = "NT-USB Mikrofon Paneli";

        /// <summary>Eski addan yeniye: ayar klasörünü ve otomatik başlatma kaydını taşır (bir kez).</summary>
        public static void Migrate()
        {
            try
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                string oldDir = System.IO.Path.Combine(appData, OldName), newDir = System.IO.Path.Combine(appData, Name);
                if (Directory.Exists(oldDir) && !Directory.Exists(newDir)) Directory.Move(oldDir, newDir);
            }
            catch { }
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                    if (k != null && k.GetValue(OldName) != null)
                    {
                        k.DeleteValue(OldName, false);
                        k.SetValue(Name, "\"" + System.Windows.Forms.Application.ExecutablePath + "\" --tray");
                    }
            }
            catch { }
        }
    }

    static class Program
    {
        public static int ShowMsg, QuitMsg;
        public static bool SelfTest, AfterInstall;

        [STAThread]
        static void Main(string[] args)
        {
            ShowMsg = Native.RegisterWindowMessage("NTUSB_MikrofonPaneli_Goster");
            QuitMsg = Native.RegisterWindowMessage("NTUSB_MikrofonPaneli_Cik");
            Brand.Migrate();
            if (Array.IndexOf(args, "--uninstall") >= 0) { MainWindow.Uninstall(); return; }
            if (Array.IndexOf(args, "--quit") >= 0)
            {
                // çalışan kopyayı düzgünce kapat (bas-konuş modundaysa mikrofonu açık bırakır)
                Native.PostMessage((IntPtr)0xffff, QuitMsg, IntPtr.Zero, IntPtr.Zero);
                return;
            }
            bool created;
            using (var mutex = new Mutex(true, "NTUSB_MikrofonPaneli_Tek", out created))
            {
                if (!created && Array.IndexOf(args, "--wait") >= 0)
                {
                    // kurulumdan sonra: eski kopyanın kapanmasını bekle
                    try { created = mutex.WaitOne(8000); } catch (AbandonedMutexException) { created = true; }
                }
                if (!created)
                {
                    Native.PostMessage((IntPtr)0xffff, ShowMsg, IntPtr.Zero, IntPtr.Zero);
                    return;
                }
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.DispatcherUnhandledException += (s, e) => { Log(e.Exception); e.Handled = true; };
                SelfTest = Array.IndexOf(args, "--selftest") >= 0;
                AfterInstall = Array.IndexOf(args, "--after-install") >= 0;
                try { new MainWindow(Array.IndexOf(args, "--tray") >= 0); }
                catch (Exception ex) { Log(ex); MessageBox.Show(ex.Message, Brand.Name); return; }
                app.Run();
            }
        }

        public static string DataDir
        {
            get { return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Brand.Name); }
        }

        public static void Log(Exception ex)
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                File.AppendAllText(System.IO.Path.Combine(DataDir, "hata.log"), DateTime.Now + "  " + ex + "\r\n\r\n");
            }
            catch { }
        }
    }

    static class Ui
    {
        public static Color C(string hex) { return (Color)ColorConverter.ConvertFromString(hex); }
        public static Color Accent = C("#E8E8E8");
        public static readonly Color Red = C("#E5322D"), Green = C("#7BD35F"),
            LedOffRed = C("#4A1C19"), LedOffGreen = C("#1F3A24");
        public static Color LedOff = C("#4A3A22"); // vurgu renginin sönük camı (ApplyAccent günceller)

        public static Color Dim(Color c, double k) { return Color.FromRgb((byte)(c.R * k), (byte)(c.G * k), (byte)(c.B * k)); }

        /// <summary>LED'i SUSTUR'daki gibi koyu bir yuvaya oturtur; sönükken de yeri belli olur.</summary>
        public static void Socket(Ellipse e, double led)
        {
            var parent = e.Parent as Panel;
            if (parent == null || e.Tag as string == "socket") return;
            int idx = parent.Children.IndexOf(e);
            parent.Children.RemoveAt(idx);
            double s = led + 5;
            var g = new Grid { Width = s, Height = s, VerticalAlignment = e.VerticalAlignment, HorizontalAlignment = e.HorizontalAlignment, Margin = e.Margin, ToolTip = e.ToolTip };
            var rim = new LinearGradientBrush(C("#000000"), C("#48484C"), 90);
            g.Children.Add(new Ellipse { Width = s, Height = s, Fill = new SolidColorBrush(C("#050505")), Stroke = rim, StrokeThickness = 1 });
            e.Margin = new Thickness(0); e.Width = led; e.Height = led; e.ToolTip = null;
            e.HorizontalAlignment = HorizontalAlignment.Center; e.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(e);
            parent.Children.Insert(idx, g);
        }

        public static readonly string[] AccentNames = { "BEYAZ", "KIRMIZI", "AMBER", "YEŞİL", "BUZ MAVİSİ" };
        public static readonly Color[] Accents = { C("#E8E8E8"), C("#F0453B"), C("#F0A841"), C("#7BD35F"), C("#7CC4F0") };

        public static void Led(Ellipse e, Color on, Color off, bool lit)
        {
            string key = lit + on.ToString() + off.ToString();
            if (key.Equals(e.Tag)) return;
            e.Tag = key;
            if (lit)
            {
                var g = new RadialGradientBrush { GradientOrigin = new Point(0.4, 0.35) };
                g.GradientStops.Add(new GradientStop(Color.FromRgb((byte)Math.Min(255, on.R + 70), (byte)Math.Min(255, on.G + 70), (byte)Math.Min(255, on.B + 70)), 0));
                g.GradientStops.Add(new GradientStop(on, 0.55));
                g.GradientStops.Add(new GradientStop(Color.FromRgb((byte)(on.R * 0.7), (byte)(on.G * 0.7), (byte)(on.B * 0.7)), 1));
                e.Fill = g;
                var fx = e.Effect as DropShadowEffect;
                if (fx == null) e.Effect = fx = new DropShadowEffect { ShadowDepth = 0, BlurRadius = 9 };
                fx.Color = on; fx.Opacity = 0.85;
            }
            else
            {
                // sönük ama görünür: renkli camın üstünde küçük bir parlama
                var g = new RadialGradientBrush { GradientOrigin = new Point(0.35, 0.3) };
                g.GradientStops.Add(new GradientStop(Color.FromRgb((byte)Math.Min(255, off.R + 45), (byte)Math.Min(255, off.G + 45), (byte)Math.Min(255, off.B + 45)), 0));
                g.GradientStops.Add(new GradientStop(off, 0.6));
                g.GradientStops.Add(new GradientStop(Dim(off, 0.6), 1));
                e.Fill = g; e.Effect = null;
            }
        }

        public static BitmapSource ToImage(System.Drawing.Icon ic)
        {
            return Imaging.CreateBitmapSourceFromHIcon(ic.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        }

        public static PathGeometry Arc(double cx, double cy, double r, double fromDeg, double toDeg)
        {
            Func<double, Point> P = d => new Point(cx + r * Math.Cos(d * Math.PI / 180), cy + r * Math.Sin(d * Math.PI / 180));
            var fig = new PathFigure { StartPoint = P(fromDeg), IsClosed = false };
            fig.Segments.Add(new ArcSegment(P(toDeg), new Size(r, r), 0, Math.Abs(toDeg - fromDeg) > 180, toDeg > fromDeg ? SweepDirection.Clockwise : SweepDirection.Counterclockwise, true));
            var g = new PathGeometry();
            g.Figures.Add(fig);
            g.Freeze();
            return g;
        }

        public static void Slide(UIElement el, double fromX, double toX, double fromOp, double toOp, double ms, Action done)
        {
            var t = el.RenderTransform as TranslateTransform;
            if (t == null) el.RenderTransform = t = new TranslateTransform();
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var a = new DoubleAnimation(fromX, toX, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease };
            var o = new DoubleAnimation(fromOp, toOp, TimeSpan.FromMilliseconds(ms * 0.8)) { EasingFunction = ease };
            if (done != null) a.Completed += delegate { done(); };
            t.BeginAnimation(TranslateTransform.XProperty, a);
            el.BeginAnimation(UIElement.OpacityProperty, o);
        }

        public static string KeyName(int mods, int vk)
        {
            var parts = new List<string>();
            if ((mods & 2) != 0) parts.Add("CTRL");
            if ((mods & 1) != 0) parts.Add("ALT");
            if ((mods & 4) != 0) parts.Add("SHIFT");
            if ((mods & 8) != 0) parts.Add("WIN");
            string k;
            switch (vk)
            {
                case 0x04: k = "FARE ORTA TUŞ"; break;
                case 0x05: k = "FARE YAN TUŞ 1"; break;
                case 0x06: k = "FARE YAN TUŞ 2"; break;
                case 0x14: k = "CAPS LOCK"; break;
                case 0x20: k = "BOŞLUK"; break;
                case 0xC0: k = "\""; break;
                default:
                    var key = KeyInterop.KeyFromVirtualKey(vk);
                    k = key.ToString().ToUpperInvariant();
                    if (k.StartsWith("D") && k.Length == 2 && char.IsDigit(k[1])) k = k.Substring(1);
                    if (k.StartsWith("NUMPAD")) k = "NUM " + k.Substring(6);
                    if (k.StartsWith("OEM")) k = "OEM-" + vk.ToString("X2");
                    break;
            }
            parts.Add(k);
            return string.Join(" + ", parts.ToArray());
        }
    }

    // ───────────────────────── Ekran üstü "susturuldu" etiketi ─────────────────────────
    class MuteOverlay : Window
    {
        const string Xaml = @"<Border xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Margin='18' CornerRadius='6' Padding='14,9,16,9' BorderThickness='1'>
  <Border.BorderBrush><LinearGradientBrush StartPoint='0,0' EndPoint='0,1'><GradientStop Color='#4A4A4D' Offset='0'/><GradientStop Color='#0E0E0F' Offset='1'/></LinearGradientBrush></Border.BorderBrush>
  <Border.Background><LinearGradientBrush StartPoint='0,0' EndPoint='0,1'><GradientStop Color='#F5222224' Offset='0'/><GradientStop Color='#F5141415' Offset='1'/></LinearGradientBrush></Border.Background>
  <Border.Effect><DropShadowEffect BlurRadius='16' ShadowDepth='3' Opacity='0.5' Color='Black'/></Border.Effect>
  <StackPanel Orientation='Horizontal'>
    <Ellipse Width='9' Height='9' VerticalAlignment='Center'>
      <Ellipse.Fill><RadialGradientBrush GradientOrigin='0.4,0.35'><GradientStop Color='#FF8C80' Offset='0'/><GradientStop Color='#E5322D' Offset='0.55'/><GradientStop Color='#9E231F' Offset='1'/></RadialGradientBrush></Ellipse.Fill>
      <Ellipse.Effect><DropShadowEffect ShadowDepth='0' BlurRadius='9' Color='#E5322D' Opacity='0.9'/></Ellipse.Effect>
    </Ellipse>
    <TextBlock Text='MİKROFON KAPALI' Margin='10,0,0,0' Foreground='#EDEDED' FontSize='13' FontFamily='Bahnschrift SemiBold, Bahnschrift, Segoe UI' VerticalAlignment='Center'/>
  </StackPanel>
</Border>";

        readonly TranslateTransform tt = new TranslateTransform(0, -20);
        readonly FrameworkElement pill;
        bool shown;
        int pos;

        public MuteOverlay()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            Focusable = false;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            pill = (FrameworkElement)XamlReader.Parse(Xaml);
            pill.RenderTransform = tt;
            pill.Opacity = 0;
            Content = pill;
            SourceInitialized += delegate
            {
                var h = new WindowInteropHelper(this).Handle;
                Native.SetWindowLong(h, -20, Native.GetWindowLong(h, -20) | 0x20 | 0x80 | 0x08000000);
            };
        }

        // 0 üst orta, 1 sağ üst, 2 sol üst, 3 alt orta
        public void ShowPill(int position, bool activeMonitor = true)
        {
            if (shown && position == pos) return;
            shown = true; pos = position;
            Lang.TranslateTree(pill); // "MİKROFON KAPALI" seçili dilde
            Show();
            UpdateLayout();
            // oyunun / ön plandaki pencerenin olduğu monitör (piksel → WPF birimi)
            Rect wa = SystemParameters.WorkArea;
            if (activeMonitor)
            {
                var r = Native.ActiveWorkArea();
                var src = PresentationSource.FromVisual(this);
                if (src != null)
                {
                    var m = src.CompositionTarget.TransformFromDevice;
                    wa = new Rect(m.Transform(new Point(r.Left, r.Top)), m.Transform(new Point(r.Right, r.Bottom)));
                }
            }
            Left = position == 1 ? wa.Right - ActualWidth : position == 2 ? wa.Left : wa.Left + (wa.Width - ActualWidth) / 2;
            Top = position == 3 ? wa.Bottom - ActualHeight : wa.Top;
            double from = position == 3 ? 20 : -20;
            pill.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(150)));
            tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
        }

        public void HidePill()
        {
            if (!shown) return;
            shown = false;
            var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(150));
            a.Completed += delegate { if (!shown) Hide(); };
            pill.BeginAnimation(OpacityProperty, a);
            tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(pos == 3 ? 20 : -20, TimeSpan.FromMilliseconds(150)));
        }
    }

    // ───────────────────────── Ana pencere ─────────────────────────
    partial class MainWindow : Window
    {
        const string PreferKey = "NT-USB"; // otomatik seçimde önce bu aranır (programın çıkış noktası olan mikrofon)

        /// <summary>
        /// Kontrol edilecek mikrofon. Ayarda seçilmişse o (takılı değilse "bağlı değil" görünür);
        /// "Otomatik"te NT-USB takılıysa o, değilse Windows'un varsayılan mikrofonu.
        /// </summary>
        string ResolveDeviceId()
        {
            string sel = cfg.GetStr("mikrofon", "");
            if (sel.Length > 0) return sel;
            string id = null, n;
            try { id = CoreAudio.FindCaptureId(PreferKey); } catch { }
            return id ?? CoreAudio.DefaultCaptureId(0, out n);
        }

        /// <summary>Başlıkta ve mesajlarda görünen kısa ad: "Mikrofon (RODE NT-USB)" → "RODE NT-USB".</summary>
        string DevShort { get { string s = CoreAudio.ShortName(devName); return string.IsNullOrEmpty(s) ? Lang.T("MİKROFON") : s.ToUpperInvariant(); } }
        bool IsNtUsb { get { return devName != null && devName.IndexOf(PreferKey, StringComparison.OrdinalIgnoreCase) >= 0; } }
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = Brand.Name;
        const int MeasureSeconds = 5, FftN = 4096, SpecPts = 160;
        const double FMin = 40, FMax = 16000, DbFloor = -84;
        const double VuAngle = 50, VuMaxPct = 141.25;

        bool exiting, hotkeyOk, muted, connected, knobDrag, settingsOpen, booting, everShown;
        Guid ctx = Guid.NewGuid();
        IMMDevice dev; IAudioEndpointVolume vol; string devId, devName;
        TextBlock DevTitle; // başlıkta seçili mikrofonun adı
        readonly WaveCapture cap = new WaveCapture();
        readonly Settings cfg = new Settings();
        double gain;

        // ayarlardan gelen değerler
        int TestSeconds { get { return new[] { 3, 5, 10 }[cfg.GetInt("testSure", 1)]; } }
        int Mode { get { return cfg.GetInt("mod", 0); } } // 0 aç/kapa, 1 bas-konuş, 2 bas-sustur
        double VuRef { get { return new[] { -14.0, -18.0, -20.0 }[cfg.GetInt("vuRef", 2)]; } }
        double Tilt { get { return new[] { 0.0, 3.0, 4.5 }[cfg.GetInt("egim", 1)]; } }
        double TargetDb { get { return new[] { -12.0, -9.0, -6.0 }[cfg.GetInt("hedef", 1)]; } }
        string RecDir { get { return cfg.GetStr("klasor", System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "NT-USB Kayıtları")); } }

        // analiz
        readonly float[] ring = new float[FftN]; int ringPos;
        readonly float[] fre = new float[FftN], fim = new float[FftN], win = new float[FftN];
        readonly double[] spec = new double[SpecPts], specPeak = new double[SpecPts], specFreq = new double[SpecPts];
        float framePeak = -90; double frameSq; int frameN; float lastRmsDb = -90;
        double shownPeak = -90, shownRms = -90, needle, needleVel, bootStart;
        DateTime peakLedUntil, lastText, statusUntil;
        int clipCount;
        readonly Queue<float> rmsHist = new Queue<float>();
        readonly Stopwatch clock = Stopwatch.StartNew();
        double lastT;
        string noiseVerdict = "";

        // test / otomatik gain
        readonly List<short> rec = new List<short>();
        bool recording, playing, measuring; short[] lastRec; DateTime playEnd, measStart, recStart;
        readonly List<float> measPeaks = new List<float>();
        byte[] muteWav, unmuteWav;

        // bas-konuş
        bool pttHeld;

        // arayüz
        FrameworkElement root;
        Grid TitleBar, VuFace, SpecHost, Knob, KnobPointer, Body, SettingsView;
        StackPanel PanelView, NavList, PageBody;
        Canvas VuScale, SpecGrid, KnobTicks;
        Line Needle;
        SPath SpecFillPath, SpecLine, SpecPeak, KnobArc;
        Ellipse PowerLed, PeakLed, AutoLed, TestLed, MuteLed, DefLed1, DefLed2, ModeLed, ReportLed, SaveLed;
        TextBlock PowerText, GainText, TestLabel, MuteLabel, HotkeyText, PeakText, RmsText, NoiseText, ClipText, StatusLine, ModeText,
                  VuLabel, PeakLbl, PageTitle, PageSub;
        Button GearBtn, BackBtn, MinBtn, CloseBtn, AutoBtn, TestBtn, SaveBtn, MuteBtn, DefBtn;
        Border ClipBox;
        Rectangle Grain, VuDim, SpecDim, NavBar;
        readonly RotateTransform needleRot = new RotateTransform(-VuAngle), knobRot = new RotateTransform(-135);
        double knobLastAngle;
        const double KnobC = 54; // düğme alanının merkezi (108 × 108)

        /// <summary>Düğme merkezine göre bir noktanın açısını gain'e çevirir (0 % sol alt, 100 % sağ alt, 270° yay).</summary>
        public static double KnobAngleToGain(double dx, double dy)
        {
            double a = Math.Atan2(dy, dx) * 180 / Math.PI;      // ekran: 0° sağ, 90° aşağı
            double t = ((a - 135) % 360 + 360) % 360;           // 0 = %0 konumu (sol alt), saat yönünde
            if (t <= 270) return t / 270 * 100;
            return t > 315 ? 0 : 100;                            // alttaki boşluk: en yakın uca
        }

        DispatcherTimer deviceTimer, frameTimer, blinkTimer;
        bool blinkOn;
        System.Windows.Forms.NotifyIcon tray;
        System.Drawing.Icon icoOn, icoOff, icoNone;
        BitmapSource imgOn, imgOff;
        readonly MuteOverlay overlay = new MuteOverlay();

        T E<T>(string name) where T : class
        {
            var o = root.FindName(name) as T;
            if (o == null) throw new InvalidOperationException("Arayüzde eksik öğe: " + name);
            return o;
        }

        public MainWindow(bool startHidden)
        {
            Title = Brand.Name;
            WindowStyle = WindowStyle.None;
            Background = new SolidColorBrush(Ui.C("#161617"));
            ResizeMode = ResizeMode.CanMinimize;
            System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome
            {
                CaptionHeight = 0, ResizeBorderThickness = new Thickness(0), GlassFrameThickness = new Thickness(0),
                CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false
            });
            Width = 820;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("ui.xaml"))
                root = (FrameworkElement)XamlReader.Load(s);
            Content = root;
            Lang.Cur = Math.Max(0, Math.Min(Lang.Codes.Length - 1, cfg.GetInt("dil", Lang.Detect())));
            Bind();
            Setup();
            Wire();
            BuildTray();
            BuildSettings();
            ApplyAll();
            Lang.TranslateTree(root); // XAML'deki sabit yazılar ve ipuçları

            for (int i = 0; i < FftN; i++) win[i] = 0.5f - 0.5f * (float)Math.Cos(2 * Math.PI * i / (FftN - 1));
            for (int i = 0; i < SpecPts; i++) { specFreq[i] = FMin * Math.Pow(FMax / FMin, i / (SpecPts - 1.0)); spec[i] = specPeak[i] = DbFloor; }

            SourceInitialized += OnSourceInitialized;
            IsVisibleChanged += delegate
            {
                if (IsVisible && !everShown) { everShown = true; if (cfg.Get("acilis", true) && !splashRunning) StartBoot(); } // açılış logosu varsa o bitince başlar
                if (IsVisible) CheckDevice();
                UpdateLive();
            };
            Closing += OnClosing;

            deviceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000) };
            deviceTimer.Tick += delegate { DeviceTick(); };
            deviceTimer.Start();
            frameTimer = new DispatcherTimer(DispatcherPriority.Render);
            frameTimer.Tick += OnFrame;
            ApplyFps();
            blinkTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(420) };
            blinkTimer.Tick += delegate { blinkOn = !blinkOn; UpdateBlinkLeds(); };
            InitFeatures(); // kısayol dinleyici, cihaz bildirimleri, kilit ekranı, mini mod, pencere konumu
            ApplyMode();

            CheckDevice();
            if (startHidden) new WindowInteropHelper(this).EnsureHandle();
            else Show();
            if (Program.SelfTest) RunSelfTest();
            int pr = Array.IndexOf(Environment.GetCommandLineArgs(), "--panelresimleri");
            if (pr >= 0 && Environment.GetCommandLineArgs().Length > pr + 1)
            {
                string dir = Environment.GetCommandLineArgs()[pr + 1];
                int pg; if (Environment.GetCommandLineArgs().Length > pr + 2 && int.TryParse(Environment.GetCommandLineArgs()[pr + 2], out pg)) DumpPage = pg;
                Dispatcher.BeginInvoke((Action)(() => DumpPanels(dir, new[] { 0, 1, 6 })), DispatcherPriority.ApplicationIdle);
            }
            int sk = Array.IndexOf(Environment.GetCommandLineArgs(), "--splashkareler");
            if (sk >= 0 && Environment.GetCommandLineArgs().Length > sk + 1) DumpSplashFrames(Environment.GetCommandLineArgs()[sk + 1]);
            int lf = Array.IndexOf(Environment.GetCommandLineArgs(), "--logokareler");
            if (lf >= 0 && Environment.GetCommandLineArgs().Length > lf + 1)
            {
                string dir = Environment.GetCommandLineArgs()[lf + 1];
                Dispatcher.BeginInvoke((Action)(() => DumpLogoFrames(dir)), DispatcherPriority.ApplicationIdle);
            }
        }

        void Bind()
        {
            TitleBar = E<Grid>("TitleBar"); VuFace = E<Grid>("VuFace"); SpecHost = E<Grid>("SpecHost"); Knob = E<Grid>("Knob"); KnobPointer = E<Grid>("KnobPointer");
            Body = E<Grid>("Body"); SettingsView = E<Grid>("SettingsView");
            PanelView = E<StackPanel>("PanelView"); NavList = E<StackPanel>("NavList"); PageBody = E<StackPanel>("PageBody");
            VuScale = E<Canvas>("VuScale"); SpecGrid = E<Canvas>("SpecGrid"); KnobTicks = E<Canvas>("KnobTicks");
            Needle = E<Line>("Needle");
            SpecFillPath = E<SPath>("SpecFillPath"); SpecLine = E<SPath>("SpecLine"); SpecPeak = E<SPath>("SpecPeak"); KnobArc = E<SPath>("KnobArc");
            PowerLed = E<Ellipse>("PowerLed"); PeakLed = E<Ellipse>("PeakLed"); AutoLed = E<Ellipse>("AutoLed"); TestLed = E<Ellipse>("TestLed");
            MuteLed = E<Ellipse>("MuteLed"); DefLed1 = E<Ellipse>("DefLed1"); DefLed2 = E<Ellipse>("DefLed2"); ModeLed = E<Ellipse>("ModeLed");
            ReportLed = E<Ellipse>("ReportLed"); SaveLed = E<Ellipse>("SaveLed");
            DevTitle = E<TextBlock>("DevTitle");
            PowerText = E<TextBlock>("PowerText"); GainText = E<TextBlock>("GainText"); TestLabel = E<TextBlock>("TestLabel"); MuteLabel = E<TextBlock>("MuteLabel");
            HotkeyText = E<TextBlock>("HotkeyText"); PeakText = E<TextBlock>("PeakText"); RmsText = E<TextBlock>("RmsText"); NoiseText = E<TextBlock>("NoiseText");
            ClipText = E<TextBlock>("ClipText"); StatusLine = E<TextBlock>("StatusLine"); ModeText = E<TextBlock>("ModeText");
            VuLabel = E<TextBlock>("VuLabel"); PeakLbl = E<TextBlock>("PeakLbl"); PageTitle = E<TextBlock>("PageTitle"); PageSub = E<TextBlock>("PageSub");
            GearBtn = E<Button>("GearBtn"); BackBtn = E<Button>("BackBtn"); MinBtn = E<Button>("MinBtn"); CloseBtn = E<Button>("CloseBtn");
            AutoBtn = E<Button>("AutoBtn"); TestBtn = E<Button>("TestBtn"); SaveBtn = E<Button>("SaveBtn"); MuteBtn = E<Button>("MuteBtn"); DefBtn = E<Button>("DefBtn");
            ClipBox = E<Border>("ClipBox"); Grain = E<Rectangle>("Grain"); VuDim = E<Rectangle>("VuDim"); SpecDim = E<Rectangle>("SpecDim"); NavBar = E<Rectangle>("NavBar");
        }

        void Setup()
        {
            var wb = new WriteableBitmap(160, 160, 96, 96, PixelFormats.Bgra32, null);
            var px = new byte[160 * 160 * 4];
            var rnd = new Random(7);
            for (int i = 0; i < px.Length; i += 4)
            {
                byte v = (byte)(rnd.Next(2) == 0 ? 0 : 255);
                px[i] = px[i + 1] = px[i + 2] = v;
                px[i + 3] = (byte)rnd.Next(0, 8);
            }
            wb.WritePixels(new Int32Rect(0, 0, 160, 160), px, 160 * 4, 0);
            wb.Freeze();
            Grain.Fill = new ImageBrush(wb) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 160, 160), ViewportUnits = BrushMappingMode.Absolute };

            foreach (var n in new[] { "Screw1", "Screw2", "Screw3", "Screw4" }) DrawScrew(E<Ellipse>(n));

            Needle.RenderTransform = needleRot;
            KnobPointer.RenderTransform = knobRot;
            VuFace.SizeChanged += delegate { LayoutVu(); };
            SpecHost.SizeChanged += delegate { LayoutSpecGrid(); };
            LayoutKnobTicks();
            // küçük LED'ler: SUSTUR'daki gibi yuvaya otur, sönükken de görünsün
            foreach (var l in new[] { AutoLed, TestLed, ReportLed, SaveLed, ModeLed, DefLed1, DefLed2, PowerLed, PeakLed }) Ui.Socket(l, 8);
            Ui.Led(PeakLed, Ui.Red, Ui.LedOffRed, false);
            Ui.Led(MuteLed, Ui.Red, Ui.LedOffRed, false);
            SaveBtn.IsEnabled = false;
            BuildLogo();
        }

        static void DrawScrew(Ellipse e)
        {
            e.Fill = new LinearGradientBrush(Ui.C("#4E4E52"), Ui.C("#18181A"), 90);
            e.Stroke = new SolidColorBrush(Ui.C("#0B0B0C"));
            e.StrokeThickness = 1;
            var parent = (Grid)e.Parent;
            var slot = new Rectangle
            {
                Width = 7, Height = 1.4, Fill = new SolidColorBrush(Ui.C("#0C0C0D")),
                HorizontalAlignment = e.HorizontalAlignment, VerticalAlignment = e.VerticalAlignment,
                Margin = new Thickness(e.Margin.Left > 0 ? e.Margin.Left + 1 : 0, e.Margin.Top > 0 ? e.Margin.Top + 3.8 : 0,
                                       e.Margin.Right > 0 ? e.Margin.Right + 1 : 0, e.Margin.Bottom > 0 ? e.Margin.Bottom + 3.8 : 0),
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new RotateTransform(new Random(e.Margin.GetHashCode()).Next(0, 180)),
                IsHitTestVisible = false
            };
            parent.Children.Insert(parent.Children.IndexOf(e) + 1, slot);
        }

        void Wire()
        {
            TitleBar.MouseLeftButtonDown += (s, e) => { if (e.ClickCount == 1) DragMove(); };
            MinBtn.Click += delegate { WindowState = WindowState.Minimized; };
            CloseBtn.Click += delegate { Close(); };
            GearBtn.Click += delegate { if (settingsOpen) CloseSettings(); else OpenSettings(); };
            BackBtn.Click += delegate { CloseSettings(); };

            MuteBtn.Click += delegate { OnHotkey(HookAction.ToggleMute); };
            AutoBtn.Click += delegate { StartMeasure(); };
            TestBtn.Click += delegate { StartTest(); };
            SaveBtn.Click += delegate { SaveTest(); };
            DefBtn.Click += delegate { MakeDefault(); };
            ClipBox.MouseLeftButtonUp += delegate { clipCount = 0; plosiveCount = 0; ClipText.Text = "0 · 0"; ClipText.ClearValue(TextBlock.ForegroundProperty); };

            // GAIN düğmesi: gerçek düğme gibi döndürerek ayar.
            //  · düğmeyi tut ve etrafında döndür → fare ne kadar dönerse değer o kadar değişir (atlama yok)
            //  · dıştaki yaya / çentiklere tıkla → değer yumuşakça oraya gider
            //  · tekerlek: %2 adım · Shift: hassas (dönüş 4 kat yavaş, tekerlek %0,25)
            Knob.MouseLeftButtonDown += (s, e) =>
            {
                if (vol == null) return;
                var p = e.GetPosition(Knob);
                double dx = p.X - KnobC, dy = p.Y - KnobC, r = Math.Sqrt(dx * dx + dy * dy);
                if (r > 38) { AnimateGainTo(KnobAngleToGain(dx, dy)); e.Handled = true; return; }
                knobDrag = true;
                knobLastAngle = Math.Atan2(dy, dx) * 180 / Math.PI;
                Knob.CaptureMouse();
                KnobArc.StrokeThickness = 3.2; // tutulduğunu göster
                e.Handled = true;
            };
            Knob.MouseMove += (s, e) =>
            {
                var p = e.GetPosition(Knob);
                double dx = p.X - KnobC, dy = p.Y - KnobC, r = Math.Sqrt(dx * dx + dy * dy);
                if (!knobDrag) return;
                if (r < 7) return; // merkeze çok yakınken açı kararsız: bekle
                double a = Math.Atan2(dy, dx) * 180 / Math.PI;
                double delta = a - knobLastAngle;
                if (delta > 180) delta -= 360; else if (delta < -180) delta += 360;
                knobLastAngle = a;
                double k = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 0.25 : 1;
                ApplyGain(gain + delta / 270 * 100 * k);
            };
            Knob.MouseLeftButtonUp += delegate { knobDrag = false; Knob.ReleaseMouseCapture(); KnobArc.StrokeThickness = 2.2; };
            Knob.LostMouseCapture += delegate { knobDrag = false; KnobArc.StrokeThickness = 2.2; };
            Knob.MouseWheel += (s, e) => { if (vol != null) ApplyGain(gain + (e.Delta > 0 ? 1 : -1) * (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 0.25 : 2)); };

            PreviewKeyDown += OnCaptureKey;
            PreviewMouseDown += OnCaptureMouse;
        }

        // düğmeyi bir değere yumuşakça çevir (çift tık)
        void AnimateGainTo(double target)
        {
            double start = gain; var t0 = clock.Elapsed.TotalSeconds;
            var tm = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
            tm.Tick += delegate
            {
                double p = Math.Min(1, (clock.Elapsed.TotalSeconds - t0) / 0.35);
                double e = 1 - Math.Pow(1 - p, 3);
                ApplyGain(start + (target - start) * e);
                if (p >= 1) tm.Stop();
            };
            tm.Start();
        }

        // ───────── tema ─────────
        void ApplyAccent()
        {
            int i = Math.Max(0, Math.Min(Ui.Accents.Length - 1, cfg.GetInt("vurgu", 0)));
            var c = Ui.Accents[i];
            Ui.Accent = c;
            Ui.LedOff = Ui.Dim(c, 0.3);
            root.Resources["Accent"] = new SolidColorBrush(c);
            root.Resources["AccentDim"] = new SolidColorBrush(Color.FromArgb(0x22, c.R, c.G, c.B));
            root.Resources["AccentGhost"] = new SolidColorBrush(Color.FromRgb((byte)(c.R * 0.1), (byte)(c.G * 0.1), (byte)(c.B * 0.1)));
            var dc = System.Drawing.Color.FromArgb(c.R, c.G, c.B);
            var old = new[] { icoOn, icoOff, icoNone };
            icoOn = Dsp.MicIcon(dc, false);
            icoOff = Dsp.MicIcon(System.Drawing.Color.FromArgb(150, 150, 150), true);
            icoNone = Dsp.MicIcon(System.Drawing.Color.FromArgb(90, 90, 90), false);
            imgOn = Ui.ToImage(icoOn); imgOff = Ui.ToImage(icoOff);
            if (tray != null) { tray.Icon = !connected ? icoNone : muted ? icoOff : icoOn; }
            Icon = muted ? imgOff : imgOn;
            // eski simgeleri Windows'a geri ver (her renk değişiminde sızıntı olmasın)
            foreach (var o in old) if (o != null) { Native.DestroyIcon(o.Handle); o.Dispose(); }
            if (mini != null) mini.SetAccent(c);
            if (levelIcons != null) BuildLevelIcons();
            RefreshLeds();
        }

        void ApplyFps()
        {
            frameTimer.Interval = TimeSpan.FromMilliseconds(cfg.GetInt("fps", 1) == 0 ? 33 : 16);
        }

        void ApplyBeep()
        {
            double amp = new[] { 0.08, 0.18, 0.32 }[cfg.GetInt("bipSeviye", 1)];
            int style = cfg.GetInt("bipTip", 0);
            muteWav = Dsp.Wav(Dsp.Cue(style, true, amp), 48000);
            unmuteWav = Dsp.Wav(Dsp.Cue(style, false, amp), 48000);
        }

        void ApplyAll()
        {
            ApplyAccent();
            ApplyBeep();
            Topmost = cfg.Get("ustte", false);
            LayoutVu();
            LayoutSpecGrid();
            SpecPeak.Visibility = cfg.Get("tepeCizgi", true) ? Visibility.Visible : Visibility.Collapsed;
            if (frameTimer != null) ApplyFps();
            RegisterToggleHotkey();
            if (hook != null) ApplyMode();
        }

        // ───────── açılış animasyonu (cihaz açılıyor gibi) ─────────
        void StartBoot()
        {
            booting = true;
            bootStart = clock.Elapsed.TotalSeconds;
            needle = 0; needleVel = 0;
            var k = new DoubleAnimationUsingKeyFrames();
            k.KeyFrames.Add(new DiscreteDoubleKeyFrame(0.95, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            k.KeyFrames.Add(new DiscreteDoubleKeyFrame(0.45, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(110))));
            k.KeyFrames.Add(new DiscreteDoubleKeyFrame(0.85, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(170))));
            k.KeyFrames.Add(new DiscreteDoubleKeyFrame(0.3, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(260))));
            k.KeyFrames.Add(new DiscreteDoubleKeyFrame(0.6, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(310))));
            k.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(900)), new CubicEase { EasingMode = EasingMode.EaseOut }));
            VuDim.BeginAnimation(OpacityProperty, k);
            var s = new DoubleAnimationUsingKeyFrames();
            s.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            s.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(350))));
            s.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1000)), new CubicEase { EasingMode = EasingMode.EaseOut }));
            SpecDim.BeginAnimation(OpacityProperty, s);
        }

        void BootFrame(double bt)
        {
            bool all = bt > 0.25 && bt < 0.8;
            Ui.Led(PowerLed, Ui.Green, Ui.LedOffGreen, bt > 0.08);
            foreach (var l in new[] { AutoLed, TestLed, ReportLed, SaveLed, DefLed1, DefLed2, ModeLed }) Ui.Led(l, Ui.Accent, Ui.LedOff, all);
            Ui.Led(PeakLed, Ui.Red, Ui.LedOffRed, all);
            Ui.Led(MuteLed, Ui.Red, Ui.LedOffRed, all);
            string lcd = bt < 0.95 ? "-88.8" : null;
            if (lcd != null)
            {
                PeakText.Text = RmsText.Text = NoiseText.Text = lcd;
                ClipText.Text = "888";
                StatusLine.Text = bt < 0.5 ? "████████████████████████████████████████████" : DevShort + " · " + Lang.T("SİSTEM KONTROLÜ…");
            }
            if (bt > 1.45)
            {
                booting = false;
                statusUntil = DateTime.MinValue;
                RefreshLeds();
                UpdateTexts();
            }
        }

        void RefreshLeds()
        {
            if (PowerLed == null) return;
            foreach (var l in new[] { PowerLed, PeakLed, AutoLed, TestLed, ReportLed, SaveLed, MuteLed, DefLed1, DefLed2, ModeLed }) l.Tag = null;
            Ui.Led(PowerLed, Ui.Green, Ui.LedOffGreen, connected);
            Ui.Led(PeakLed, Ui.Red, Ui.LedOffRed, false);
            if (connected) UpdateDefault(); else { Ui.Led(DefLed1, Ui.Green, Ui.LedOffGreen, false); Ui.Led(DefLed2, Ui.Green, Ui.LedOffGreen, false); }
            ApplyMute(false);
            UpdateBlinkLeds();
            UpdateModeUi();
        }

        // ───────── VU metre ─────────
        static double VuToFrac(double vu) { return Math.Pow(10, vu / 20) * 100 / VuMaxPct; }

        void LayoutVu()
        {
            double w = VuFace.ActualWidth, h = VuFace.ActualHeight;
            if (w <= 0) return;
            bool black = cfg.GetInt("kadran", 0) == 1;
            if (black)
            {
                var bg = new RadialGradientBrush { Center = new Point(0.5, 0.8), GradientOrigin = new Point(0.5, 0.8), RadiusX = 0.8, RadiusY = 1.1 };
                bg.GradientStops.Add(new GradientStop(Ui.C("#1E1E20"), 0));
                bg.GradientStops.Add(new GradientStop(Ui.C("#0A0A0B"), 1));
                VuFace.Background = bg;
            }
            else
            {
                var bg = new RadialGradientBrush { Center = new Point(0.5, 0.75), GradientOrigin = new Point(0.5, 0.75), RadiusX = 0.75, RadiusY = 1.1 };
                bg.GradientStops.Add(new GradientStop(Ui.C("#F4EAD0"), 0));
                bg.GradientStops.Add(new GradientStop(Ui.C("#E6D7B2"), 0.6));
                bg.GradientStops.Add(new GradientStop(Ui.C("#C9B88F"), 1));
                VuFace.Background = bg;
            }
            var ink = new SolidColorBrush(black ? Ui.C("#D6D6D6") : Ui.C("#2A251D"));
            var red = new SolidColorBrush(black ? Ui.C("#F0453B") : Ui.C("#B8321F"));
            Needle.Stroke = new SolidColorBrush(black ? Ui.C("#F2F2F2") : Ui.C("#1A1815"));
            VuLabel.Foreground = new SolidColorBrush(black ? Ui.C("#CFCFCF") : Ui.C("#2E2A22"));
            PeakLbl.Foreground = new SolidColorBrush(black ? Ui.C("#6A6A6A") : Ui.C("#5A5245"));

            VuScale.Children.Clear();
            double cx = w / 2, cy = h + 46, r = h + 2;
            double a0 = -90 - VuAngle, a1 = -90 + VuAngle, aZero = -90 - VuAngle + VuToFrac(0) * 2 * VuAngle;
            VuScale.Children.Add(new SPath { Data = Ui.Arc(cx, cy, r, a0, aZero), Stroke = ink, StrokeThickness = 1.2 });
            VuScale.Children.Add(new SPath { Data = Ui.Arc(cx, cy, r + 2.5, aZero, a1), Stroke = red, StrokeThickness = 6 });
            VuScale.Children.Add(new SPath { Data = Ui.Arc(cx, cy, r, aZero, a1), Stroke = red, StrokeThickness = 1.2 });
            var ff = new FontFamily("Bahnschrift SemiCondensed, Bahnschrift, Segoe UI");
            foreach (int vu in new[] { -20, -10, -7, -5, -3, -2, -1, 0, 1, 2, 3 })
            {
                double ang = (-90 - VuAngle + VuToFrac(vu) * 2 * VuAngle) * Math.PI / 180;
                bool major = vu == -20 || vu == -10 || vu == -7 || vu == -5 || vu == -3 || vu == 0 || vu == 3;
                double r1 = r - (major ? 9 : 6);
                var brush = vu > 0 ? red : ink;
                VuScale.Children.Add(new Line { X1 = cx + r1 * Math.Cos(ang), Y1 = cy + r1 * Math.Sin(ang), X2 = cx + r * Math.Cos(ang), Y2 = cy + r * Math.Sin(ang), Stroke = brush, StrokeThickness = major ? 1.5 : 1 });
                var tb = new TextBlock { Text = vu > 0 ? "+" + vu : vu.ToString(), FontSize = vu == 0 ? 13 : 11.5, Foreground = brush, FontFamily = ff, FontWeight = vu == 0 ? FontWeights.SemiBold : FontWeights.Normal };
                tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double rl = r + 13;
                Canvas.SetLeft(tb, cx + rl * Math.Cos(ang) - tb.DesiredSize.Width / 2);
                Canvas.SetTop(tb, cy + rl * Math.Sin(ang) - tb.DesiredSize.Height / 2);
                VuScale.Children.Add(tb);
            }
            for (int pct = 20; pct <= 140; pct += 10)
            {
                double ang = (-90 - VuAngle + pct / VuMaxPct * 2 * VuAngle) * Math.PI / 180;
                VuScale.Children.Add(new Line { X1 = cx + (r - 3) * Math.Cos(ang), Y1 = cy + (r - 3) * Math.Sin(ang), X2 = cx + r * Math.Cos(ang), Y2 = cy + r * Math.Sin(ang), Stroke = pct > 100 ? red : ink, StrokeThickness = 0.8, Opacity = 0.7 });
            }
            var refTb = new TextBlock { Text = string.Format("0 VU = {0} dBFS", VuRef), FontSize = 9, Foreground = ink, Opacity = 0.55, FontFamily = ff };
            Canvas.SetLeft(refTb, 8); Canvas.SetTop(refTb, h - 30 - 16);
            VuScale.Children.Add(refTb);

            Needle.X1 = cx; Needle.Y1 = cy; Needle.X2 = cx; Needle.Y2 = cy - (r + 6);
            needleRot.CenterX = cx; needleRot.CenterY = cy;
        }

        void LayoutSpecGrid()
        {
            double w = SpecHost.ActualWidth, h = SpecHost.ActualHeight;
            if (w <= 0) return;
            SpecGrid.Children.Clear();
            var line = new SolidColorBrush(Ui.C("#18181A"));
            var lab = new SolidColorBrush(Ui.C("#4E4E4E"));
            var ff = new FontFamily("Bahnschrift SemiCondensed, Bahnschrift, Segoe UI");
            for (int db = 0; db >= -72; db -= 12)
            {
                double y = SpecY(db, h);
                SpecGrid.Children.Add(new Rectangle { Width = w, Height = 1, Fill = line, Margin = new Thickness(0, y, 0, 0) });
                if (db > -72)
                {
                    var tb = new TextBlock { Text = db.ToString(), FontSize = 9.5, Foreground = lab, FontFamily = ff };
                    Canvas.SetLeft(tb, 6); Canvas.SetTop(tb, y + 1);
                    SpecGrid.Children.Add(tb);
                }
            }
            foreach (int f in new[] { 50, 100, 200, 500, 1000, 2000, 5000, 10000 })
            {
                double x = SpecX(f, w);
                SpecGrid.Children.Add(new Rectangle { Width = 1, Height = h, Fill = line, Margin = new Thickness(x, 0, 0, 0) });
                var tb = new TextBlock { Text = f >= 1000 ? (f / 1000) + "k" : f.ToString(), FontSize = 9.5, Foreground = lab, FontFamily = ff };
                tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(tb, x + 3); Canvas.SetTop(tb, h - tb.DesiredSize.Height - 2);
                SpecGrid.Children.Add(tb);
            }
        }

        static double SpecX(double f, double w) { return Math.Log(f / FMin) / Math.Log(FMax / FMin) * w; }
        static double SpecY(double db, double h) { double top = 10, bottom = h - 16; return top + (0 - db) / (0 - DbFloor) * (bottom - top); }

        void LayoutKnobTicks()
        {
            KnobTicks.Children.Clear();
            double c = 54;
            var ink = new SolidColorBrush(Ui.C("#6E6E6E"));
            for (int i = 0; i <= 10; i++)
            {
                double ang = (-225 + i * 27) * Math.PI / 180;
                double r1 = 47, r2 = i % 5 == 0 ? 53 : 51;
                KnobTicks.Children.Add(new Line { X1 = c + r1 * Math.Cos(ang), Y1 = c + r1 * Math.Sin(ang), X2 = c + r2 * Math.Cos(ang), Y2 = c + r2 * Math.Sin(ang), Stroke = ink, StrokeThickness = 1.2 });
            }
        }

        void UpdateKnob()
        {
            knobRot.Angle = -135 + gain / 100 * 270;
            KnobArc.Data = gain > 0.3 ? Ui.Arc(54, 54, 42, -225, -225 + gain / 100 * 270) : null;
        }

        // ───────── pencere / sistem ─────────
        void OnSourceInitialized(object sender, EventArgs e)
        {
            var h = new WindowInteropHelper(this).Handle;
            var src = HwndSource.FromHwnd(h);
            src.AddHook(WndHook);
            src.CompositionTarget.BackgroundColor = Ui.C("#161617");
            int round = 2, dark = 1, border = 0x00333333;
            Native.DwmSetWindowAttribute(h, 33, ref round, 4);
            Native.DwmSetWindowAttribute(h, 20, ref dark, 4);
            Native.DwmSetWindowAttribute(h, 34, ref border, 4);
            RegisterToggleHotkey();
        }

        // Kısayol artık alt seviye dinleyicide: başka bir program (SteelSeries GG, NVIDIA vb.) aynı
        // kombinasyonu RegisterHotKey ile almış olsa bile önce bizimki çalışır ve tuş onlara gitmez.
        void RegisterToggleHotkey()
        {
            int mods = cfg.GetInt("hkMods", 3), vk = cfg.GetInt("hkKey", 0x4D);
            if (hook != null) { hook.ToggleMods = mods; hook.ToggleVk = vk; }
            hotkeyOk = hook != null && hook.Installed;
            if (HotkeyText != null) HotkeyText.Text = hotkeyOk ? Lang.Tx(Ui.KeyName(mods, vk)) : Lang.T("KISAYOL KURULAMADI");
        }

        IntPtr WndHook(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (Program.ShowMsg != 0 && msg == Program.ShowMsg) { ShowPanel(); handled = true; }
            else if (Program.QuitMsg != 0 && msg == Program.QuitMsg) { exiting = true; Close(); handled = true; }
            return IntPtr.Zero;
        }

        void ShowPanel()
        {
            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            if (!Topmost) { Topmost = true; Topmost = false; }
        }

        void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!exiting && cfg.Get("tepsi", true))
            {
                e.Cancel = true;
                Hide();
                if (!cfg.Get("balon", false))
                {
                    tray.ShowBalloonTip(4000, Lang.T("Panel tepside çalışıyor"), Lang.T("Kısayolla susturabilirsin. Tamamen kapatmak için tepsi simgesine sağ tıkla → Çıkış."), System.Windows.Forms.ToolTipIcon.Info);
                    cfg.Set("balon", true);
                }
                return;
            }
            frameTimer.Stop(); deviceTimer.Stop(); blinkTimer.Stop();
            ShutdownFeatures(); // bas-konuş modunda mikrofonu açık bırak, dinleyicileri kapat, konumu kaydet
            cap.Close();
            overlay.Close();
            tray.Visible = false;
            tray.Dispose();
            Application.Current.Shutdown();
        }

        System.Windows.Forms.ContextMenuStrip BuildTrayMenu()
        {
            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add(Lang.T("Paneli göster"), null, delegate { ShowPanel(); });
            menu.Items.Add(Lang.T("Sustur / Aç"), null, delegate { OnHotkey(HookAction.ToggleMute); });
            menu.Items.Add(Lang.T("Mini mod"), null, delegate { ToggleMini(); });
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            var prof = new System.Windows.Forms.ToolStripMenuItem(Lang.T("Profil"));
            for (int i = 0; i < 3; i++) { int idx = i; prof.DropDownItems.Add(Lang.T(ProfileNames[i]) + "   (Ctrl+Alt+" + (i + 1) + ")", null, delegate { ApplyProfile(idx, true); }); }
            menu.Items.Add(prof);
            menu.Items.Add(Lang.T("Ses kontrolü raporu"), null, delegate { ShowPanel(); OpenSettings(); ShowPage(PageReport); });
            menu.Items.Add(Lang.T("Ayarlar"), null, delegate { ShowPanel(); OpenSettings(); });
            menu.Items.Add(Lang.T("Varsayılan mikrofon yap"), null, delegate { MakeDefault(); });
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            menu.Items.Add(Lang.T("Çıkış"), null, delegate { exiting = true; Close(); });
            return menu;
        }

        void BuildTray()
        {
            var menu = BuildTrayMenu();
            tray = new System.Windows.Forms.NotifyIcon { Icon = icoNone, Text = Brand.Name, Visible = true, ContextMenuStrip = menu };
            tray.MouseClick += (s, e) =>
            {
                if (e.Button != System.Windows.Forms.MouseButtons.Left) return;
                if (cfg.GetInt("tepsiTik", 0) == 1) OnHotkey(HookAction.ToggleMute); else ShowPanel();
            };
        }

        void Say(string msg, double seconds = 4, Color? c = null)
        {
            StatusLine.Text = Lang.Tx(msg);
            // ClearValue XAML'deki {DynamicResource Accent} bağını da siliyordu → yazı siyaha düşüyordu
            if (c.HasValue) StatusLine.Foreground = new SolidColorBrush(c.Value); else StatusLine.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            statusUntil = DateTime.Now.AddSeconds(seconds);
        }

        void IdleStatus()
        {
            if (booting || DateTime.Now < statusUntil || measuring || recording || playing) return;
            if (!connected)
            {
                StatusLine.Text = Lang.T("MİKROFON BULUNAMADI — KABLOYU YA DA AYARLAR › CİHAZ SEÇİMİNİ KONTROL ET");
                StatusLine.Foreground = new SolidColorBrush(Ui.Red);
                return;
            }
            StatusLine.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            string s = muted ? "SUSTURULDU" : "CANLI";
            if (noiseVerdict.Length > 0) s += "  ·  ODA: " + noiseVerdict;
            if (Mode == 0) s += "  ·  " + HotkeyText.Text + " = SUSTUR";
            else if (pttLatch) s += "  ·  KİLİTLİ — " + HotkeyText.Text + " İLE AÇ";
            else s += "  ·  " + (Mode == 1 ? "KONUŞMAK İÇİN: " : "SUSTURMAK İÇİN: ") + Ui.KeyName(0, cfg.GetInt("pttKey", 0x05)) + " BASILI TUT";
            StatusLine.Text = Lang.Tx(s);
        }

        // ───────── çalışma modu (aç/kapa, bas-konuş, bas-sustur) ─────────
        void ApplyMode()
        {
            pttHeld = false; pttLatch = false;
            if (hook != null)
            {
                hook.PttVk = cfg.GetInt("pttKey", 0x05);
                hook.SwallowPtt = cfg.Get("pttYut", false);
                hook.PttActive = Mode != 0;
            }
            if (Mode != 0) SetMuted(Mode == 1, false);
            UpdateModeUi();
        }

        void UpdateModeUi()
        {
            string key = Ui.KeyName(0, cfg.GetInt("pttKey", 0x05));
            string t = Mode == 0 ? "MOD: AÇ / KAPA" : Mode == 1 ? "MOD: BAS-KONUŞ  ·  " + key : "MOD: BAS-SUSTUR  ·  " + key;
            if (Mode != 0 && pttLatch) t += "  ·  KİLİTLİ";
            ModeText.Text = Lang.Tx(t);
            Ui.Led(ModeLed, Ui.Accent, Ui.LedOff, Mode != 0 && (pttHeld || pttLatch));
        }

        // bas-konuş tuşu basıldı / bırakıldı (dinleyici → arayüz)
        void OnPtt(bool held)
        {
            if (Mode == 0 || pttLatch || held == pttHeld) return;
            pttHeld = held;
            SetMuted(Mode == 1 ? !held : held, cfg.Get("pttBip", false));
            UpdateModeUi();
        }

        // ───────── cihaz ─────────
        void CheckDevice()
        {
            string id = null, name = null;
            IMMDevice d = null;
            try { id = ResolveDeviceId(); d = CoreAudio.GetActiveCapture(id, out name); } catch { d = null; }
            if (d == null)
            {
                if (dev != null) DropDevice();
                SetConnected(false);
                return;
            }
            if (dev != null && id == devId) Marshal.ReleaseComObject(d);
            else
            {
                DropDevice();
                dev = d; devId = id; devName = name;
                try { vol = CoreAudio.Volume(dev); } catch { vol = null; }
                if (Mode == 1) SetMuted(true, false);
                if (DevTitle != null) { DevTitle.Text = DevShort; DevTitle.ToolTip = devName; }
            }
            if (LiveNeeded && !cap.IsOpen) OpenCapture();
            SetConnected(true);
            SyncFromDevice();
            GuardDefault();
            if (!booting) UpdateDefault();
        }

        void OpenCapture()
        {
            int wi = WaveCapture.FindByEndpoint(devId, devName);
            if (wi >= 0) cap.Open(wi);
        }

        /// <summary>Ayarlardan başka mikrofon seçilince: eskisini bırak, yenisine bağlan.</summary>
        void SwitchDevice()
        {
            DropDevice();
            CheckDevice();
            if (!connected && DevTitle != null) DevTitle.Text = Lang.T("MİKROFON");
            IdleStatus();
            UpdateMicUsers();
        }

        void DropDevice()
        {
            cap.Close();
            if (vol != null) { try { Marshal.ReleaseComObject(vol); } catch { } vol = null; }
            if (dev != null) { try { Marshal.ReleaseComObject(dev); } catch { } dev = null; }
            devId = null; devName = null;
        }

        void SetConnected(bool on)
        {
            bool changed = on != connected;
            connected = on;
            if (!booting) Ui.Led(PowerLed, Ui.Green, Ui.LedOffGreen, on);
            PowerText.Text = Lang.T(on ? "BAĞLI" : "BAĞLI DEĞİL");
            AutoBtn.IsEnabled = TestBtn.IsEnabled = on && !recording && !playing && !measuring;
            MuteBtn.IsEnabled = on;
            if (!on)
            {
                DefBtn.IsEnabled = false;
                if (!booting) { Ui.Led(DefLed1, Ui.Green, Ui.LedOffGreen, false); Ui.Led(DefLed2, Ui.Green, Ui.LedOffGreen, false); }
                tray.Icon = icoNone;
                tray.Text = Lang.T("Mikrofon: bağlı değil");
                if (devName == null && DevTitle != null) DevTitle.Text = Lang.T("MİKROFON");
                GainText.Text = "—";
            }
            if (changed) { ApplyMute(false); IdleStatus(); OnConnectionChanged(on); }
        }

        void SyncFromDevice()
        {
            if (vol == null) return;
            try
            {
                float s; vol.GetMasterVolumeLevelScalar(out s);
                bool m; vol.GetMute(out m);
                if (!knobDrag)
                {
                    double ng = Math.Round(s * 100, 2);
                    if (Math.Abs(ng - gain) > 0.05 || KnobArc.Data == null) { gain = ng; UpdateKnob(); }
                    UpdateGainText();
                }
                if (m != muted || tray.Icon == icoNone) { muted = m; ApplyMute(false); }
            }
            catch { }
        }

        void ApplyGain(double v)
        {
            gain = Math.Max(0, Math.Min(100, v));
            UpdateKnob();
            if (vol == null) return;
            try { vol.SetMasterVolumeLevelScalar((float)(gain / 100), ref ctx); } catch { }
            UpdateGainText();
        }

        void UpdateGainText()
        {
            if (vol == null) { GainText.Text = "—"; return; }
            try { float db; vol.GetMasterVolumeLevel(out db); GainText.Text = string.Format("{0:+0.0;-0.0;0.0} dB", db); }
            catch { }
        }

        void UpdateDefault()
        {
            string n1, n2;
            string c = CoreAudio.DefaultCaptureId(0, out n1), m = CoreAudio.DefaultCaptureId(2, out n2);
            string target = DefaultTargetId();
            bool a = target != null && c == target, b = target != null && m == target;
            Ui.Led(DefLed1, Ui.Green, Ui.LedOffGreen, a);
            Ui.Led(DefLed2, Ui.Green, Ui.LedOffGreen, b);
            DefLed1.ToolTip = Lang.Tx("Windows varsayılanı: ") + (n1 ?? Lang.T("yok"));
            DefLed2.ToolTip = Lang.Tx("İletişim varsayılanı: ") + (n2 ?? Lang.T("yok"));
            DefBtn.IsEnabled = devId != null && !(a && b);
        }

        void MakeDefault()
        {
            string target = DefaultTargetId();
            if (target == null) return;
            try { CoreAudio.SetDefault(target); Say((target == devId ? DevShort : "NVIDIA BROADCAST") + " ARTIK VARSAYILAN VE İLETİŞİM MİKROFONU"); }
            catch (Exception ex) { Say("VARSAYILAN YAPILAMADI: " + ex.Message, 6, Ui.Red); }
            UpdateDefault();
        }

        // ───────── susturma ─────────
        void ToggleMute() { SetMuted(!muted, cfg.Get("bip", true)); if (muted) Stat("sustur"); }

        void SetMuted(bool m, bool beep)
        {
            if (vol == null) return;
            try { vol.SetMute(m, ref ctx); bool r; vol.GetMute(out r); muted = r; }
            catch { return; }
            ApplyMute(Mode == 0);
            if (beep) try { new SoundPlayer(new MemoryStream(muted ? muteWav : unmuteWav)).Play(); } catch { }
        }

        void ApplyMute(bool announce)
        {
            bool m = muted && connected;
            if (!booting) Ui.Led(MuteLed, Ui.Red, Ui.LedOffRed, m);
            MuteLabel.Text = Lang.T(m ? "SESİ AÇ" : "SUSTUR");
            MuteLabel.Foreground = new SolidColorBrush(m ? Ui.C("#F07A70") : Ui.C("#E6E6E6"));
            if (connected && tray != null)
            {
                tray.Icon = m ? icoOff : icoOn;
                tray.Text = Lang.T(m ? "Mikrofon: SUSTURULDU" : "Mikrofon: açık");
                Icon = m ? imgOff : imgOn;
            }
            if (m && (Mode == 0 || pttLatch) && cfg.Get("yazi", true)) overlay.ShowPill(cfg.GetInt("uyariKonum", 0), cfg.GetInt("uyariEkran", 0) == 0); else overlay.HidePill();
            if (mini != null) mini.SetState(connected, m);
            if (connected && (obsSynced < 0 || (obsSynced == 1) != m)) { obsSynced = m ? 1 : 0; ObsSync(m); }
            trayLevel = -1;
            if (announce) Say(m ? "MİKROFON SUSTURULDU" : "MİKROFON AÇIK", 2.5, m ? (Color?)Ui.Red : null);
        }

        // ───────── ses işleme ─────────
        void OnAudio(short[] s)
        {
            int n = s.Length;
            float pk = 0; double sum = 0; bool clip = false;
            for (int i = 0; i < n; i++)
            {
                float v = s[i] / 32768f;
                float a = v < 0 ? -v : v;
                if (a > pk) pk = a;
                sum += v * v;
                if (s[i] >= 32700 || s[i] <= -32700) clip = true;
                ring[ringPos] = v; ringPos = (ringPos + 1) & (FftN - 1);
            }
            frameSq += sum; frameN += n;
            float pdb = Dsp.ToDb(pk);
            if (pdb > framePeak) framePeak = pdb;
            ExtrasAudio(pdb, sum, n);
            if (muted) return;
            if (clip) { clipCount++; peakLedUntil = DateTime.Now.AddMilliseconds(600); OnClipEvent(); Stat("clip"); }
            if (plosive.Feed(s)) { plosiveCount++; Stat("p"); }
            rmsHist.Enqueue(Dsp.ToDb((float)Math.Sqrt(sum / n)));
            while (rmsHist.Count > 1500) rmsHist.Dequeue();
            if (recording)
            {
                int need = WaveCapture.Rate * recSeconds - rec.Count;
                for (int i = 0; i < n && i < need; i++) rec.Add(s[i]);
            }
            if (measuring) measPeaks.Add(pk);
        }

        void OnFrame(object sender, EventArgs e)
        {
            double now = clock.Elapsed.TotalSeconds;
            double dt = Math.Min(0.05, now - lastT);
            lastT = now;

            framePeak = -90; frameSq = 0; frameN = 0;
            if (!cap.Poll(OnAudio)) cap.Close();
            if (frameN > 0) lastRmsDb = Dsp.ToDb((float)Math.Sqrt(frameSq / frameN));
            if (framePeak > -3) peakLedUntil = DateTime.Now.AddMilliseconds(250);
            shownPeak = Math.Max(framePeak, shownPeak - 12 * dt);
            shownRms += (lastRmsDb - shownRms) * Math.Min(1, dt * 6);

            double bt = now - bootStart;
            TrayLevelTick();
            if (IsVisible && WindowState != WindowState.Minimized && !settingsOpen)
            {
                UpdateNeedle(dt, booting ? (bt < 0.55 ? 1.04 : 0) : (double?)null);
                UpdateSpectrum(dt);
                if (!booting) Ui.Led(PeakLed, Ui.Red, Ui.LedOffRed, connected && !muted && DateTime.Now < peakLedUntil);
                if (booting) BootFrame(bt);
                else if ((DateTime.Now - lastText).TotalMilliseconds > 120) { lastText = DateTime.Now; UpdateTexts(); }
            }
            else if (booting && bt > 1.45) BootFrame(bt);
            UpdateMini(dt);

            if (recording)
            {
                if (rec.Count >= WaveCapture.Rate * recSeconds) FinishTest();
                else if (recForReport) ReportProgress((DateTime.Now - recStart).TotalSeconds / recSeconds);
                else StatusLine.Text = string.Format(Lang.T("● KAYIT  {0:0.0} / {1} SN  — NORMAL KONUŞ"), (DateTime.Now - recStart).TotalSeconds, recSeconds);
            }
            if (playing)
            {
                if (DateTime.Now > playEnd) { playing = false; SetBusy(false); statusUntil = DateTime.MinValue; }
                else StatusLine.Text = Lang.T("▶ DİNLENİYOR — SESİN BÖYLE DUYULUYOR");
            }
            if (measuring)
            {
                double el = (DateTime.Now - measStart).TotalSeconds;
                if (el >= MeasureSeconds) FinishMeasure();
                else StatusLine.Text = string.Format(Lang.T("OTO GAIN: KONUŞ…  {0}  (NORMAL SESİNLE, HER ZAMANKİ MESAFEDEN)"), MeasureSeconds - (int)el);
            }
        }

        // VU iğnesi: ~300 ms tepki, hafif taşma (yay-sönüm modeli)
        void UpdateNeedle(double dt, double? force)
        {
            double target = 0;
            if (force.HasValue) target = force.Value;
            else if (connected && !muted) target = Math.Min(1.04, VuToFrac(lastRmsDb - VuRef));
            const double K = 170, Cd = 21;
            int steps = 4;
            double h = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                double acc = K * (target - needle) - Cd * needleVel;
                needleVel += acc * h;
                needle += needleVel * h;
                if (needle < -0.015) { needle = -0.015; needleVel = -needleVel * 0.25; }
            }
            needleRot.Angle = -VuAngle + needle * 2 * VuAngle;
        }

        void UpdateSpectrum(double dt)
        {
            double w = SpecHost.ActualWidth, h = SpecHost.ActualHeight;
            if (w <= 0) return;
            bool live = connected && !muted;
            if (live)
            {
                for (int i = 0; i < FftN; i++) { fre[i] = ring[(ringPos + i) & (FftN - 1)] * win[i]; fim[i] = 0; }
                Dsp.FFT(fre, fim);
            }
            int speed = cfg.GetInt("hiz", 1);
            double up = new[] { 14.0, 28.0, 50.0 }[speed], down = new[] { 3.0, 7.0, 14.0 }[speed], tilt = Tilt;
            double binHz = (double)WaveCapture.Rate / FftN;
            for (int p = 0; p < SpecPts; p++)
            {
                double v = DbFloor;
                if (live)
                {
                    double f = specFreq[p];
                    double fLo = p > 0 ? Math.Sqrt(specFreq[p - 1] * f) : f, fHi = p < SpecPts - 1 ? Math.Sqrt(specFreq[p + 1] * f) : f;
                    int k0 = (int)Math.Floor(fLo / binHz), k1 = (int)Math.Ceiling(fHi / binHz);
                    double mag;
                    if (k1 - k0 <= 1)
                    {
                        double kf = f / binHz; int k = (int)kf; double t = kf - k;
                        double m0 = Math.Sqrt(fre[k] * fre[k] + fim[k] * fim[k]), m1 = Math.Sqrt(fre[k + 1] * fre[k + 1] + fim[k + 1] * fim[k + 1]);
                        mag = m0 + (m1 - m0) * t;
                    }
                    else
                    {
                        mag = 0;
                        for (int k = k0; k <= k1 && k < FftN / 2; k++) mag = Math.Max(mag, Math.Sqrt(fre[k] * fre[k] + fim[k] * fim[k]));
                    }
                    v = 20 * Math.Log10(mag / (FftN / 4.0) + 1e-9) + tilt * Math.Log(f / 1000, 2);
                    v = Math.Max(DbFloor, Math.Min(0, v));
                }
                spec[p] += (v - spec[p]) * Math.Min(1, dt * (v > spec[p] ? up : down));
                specPeak[p] = spec[p] > specPeak[p] ? spec[p] : Math.Max(DbFloor, specPeak[p] - 9 * dt);
            }

            var line = new StreamGeometry(); var fill = new StreamGeometry(); var peak = new StreamGeometry();
            using (var gl = line.Open())
            using (var gf = fill.Open())
            using (var gp = peak.Open())
            {
                var pts = new Point[SpecPts]; var pk = new Point[SpecPts];
                for (int p = 0; p < SpecPts; p++)
                {
                    double x = SpecX(specFreq[p], w);
                    pts[p] = new Point(x, SpecY(spec[p], h));
                    pk[p] = new Point(x, SpecY(specPeak[p], h));
                }
                gl.BeginFigure(pts[0], false, false); gl.PolyLineTo(pts, true, true);
                gp.BeginFigure(pk[0], false, false); gp.PolyLineTo(pk, true, true);
                gf.BeginFigure(new Point(pts[0].X, h), true, true);
                gf.PolyLineTo(pts, false, true);
                gf.LineTo(new Point(pts[SpecPts - 1].X, h), false, false);
            }
            line.Freeze(); fill.Freeze(); peak.Freeze();
            SpecLine.Data = line; SpecFillPath.Data = fill; SpecPeak.Data = peak;
        }

        static string Db(double v) { return v <= -89 ? "—" : v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture); }

        void UpdateTexts()
        {
            PeakText.Text = connected && !muted ? Db(shownPeak) : "—";
            RmsText.Text = connected && !muted ? Db(shownRms) : "—";
            ClipText.Text = clipCount + " · " + plosiveCount;
            if (clipCount > 0) ClipText.Foreground = new SolidColorBrush(Ui.Red); else ClipText.ClearValue(TextBlock.ForegroundProperty);
            if (rmsHist.Count >= 200)
            {
                var a = rmsHist.ToArray();
                Array.Sort(a);
                float nf = a[a.Length / 10];
                NoiseText.Text = nf.ToString("0");
                noiseVerdict = nf < -60 ? "ÇOK SESSİZ" : nf < -50 ? "SESSİZ" : nf < -40 ? "HAFİF UĞULTU (FAN?)" : "GÜRÜLTÜLÜ — NVIDIA BROADCAST AÇ";
                if (nf < -40) NoiseText.ClearValue(TextBlock.ForegroundProperty); else NoiseText.Foreground = new SolidColorBrush(Ui.Red);
            }
            else NoiseText.Text = "—";
            IdleStatus();
        }

        // ───────── LED yanıp sönme ─────────
        void SetBusy(bool busy)
        {
            AutoBtn.IsEnabled = TestBtn.IsEnabled = !busy && connected;
            if (busy) { blinkOn = true; blinkTimer.Start(); } else blinkTimer.Stop();
            UpdateBlinkLeds();
        }

        void UpdateBlinkLeds()
        {
            if (booting) return;
            Ui.Led(AutoLed, Ui.Accent, Ui.LedOff, measuring && blinkOn);
            if (recording && !recForReport) Ui.Led(TestLed, Ui.Red, Ui.LedOffRed, blinkOn);
            else Ui.Led(TestLed, Ui.Green, Ui.LedOff, playing);
            Ui.Led(ReportLed, Ui.Accent, Ui.LedOff, recording && recForReport && blinkOn);
            Ui.Led(SaveLed, Ui.Green, Ui.LedOffGreen, lastRec != null && !recording);
        }

        // ───────── test kaydı ─────────
        void StartTest()
        {
            if (recording || playing || !cap.IsOpen) return;
            if (muted) { Say("MİKROFON SUSTURULMUŞ — ÖNCE SESİ AÇ", 3, Ui.Red); return; }
            rec.Clear();
            recSeconds = TestSeconds; recForReport = false;
            recording = true;
            recStart = DateTime.Now;
            TestLabel.Text = Lang.T("KAYIT…");
            SetBusy(true);
        }

        void FinishTest()
        {
            recording = false;
            lastRec = rec.ToArray();
            SaveBtn.IsEnabled = true;
            if (recForReport) { recForReport = false; SetBusy(false); FinishReport(lastRec); return; }
            playing = true;
            playEnd = DateTime.Now.AddSeconds(recSeconds + 0.3);
            TestLabel.Text = Lang.T("TEST " + TestSeconds + " SN");
            UpdateBlinkLeds();
            try { new SoundPlayer(new MemoryStream(Dsp.Wav(lastRec, WaveCapture.Rate))).Play(); } catch { }
        }

        void SaveTest()
        {
            if (lastRec == null) return;
            try
            {
                string dir = RecDir;
                Directory.CreateDirectory(dir);
                string path = System.IO.Path.Combine(dir, "kayit_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") + ".wav");
                File.WriteAllBytes(path, Dsp.Wav(lastRec, WaveCapture.Rate));
                Say("KAYDEDİLDİ: " + System.IO.Path.GetFileName(path).ToUpperInvariant(), 5);
                Process.Start("explorer.exe", "/select,\"" + path + "\"");
            }
            catch (Exception ex) { Say("KAYDEDİLEMEDİ: " + ex.Message, 6, Ui.Red); }
        }

        // ───────── otomatik gain ─────────
        void StartMeasure()
        {
            if (measuring || vol == null || !cap.IsOpen) return;
            if (muted) { Say("MİKROFON SUSTURULMUŞ — ÖNCE SESİ AÇ", 3, Ui.Red); return; }
            measPeaks.Clear();
            measuring = true;
            measStart = DateTime.Now;
            SetBusy(true);
        }

        void FinishMeasure()
        {
            measuring = false;
            SetBusy(false);
            if (measPeaks.Count < 100 || vol == null) { Say("ÖLÇÜM YAPILAMADI, TEKRAR DENE", 5, Ui.Red); return; }
            measPeaks.Sort();
            float pdb = Dsp.ToDb(measPeaks[(int)(measPeaks.Count * 0.97)]);
            if (pdb < -50) { Say("SES GELMEDİ — MİKROFONUN ÖNÜNDEN KONUŞUP TEKRAR DENE", 6, Ui.Red); return; }
            try
            {
                float cur, min, max, inc;
                vol.GetMasterVolumeLevel(out cur);
                vol.GetVolumeRange(out min, out max, out inc);
                float target = (float)TargetDb;
                float nw = cur + (target - pdb);
                bool atMax = nw > max, atMin = nw < min;
                nw = Math.Max(min, Math.Min(max, nw));
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                if (Math.Abs(nw - cur) < 1.5f && !atMax && !atMin)
                {
                    Say(string.Format(inv, Lang.T("ZATEN İYİ AYARLI (KONUŞMA TEPEN {0:0.0} dBFS) — DOKUNMADIM"), pdb), 7);
                    return;
                }
                vol.SetMasterVolumeLevel(nw, ref ctx);
                float s; vol.GetMasterVolumeLevelScalar(out s);
                double newGain = s * 100;
                AnimateGainVisual(newGain); // düğme yeni değere yumuşakça döner
                string msg = string.Format(inv, Lang.T("OTO GAIN: TEPE {0:0.0} dBFS İDİ → GAIN {1:+0.0;-0.0;0} dB"), pdb, nw - cur);
                if (atMax) msg += " · EN YÜKSEKTE, MİKROFONA YAKLAŞ";
                else if (atMin) msg += " · EN DÜŞÜKTE, BİRAZ UZAKLAŞ";
                Say(msg, 7);
            }
            catch (Exception ex) { Say("GAIN AYARLANAMADI: " + ex.Message, 6, Ui.Red); }
        }

        void AnimateGainVisual(double target)
        {
            double start = gain; var t0 = clock.Elapsed.TotalSeconds;
            var tm = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
            tm.Tick += delegate
            {
                double p = Math.Min(1, (clock.Elapsed.TotalSeconds - t0) / 0.6);
                gain = start + (target - start) * (1 - Math.Pow(1 - p, 3));
                UpdateKnob();
                if (p >= 1) { tm.Stop(); UpdateGainText(); }
            };
            tm.Start();
        }

        // ───────── başlangıç ─────────
        static bool StartupEnabled()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                return k != null && k.GetValue(RunName) != null;
        }

        static void SetStartup(bool on)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) k.SetValue(RunName, "\"" + System.Windows.Forms.Application.ExecutablePath + "\" --tray");
                else k.DeleteValue(RunName, false);
            }
        }
    }
}
