// DeadMic — ses / sistem katmanı (arayüzden bağımsız)
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace RodeMikrofon
{
    static class Native
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int RegisterWindowMessage(string s);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int idx);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int idx, int val);
        [DllImport("ole32.dll")] public static extern int PropVariantClear(ref PROPVARIANT pv);
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFO mi);
        [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] inputs, int size);

        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] public struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

        // SendInput (yalnızca kendi kendini test için)
        [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)] public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Explicit)] public struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
        [StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint type; public INPUTUNION u; }

        public static void SendKeys(params int[] vkDownThenUp)
        {
            // pozitif = bas, negatif = bırak
            var list = new List<INPUT>();
            foreach (int v in vkDownThenUp)
            {
                var i = new INPUT { type = 1 };
                i.u.ki.wVk = (ushort)Math.Abs(v);
                i.u.ki.dwFlags = v < 0 ? 2u : 0u;
                list.Add(i);
            }
            SendInput((uint)list.Count, list.ToArray(), Marshal.SizeOf(typeof(INPUT)));
        }

        /// <summary>Ön plandaki pencerenin bulunduğu monitörün çalışma alanı (piksel).</summary>
        public static RECT ActiveWorkArea()
        {
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            IntPtr mon = MonitorFromWindow(GetForegroundWindow(), 2 /*NEAREST*/);
            if (mon != IntPtr.Zero && GetMonitorInfo(mon, ref mi)) return mi.rcWork;
            var wa = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
            return new RECT { Left = wa.Left, Top = wa.Top, Right = wa.Right, Bottom = wa.Bottom };
        }

        public static string ForegroundProcessName()
        {
            try
            {
                uint pid; GetWindowThreadProcessId(GetForegroundWindow(), out pid);
                if (pid == 0) return null;
                using (var p = System.Diagnostics.Process.GetProcessById((int)pid)) return p.ProcessName;
            }
            catch { return null; }
        }
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);
        [DllImport("winmm.dll")] public static extern int timeBeginPeriod(int ms);
        [DllImport("winmm.dll")] public static extern int timeEndPeriod(int ms);
    }

    // ───────── waveIn ─────────
    [StructLayout(LayoutKind.Sequential)]
    struct WAVEFORMATEX { public ushort wFormatTag, nChannels; public uint nSamplesPerSec, nAvgBytesPerSec; public ushort nBlockAlign, wBitsPerSample, cbSize; }

    [StructLayout(LayoutKind.Sequential)]
    struct WAVEHDR { public IntPtr lpData; public uint dwBufferLength, dwBytesRecorded; public IntPtr dwUser; public uint dwFlags, dwLoops; public IntPtr lpNext, reserved; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WAVEINCAPS { public ushort wMid, wPid; public uint vDriverVersion; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname; public uint dwFormats; public ushort wChannels, wReserved1; }

    static class WinMM
    {
        [DllImport("winmm.dll")] public static extern int waveInGetNumDevs();
        [DllImport("winmm.dll", CharSet = CharSet.Unicode, EntryPoint = "waveInGetDevCapsW")] public static extern int waveInGetDevCaps(IntPtr id, ref WAVEINCAPS caps, int size);
        [DllImport("winmm.dll")] public static extern int waveInOpen(out IntPtr h, IntPtr id, ref WAVEFORMATEX fmt, IntPtr cb, IntPtr inst, int flags);
        [DllImport("winmm.dll")] public static extern int waveInPrepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] public static extern int waveInUnprepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] public static extern int waveInAddBuffer(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] public static extern int waveInStart(IntPtr h);
        [DllImport("winmm.dll")] public static extern int waveInReset(IntPtr h);
        [DllImport("winmm.dll")] public static extern int waveInClose(IntPtr h);
    }

    class WaveCapture
    {
        public const int Rate = 48000;
        const int N = 480, NB = 16; // 10 ms'lik 16 tampon
        IntPtr h = IntPtr.Zero;
        readonly IntPtr[] hdrs = new IntPtr[NB], datas = new IntPtr[NB];
        int next;
        readonly int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
        readonly int flagsOff = (int)Marshal.OffsetOf(typeof(WAVEHDR), "dwFlags");

        public bool IsOpen { get { return h != IntPtr.Zero; } }

        [DllImport("winmm.dll")] static extern int waveInMessage(IntPtr dev, int msg, IntPtr p1, IntPtr p2);
        const int DRV_QUERYFUNCTIONINSTANCEIDSIZE = 0x811, DRV_QUERYFUNCTIONINSTANCEID = 0x812;

        /// <summary>Windows mikrofon kimliğine karşılık gelen waveIn numarası (ad kısaltmalarından etkilenmez). Bulamazsa adla dener.</summary>
        public static int FindByEndpoint(string endpointId, string name)
        {
            int n = WinMM.waveInGetNumDevs();
            if (!string.IsNullOrEmpty(endpointId))
                for (int i = 0; i < n; i++)
                {
                    try
                    {
                        IntPtr sz = Marshal.AllocHGlobal(4);
                        try
                        {
                            if (waveInMessage((IntPtr)i, DRV_QUERYFUNCTIONINSTANCEIDSIZE, sz, IntPtr.Zero) != 0) continue;
                            int bytes = Marshal.ReadInt32(sz);
                            if (bytes <= 0 || bytes > 4096) continue;
                            IntPtr buf = Marshal.AllocHGlobal(bytes);
                            try
                            {
                                if (waveInMessage((IntPtr)i, DRV_QUERYFUNCTIONINSTANCEID, buf, (IntPtr)bytes) == 0 &&
                                    string.Equals(Marshal.PtrToStringUni(buf), endpointId, StringComparison.OrdinalIgnoreCase)) return i;
                            }
                            finally { Marshal.FreeHGlobal(buf); }
                        }
                        finally { Marshal.FreeHGlobal(sz); }
                    }
                    catch { }
                }
            // yedek: waveIn adları 31 karakterle kesilir; donanım adının başıyla eşleştir
            string key = CoreAudio.ShortName(name);
            if (string.IsNullOrEmpty(key)) return -1;
            return FindDevice(key.Length > 20 ? key.Substring(0, 20) : key);
        }

        public static int FindDevice(string key)
        {
            int n = WinMM.waveInGetNumDevs();
            for (int i = 0; i < n; i++)
            {
                var c = new WAVEINCAPS();
                if (WinMM.waveInGetDevCaps((IntPtr)i, ref c, Marshal.SizeOf(typeof(WAVEINCAPS))) == 0 &&
                    c.szPname != null && c.szPname.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0) return i;
            }
            return -1;
        }

        public bool Open(int dev)
        {
            var f = new WAVEFORMATEX();
            f.wFormatTag = 1; f.nChannels = 1; f.nSamplesPerSec = Rate; f.wBitsPerSample = 16;
            f.nBlockAlign = 2; f.nAvgBytesPerSec = Rate * 2; f.cbSize = 0;
            IntPtr hh;
            if (WinMM.waveInOpen(out hh, (IntPtr)dev, ref f, IntPtr.Zero, IntPtr.Zero, 0x0004 /*WAVE_MAPPED*/) != 0) return false;
            h = hh;
            for (int i = 0; i < NB; i++)
            {
                datas[i] = Marshal.AllocHGlobal(N * 2);
                var w = new WAVEHDR(); w.lpData = datas[i]; w.dwBufferLength = (uint)(N * 2);
                hdrs[i] = Marshal.AllocHGlobal(hdrSize);
                Marshal.StructureToPtr(w, hdrs[i], false);
                WinMM.waveInPrepareHeader(h, hdrs[i], hdrSize);
                WinMM.waveInAddBuffer(h, hdrs[i], hdrSize);
            }
            next = 0;
            WinMM.waveInStart(h);
            return true;
        }

        public bool Poll(Action<short[]> onData)
        {
            if (h == IntPtr.Zero) return true;
            for (int guard = 0; guard < NB; guard++)
            {
                var w = (WAVEHDR)Marshal.PtrToStructure(hdrs[next], typeof(WAVEHDR));
                if ((w.dwFlags & 1) == 0) break; // WHDR_DONE
                int cnt = (int)w.dwBytesRecorded / 2;
                if (cnt > 0)
                {
                    var s = new short[cnt];
                    Marshal.Copy(w.lpData, s, 0, cnt);
                    onData(s);
                }
                Marshal.WriteInt32(hdrs[next], flagsOff, (int)(w.dwFlags & ~1u));
                if (WinMM.waveInAddBuffer(h, hdrs[next], hdrSize) != 0) return false;
                next = (next + 1) % NB;
            }
            return true;
        }

        public void Close()
        {
            if (h == IntPtr.Zero) return;
            WinMM.waveInReset(h);
            for (int i = 0; i < NB; i++)
            {
                WinMM.waveInUnprepareHeader(h, hdrs[i], hdrSize);
                Marshal.FreeHGlobal(hdrs[i]);
                Marshal.FreeHGlobal(datas[i]);
            }
            WinMM.waveInClose(h);
            h = IntPtr.Zero;
        }
    }

    // ───────── Core Audio COM ─────────
    [StructLayout(LayoutKind.Sequential)]
    public struct PROPERTYKEY { public Guid fmtid; public int pid; public PROPERTYKEY(Guid g, int p) { fmtid = g; pid = p; } }

    [StructLayout(LayoutKind.Sequential)]
    struct PROPVARIANT { public ushort vt; ushort r1, r2, r3; public IntPtr p; public IntPtr p2; }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
        void GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
        void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        void RegisterEndpointNotificationCallback(IMMNotificationClient client);
        void UnregisterEndpointNotificationCallback(IMMNotificationClient client);
    }

    // Windows ses cihazı değişikliklerini anında bildirir (takıldı, çıkarıldı, varsayılan değişti)
    [ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMNotificationClient
    {
        void OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string id, int state);
        void OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string id);
        void OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string id);
        void OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string id);
        void OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string id, PROPERTYKEY key);
    }

    [ComVisible(true)]
    class DeviceNotifier : IMMNotificationClient
    {
        public Action<bool> Changed; // true = varsayılan cihaz değişti
        IMMDeviceEnumerator en;
        public bool Start()
        {
            try { en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom(); en.RegisterEndpointNotificationCallback(this); return true; }
            catch { en = null; return false; }
        }
        public void Stop() { try { if (en != null) { en.UnregisterEndpointNotificationCallback(this); Marshal.ReleaseComObject(en); en = null; } } catch { } }
        void Fire(bool def) { var c = Changed; if (c != null) c(def); }
        public void OnDeviceStateChanged(string id, int state) { Fire(false); }
        public void OnDeviceAdded(string id) { Fire(false); }
        public void OnDeviceRemoved(string id) { Fire(false); }
        public void OnDefaultDeviceChanged(int flow, int role, string id) { if (flow == 1) Fire(true); }
        public void OnPropertyValueChanged(string id, PROPERTYKEY key) { }
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        void GetCount(out uint count);
        void Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        void Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        void OpenPropertyStore(int access, out IPropertyStore store);
        void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        void GetState(out int state);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PROPERTYKEY key);
        void GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
        void SetValue(ref PROPERTYKEY key, ref PROPVARIANT pv);
        void Commit();
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
    {
        void RegisterControlChangeNotify(IntPtr notify);
        void UnregisterControlChangeNotify(IntPtr notify);
        void GetChannelCount(out uint count);
        void SetMasterVolumeLevel(float db, ref Guid ctx);
        void SetMasterVolumeLevelScalar(float level, ref Guid ctx);
        void GetMasterVolumeLevel(out float db);
        void GetMasterVolumeLevelScalar(out float level);
        void SetChannelVolumeLevel(uint ch, float db, ref Guid ctx);
        void SetChannelVolumeLevelScalar(uint ch, float level, ref Guid ctx);
        void GetChannelVolumeLevel(uint ch, out float db);
        void GetChannelVolumeLevelScalar(uint ch, out float level);
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        void GetVolumeStepInfo(out uint step, out uint count);
        void VolumeStepUp(ref Guid ctx);
        void VolumeStepDown(ref Guid ctx);
        void QueryHardwareSupport(out uint mask);
        void GetVolumeRange(out float min, out float max, out float inc);
    }

    // Windows Ses panelinin varsayılan cihaz atamak için kullandığı (belgelenmemiş) arayüz
    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat();
        [PreserveSig] int GetDeviceFormat();
        [PreserveSig] int ResetDeviceFormat();
        [PreserveSig] int SetDeviceFormat();
        [PreserveSig] int GetProcessingPeriod();
        [PreserveSig] int SetProcessingPeriod();
        [PreserveSig] int GetShareMode();
        [PreserveSig] int SetShareMode();
        [PreserveSig] int GetPropertyValue();
        [PreserveSig] int SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCom { }

    // ses oturumları: bir mikrofondan şu an hangi programın ses aldığını gösterir
    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl();
        [PreserveSig] int GetSimpleAudioVolume();
        void GetSessionEnumerator(out IAudioSessionEnumerator e);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator
    {
        void GetCount(out int n);
        void GetSession(int i, out IAudioSessionControl2 s);
    }

    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2
    {
        void GetState(out int state);
        [PreserveSig] int GetDisplayName(out IntPtr n);
        [PreserveSig] int SetDisplayName();
        [PreserveSig] int GetIconPath(out IntPtr p);
        [PreserveSig] int SetIconPath();
        [PreserveSig] int GetGroupingParam(out Guid g);
        [PreserveSig] int SetGroupingParam();
        [PreserveSig] int RegisterAudioSessionNotification();
        [PreserveSig] int UnregisterAudioSessionNotification();
        [PreserveSig] int GetSessionIdentifier(out IntPtr s);
        [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr s);
        void GetProcessId(out uint pid);
    }

    static class CoreAudio
    {
        const int eCapture = 1, DEVICE_STATE_ACTIVE = 1;
        static PROPERTYKEY PKEY_FriendlyName = new PROPERTYKEY(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 14);

        static IMMDeviceEnumerator Enumerator() { return (IMMDeviceEnumerator)new MMDeviceEnumeratorCom(); }
        public static IMMDeviceEnumerator NewEnumerator() { return Enumerator(); }

        // tüm kayıt cihazları (durum: 1 etkin, 2 devre dışı, 4 yok, 8 fişte değil)
        public static List<string[]> ListCapture()
        {
            var r = new List<string[]>();
            var en = Enumerator();
            IMMDeviceCollection col;
            en.EnumAudioEndpoints(eCapture, 0xF, out col);
            uint n; col.GetCount(out n);
            for (uint i = 0; i < n; i++)
            {
                IMMDevice d; col.Item(i, out d);
                string id, nm = "?"; int st;
                d.GetId(out id); d.GetState(out st);
                try { nm = Name(d); } catch { }
                r.Add(new[] { nm, st.ToString(), id });
                Marshal.ReleaseComObject(d);
            }
            Marshal.ReleaseComObject(col);
            Marshal.ReleaseComObject(en);
            return r;
        }

        /// <summary>Şu an etkin (takılı, açık) tüm mikrofonlar: [ad, kimlik].</summary>
        public static List<string[]> ActiveCaptures()
        {
            var r = new List<string[]>();
            try
            {
                var en = Enumerator();
                IMMDeviceCollection col;
                en.EnumAudioEndpoints(eCapture, DEVICE_STATE_ACTIVE, out col);
                uint n; col.GetCount(out n);
                for (uint i = 0; i < n; i++)
                {
                    IMMDevice d; col.Item(i, out d);
                    string id, nm = "?";
                    d.GetId(out id);
                    try { nm = Name(d); } catch { }
                    r.Add(new[] { nm, id });
                    Marshal.ReleaseComObject(d);
                }
                Marshal.ReleaseComObject(col);
                Marshal.ReleaseComObject(en);
            }
            catch { }
            return r;
        }

        /// <summary>Kimliği verilen mikrofon etkinse (takılıysa) onu döndürür, değilse null.</summary>
        public static IMMDevice GetActiveCapture(string id, out string name)
        {
            name = null;
            if (string.IsNullOrEmpty(id)) return null;
            var en = Enumerator();
            try
            {
                IMMDevice d; en.GetDevice(id, out d);
                int st; d.GetState(out st);
                if (st != DEVICE_STATE_ACTIVE) { Marshal.ReleaseComObject(d); return null; }
                name = Name(d);
                return d;
            }
            catch { return null; }
            finally { Marshal.ReleaseComObject(en); }
        }

        /// <summary>"Mikrofon (RODE NT-USB)" → "RODE NT-USB": Windows adındaki donanım kısmı (parantez içi).</summary>
        public static string ShortName(string full)
        {
            if (string.IsNullOrEmpty(full)) return full;
            int a = full.IndexOf('('), b = full.LastIndexOf(')');
            string s = a >= 0 && b > a + 1 ? full.Substring(a + 1, b - a - 1).Trim() : full;
            // "2- RODE NT-USB" gibi Windows'un eklediği sıra numarası
            int dash = s.IndexOf("- ");
            if (dash > 0 && dash <= 3 && char.IsDigit(s[0])) s = s.Substring(dash + 2);
            return s;
        }

        public static string FindCaptureId(string key)
        {
            string id, name;
            var d = FindCapture(key, out id, out name);
            if (d != null) Marshal.ReleaseComObject(d);
            return id;
        }

        public static string Name(IMMDevice d)
        {
            IPropertyStore ps;
            d.OpenPropertyStore(0, out ps);
            PROPVARIANT pv;
            ps.GetValue(ref PKEY_FriendlyName, out pv);
            string s = pv.vt == 31 ? Marshal.PtrToStringUni(pv.p) : "";
            Native.PropVariantClear(ref pv);
            Marshal.ReleaseComObject(ps);
            return s;
        }

        public static IMMDevice FindCapture(string key, out string id, out string name)
        {
            id = null; name = null;
            var en = Enumerator();
            IMMDeviceCollection col;
            en.EnumAudioEndpoints(eCapture, DEVICE_STATE_ACTIVE, out col);
            uint n; col.GetCount(out n);
            IMMDevice found = null;
            for (uint i = 0; i < n; i++)
            {
                IMMDevice d; col.Item(i, out d);
                string nm = Name(d);
                if (found == null && nm.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    found = d; name = nm; d.GetId(out id);
                }
                else Marshal.ReleaseComObject(d);
            }
            Marshal.ReleaseComObject(col);
            Marshal.ReleaseComObject(en);
            return found;
        }

        /// <summary>Adı key içeren mikrofonda şu an ses alan (etkin oturumu olan) programların adları; bu program hariç.</summary>
        public static List<string> ActiveCaptureApps(string key)
        {
            string id, name;
            IMMDevice d = null;
            try { d = FindCapture(key, out id, out name); } catch { }
            return SessionApps(d);
        }

        /// <summary>Kimliği verilen mikrofonda şu an ses alan programlar; bu program hariç.</summary>
        public static List<string> ActiveCaptureAppsById(string devId)
        {
            string name;
            return SessionApps(GetActiveCapture(devId, out name));
        }

        static List<string> SessionApps(IMMDevice d)
        {
            var list = new List<string>();
            try
            {
                if (d == null) return list;
                Guid iid = typeof(IAudioSessionManager2).GUID;
                object o; d.Activate(ref iid, 23, IntPtr.Zero, out o);
                var sm = (IAudioSessionManager2)o;
                IAudioSessionEnumerator e; sm.GetSessionEnumerator(out e);
                int n; e.GetCount(out n);
                int self = System.Diagnostics.Process.GetCurrentProcess().Id;
                for (int i = 0; i < n; i++)
                {
                    IAudioSessionControl2 s; e.GetSession(i, out s);
                    try
                    {
                        int st; s.GetState(out st);
                        uint pid; s.GetProcessId(out pid);
                        if (st == 1 && pid != 0 && pid != self)
                        {
                            string pn;
                            try { using (var p = System.Diagnostics.Process.GetProcessById((int)pid)) pn = p.ProcessName; } catch { pn = "PID " + pid; }
                            pn = FriendlyApp(pn);
                            if (!list.Contains(pn)) list.Add(pn);
                        }
                    }
                    finally { Marshal.ReleaseComObject(s); }
                }
                Marshal.ReleaseComObject(e); Marshal.ReleaseComObject(sm);
            }
            catch { }
            finally { if (d != null) Marshal.ReleaseComObject(d); }
            return list;
        }

        public static string FriendlyApp(string proc)
        {
            switch (proc.ToLowerInvariant())
            {
                case "obs64": case "obs32": return "OBS";
                case "msedge": return "Edge";
                case "chrome": return "Chrome";
                case "firefox": return "Firefox";
                case "msedgewebview2": return "Web görünümü";
                case "steam": case "steamwebhelper": return "Steam";
                case "ms-teams": case "teams": return "Teams";
                case "zoom": return "Zoom";
                case "nvcontainer": return "NVIDIA";
                default: return proc.Length > 0 ? char.ToUpper(proc[0]) + proc.Substring(1) : proc;
            }
        }

        public static string NameOf(string id)
        {
            if (id == null) return null;
            var en = Enumerator();
            try { IMMDevice d; en.GetDevice(id, out d); string n = Name(d); Marshal.ReleaseComObject(d); return n; }
            catch { return null; }
            finally { Marshal.ReleaseComObject(en); }
        }

        public static string DefaultCaptureId(int role, out string name)
        {
            name = null;
            var en = Enumerator();
            try
            {
                IMMDevice d; en.GetDefaultAudioEndpoint(eCapture, role, out d);
                string id; d.GetId(out id);
                name = Name(d);
                Marshal.ReleaseComObject(d);
                return id;
            }
            catch { return null; }
            finally { Marshal.ReleaseComObject(en); }
        }

        public static IAudioEndpointVolume Volume(IMMDevice d)
        {
            Guid iid = typeof(IAudioEndpointVolume).GUID;
            object o; d.Activate(ref iid, 23, IntPtr.Zero, out o);
            return (IAudioEndpointVolume)o;
        }

        public static bool SetDefault(string id)
        {
            var t = Type.GetTypeFromCLSID(new Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9"));
            var pc = (IPolicyConfig)Activator.CreateInstance(t);
            bool ok = true;
            for (int role = 0; role < 3; role++) ok &= pc.SetDefaultEndpoint(id, role) == 0;
            Marshal.ReleaseComObject(pc);
            return ok;
        }
    }

    // ───────── Ayarlar ─────────
    class Settings
    {
        readonly string path;
        readonly Dictionary<string, string> d = new Dictionary<string, string>();
        public Settings()
        {
            string dir = Program.DataDir;
            Directory.CreateDirectory(dir);
            path = System.IO.Path.Combine(dir, "ayarlar.ini");
            if (File.Exists(path))
                foreach (var line in File.ReadAllLines(path))
                {
                    int i = line.IndexOf('=');
                    if (i > 0) d[line.Substring(0, i)] = line.Substring(i + 1);
                }
        }
        public void Clear() { d.Clear(); try { File.Delete(path); } catch { } }
        public string FilePath { get { return path; } }
        /// <summary>Dosyadan yeniden oku (yedekten geri yüklemede).</summary>
        public void Reload()
        {
            d.Clear();
            if (File.Exists(path))
                foreach (var line in File.ReadAllLines(path))
                {
                    int i = line.IndexOf('=');
                    if (i > 0) d[line.Substring(0, i)] = line.Substring(i + 1);
                }
        }
        public IEnumerable<KeyValuePair<string, string>> All() { return d; }
        public bool Get(string k, bool def) { string v; return d.TryGetValue(k, out v) ? v == "1" : def; }
        public int GetInt(string k, int def) { string v; int r; return d.TryGetValue(k, out v) && int.TryParse(v, out r) ? r : def; }
        public string GetStr(string k, string def) { string v; return d.TryGetValue(k, out v) && v.Length > 0 ? v : def; }
        public void Set(string k, bool v) { SetStr(k, v ? "1" : "0"); }
        public void Set(string k, int v) { SetStr(k, v.ToString()); }
        public void SetStr(string k, string v)
        {
            d[k] = v;
            var lines = new List<string>();
            foreach (var kv in d) lines.Add(kv.Key + "=" + kv.Value);
            try { File.WriteAllLines(path, lines.ToArray()); } catch { }
        }
    }

    // ───────── DSP / yardımcılar ─────────
    static class Dsp
    {
        public static float ToDb(float v) { return v <= 0.0000316f ? -90f : (float)(20 * Math.Log10(v)); }
        public static double Pos(double db) { double t = (db + 60) / 60; return t < 0 ? 0 : t > 1 ? 1 : t; }

        public static void FFT(float[] re, float[] im)
        {
            int n = re.Length;
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j) { float t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; }
            }
            for (int len = 2; len <= n; len <<= 1)
            {
                double ang = -2 * Math.PI / len;
                float wr = (float)Math.Cos(ang), wi = (float)Math.Sin(ang);
                for (int i = 0; i < n; i += len)
                {
                    float cr = 1, ci = 0;
                    for (int k = 0; k < len / 2; k++)
                    {
                        int a = i + k, b = a + len / 2;
                        float tr = re[b] * cr - im[b] * ci, ti = re[b] * ci + im[b] * cr;
                        re[b] = re[a] - tr; im[b] = im[a] - ti;
                        re[a] += tr; im[a] += ti;
                        float ncr = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = ncr;
                    }
                }
            }
        }

        public static byte[] Wav(short[] s, int rate)
        {
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + s.Length * 2);
            w.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16);
            w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2);
            w.Write((short)2); w.Write((short)16);
            w.Write(Encoding.ASCII.GetBytes("data")); w.Write(s.Length * 2);
            foreach (short x in s) w.Write(x);
            w.Flush();
            return ms.ToArray();
        }

        public static readonly string[] CueNames = { "İKİ TON", "KLİK", "YUMUŞAK", "TELSİZ" };

        /// <summary>Susturma / açma sesi. style: 0 iki ton, 1 klik, 2 yumuşak, 3 telsiz.</summary>
        public static short[] Cue(int style, bool mute, double amp)
        {
            const int fs = 48000;
            var rnd = new Random(7);
            var o = new List<short>();
            Action<double> add = v => o.Add((short)Math.Max(-32768, Math.Min(32767, v * 32767)));
            switch (style)
            {
                case 1: // klik: kısa, kuru mekanik tık (açarken çift)
                    for (int k = 0; k < (mute ? 1 : 2); k++)
                    {
                        for (int i = 0; i < fs * 0.012; i++)
                        {
                            double t = i / (double)fs, env = Math.Exp(-t * 900);
                            add(amp * 1.6 * env * (Math.Sin(2 * Math.PI * 2600 * t) * 0.7 + (rnd.NextDouble() - 0.5) * 0.6));
                        }
                        for (int i = 0; i < fs * 0.05; i++) add(0);
                    }
                    break;
                case 2: // yumuşak: tek, yavaş açılıp kapanan ton
                    {
                        int n = (int)(fs * 0.16);
                        double f0 = mute ? 660 : 440, f1 = mute ? 440 : 660, ph = 0;
                        for (int i = 0; i < n; i++)
                        {
                            double p = i / (double)n, f = f0 + (f1 - f0) * p;
                            ph += 2 * Math.PI * f / fs;
                            double env = Math.Sin(Math.PI * p);
                            add(amp * 0.9 * env * env * Math.Sin(ph));
                        }
                        break;
                    }
                case 3: // telsiz: hışırtı + kısa bip (susturunca hışırtı sonda)
                    {
                        int noise = (int)(fs * 0.07), beep = (int)(fs * 0.05);
                        double lp = 0;
                        Action noiseBurst = () =>
                        {
                            for (int i = 0; i < noise; i++)
                            {
                                lp += ((rnd.NextDouble() - 0.5) - lp) * 0.35;
                                double env = Math.Min(1, Math.Min(i, noise - i) / (fs * 0.006));
                                add(amp * 2.2 * env * lp);
                            }
                        };
                        Action tone = () =>
                        {
                            for (int i = 0; i < beep; i++)
                            {
                                double t = i / (double)fs, env = Math.Min(1, Math.Min(i, beep - i) / (fs * 0.004));
                                add(amp * 0.8 * env * Math.Sin(2 * Math.PI * 1250 * t));
                            }
                        };
                        if (mute) { tone(); noiseBurst(); } else { noiseBurst(); tone(); }
                        break;
                    }
                default:
                    return mute ? Tones(amp, 880, 523) : Tones(amp, 523, 880);
            }
            for (int i = 0; i < fs * 0.02; i++) o.Add(0);
            return o.ToArray();
        }

        public static short[] Tones(params double[] freqs) { return Tones(0.22, freqs); }
        public static short[] Tones(double amp, params double[] freqs)
        {
            int rate = 48000, per = rate * 70 / 1000, gap = rate * 25 / 1000;
            var o = new List<short>();
            foreach (double f in freqs)
            {
                for (int i = 0; i < per; i++)
                {
                    double env = Math.Min(1, Math.Min(i, per - i) / (rate * 0.008));
                    o.Add((short)(Math.Sin(2 * Math.PI * f * i / rate) * env * amp * 32767));
                }
                for (int i = 0; i < gap; i++) o.Add(0);
            }
            return o.ToArray();
        }

        // Tepsi simgesi (GDI ile çizilir). level 0..1 verilirse kapsülün içi alttan seviye kadar dolar.
        public static System.Drawing.Icon MicIcon(System.Drawing.Color c, bool slash, double level)
        {
            var bmp = new System.Drawing.Bitmap(32, 32);
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(System.Drawing.Color.Transparent);
                using (var path = new System.Drawing.Drawing2D.GraphicsPath())
                {
                    path.AddArc(10.5f, 1.5f, 11, 11, 180, 180);
                    path.AddArc(10.5f, 8.5f, 11, 11, 0, 180);
                    path.CloseFigure();
                    using (var dim = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(90, c))) g.FillPath(dim, path);
                    float top = 1.5f + 18f * (float)(1 - Math.Max(0, Math.Min(1, level)));
                    g.SetClip(new System.Drawing.RectangleF(0, top, 32, 32));
                    using (var b = new System.Drawing.SolidBrush(c)) g.FillPath(b, path);
                    g.ResetClip();
                    using (var p = new System.Drawing.Pen(c, 1.2f)) g.DrawPath(p, path);
                }
                using (var p = new System.Drawing.Pen(c, 2.6f))
                {
                    g.DrawArc(p, 6f, 6f, 20f, 17f, 0, 180);
                    g.DrawLine(p, 16, 23, 16, 28);
                    g.DrawLine(p, 10, 29, 22, 29);
                }
            }
            return System.Drawing.Icon.FromHandle(bmp.GetHicon());
        }

        public static System.Drawing.Icon MicIcon(System.Drawing.Color c, bool slash)
        {
            var bmp = new System.Drawing.Bitmap(32, 32);
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(System.Drawing.Color.Transparent);
                using (var b = new System.Drawing.SolidBrush(c))
                using (var path = new System.Drawing.Drawing2D.GraphicsPath())
                {
                    path.AddArc(10.5f, 1.5f, 11, 11, 180, 180);
                    path.AddArc(10.5f, 8.5f, 11, 11, 0, 180);
                    path.CloseFigure();
                    g.FillPath(b, path);
                }
                using (var p = new System.Drawing.Pen(c, 2.6f))
                {
                    g.DrawArc(p, 6f, 6f, 20f, 17f, 0, 180);
                    g.DrawLine(p, 16, 23, 16, 28);
                    g.DrawLine(p, 10, 29, 22, 29);
                }
                if (slash) using (var p = new System.Drawing.Pen(System.Drawing.Color.FromArgb(255, 77, 94), 3.6f)) g.DrawLine(p, 4, 4, 28, 28);
            }
            return System.Drawing.Icon.FromHandle(bmp.GetHicon());
        }
    }
}
