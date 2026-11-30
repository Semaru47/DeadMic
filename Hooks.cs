// DeadMic — genel kısayollar (alt seviye klavye/fare dinleyici)
// RegisterHotKey yerine: başka bir program aynı kombinasyonu kapmış olsa bile çalışır.
using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace RodeMikrofon
{
    enum HookAction { ToggleMute, GainUp, GainDown, Profile1, Profile2, Profile3, PttDown, PttUp, Report, Test }

    class InputHook : IDisposable
    {
        delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr mod, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] static extern int GetMessage(out MSG m, IntPtr h, uint min, uint max);
        [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread, uint msg, IntPtr w, IntPtr l);

        [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }
        [StructLayout(LayoutKind.Sequential)] struct KBD { public uint vk, scan, flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Sequential)] struct MS { public int x, y; public uint data, flags, time; public IntPtr extra; }

        const int WH_KEYBOARD_LL = 13, WH_MOUSE_LL = 14;

        // Arayüz iş parçacığından ayarlanır, dinleyici iş parçacığından okunur
        public volatile int ToggleMods = 3, ToggleVk = 0x4D;     // Ctrl+Alt+M
        public volatile int PttVk = 0x05;                        // fare yan tuş 1
        public volatile bool PttActive;                          // bas-konuş / bas-sustur modunda mı
        public volatile bool SwallowPtt;                         // bas-konuş tuşu diğer programlara gitmesin
        public volatile bool Capturing;                          // ayarlarda yeni tuş yakalanıyor
        public volatile bool Enabled = true;

        public Action<HookAction> OnAction; // dinleyici iş parçacığında çağrılır: kısa tut, arayüze aktar
        public bool Installed { get; private set; }
        public int LastError { get; private set; }

        HookProc kbProc, msProc;
        IntPtr kbHook, msHook;
        Thread thread;
        uint threadId;
        readonly bool[] down = new bool[256];
        readonly ManualResetEvent ready = new ManualResetEvent(false);

        public bool Start()
        {
            thread = new Thread(Run) { IsBackground = true, Name = "NTUSB-Kisayol", Priority = ThreadPriority.AboveNormal };
            thread.Start();
            ready.WaitOne(3000);
            return Installed;
        }

        void Run()
        {
            threadId = GetCurrentThreadId();
            kbProc = KeyboardProc;
            msProc = MouseProc;
            IntPtr mod = GetModuleHandle(null);
            kbHook = SetWindowsHookEx(WH_KEYBOARD_LL, kbProc, mod, 0);
            if (kbHook == IntPtr.Zero) LastError = Marshal.GetLastWin32Error();
            msHook = SetWindowsHookEx(WH_MOUSE_LL, msProc, mod, 0);
            Installed = kbHook != IntPtr.Zero;
            ready.Set();
            MSG m;
            while (GetMessage(out m, IntPtr.Zero, 0, 0) > 0) { }
            if (kbHook != IntPtr.Zero) UnhookWindowsHookEx(kbHook);
            if (msHook != IntPtr.Zero) UnhookWindowsHookEx(msHook);
            Installed = false;
        }

        int Mods() { return ModsFrom(down); }

        /// <summary>
        /// Basılı tuşlardan değiştirici maskesi. AltGr (Türkçe klavyede #, £, ₺, @ yazan tuş) Windows'a
        /// "sol Ctrl + sağ Alt" olarak gelir; bunu gerçek Ctrl+Alt sanmamak için ayrı işaretlenir (0x10)
        /// ve hiçbir kısayolla eşleşmez.
        /// </summary>
        public static int ModsFrom(bool[] d)
        {
            bool rAlt = d[0xA5], lAlt = d[0xA4], lCtrl = d[0xA2], rCtrl = d[0xA3];
            if (rAlt && !lAlt && !rCtrl) return 0x10 | (d[0xA0] || d[0xA1] ? 4 : 0); // AltGr (+Shift)
            int m = 0;
            if (lAlt || rAlt) m |= 1;                     // Alt
            if (lCtrl || rCtrl) m |= 2;                   // Ctrl
            if (d[0xA0] || d[0xA1]) m |= 4;               // Shift
            if (d[0x5B] || d[0x5C]) m |= 8;               // Win
            return m;
        }

        static int Generic(int vk)
        {
            switch (vk)
            {
                case 0xA0: case 0xA1: return 0x10;
                case 0xA2: case 0xA3: return 0x11;
                case 0xA4: case 0xA5: return 0x12;
                default: return vk;
            }
        }

        void Fire(HookAction a) { var h = OnAction; if (h != null) try { h(a); } catch { } }

        IntPtr KeyboardProc(int code, IntPtr w, IntPtr l)
        {
            if (code >= 0 && Enabled)
            {
                var k = (KBD)Marshal.PtrToStructure(l, typeof(KBD));
                int vk = (int)(k.vk & 0xFF);
                int msg = w.ToInt32();
                bool isDown = msg == 0x100 || msg == 0x104, isUp = msg == 0x101 || msg == 0x105;
                bool repeat = isDown && down[vk];
                if (isDown) down[vk] = true; else if (isUp) down[vk] = false;

                if (!Capturing)
                {
                    int ptt = PttVk;
                    if (PttActive && ptt > 0x07 && (vk == ptt || Generic(vk) == ptt))
                    {
                        if (isDown && !repeat) Fire(HookAction.PttDown);
                        if (isUp) Fire(HookAction.PttUp);
                        if (SwallowPtt) return (IntPtr)1;
                    }
                    if (isDown)
                    {
                        int mods = Mods();
                        if (vk == ToggleVk && mods == ToggleMods) { if (!repeat) Fire(HookAction.ToggleMute); return (IntPtr)1; }
                        if (mods == 3)
                        {
                            if (vk == 0x26) { Fire(HookAction.GainUp); return (IntPtr)1; }
                            if (vk == 0x28) { Fire(HookAction.GainDown); return (IntPtr)1; }
                            if (!repeat && vk == 0x31) { Fire(HookAction.Profile1); return (IntPtr)1; }
                            if (!repeat && vk == 0x32) { Fire(HookAction.Profile2); return (IntPtr)1; }
                            if (!repeat && vk == 0x33) { Fire(HookAction.Profile3); return (IntPtr)1; }
                            if (!repeat && vk == 0x52) { Fire(HookAction.Report); return (IntPtr)1; } // R
                            if (!repeat && vk == 0x54) { Fire(HookAction.Test); return (IntPtr)1; }   // T
                        }
                    }
                }
            }
            return CallNextHookEx(kbHook, code, w, l);
        }

        IntPtr MouseProc(int code, IntPtr w, IntPtr l)
        {
            if (code >= 0 && Enabled && !Capturing && PttActive)
            {
                int msg = w.ToInt32();
                int ptt = PttVk, btn = 0; bool isDown = false, isUp = false;
                if (msg == 0x020B || msg == 0x020C)
                {
                    var m = (MS)Marshal.PtrToStructure(l, typeof(MS));
                    btn = ((m.data >> 16) & 0xFFFF) == 1 ? 0x05 : 0x06;
                    isDown = msg == 0x020B; isUp = !isDown;
                }
                else if (msg == 0x0207 || msg == 0x0208) { btn = 0x04; isDown = msg == 0x0207; isUp = !isDown; }
                if (btn != 0 && btn == ptt)
                {
                    if (isDown) Fire(HookAction.PttDown);
                    if (isUp) Fire(HookAction.PttUp);
                    if (SwallowPtt) return (IntPtr)1;
                }
            }
            return CallNextHookEx(msHook, code, w, l);
        }

        public void Dispose()
        {
            if (threadId != 0) PostThreadMessage(threadId, 0x0012 /*WM_QUIT*/, IntPtr.Zero, IntPtr.Zero);
        }
    }
}
