// DeadMic — dil desteği (7 dil)
// Kaynak dil Türkçe. T(s): tam eşleşme. Tx(s): tam eşleşme yoksa, birleştirilmiş metinlerdeki bilinen
// parçaları (F ile işaretli) değiştirir. TranslateTree: XAML'den gelen yazıları ve ipuçlarını çevirir;
// özgün Türkçe metni saklar, böylece dil anında (yeniden başlatmadan) değiştirilebilir.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace RodeMikrofon
{
    static partial class Lang
    {
        public static readonly string[] Codes = { "tr", "en", "de", "fr", "es", "ru", "ja" };
        public static readonly string[] Names = { "Türkçe", "English", "Deutsch", "Français", "Español", "Русский", "日本語" };
        public static int Cur;

        static readonly Dictionary<string, string[]> map = new Dictionary<string, string[]>();
        static readonly List<string[]> frags = new List<string[]>();
        static bool built;

        static void E(params string[] v) { map[v[0]] = v; }
        static void F(params string[] v) { map[v[0]] = v; frags.Add(v); }

        static void Ensure()
        {
            if (built) return;
            built = true;
            Table();
            frags.Sort((a, b) => b[0].Length.CompareTo(a[0].Length)); // uzun parça önce
        }

        public static CultureInfo Culture
        {
            get { try { return new CultureInfo(new[] { "tr-TR", "en-US", "de-DE", "fr-FR", "es-ES", "ru-RU", "ja-JP" }[Cur]); } catch { return CultureInfo.InvariantCulture; } }
        }

        /// <summary>Kayıtlı dil yoksa Windows dilinden seç; listede yoksa İngilizce.</summary>
        public static int Detect()
        {
            string two = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            int i = Array.IndexOf(Codes, two);
            return i >= 0 ? i : 1;
        }

        public static string T(string s)
        {
            if (Cur == 0 || string.IsNullOrEmpty(s)) return s;
            Ensure();
            string[] v;
            return map.TryGetValue(s, out v) && v.Length > Cur && v[Cur] != null ? v[Cur] : s;
        }

        static bool IsLetter(char c) { return char.IsLetter(c); }

        /// <summary>Birleştirilmiş metin: önce tam eşleşme, yoksa bilinen parçaları (kelime sınırına dikkat ederek) değiştir.</summary>
        public static string Tx(string s)
        {
            if (Cur == 0 || string.IsNullOrEmpty(s)) return s;
            Ensure();
            string[] v;
            if (map.TryGetValue(s, out v)) return v.Length > Cur && v[Cur] != null ? v[Cur] : s;
            string r = s;
            foreach (var f in frags)
            {
                string from = f[0], to = f.Length > Cur ? f[Cur] : null;
                if (to == null || from.Length == 0) continue;
                int idx = 0;
                while ((idx = r.IndexOf(from, idx, StringComparison.Ordinal)) >= 0)
                {
                    bool okL = idx == 0 || !IsLetter(from[0]) || !IsLetter(r[idx - 1]);
                    int end = idx + from.Length;
                    bool okR = end >= r.Length || !IsLetter(from[from.Length - 1]) || !IsLetter(r[end]);
                    if (okL && okR) { r = r.Substring(0, idx) + to + r.Substring(end); idx += to.Length; }
                    else idx = end;
                }
            }
            return r;
        }

        // ── XAML ağacı ──
        static readonly Dictionary<object, string> origText = new Dictionary<object, string>();
        static readonly Dictionary<object, string> origTip = new Dictionary<object, string>();
        static readonly HashSet<string> dynamicTips = new HashSet<string> { "DefLed1", "DefLed2", "UsersText" };

        public static void TranslateTree(DependencyObject root)
        {
            if (root == null) return;
            var fe = root as FrameworkElement;
            if (fe != null)
            {
                var tb = root as TextBlock;
                if (tb != null && string.IsNullOrEmpty(tb.Name))
                {
                    string o;
                    if (!origText.TryGetValue(tb, out o)) { o = tb.Text; origText[tb] = o; }
                    if (!string.IsNullOrEmpty(o)) tb.Text = Tx(o);
                }
                if (!dynamicTips.Contains(fe.Name ?? ""))
                {
                    string ot;
                    if (!origTip.TryGetValue(fe, out ot)) { ot = fe.ToolTip as string; if (ot != null) origTip[fe] = ot; }
                    if (ot != null) fe.ToolTip = Tx(ot);
                }
            }
            foreach (object c in LogicalTreeHelper.GetChildren(root))
            {
                var d = c as DependencyObject;
                if (d != null) TranslateTree(d);
            }
        }

        /// <summary>Test: ekrandaki yazı, bu dilde farklı karşılığı olan bir Türkçe kaynak metnin kendisi mi? (çevrilmeden kalmış)</summary>
        public static bool IsUntranslatedSource(string s)
        {
            if (Cur == 0 || string.IsNullOrEmpty(s)) return false;
            Ensure();
            string[] v;
            return map.TryGetValue(s, out v) && v.Length > Cur && v[Cur] != null && v[Cur] != s;
        }

        /// <summary>Test: bu dilde karşılığı olmayan kaynak yazıları (Türkçe kalanlar) döndürür.</summary>
        public static List<string> Missing(IEnumerable<string> sources)
        {
            Ensure();
            var list = new List<string>();
            foreach (var s in sources)
            {
                string[] v;
                if (!map.TryGetValue(s, out v) || v.Length <= Cur || v[Cur] == null) list.Add(s);
            }
            return list;
        }
    }
}
