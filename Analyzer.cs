// DeadMic — ses kontrolü raporu (analiz) ve canlı "P" patlaması algılayıcı
using System;
using System.Collections.Generic;

namespace RodeMikrofon
{
    /// <summary>İkinci dereceden süzgeç (biquad), doğrudan biçim I.</summary>
    class Biquad
    {
        double b0, b1, b2, a1, a2, x1, x2, y1, y2;
        public Biquad(double b0, double b1, double b2, double a0, double a1, double a2)
        { this.b0 = b0 / a0; this.b1 = b1 / a0; this.b2 = b2 / a0; this.a1 = a1 / a0; this.a2 = a2 / a0; }
        public double Run(double x)
        {
            double y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
            x2 = x1; x1 = x; y2 = y1; y1 = y;
            return y;
        }
        public void Reset() { x1 = x2 = y1 = y2 = 0; }

        // RBJ ses EQ formülleri
        public static Biquad LowPass(double fs, double f, double q)
        {
            double w = 2 * Math.PI * f / fs, c = Math.Cos(w), a = Math.Sin(w) / (2 * q);
            return new Biquad((1 - c) / 2, 1 - c, (1 - c) / 2, 1 + a, -2 * c, 1 - a);
        }
        public static Biquad HighPass(double fs, double f, double q)
        {
            double w = 2 * Math.PI * f / fs, c = Math.Cos(w), a = Math.Sin(w) / (2 * q);
            return new Biquad((1 + c) / 2, -(1 + c), (1 + c) / 2, 1 + a, -2 * c, 1 - a);
        }
        public static Biquad BandPass(double fs, double f, double q)
        {
            double w = 2 * Math.PI * f / fs, c = Math.Cos(w), a = Math.Sin(w) / (2 * q);
            return new Biquad(a, 0, -a, 1 + a, -2 * c, 1 - a);
        }
        // ITU-R BS.1770 K-ağırlıklandırma, 48 kHz katsayıları
        public static Biquad KShelf() { return new Biquad(1.53512485958697, -2.69169618940638, 1.19839281085285, 1, -1.69065929318241, 0.73248077421585); }
        public static Biquad KHighPass() { return new Biquad(1, -2, 1, 1, -1.99004745483398, 0.99007225036621); }
    }

    /// <summary>Canlı "P/B" patlaması algılayıcı: alçak frekansta ani, baskın enerji.</summary>
    class PlosiveDetector
    {
        readonly Biquad lp = Biquad.LowPass(48000, 150, 0.707), lp2 = Biquad.LowPass(48000, 150, 0.707);
        double lfAvg = -90; int refractory;
        /// <summary>10–20 ms'lik blok; patlama varsa true.</summary>
        public bool Feed(short[] s)
        {
            double lf = 0, all = 0;
            for (int i = 0; i < s.Length; i++)
            {
                double v = s[i] / 32768.0;
                double y = lp2.Run(lp.Run(v));
                lf += y * y; all += v * v;
            }
            int n = Math.Max(1, s.Length);
            double lfDb = 10 * Math.Log10(lf / n + 1e-12), allDb = 10 * Math.Log10(all / n + 1e-12);
            bool hit = false;
            if (refractory > 0) refractory--;
            else if (lfDb > -26 && lfDb - allDb > -2.5 && lfDb - lfAvg > 12) { hit = true; refractory = 15; }
            lfAvg += (lfDb - lfAvg) * 0.08;
            return hit;
        }
        public void Reset() { lp.Reset(); lp2.Reset(); lfAvg = -90; refractory = 0; }
    }

    class ReportResult
    {
        public double Seconds, Lufs = -99, PeakDb = -99, NoiseDb = -99, SpeechDb = -99, Snr, SibilancePct, SpeechPct;
        public int Clips, Plosives;
        public double SuggestGainDb; // önerilen gain değişimi (0 = gerek yok)
        public List<string[]> Advice = new List<string[]>(); // {seviye: iyi|uyari|sorun, metin}
        public int Score;
    }

    static class Analyzer
    {
        public const double TargetLufs = -20; // sesli sohbet / yayın konuşması için hedef

