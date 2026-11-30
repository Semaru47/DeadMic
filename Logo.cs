// DeadMic — el yazısı logo ve açılış animasyonu
// Logo Yellowtail fontundan (Apache 2.0, programın içine gömülü) çizgi geometrisine çevrilir. Böylece:
//  1) harflerin konturları kalemle yazılır gibi soldan sağa çizilir,
//  2) içi eski bir amfi lambası ısınır gibi kıpırdayarak yanar (sıcak parıltı),
//  3) programın ilk açılışında logo küçülerek başlıktaki yerine uçar.
// Başlıktaki logo pencere her açıldığında kısa sürümü bir kez oynatır; pencere açıkken döngü yok.
// Logo pencere gizlenirken/ilk kurulurken görünmez yapılır: açılışta önce hazır logo görünüp sonra ikinci kez gelmez.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace RodeMikrofon
{
    partial class MainWindow
    {
        /// <summary>Bir logo örneği: dolgu + gölge + her kontur için ayrı "kalem" çizgisi.</summary>
        class ScriptLogo
        {
            public string Text;
            public Grid Root;
            public Path Fill, Shadow;
            public Path Glow; // yazının arkasında bulanık, sıcak renkli kopya (lamba parıltısı)
            public readonly List<Path> Strokes = new List<Path>();
            public readonly List<double> Units = new List<double>();
            public readonly List<double> Starts = new List<double>(); // 0..1: konturun soldan konumu (yazma sırası)
        }

        ScriptLogo headerLogo;
        DateTime lastLogoPlay;
        static readonly Color LogoInk = Color.FromRgb(0xF3, 0xEF, 0xE6);   // krem beyaz
        static readonly Color LogoGlow = Color.FromRgb(0xFF, 0xC9, 0x7A);  // lamba parıltısı

        // ── font: gömülü Yellowtail, ayar klasörüne bir kez çıkarılır ──
        static FontFamily scriptFont;
        public static bool ScriptFontLoaded;
        static FontFamily ScriptFont
        {
            get
            {
                if (scriptFont != null) return scriptFont;
                try
                {
                    string dir = System.IO.Path.Combine(Program.DataDir, "fonts"), file = System.IO.Path.Combine(dir, "Yellowtail-Regular.ttf");
                    using (var s = typeof(MainWindow).Assembly.GetManifestResourceStream("Yellowtail-Regular.ttf"))
                    {
                        if (s != null && (!File.Exists(file) || new FileInfo(file).Length != s.Length))
                        {
                            Directory.CreateDirectory(dir);
                            using (var f = File.Create(file)) s.CopyTo(f);
                        }
                    }
                    if (File.Exists(file))
                    {
                        scriptFont = new FontFamily(new Uri(file), "./#Yellowtail");
                        ScriptFontLoaded = true;
                        return scriptFont;
                    }
                }
                catch (Exception ex) { Program.Log(ex); }
                return scriptFont = new FontFamily("Segoe Script, Segoe UI");
            }
        }

        ScriptLogo MakeLogo(double size)
        {
            var lg = new ScriptLogo { Text = "DeadMic" };
            var tf = new Typeface(ScriptFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
#pragma warning disable 618
            var ft = new FormattedText(lg.Text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, size, Brushes.White);
#pragma warning restore 618
            Geometry raw = ft.BuildGeometry(new Point(0, 0));
            Rect b = raw.Bounds;
            double pad = Math.Ceiling(size * 0.08);
            var shift = new TranslateTransform(-b.Left + pad, -b.Top + pad);
            var outline = raw.GetOutlinedPathGeometry();
            outline.Transform = shift;
            outline = outline.GetOutlinedPathGeometry(); // dönüşümü içine işle
            outline.Freeze();
            double w = Math.Ceiling(b.Width + pad * 2), h = Math.Ceiling(b.Height + pad * 2);
            lg.Root = new Grid { Width = w, Height = h, VerticalAlignment = VerticalAlignment.Center };

            // gölge (Marshall yazısındaki gibi hafif derinlik)
            lg.Shadow = new Path { Data = outline, Fill = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), RenderTransform = new TranslateTransform(size * 0.025, size * 0.04) };
            lg.Root.Children.Add(lg.Shadow);
            lg.Glow = new Path { Data = outline, Fill = new SolidColorBrush(LogoGlow), Stroke = new SolidColorBrush(LogoGlow), StrokeThickness = size * 0.06, Effect = new BlurEffect { Radius = size * 0.22, KernelType = KernelType.Gaussian }, Opacity = 0, IsHitTestVisible = false };
            lg.Root.Children.Add(lg.Glow);
            lg.Fill = new Path { Data = outline, Fill = new SolidColorBrush(LogoInk) };
            lg.Root.Children.Add(lg.Fill);

            // kalem: her kontur ayrı çizgi, soldan sağa sıralı
            double th = Math.Max(1.1, size * 0.032);
            var flat = outline.GetFlattenedPathGeometry(0.25, ToleranceType.Absolute);
            var figs = flat.Figures.OrderBy(f => FigureBounds(f).Left).ToList();
            foreach (var fig in figs)
            {
                double len = FigureLength(fig);
                if (len < size * 0.05) continue;
                var pg = new PathGeometry(new[] { fig.Clone() }); pg.Freeze();
                double units = len / th;
                var p = new Path
                {
                    Data = pg, Stroke = new SolidColorBrush(LogoInk), StrokeThickness = th,
                    StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                    StrokeDashArray = new DoubleCollection { units, units * 3 }, StrokeDashOffset = units
                };
                lg.Strokes.Add(p); lg.Units.Add(units); lg.Starts.Add(Math.Max(0, Math.Min(1, (FigureBounds(fig).Left - pad) / Math.Max(1, w - pad * 2))));
                lg.Root.Children.Add(p);
            }
            return lg;
        }

        static Rect FigureBounds(PathFigure f) { var g = new PathGeometry(new[] { f.Clone() }); return g.Bounds; }

        static double FigureLength(PathFigure f)
        {
            double len = 0; Point prev = f.StartPoint;
            foreach (var seg in f.Segments)
            {
                IEnumerable<Point> pts = null;
                var pl = seg as PolyLineSegment; if (pl != null) pts = pl.Points;
                var ls = seg as LineSegment; if (ls != null) pts = new[] { ls.Point };
                if (pts == null) continue;
                foreach (var p in pts) { len += (p - prev).Length; prev = p; }
            }
            if (f.IsClosed) len += (f.StartPoint - prev).Length;
            return len;
        }

        void BuildLogo()
        {
            var host = E<StackPanel>("LogoHost");
            headerLogo = MakeLogo(34);
            headerLogo.Root.Margin = new Thickness(0, -4, 0, -4); // el yazısının alt/üst kuyrukları başlık satırını büyütmesin
            host.Children.Add(headerLogo.Root);
            HideLogo();
            IsVisibleChanged += delegate
            {
                if (IsVisible)
                {
                    // programın ilk açılışı: pencerenin ortasında büyük açılış; sonra her açılışta kısa başlık animasyonu
                    if (!splashDone && SplashWanted) StartSplash();
                    else if (!splashRunning) PlayLogoIntro();
                }
                else { lastLogoPlay = DateTime.MinValue; if (!splashRunning) HideLogo(); } // tepsiye gizlenince bir sonraki açılış için hazırla
            };
        }

        // ── ortak durumlar ──
        static void LogoHidden(ScriptLogo lg)
        {
            lg.Fill.BeginAnimation(OpacityProperty, null); lg.Fill.Opacity = 0;
            lg.Shadow.BeginAnimation(OpacityProperty, null); lg.Shadow.Opacity = 0;
            lg.Glow.BeginAnimation(OpacityProperty, null); lg.Glow.Opacity = 0;
            for (int i = 0; i < lg.Strokes.Count; i++)
            {
                var p = lg.Strokes[i];
                p.BeginAnimation(Shape.StrokeDashOffsetProperty, null); p.StrokeDashOffset = lg.Units[i];
                p.BeginAnimation(OpacityProperty, null); p.Opacity = 1;
            }
        }

        static void LogoFinal(ScriptLogo lg)
        {
            lg.Fill.BeginAnimation(OpacityProperty, null); lg.Fill.Opacity = 1;
            lg.Shadow.BeginAnimation(OpacityProperty, null); lg.Shadow.Opacity = 1;
            lg.Glow.BeginAnimation(OpacityProperty, null); lg.Glow.Opacity = 0;
            foreach (var p in lg.Strokes)
            {
                p.BeginAnimation(Shape.StrokeDashOffsetProperty, null); p.StrokeDashOffset = 0;
                p.BeginAnimation(OpacityProperty, null); p.Opacity = 0;
            }
        }

        /// <summary>Kalemle yazma: her kontur soldaki konumuna göre sırayla çizilir.</summary>
        static void AnimateWrite(ScriptLogo lg, double at, double span, double each)
        {
            var e = new QuadraticEase { EasingMode = EasingMode.EaseInOut };
            for (int i = 0; i < lg.Strokes.Count; i++)
                lg.Strokes[i].BeginAnimation(Shape.StrokeDashOffsetProperty, new DoubleAnimation(lg.Units[i], 0, TimeSpan.FromMilliseconds(each)) { BeginTime = TimeSpan.FromMilliseconds(at + lg.Starts[i] * span), EasingFunction = e });
        }

        /// <summary>Amfi lambası: dolgu ve sıcak parıltı düzensizce kıpırdayıp tam yanar, parıltı sonra yavaşça söner.</summary>
        static void AnimateTube(ScriptLogo lg, double at, bool full)
        {
            Func<double, TimeSpan> ms = v => TimeSpan.FromMilliseconds(at + v);
            var fill = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(at) };
            var glow = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(at) };
            double[][] keys = full
                ? new[] { new[] { 0, 0.0, 0.0 }, new[] { 70, 0.45, 0.5 }, new[] { 120, 0.08, 0.1 }, new[] { 190, 0.7, 0.8 }, new[] { 240, 0.25, 0.3 }, new[] { 330, 0.95, 1.0 }, new[] { 380, 0.6, 0.6 }, new[] { 470, 1.0, 1.0 }, new[] { 800, 1.0, 0.55 }, new[] { 1250, 1.0, 0.0 } }
                : new[] { new[] { 0, 0.0, 0.0 }, new[] { 60, 0.6, 0.6 }, new[] { 110, 0.2, 0.2 }, new[] { 200, 1.0, 0.8 }, new[] { 700, 1.0, 0.0 } };
            foreach (var k in keys)
            {
                var t = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(k[0]));
                fill.KeyFrames.Add(new LinearDoubleKeyFrame(k[1], t));
                glow.KeyFrames.Add(new LinearDoubleKeyFrame(k[2], t));
            }
            lg.Fill.BeginAnimation(OpacityProperty, fill);
            lg.Shadow.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(400)) { BeginTime = ms(200) });
            lg.Glow.BeginAnimation(OpacityProperty, glow);
            // kalem izi dolgunun altında kalsın diye yavaşça kaybolur
            foreach (var p in lg.Strokes) p.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(300)) { BeginTime = ms(full ? 420 : 160) });
        }

        // ───────── ilk açılış: büyük logo ─────────
        bool splashDone, splashRunning;
        Grid splashLayer;
        bool SplashWanted
        {
            get
            {
                var a = Environment.GetCommandLineArgs();
                if (Array.IndexOf(a, "--splashkareler") >= 0) return true;
                if (Array.IndexOf(a, "--logokareler") >= 0 || Array.IndexOf(a, "--panelresimleri") >= 0) return false;
                return cfg.Get("acilis", true) && SystemParameters.ClientAreaAnimation && !Program.SelfTest;
            }
        }

        /// <summary>
        /// Pencerenin ortasında büyük logo: kalemle yazılır (~1,1 sn), amfi lambası gibi kıpırdayıp yanar (~0,5 sn),
        /// sonra küçülerek sol üstteki yerine uçar ve tam üstüne oturur, örtü açılır. Toplam ~2,6 sn, bir kez.
        /// </summary>
        void StartSplash()
        {
            splashDone = true; splashRunning = true;
            HideLogo();
            var stage = (Grid)E<Border>("Root").Child;
            var bg = new Rectangle { Fill = E<Border>("Root").Background.Clone(), IsHitTestVisible = true };
            // lamba ısınınca arkada hafif sıcak ışık
            var warm = new Rectangle { Opacity = 0, IsHitTestVisible = false, Fill = new RadialGradientBrush(Color.FromArgb(120, 0xFF, 0xB0, 0x50), Color.FromArgb(0, 0xFF, 0xB0, 0x50)) { RadiusX = 0.45, RadiusY = 0.4 } };
            var canvas = new Canvas { IsHitTestVisible = false };
            splashLayer = new Grid();
            splashLayer.Children.Add(bg); splashLayer.Children.Add(warm); splashLayer.Children.Add(canvas);
            stage.Children.Add(splashLayer);

            const double k = 3; // büyük logo başlıktakinin tam 3 katı: küçülünce birebir üstüne oturur
            var lg = MakeLogo(34 * k);
            LogoHidden(lg);
            var scale = new ScaleTransform(1, 1);
            var move = new TranslateTransform();
            var tg = new TransformGroup(); tg.Children.Add(scale); tg.Children.Add(move);
            lg.Root.RenderTransform = tg;
            canvas.Children.Add(lg.Root);

            Dispatcher.BeginInvoke((Action)(() =>
            {
                stage.UpdateLayout();
                double rw = lg.Root.Width, rh = lg.Root.Height;
                double cx = (stage.ActualWidth - rw) / 2, cy = (stage.ActualHeight - rh) / 2 - 10;
                move.X = cx; move.Y = cy;
                Point target = headerLogo.Root.TranslatePoint(new Point(0, 0), stage);
                double s = 1 / k;
                Func<double, TimeSpan> ms = v => TimeSpan.FromMilliseconds(v);

                // 1) kalemle yazılır
                AnimateWrite(lg, 80, 800, 420);
                // 2) amfi lambası gibi yanar, arkada sıcak ışık
                const double tubeAt = 1150;
                AnimateTube(lg, tubeAt, true);
                var wk = new DoubleAnimationUsingKeyFrames { BeginTime = ms(tubeAt) };
                foreach (var kf in new[] { new[] { 0, 0.0 }, new[] { 70, 0.5 }, new[] { 120, 0.1 }, new[] { 190, 0.8 }, new[] { 240, 0.3 }, new[] { 330, 1.0 }, new[] { 380, 0.7 }, new[] { 470, 1.0 }, new[] { 800, 0.7 }, new[] { 1300, 0.0 } })
                    wk.KeyFrames.Add(new LinearDoubleKeyFrame(kf[1], KeyTime.FromTimeSpan(ms(kf[0]))));
                warm.BeginAnimation(OpacityProperty, wk);
                // 3) küçülüp sol üstteki yerine uçar, örtü ve ışık açılır
                var flyE = new CubicEase { EasingMode = EasingMode.EaseInOut };
                const double flyAt = 1950, flyDur = 640;
                var sx = new DoubleAnimation(1, s, ms(flyDur)) { BeginTime = ms(flyAt), EasingFunction = flyE };
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, sx); scale.BeginAnimation(ScaleTransform.ScaleYProperty, sx);
                move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(cx, target.X, ms(flyDur)) { BeginTime = ms(flyAt), EasingFunction = flyE });
                var my = new DoubleAnimation(cy, target.Y, ms(flyDur)) { BeginTime = ms(flyAt), EasingFunction = flyE };
                my.Completed += delegate
                {
                    // tam üstüne oturdu: başlıktaki logoyu göster, büyük olanı kaldır
                    ShowLogoFinal();
                    stage.Children.Remove(splashLayer); splashLayer = null;
                    splashRunning = false; lastLogoPlay = DateTime.Now;
                    if (cfg.Get("acilis", true)) StartBoot(); // ardından cihaz açılış testi (VU, LED)
                };
                move.BeginAnimation(TranslateTransform.YProperty, my);
                bg.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, ms(560)) { BeginTime = ms(flyAt + 80), EasingFunction = flyE });
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        // animasyon başlamadan önceki durum: hiçbir şey görünmez (ilk karede hazır logo görünmesin)
        void HideLogo()
        {
            if (headerLogo == null) return;
            if (!SystemParameters.ClientAreaAnimation) { ShowLogoFinal(); return; }
            LogoHidden(headerLogo);
        }

        void ShowLogoFinal() { if (headerLogo != null) LogoFinal(headerLogo); }

        /// <summary>Başlıktaki kısa sürüm: hızlı yazılır, bir kez kıpırdayıp yanar (~1 sn).</summary>
        void PlayLogoIntro()
        {
            if (headerLogo == null) return;
            if ((DateTime.Now - lastLogoPlay).TotalMilliseconds < 2000) return; // art arda iki kez oynamasın
            lastLogoPlay = DateTime.Now;
            if (!SystemParameters.ClientAreaAnimation) { ShowLogoFinal(); return; } // Windows'ta animasyonlar kapalı
            LogoHidden(headerLogo);
            AnimateWrite(headerLogo, 60, 420, 300);
            AnimateTube(headerLogo, 560, false);
        }

        /// <summary>Tanı için: logo alanını animasyon boyunca kare kare PNG'ye çizer (ekran görüntüsü değil, sadece kendi logosu).</summary>
        public void DumpLogoFrames(string dir)
        {
            System.IO.Directory.CreateDirectory(dir);
            var host = E<StackPanel>("LogoHost");
            lastLogoPlay = DateTime.MinValue;
            PlayLogoIntro();
            int n = 0;
            var t0 = DateTime.Now;
            var tm = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(80) };
            tm.Tick += delegate
            {
                int ms = (int)(DateTime.Now - t0).TotalMilliseconds;
                double w = host.ActualWidth + 16, h = host.ActualHeight + 16;
                var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(w * 3), (int)(h * 3), 288, 288, PixelFormats.Pbgra32);
                var dv = new DrawingVisual();
                using (var dc = dv.RenderOpen())
                {
                    dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1B, 0x1B, 0x1D)), null, new Rect(0, 0, w, h));
                    dc.DrawRectangle(new VisualBrush(host), null, new Rect(8, 8, host.ActualWidth, host.ActualHeight));
                }
                rtb.Render(dv);
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                using (var f = System.IO.File.Create(System.IO.Path.Combine(dir, string.Format("kare_{0:00}_{1:0000}ms.png", n++, ms)))) enc.Save(f);
                if (ms > 1700) { tm.Stop(); exiting = true; Close(); }
            };
            tm.Start();
        }

        /// <summary>Teşhis: ilk açılış animasyonunu (yalnız bu pencerenin içeriği) kare kare PNG'ye yazar.</summary>
        public void DumpSplashFrames(string dir)
        {
            System.IO.Directory.CreateDirectory(dir);
            var root = E<Border>("Root");
            int n = 0;
            var t0 = DateTime.Now;
            var tm = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(110) };
            tm.Tick += delegate
            {
                int ms = (int)(DateTime.Now - t0).TotalMilliseconds;
                double w = root.ActualWidth, h = root.ActualHeight;
                var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)w, (int)h, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(root);
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                using (var f = System.IO.File.Create(System.IO.Path.Combine(dir, string.Format("splash_{0:00}_{1:0000}ms.png", n++, ms)))) enc.Save(f);
                if (ms > 3100) { tm.Stop(); exiting = true; Close(); }
            };
            tm.Start();
        }
    }
}