        public static ReportResult Analyze(short[] pcm, int fs)
        {
            var r = new ReportResult { Seconds = pcm.Length / (double)fs };
            int n = pcm.Length;
            if (n < fs) return r;

            // tepe ve patlama
            int peak = 0; bool inClip = false;
            for (int i = 0; i < n; i++)
            {
                int a = Math.Abs((int)pcm[i]);
                if (a > peak) peak = a;
                bool c = a >= 32700;
                if (c && !inClip) r.Clips++;
                inClip = c;
            }
            r.PeakDb = 20 * Math.Log10(Math.Max(1, peak) / 32768.0);

            // 50 ms RMS blokları → gürültü tabanı ve konuşma seviyesi
            int blk = fs / 20;
            var rms = new List<double>();
            for (int s = 0; s + blk <= n; s += blk)
            {
                double sum = 0;
                for (int i = s; i < s + blk; i++) { double v = pcm[i] / 32768.0; sum += v * v; }
                rms.Add(10 * Math.Log10(sum / blk + 1e-12));
            }
            var sorted = new List<double>(rms); sorted.Sort();
            r.NoiseDb = sorted[sorted.Count / 10];
            r.SpeechDb = sorted[(int)(sorted.Count * 0.9)];
            r.Snr = r.SpeechDb - r.NoiseDb;
            double speechGate = Math.Max(r.NoiseDb + 10, -50);
            int speechBlocks = 0; foreach (var x in rms) if (x > speechGate) speechBlocks++;
            r.SpeechPct = 100.0 * speechBlocks / rms.Count;

            // LUFS (BS.1770-4): K-ağırlık, 400 ms pencere, %75 bindirme, -70 mutlak ve -10 göreli kapı
            var k1 = Biquad.KShelf(); var k2 = Biquad.KHighPass();
            var kw = new double[n];
            for (int i = 0; i < n; i++) { double y = k2.Run(k1.Run(pcm[i] / 32768.0)); kw[i] = y * y; }
            int win = (int)(fs * 0.4), hop = fs / 10;
            var ms = new List<double>();
            double run = 0;
            for (int i = 0; i < win && i < n; i++) run += kw[i];
            for (int s = 0; s + win <= n; s += hop)
            {
                if (s > 0) { for (int i = s - hop; i < s; i++) run -= kw[i]; for (int i = s + win - hop; i < s + win; i++) run += kw[i]; }
                ms.Add(Math.Max(0, run) / win);
            }
            Func<double, double> L = m => -0.691 + 10 * Math.Log10(m + 1e-12);
            double sumAbs = 0; int cntAbs = 0;
            foreach (var m in ms) if (L(m) > -70) { sumAbs += m; cntAbs++; }
            if (cntAbs > 0)
            {
                double rel = L(sumAbs / cntAbs) - 10, sumRel = 0; int cntRel = 0;
                foreach (var m in ms) if (L(m) > -70 && L(m) > rel) { sumRel += m; cntRel++; }
                if (cntRel > 0) r.Lufs = L(sumRel / cntRel);
            }

            // "P" patlamaları
            var det = new PlosiveDetector();
            int pb = fs / 50;
            var buf = new short[pb];
            for (int s = 0; s + pb <= n; s += pb) { Array.Copy(pcm, s, buf, 0, pb); if (det.Feed(buf)) r.Plosives++; }

            // "S" cızırtısı: konuşma bloklarında 5–9 kHz bandının toplam içindeki payı
            var bp1 = Biquad.BandPass(fs, 6700, 1.1); var bp2 = Biquad.BandPass(fs, 6700, 1.1);
            int sib = 0, sp = 0, bi = 0;
            for (int s = 0; s + blk <= n; s += blk, bi++)
            {
                double band = 0, all = 0;
                for (int i = s; i < s + blk; i++) { double v = pcm[i] / 32768.0; double y = bp2.Run(bp1.Run(v)); band += y * y; all += v * v; }
                if (bi < rms.Count && rms[bi] > speechGate)
                {
                    sp++;
                    if (10 * Math.Log10(band / (all + 1e-12) + 1e-12) > -6) sib++;
                }
            }
            r.SibilancePct = sp > 0 ? 100.0 * sib / sp : 0;

            BuildAdvice(r);
            return r;
        }

        static void BuildAdvice(ReportResult r)
        {
            int score = 100;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            if (r.SpeechPct < 15)
            {
                r.Advice.Add(new[] { "sorun", Lang.T("Neredeyse hiç konuşma algılanmadı. Testi normal sesinle konuşarak tekrarla.") });
                r.Score = 0; return;
            }
            if (r.Clips > 0 || r.PeakDb > -1)
            {
                score -= 30;
                r.Advice.Add(new[] { "sorun", string.Format(Lang.T("Ses {0} kez patladı (tepe {1:0.0} dBFS). Gain'i düşür ya da mikrofondan biraz uzaklaş."), r.Clips, r.PeakDb) });
            }
            double diff = TargetLufs - r.Lufs;
            if (r.Lufs > -99)
            {
                if (diff > 4)
                {
                    score -= 20;
                    r.SuggestGainDb = Math.Min(diff, r.Clips > 0 ? 0 : -1 - r.PeakDb);
                    r.Advice.Add(new[] { "uyari", string.Format(inv, Lang.T("Sesin kısık ({0:0.0} LUFS, hedef {1}). Gain'i yaklaşık {2:+0} dB artır."), r.Lufs, TargetLufs, Math.Round(diff)) });
                }
                else if (diff < -4)
                {
                    score -= 15;
                    r.SuggestGainDb = diff;
                    r.Advice.Add(new[] { "uyari", string.Format(inv, Lang.T("Sesin yüksek ({0:0.0} LUFS, hedef {1}). Gain'i yaklaşık {2:0} dB düşür."), r.Lufs, TargetLufs, Math.Round(diff)) });
                }
                else r.Advice.Add(new[] { "iyi", string.Format(inv, Lang.T("Ses yüksekliği yerinde ({0:0.0} LUFS)."), r.Lufs) });
            }
            if (r.NoiseDb > -45) { score -= 20; r.Advice.Add(new[] { "sorun", Lang.T("Oda gürültülü. NVIDIA Broadcast'te Noise Removal'ı aç, fan/klimayı mikrofondan uzaklaştır.") }); }
            else if (r.NoiseDb > -55) { score -= 8; r.Advice.Add(new[] { "uyari", Lang.T("Hafif arka plan uğultusu var. Rahatsız ediyorsa NVIDIA Broadcast gürültü engellemeyi aç.") }); }
            else r.Advice.Add(new[] { "iyi", Lang.T("Oda sessiz.") });
            if (r.Snr < 25) { score -= 10; r.Advice.Add(new[] { "uyari", string.Format(inv, Lang.T("Konuşma ile gürültü arası dar ({0:0} dB). Mikrofona biraz yaklaş."), r.Snr) }); }
            if (r.Plosives >= 3) { score -= 12; r.Advice.Add(new[] { "uyari", string.Format(Lang.T("{0} \"P/B\" patlaması var. Pop filtresi kullan ya da mikrofonu ağzının hafif yanına al."), r.Plosives) }); }
            else if (r.Plosives > 0) r.Advice.Add(new[] { "iyi", string.Format(Lang.T("{0} hafif \"P\" patlaması, sorun değil."), r.Plosives) });
            if (r.SibilancePct > 10) { score -= 8; r.Advice.Add(new[] { "uyari", Lang.T("\"S\" sesleri keskin. Mikrofonu ağzına hafif açılı tut.") }); }
            r.Score = Math.Max(0, Math.Min(100, score));
            if (r.Score >= 90) r.Advice.Insert(0, new[] { "iyi", Lang.T("Sesin çok iyi durumda.") });
        }

        /// <summary>Test için yapay konuşma benzeri sinyal: tonlar, sessizlik, gürültü ve patlamalar.</summary>
        public static short[] Synthetic(int fs, double seconds, double levelDb, int plosives, bool clip)
        {
            var rnd = new Random(42);
            int n = (int)(fs * seconds);
            var o = new short[n];
            double amp = Math.Pow(10, levelDb / 20);
            for (int i = 0; i < n; i++)
            {
                double t = i / (double)fs;
                bool talk = (t % 2.0) < 1.4;
                double env = talk ? 0.6 + 0.4 * Math.Sin(2 * Math.PI * 3 * t) : 0;
                double v = env * amp * (0.6 * Math.Sin(2 * Math.PI * 180 * t) + 0.3 * Math.Sin(2 * Math.PI * 720 * t) + 0.1 * Math.Sin(2 * Math.PI * 2400 * t));
                v += (rnd.NextDouble() - 0.5) * 2 * Math.Pow(10, -62 / 20.0);
                if (clip && t > 3 && t < 3.01) v = 1.2;
                o[i] = (short)Math.Max(-32768, Math.Min(32767, v * 32767));
            }
            for (int p = 0; p < plosives; p++)
            {
                int start = (int)(fs * (0.5 + p * 1.9));
                for (int i = 0; i < fs / 25 && start + i < n; i++)
                {
                    double t = i / (double)fs;
                    double v = 0.7 * Math.Exp(-t * 60) * Math.Sin(2 * Math.PI * 60 * t);
                    o[start + i] = (short)Math.Max(-32768, Math.Min(32767, o[start + i] + v * 32767));
                }
            }
            return o;
        }
    }
}
