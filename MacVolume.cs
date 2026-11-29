using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Media;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MacVolume
{
    static class Program
    {
        private static Mutex _mutex;

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main()
        {
            bool createdNew;
            _mutex = new Mutex(true, "MacVolumeTrayApp_SingleInstance_v1", out createdNew);
            if (!createdNew)
            {
                return;
            }

            try { SetProcessDPIAware(); } catch { }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new TrayAppContext());

            GC.KeepAlive(_mutex);
        }
    }

    internal class AudioDeviceInfo
    {
        public string Id;
        public string Name;
        public bool IsDefault;
    }

    // -------------------------------------------------------------------------
    // Core Audio COM Interop (Zero external dependencies)
    // -------------------------------------------------------------------------
    internal static class CoreAudio
    {
        private const int ERender = 0;
        private const int EConsole = 0;
        private const int EMultimedia = 1;
        private const int ECommunications = 2;
        private const int DEVICE_STATE_ACTIVE = 0x00000001;
        private const uint STGM_READ = 0x00000000;
        private const uint CLSCTX_ALL = 23;

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PropVariant pvar);

        [StructLayout(LayoutKind.Sequential)]
        private struct PropertyKey
        {
            public Guid fmtid;
            public uint pid;
            public PropertyKey(Guid g, uint p) { fmtid = g; pid = p; }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PropVariant
        {
            public ushort vt;
            public ushort wReserved1;
            public ushort wReserved2;
            public ushort wReserved3;
            public IntPtr ptr1;
            public IntPtr ptr2;
        }

        private static readonly PropertyKey PKEY_Device_FriendlyName =
            new PropertyKey(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 14);

        [ComImport]
        [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumeratorComObject { }

        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IMMDeviceCollection ppDevices);
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
        }

        [Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceCollection
        {
            int GetCount(out uint pcDevices);
            int Item(uint nDevice, out IMMDevice ppDevice);
        }

        [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            int Activate(ref Guid iid, uint dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
            int OpenPropertyStore(uint stgmAccess, out IPropertyStore ppProperties);
            int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
            int GetState(out uint pdwState);
        }

        [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            int GetCount(out uint cProps);
            int GetAt(uint iProp, out PropertyKey pkey);
            int GetValue(ref PropertyKey key, out PropVariant pv);
            int SetValue(ref PropertyKey key, ref PropVariant propvar);
            int Commit();
        }

        [ComImport]
        [Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
        private class PolicyConfigClient { }

        [Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPolicyConfig
        {
            int GetMixFormat(string pszDeviceName, IntPtr ppFormat);
            int GetDeviceFormat(string pszDeviceName, bool bDefault, IntPtr ppFormat);
            int ResetDeviceFormat(string pszDeviceName);
            int SetDeviceFormat(string pszDeviceName, IntPtr pEndpointFormat, IntPtr pMixFormat);
            int GetProcessingPeriod(string pszDeviceName, bool bDefault, IntPtr pmftDefaultPeriod, IntPtr pmftMinimumPeriod);
            int SetProcessingPeriod(string pszDeviceName, IntPtr pmftPeriod);
            int GetShareMode(string pszDeviceName, IntPtr pMode);
            int SetShareMode(string pszDeviceName, IntPtr mode);
            int GetPropertyValue(string pszDeviceName, ref PropertyKey key, out PropVariant pv);
            int SetPropertyValue(string pszDeviceName, ref PropertyKey key, ref PropVariant pv);
            int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string wszDeviceId, int eRole);
            int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string wszDeviceId, bool bVisible);
        }

        public static List<AudioDeviceInfo> GetPlaybackDevices()
        {
            var result = new List<AudioDeviceInfo>();
            IMMDeviceEnumerator enumerator = null;
            IMMDevice defaultDev = null;
            IMMDeviceCollection collection = null;
            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                string defaultId = null;
                if (enumerator.GetDefaultAudioEndpoint(ERender, EMultimedia, out defaultDev) == 0 && defaultDev != null)
                {
                    defaultDev.GetId(out defaultId);
                }

                if (enumerator.EnumAudioEndpoints(ERender, DEVICE_STATE_ACTIVE, out collection) == 0 && collection != null)
                {
                    uint count;
                    collection.GetCount(out count);
                    for (uint i = 0; i < count; i++)
                    {
                        IMMDevice dev = null;
                        IPropertyStore store = null;
                        try
                        {
                            if (collection.Item(i, out dev) != 0 || dev == null) continue;
                            string id;
                            dev.GetId(out id);
                            string name = id;

                            if (dev.OpenPropertyStore(STGM_READ, out store) == 0 && store != null)
                            {
                                PropertyKey key = PKEY_Device_FriendlyName;
                                PropVariant pv;
                                if (store.GetValue(ref key, out pv) == 0)
                                {
                                    try
                                    {
                                        if (pv.vt == 31 && pv.ptr1 != IntPtr.Zero) // VT_LPWSTR
                                        {
                                            name = Marshal.PtrToStringUni(pv.ptr1);
                                        }
                                    }
                                    finally
                                    {
                                        PropVariantClear(ref pv);
                                    }
                                }
                            }

                            result.Add(new AudioDeviceInfo
                            {
                                Id = id,
                                Name = name,
                                IsDefault = string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase)
                            });
                        }
                        finally
                        {
                            if (store != null) Marshal.ReleaseComObject(store);
                            if (dev != null) Marshal.ReleaseComObject(dev);
                        }
                    }
                }
            }
            catch { }
            finally
            {
                if (collection != null) Marshal.ReleaseComObject(collection);
                if (defaultDev != null) Marshal.ReleaseComObject(defaultDev);
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);
            }
            return result;
        }

        public static void SetDefaultPlaybackDevice(string deviceId)
        {
            if (string.IsNullOrEmpty(deviceId)) return;
            IPolicyConfig policy = null;
            try
            {
                policy = (IPolicyConfig)new PolicyConfigClient();
                policy.SetDefaultEndpoint(deviceId, EConsole);
                policy.SetDefaultEndpoint(deviceId, EMultimedia);
                policy.SetDefaultEndpoint(deviceId, ECommunications);
            }
            catch { }
            finally
            {
                if (policy != null) Marshal.ReleaseComObject(policy);
            }
        }

        [Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            int RegisterControlChangeNotify(IntPtr pNotify);
            int UnregisterControlChangeNotify(IntPtr pNotify);
            int GetChannelCount(out uint pnChannelCount);
            int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
            int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
            int GetMasterVolumeLevel(out float pfLevelDB);
            int GetMasterVolumeLevelScalar(out float pfLevel);
            int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);
            int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);
            int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
            int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
            int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
            int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
        }

        private static IAudioEndpointVolume GetEndpointVolume()
        {
            IMMDeviceEnumerator enumerator = null;
            IMMDevice device = null;
            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                int hr = enumerator.GetDefaultAudioEndpoint(ERender, EMultimedia, out device);
                if (hr != 0 || device == null) return null;

                Guid iid = typeof(IAudioEndpointVolume).GUID;
                object o;
                hr = device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out o);
                if (hr != 0 || o == null) return null;

                return (IAudioEndpointVolume)o;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (device != null) Marshal.ReleaseComObject(device);
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);
            }
        }

        public static float GetVolume()
        {
            IAudioEndpointVolume vol = GetEndpointVolume();
            if (vol == null) return 0f;
            try
            {
                float level;
                vol.GetMasterVolumeLevelScalar(out level);
                return Math.Max(0f, Math.Min(1f, level));
            }
            catch { return 0f; }
            finally { Marshal.ReleaseComObject(vol); }
        }

        public static void SetVolume(float level)
        {
            level = Math.Max(0f, Math.Min(1f, level));
            IAudioEndpointVolume vol = GetEndpointVolume();
            if (vol == null) return;
            try
            {
                Guid ctx = Guid.Empty;
                vol.SetMasterVolumeLevelScalar(level, ref ctx);
                if (level > 0.001f)
                {
                    bool muted;
                    vol.GetMute(out muted);
                    if (muted) vol.SetMute(false, ref ctx);
                }
            }
            catch { }
            finally { Marshal.ReleaseComObject(vol); }
        }

        public static bool GetMute()
        {
            IAudioEndpointVolume vol = GetEndpointVolume();
            if (vol == null) return false;
            try
            {
                bool muted;
                vol.GetMute(out muted);
                return muted;
            }
            catch { return false; }
            finally { Marshal.ReleaseComObject(vol); }
        }

        public static void SetMute(bool mute)
        {
            IAudioEndpointVolume vol = GetEndpointVolume();
            if (vol == null) return;
            try
            {
                Guid ctx = Guid.Empty;
                vol.SetMute(mute, ref ctx);
            }
            catch { }
            finally { Marshal.ReleaseComObject(vol); }
        }
    }

    // -------------------------------------------------------------------------
    // Synthesized Classic macOS Soft Pop Sound (In-memory PCM WAV)
    // -------------------------------------------------------------------------
    internal static class PopSound
    {
        private static readonly byte[] _wavBytes = GeneratePopWav();

        private static byte[] GeneratePopWav()
        {
            const int sampleRate = 44100;
            const double durationSec = 0.042;
            int sampleCount = (int)(sampleRate * durationSec);
            int dataSize = sampleCount * 2;

            using (var ms = new MemoryStream(44 + dataSize))
            using (var bw = new BinaryWriter(ms))
            {
                // RIFF WAV header
                bw.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
                bw.Write(36 + dataSize);
                bw.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));
                bw.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
                bw.Write(16);
                bw.Write((short)1); // PCM
                bw.Write((short)1); // Mono
                bw.Write(sampleRate);
                bw.Write(sampleRate * 2);
                bw.Write((short)2);
                bw.Write((short)16);
                bw.Write(System.Text.Encoding.ASCII.GetBytes("data"));
                bw.Write(dataSize);

                // Soft damped droplet/pop pitch sweep
                double phase = 0;
                for (int i = 0; i < sampleCount; i++)
                {
                    double t = (double)i / sampleRate;
                    double env = Math.Sin(Math.Min(1.0, t / 0.004) * Math.PI * 0.5) * Math.Exp(-t * 95.0);
                    double freq = 460.0 + 260.0 * Math.Exp(-t * 80.0);
                    phase += 2.0 * Math.PI * freq / sampleRate;
                    double sample = Math.Sin(phase) * env * 0.32;
                    short s = (short)Math.Max(short.MinValue, Math.Min(short.MaxValue, sample * 32767.0));
                    bw.Write(s);
                }
                return ms.ToArray();
            }
        }

        public static void Play()
        {
            if ((Control.ModifierKeys & Keys.Shift) == Keys.Shift) return;
            try
            {
                var ms = new MemoryStream(_wavBytes, false);
                var player = new SoundPlayer(ms);
                player.Play();
            }
            catch { }
        }
    }

    // -------------------------------------------------------------------------
    // Theme & Native Windows 10 Icon Helpers (Read-only SndVolSSO.dll)
    // -------------------------------------------------------------------------
    internal static class ThemeHelper
    {
        private const uint LOAD_LIBRARY_AS_DATAFILE = 0x00000002;
        private const uint IMAGE_ICON = 1;

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr LoadLibraryEx(string lpFileName, IntPtr hFile, uint dwFlags);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool FreeLibrary(IntPtr hModule);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr LoadImage(IntPtr hInst, IntPtr lpszName, uint uType, int cxDesired, int cyDesired, uint fuLoad);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool DestroyIcon(IntPtr handle);

        public static bool IsDarkTaskbar()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("SystemUsesLightTheme");
                        if (val is int) return ((int)val) == 0;
                    }
                }
            }
            catch { }
            return true;
        }

        public static bool UseAccentBackground()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("ColorPrevalence");
                        if (val is int) return ((int)val) == 1 && IsDarkTaskbar();
                    }
                }
            }
            catch { }
            return false;
        }

        public static Color GetWindowsAccentColor()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM"))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("AccentColor");
                        if (val is int)
                        {
                            uint abgr = unchecked((uint)(int)val);
                            int r = (int)(abgr & 0xFF);
                            int g = (int)((abgr >> 8) & 0xFF);
                            int b = (int)((abgr >> 16) & 0xFF);
                            return Color.FromArgb(r, g, b);
                        }
                    }
                }
            }
            catch { }
            return Color.FromArgb(0, 120, 215); // Default Windows 10 blue
        }

        public static Icon CreateVolumeIcon(float volume, bool muted, bool darkTaskbar)
        {
            Size iconSize = SystemInformation.SmallIconSize;
            int w = Math.Max(16, iconSize.Width);
            int h = Math.Max(16, iconSize.Height);

            // Native Windows 10 taskbar volume icon resource IDs in SndVolSSO.dll (read-only)
            int resId;
            if (muted)
                resId = 120; // Mute (speaker + X)
            else if (volume <= 0.005f)
                resId = 121; // Volume 0 (no waves)
            else if (volume < 0.34f)
                resId = 122; // Volume 1 (1 wave)
            else if (volume < 0.67f)
                resId = 123; // Volume 2 (2 waves)
            else
                resId = 124; // Volume 3 (3 waves)

            string dllPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "SndVolSSO.dll");
            IntPtr hMod = LoadLibraryEx(dllPath, IntPtr.Zero, LOAD_LIBRARY_AS_DATAFILE);
            if (hMod != IntPtr.Zero)
            {
                try
                {
                    IntPtr hIcon = LoadImage(hMod, (IntPtr)resId, IMAGE_ICON, w, h, 0);
                    if (hIcon != IntPtr.Zero)
                    {
                        try
                        {
                            if (darkTaskbar)
                            {
                                // Return the exact native pure-white Windows 10 icon directly
                                return (Icon)Icon.FromHandle(hIcon).Clone();
                            }
                            else
                            {
                                // For light taskbar: recolor pure-white pixels to crisp dark while keeping native alpha
                                using (var nativeIcon = Icon.FromHandle(hIcon))
                                using (var bmp = nativeIcon.ToBitmap())
                                {
                                    for (int y = 0; y < bmp.Height; y++)
                                    {
                                        for (int x = 0; x < bmp.Width; x++)
                                        {
                                            Color c = bmp.GetPixel(x, y);
                                            if (c.A > 0)
                                            {
                                                bmp.SetPixel(x, y, Color.FromArgb(c.A, 24, 24, 24));
                                            }
                                        }
                                    }
                                    IntPtr hDark = bmp.GetHicon();
                                    try { return (Icon)Icon.FromHandle(hDark).Clone(); }
                                    finally { DestroyIcon(hDark); }
                                }
                            }
                        }
                        finally
                        {
                            DestroyIcon(hIcon);
                        }
                    }
                }
                finally
                {
                    FreeLibrary(hMod);
                }
            }

            // Fallback if SndVolSSO.dll is unavailable
            return CreateFallbackIcon(volume, muted, darkTaskbar, w, h);
        }

        private static Icon CreateFallbackIcon(float volume, bool muted, bool darkTaskbar, int w, int h)
        {
            Color fg = darkTaskbar ? Color.White : Color.FromArgb(24, 24, 24);
            string glyph = muted ? "\uE74F" : (volume <= 0.005f ? "\uE992" : (volume < 0.34f ? "\uE993" : (volume < 0.67f ? "\uE994" : "\uE995")));
            using (var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                using (var font = new Font("Segoe MDL2 Assets", h * 0.96f, FontStyle.Regular, GraphicsUnit.Pixel))
                using (var brush = new SolidBrush(fg))
                using (var sf = new StringFormat(StringFormat.GenericTypographic))
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawString(glyph, font, brush, new RectangleF(0, 0, w, h), sf);
                }
                IntPtr hIcon = bmp.GetHicon();
                try { return (Icon)Icon.FromHandle(hIcon).Clone(); }
                finally { DestroyIcon(hIcon); }
            }
        }
    }

    // -------------------------------------------------------------------------
    // Windows 10 Flat Dark/Light Renderer for Device Picker Menu
    // -------------------------------------------------------------------------
    internal class Win10MenuRenderer : ToolStripProfessionalRenderer
    {
        private readonly bool _dark;
        private readonly Color _accent;

        public Win10MenuRenderer(bool dark, Color accent) : base(new Win10ColorTable(dark))
        {
            _dark = dark;
            _accent = accent;
            RoundedEdges = false;
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            Rectangle rc = new Rectangle(Point.Empty, e.Item.Size);
            Color fill = e.Item.Selected
                ? (_dark ? Color.FromArgb(58, 58, 58) : Color.FromArgb(222, 222, 222))
                : (_dark ? Color.FromArgb(31, 31, 31) : Color.FromArgb(242, 242, 242));
            using (var b = new SolidBrush(fill))
            {
                e.Graphics.FillRectangle(b, rc);
            }
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = !e.Item.Enabled
                ? (_dark ? Color.FromArgb(128, 128, 128) : Color.FromArgb(140, 140, 140))
                : (_dark ? Color.White : Color.FromArgb(20, 20, 20));
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            Color sep = _dark ? Color.FromArgb(68, 68, 68) : Color.FromArgb(212, 212, 212);
            using (var pen = new Pen(sep, 1f))
            {
                e.Graphics.DrawLine(pen, 10, y, e.Item.Width - 10, y);
            }
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = _dark ? Color.FromArgb(220, 220, 220) : Color.FromArgb(40, 40, 40);
            base.OnRenderArrow(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            Rectangle r = e.ImageRectangle;
            using (var pen = new Pen(_accent, 2f))
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                int cx = r.Left + r.Width / 2;
                int cy = r.Top + r.Height / 2;
                e.Graphics.DrawLines(pen, new Point[]
                {
                    new Point(cx - 4, cy),
                    new Point(cx - 1, cy + 3),
                    new Point(cx + 5, cy - 4)
                });
            }
        }

        private class Win10ColorTable : ProfessionalColorTable
        {
            private readonly bool _dark;
            public Win10ColorTable(bool dark) { _dark = dark; }
            public override Color ToolStripDropDownBackground { get { return _dark ? Color.FromArgb(31, 31, 31) : Color.FromArgb(242, 242, 242); } }
            public override Color ImageMarginGradientBegin { get { return ToolStripDropDownBackground; } }
            public override Color ImageMarginGradientMiddle { get { return ToolStripDropDownBackground; } }
            public override Color ImageMarginGradientEnd { get { return ToolStripDropDownBackground; } }
            public override Color MenuBorder { get { return _dark ? Color.FromArgb(58, 58, 58) : Color.FromArgb(204, 204, 204); } }
            public override Color MenuItemBorder { get { return Color.Transparent; } }
        }
    }

    // -------------------------------------------------------------------------
    // Windows 10 Styled Vertical Volume Flyout (Classic Compact Inline Behavior)
    // -------------------------------------------------------------------------
    internal class VolumePopupForm : Form
    {
        private const int CS_DROPSHADOW = 0x00020000;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_TOPMOST = 0x00000008;
        private const int DWMWA_TRANSITIONS_FORCEDISABLED = 3;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [StructLayout(LayoutKind.Sequential)]
        private struct AccentPolicy
        {
            public int AccentState;
            public int AccentFlags;
            public uint GradientColor;
            public int AnimationId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WindowCompositionAttributeData
        {
            public int Attribute;
            public IntPtr Data;
            public int SizeOfData;
        }

        [DllImport("user32.dll")]
        private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

        private static void ApplyWin10Blur(IntPtr hwnd)
        {
            try
            {
                var accent = new AccentPolicy
                {
                    AccentState = 3, // ACCENT_ENABLE_BLURBEHIND (smooth native Windows 10 frosted blur)
                    AccentFlags = 2,
                    GradientColor = 0,
                    AnimationId = 0
                };
                int size = Marshal.SizeOf(accent);
                IntPtr ptr = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.StructureToPtr(accent, ptr, false);
                    var data = new WindowCompositionAttributeData
                    {
                        Attribute = 19, // WCA_ACCENT_POLICY
                        Data = ptr,
                        SizeOfData = size
                    };
                    SetWindowCompositionAttribute(hwnd, ref data);
                }
                finally
                {
                    Marshal.FreeHGlobal(ptr);
                }
            }
            catch { }
        }

        private float _volume;
        private bool _muted;
        private bool _dragging;
        private bool _hoveringSlider;
        private bool _hoveringDeviceBtn;
        private bool _deviceMenuOpen;
        private bool _darkTheme;
        private bool _accentBg;
        private Color _accentColor;
        private DateTime _lastPopTime = DateTime.MinValue;
        private DateTime _lastShowTime = DateTime.MinValue;

        private readonly int _deviceBtnHeight = 24;
        private readonly int _trackTop = 53;
        private readonly int _trackBottom = 167;
        private readonly int _thumbWidth = 18;
        private readonly int _thumbHeight = 8;

        private readonly ToolTip _toolTip = new ToolTip();
        private string _currentDeviceName = "Playback Device";

        public event Action VolumeChanged;

        public VolumePopupForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            DoubleBuffered = true;
            KeyPreview = true;
            Size = new Size(42, 183);
            Opacity = 1.0;
            _darkTheme = ThemeHelper.IsDarkTaskbar();
            _accentColor = ThemeHelper.GetWindowsAccentColor();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int disable = 1;
                DwmSetWindowAttribute(Handle, DWMWA_TRANSITIONS_FORCEDISABLED, ref disable, sizeof(int));
            }
            catch { }
        }

        public void SyncCachedState(float vol, bool muted, bool dark)
        {
            _volume = vol;
            _muted = muted;
            _darkTheme = dark;
            if (Visible) Invalidate();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= CS_DROPSHADOW;
                cp.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_TOPMOST;
                return cp;
            }
        }

        private static GraphicsPath CreatePillPath(RectangleF bounds, float radius)
        {
            float d = radius * 2f;
            var path = new GraphicsPath();
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private void RefreshCurrentDeviceName()
        {
            try
            {
                var devices = CoreAudio.GetPlaybackDevices();
                foreach (var d in devices)
                {
                    if (d.IsDefault)
                    {
                        _currentDeviceName = d.Name;
                        return;
                    }
                }
            }
            catch { }
        }

        public void ShowAtCursor(Point clickPoint)
        {
            Screen screen = Screen.FromPoint(clickPoint);
            Rectangle work = screen.WorkingArea;
            Rectangle full = screen.Bounds;

            int x = clickPoint.X - (Width / 2);
            int y;

            // Position directly inline with the tray icon, flush with Windows 10 taskbar
            if (work.Bottom < full.Bottom)
            {
                y = work.Bottom - Height;
            }
            else if (work.Top > full.Top)
            {
                y = work.Top;
            }
            else if (work.Right < full.Right)
            {
                x = work.Right - Width;
                y = clickPoint.Y - (Height / 2);
            }
            else if (work.Left > full.Left)
            {
                x = work.Left;
                y = clickPoint.Y - (Height / 2);
            }
            else
            {
                y = work.Bottom - Height;
            }

            x = Math.Max(work.Left, Math.Min(work.Right - Width, x));
            y = Math.Max(work.Top, Math.Min(work.Bottom - Height, y));

            _lastShowTime = DateTime.UtcNow;
            Location = new Point(x, y);
            Invalidate();
            Show();
            Activate();
            SetForegroundWindow(Handle);

            // Refresh live values immediately after showing so the window appears with zero COM/registry lag
            _accentColor = ThemeHelper.GetWindowsAccentColor();
            _accentBg = ThemeHelper.UseAccentBackground();
            _volume = CoreAudio.GetVolume();
            _muted = CoreAudio.GetMute();
            Invalidate();
        }

        private void ShowDevicePickerMenu()
        {
            var devices = CoreAudio.GetPlaybackDevices();
            if (devices.Count == 0) return;

            var menu = new ContextMenuStrip
            {
                Renderer = new Win10MenuRenderer(_darkTheme, _accentColor),
                Font = new Font("Segoe UI", 9.5f, FontStyle.Regular),
                ShowImageMargin = true,
                ShowCheckMargin = false,
                Padding = new Padding(1, 3, 1, 3)
            };

            Color textCol = _darkTheme ? Color.White : Color.FromArgb(20, 20, 20);
            foreach (var dev in devices)
            {
                var captured = dev;
                var item = new ToolStripMenuItem(dev.Name)
                {
                    Checked = dev.IsDefault,
                    ForeColor = textCol,
                    Padding = new Padding(2, 4, 10, 4)
                };
                item.Click += (s, e) =>
                {
                    CoreAudio.SetDefaultPlaybackDevice(captured.Id);
                    _currentDeviceName = captured.Name;
                    _volume = CoreAudio.GetVolume();
                    _muted = CoreAudio.GetMute();
                    Invalidate();
                    if (VolumeChanged != null) VolumeChanged();
                };
                menu.Items.Add(item);
            }

            _deviceMenuOpen = true;
            menu.Closed += (s, e) =>
            {
                _deviceMenuOpen = false;
                if (Visible) Activate();
            };

            // Position menu directly above the top edge of the vertical volume bar
            Size pref = menu.GetPreferredSize(Size.Empty);
            Screen screen = Screen.FromControl(this);
            Rectangle work = screen.WorkingArea;

            int mx = Left + (Width / 2) - (pref.Width / 2);
            mx = Math.Max(work.Left + 2, Math.Min(work.Right - pref.Width - 2, mx));
            int my = Top - pref.Height - 2;
            if (my < work.Top + 2) my = Top + _deviceBtnHeight;

            menu.Show(new Point(mx, my));
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (_deviceMenuOpen) return;
            if ((DateTime.UtcNow - _lastShowTime).TotalMilliseconds < 150) { Activate(); return; }
            _dragging = false;
            _hoveringSlider = false;
            _hoveringDeviceBtn = false;
            Hide();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hoveringSlider = false;
            _hoveringDeviceBtn = false;
            _toolTip.Hide(this);
            Invalidate();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape)
            {
                Hide();
            }
            else if (e.KeyCode == Keys.Up)
            {
                SetVolumeFromValue(_volume + 0.05f, true);
            }
            else if (e.KeyCode == Keys.Down)
            {
                SetVolumeFromValue(_volume - 0.05f, true);
            }
            else if (e.KeyCode == Keys.M)
            {
                _muted = !_muted;
                CoreAudio.SetMute(_muted);
                Invalidate();
                if (VolumeChanged != null) VolumeChanged();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;

            if (e.Y <= _deviceBtnHeight)
            {
                ShowDevicePickerMenu();
                return;
            }

            _dragging = true;
            Capture = true;
            UpdateVolumeFromY(e.Y, false);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragging)
            {
                UpdateVolumeFromY(e.Y, false);
                return;
            }

            bool onBtn = e.Y <= _deviceBtnHeight;
            bool onSlider = e.Y > _deviceBtnHeight;
            if (onBtn != _hoveringDeviceBtn || onSlider != _hoveringSlider)
            {
                _hoveringDeviceBtn = onBtn;
                _hoveringSlider = onSlider;
                Cursor = onBtn ? Cursors.Hand : Cursors.Default;
                if (onBtn)
                    _toolTip.SetToolTip(this, "Select playback device (" + _currentDeviceName + ")");
                else
                    _toolTip.SetToolTip(this, "");
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_dragging && e.Button == MouseButtons.Left)
            {
                _dragging = false;
                Capture = false;
                UpdateVolumeFromY(e.Y, true);
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            float delta = e.Delta > 0 ? 0.04f : -0.04f;
            SetVolumeFromValue(_volume + delta, true);
        }

        private void UpdateVolumeFromY(int mouseY, bool playFeedback)
        {
            float clamped = Math.Max(_trackTop, Math.Min(_trackBottom, mouseY));
            float ratio = 1f - ((clamped - _trackTop) / (float)(_trackBottom - _trackTop));
            SetVolumeFromValue(ratio, playFeedback);
        }

        private void SetVolumeFromValue(float value, bool playFeedback)
        {
            _volume = Math.Max(0f, Math.Min(1f, value));
            _muted = _volume <= 0.002f;
            CoreAudio.SetVolume(_volume);
            if (_muted) CoreAudio.SetMute(true);

            Invalidate();
            if (VolumeChanged != null) VolumeChanged();

            if (playFeedback && !_muted && (DateTime.UtcNow - _lastPopTime).TotalMilliseconds > 80)
            {
                _lastPopTime = DateTime.UtcNow;
                PopSound.Play();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            // Authentic Windows 10 flat flyout palette (with ColorPrevalence accent tint when enabled)
            Color bg = _accentBg
                ? Color.FromArgb(14 + (int)(_accentColor.R * 0.30), 14 + (int)(_accentColor.G * 0.30), 14 + (int)(_accentColor.B * 0.30))
                : (_darkTheme ? Color.FromArgb(31, 31, 31) : Color.FromArgb(242, 242, 242));
            Color border = _accentBg
                ? Color.FromArgb(Math.Min(255, bg.R + 28), Math.Min(255, bg.G + 28), Math.Min(255, bg.B + 28))
                : (_darkTheme ? Color.FromArgb(58, 58, 58) : Color.FromArgb(204, 204, 204));
            Color btnHover = _darkTheme ? Color.FromArgb(52, 52, 52) : Color.FromArgb(224, 224, 224);
            Color sepCol = _darkTheme ? Color.FromArgb(48, 48, 48) : Color.FromArgb(218, 218, 218);
            Color chevronCol = _darkTheme ? Color.FromArgb(220, 220, 220) : Color.FromArgb(40, 40, 40);
            Color textCol = _darkTheme
                ? (_muted ? Color.FromArgb(145, 145, 145) : Color.White)
                : (_muted ? Color.FromArgb(128, 128, 128) : Color.FromArgb(20, 20, 20));
            Color trackEmpty = _darkTheme ? Color.FromArgb(102, 102, 102) : Color.FromArgb(153, 153, 153);
            Color trackFill = _muted
                ? (_darkTheme ? Color.FromArgb(118, 118, 118) : Color.FromArgb(153, 153, 153))
                : _accentColor;
            Color thumbCol = (_dragging || _hoveringSlider)
                ? (_darkTheme ? Color.White : Color.FromArgb(23, 23, 23))
                : trackFill;

            // Sharp Windows 10 rectangle & 1px border
            using (var bgBrush = new SolidBrush(bg))
            using (var borderPen = new Pen(border, 1f))
            {
                g.FillRectangle(bgBrush, 0, 0, Width, Height);
                g.DrawRectangle(borderPen, 0, 0, Width - 1, Height - 1);
            }

            // Top playback device selector button (^ chevron)
            if (_hoveringDeviceBtn || _deviceMenuOpen)
            {
                using (var hb = new SolidBrush(btnHover))
                {
                    g.FillRectangle(hb, 1, 1, Width - 2, _deviceBtnHeight - 1);
                }
            }
            using (var sepPen = new Pen(sepCol, 1f))
            {
                g.DrawLine(sepPen, 6, _deviceBtnHeight, Width - 7, _deviceBtnHeight);
            }
            int cx = Width / 2;
            int cy = _deviceBtnHeight / 2;
            using (var chevPen = new Pen(chevronCol, 1.35f))
            {
                chevPen.StartCap = LineCap.Round;
                chevPen.EndCap = LineCap.Round;
                g.DrawLine(chevPen, cx - 4, cy + 2, cx, cy - 2);
                g.DrawLine(chevPen, cx, cy - 2, cx + 4, cy + 2);
            }

            // Crisp Windows 10 Segoe UI volume readout below chevron
            int pct = _muted ? 0 : (int)Math.Round(_volume * 100);
            using (var font = new Font("Segoe UI", 10f, FontStyle.Regular, GraphicsUnit.Point))
            using (var textBrush = new SolidBrush(textCol))
            using (var sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                g.DrawString(pct.ToString(), font, textBrush, new RectangleF(0, _deviceBtnHeight + 1, Width, 23), sf);
            }

            int centerX = Width / 2;
            float displayVol = _muted ? 0f : _volume;
            float thumbY = _trackBottom - (displayVol * (_trackBottom - _trackTop));

            // Thin 2px Windows 10 vertical slider track
            g.SmoothingMode = SmoothingMode.None;
            using (var trackPen = new Pen(trackEmpty, 2f))
            {
                g.DrawLine(trackPen, centerX, _trackTop, centerX, _trackBottom);
            }

            if (displayVol > 0.005f)
            {
                using (var fillPen = new Pen(trackFill, 2f))
                {
                    g.DrawLine(fillPen, centerX, _trackBottom, centerX, thumbY);
                }
            }

            // Windows 10 horizontal pill thumb
            g.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF thumbRect = new RectangleF(
                centerX - (_thumbWidth / 2f),
                thumbY - (_thumbHeight / 2f),
                _thumbWidth,
                _thumbHeight);
            using (var thumbPath = CreatePillPath(thumbRect, _thumbHeight / 2f))
            using (var thumbBrush = new SolidBrush(thumbCol))
            {
                g.FillPath(thumbBrush, thumbPath);
            }
        }
    }

    // -------------------------------------------------------------------------
    // System Tray Application Context
    // -------------------------------------------------------------------------
    internal class TrayAppContext : ApplicationContext
    {
        private const string StartupRegKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string StartupValueName = "MacVolume";

        [StructLayout(LayoutKind.Sequential)]
        private struct NOTIFYICONIDENTIFIER
        {
            public uint cbSize;
            public IntPtr hWnd;
            public uint uID;
            public Guid guidItem;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [DllImport("shell32.dll", SetLastError = true)]
        private static extern int Shell_NotifyIconGetRect(ref NOTIFYICONIDENTIFIER identifier, out RECT iconLocation);

        private Rectangle GetTrayIconRect()
        {
            try
            {
                var flags = BindingFlags.NonPublic | BindingFlags.Instance;
                var winField = typeof(NotifyIcon).GetField("window", flags);
                var idField = typeof(NotifyIcon).GetField("id", flags);
                if (winField != null && idField != null)
                {
                    var nativeWin = winField.GetValue(_trayIcon) as NativeWindow;
                    int iconId = (int)idField.GetValue(_trayIcon);
                    if (nativeWin != null && nativeWin.Handle != IntPtr.Zero)
                    {
                        var niid = new NOTIFYICONIDENTIFIER
                        {
                            cbSize = (uint)Marshal.SizeOf(typeof(NOTIFYICONIDENTIFIER)),
                            hWnd = nativeWin.Handle,
                            uID = (uint)iconId,
                            guidItem = Guid.Empty
                        };
                        RECT rc;
                        if (Shell_NotifyIconGetRect(ref niid, out rc) == 0 && rc.Right > rc.Left && rc.Bottom > rc.Top)
                        {
                            return Rectangle.FromLTRB(rc.Left, rc.Top, rc.Right, rc.Bottom);
                        }
                    }
                }
            }
            catch { }
            return Rectangle.Empty;
        }

        private Point GetTrayIconCenter()
        {
            Rectangle rc = GetTrayIconRect();
            if (!rc.IsEmpty)
            {
                return new Point((rc.Left + rc.Right) / 2, (rc.Top + rc.Bottom) / 2);
            }
            return Cursor.Position;
        }

        private readonly NotifyIcon _trayIcon;
        private readonly VolumePopupForm _popup;
        private readonly System.Windows.Forms.Timer _syncTimer;
        private readonly ToolStripMenuItem _muteMenuItem;
        private readonly ToolStripMenuItem _startupMenuItem;

        private int _lastIconBucket = -999;
        private bool _lastDarkTheme;
        private bool _suppressNextTrayOpen;
        private DateTime _lastDeactivateTime = DateTime.MinValue;

        public TrayAppContext()
        {
            _popup = new VolumePopupForm();
            _popup.VolumeChanged += UpdateTrayVisuals;
            _popup.Deactivate += (s, e) =>
            {
                _lastDeactivateTime = DateTime.UtcNow;
                Rectangle rc = GetTrayIconRect();
                if (!rc.IsEmpty)
                {
                    rc.Inflate(4, 4);
                    _suppressNextTrayOpen = rc.Contains(Cursor.Position);
                }
                else
                {
                    _suppressNextTrayOpen = true;
                }
            };

            var menu = new ContextMenuStrip
            {
                Font = new Font("Segoe UI", 9.5f, FontStyle.Regular),
                ShowImageMargin = true,
                ShowCheckMargin = false,
                Padding = new Padding(1, 4, 1, 4)
            };

            var devicesMenu = new ToolStripMenuItem("Playback Device");
            devicesMenu.DropDownOpening += (s, e) =>
            {
                bool dark = ThemeHelper.IsDarkTaskbar();
                Color accent = ThemeHelper.GetWindowsAccentColor();
                Color textCol = dark ? Color.White : Color.FromArgb(20, 20, 20);
                devicesMenu.DropDown.Renderer = new Win10MenuRenderer(dark, accent);
                devicesMenu.DropDown.Font = menu.Font;

                devicesMenu.DropDownItems.Clear();
                var devices = CoreAudio.GetPlaybackDevices();
                if (devices.Count == 0)
                {
                    devicesMenu.DropDownItems.Add(new ToolStripMenuItem("(No playback devices)") { Enabled = false });
                    return;
                }
                foreach (var dev in devices)
                {
                    var captured = dev;
                    var item = new ToolStripMenuItem(dev.Name)
                    {
                        Checked = dev.IsDefault,
                        ForeColor = textCol,
                        Padding = new Padding(2, 4, 10, 4)
                    };
                    item.Click += (s2, e2) =>
                    {
                        CoreAudio.SetDefaultPlaybackDevice(captured.Id);
                        UpdateTrayVisuals();
                    };
                    devicesMenu.DropDownItems.Add(item);
                }
            };
            menu.Items.Add(devicesMenu);

            menu.Items.Add(new ToolStripSeparator());

            _muteMenuItem = new ToolStripMenuItem("Mute", null, (s, e) =>
            {
                CoreAudio.SetMute(!CoreAudio.GetMute());
                UpdateTrayVisuals();
            });
            menu.Items.Add(_muteMenuItem);

            menu.Items.Add(new ToolStripSeparator());

            menu.Items.Add("Sound Settings...", null, (s, e) =>
            {
                try { System.Diagnostics.Process.Start("ms-settings:sound"); } catch { }
            });
            menu.Items.Add("Volume Mixer...", null, (s, e) =>
            {
                try { System.Diagnostics.Process.Start("sndvol.exe"); } catch { }
            });

            menu.Items.Add(new ToolStripSeparator());

            _startupMenuItem = new ToolStripMenuItem("Start with Windows", null, ToggleStartup);
            _startupMenuItem.Checked = IsStartupEnabled();
            menu.Items.Add(_startupMenuItem);

            menu.Items.Add(new ToolStripSeparator());

            menu.Items.Add("Exit", null, (s, e) => ExitApplication());

            menu.Opening += (s, e) =>
            {
                bool dark = ThemeHelper.IsDarkTaskbar();
                Color accent = ThemeHelper.GetWindowsAccentColor();
                Color textCol = dark ? Color.White : Color.FromArgb(20, 20, 20);
                menu.Renderer = new Win10MenuRenderer(dark, accent);
                foreach (ToolStripItem item in menu.Items)
                {
                    item.ForeColor = textCol;
                    if (item is ToolStripMenuItem)
                    {
                        item.Padding = new Padding(2, 4, 12, 4);
                    }
                }
            };

            _trayIcon = new NotifyIcon
            {
                ContextMenuStrip = menu,
                Visible = true
            };

            _trayIcon.MouseDown += OnTrayMouseDown;

            _lastDarkTheme = ThemeHelper.IsDarkTaskbar();
            UpdateTrayVisuals();

            _syncTimer = new System.Windows.Forms.Timer { Interval = 450 };
            _syncTimer.Tick += (s, e) => UpdateTrayVisuals();
            _syncTimer.Start();
        }

        private void OnTrayMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;

            // Alt+Click opens Sound Settings (like Option+Click on macOS)
            if ((Control.ModifierKeys & Keys.Alt) == Keys.Alt)
            {
                try { System.Diagnostics.Process.Start("ms-settings:sound"); } catch { }
                return;
            }

            if (_popup.Visible)
            {
                _suppressNextTrayOpen = false;
                _popup.Hide();
                return;
            }

            // If this click just deactivated/hid the open popup on the tray icon, keep it hidden
            if (_suppressNextTrayOpen && (DateTime.UtcNow - _lastDeactivateTime).TotalMilliseconds < 600)
            {
                _suppressNextTrayOpen = false;
                return;
            }

            _suppressNextTrayOpen = false;
            _popup.ShowAtCursor(GetTrayIconCenter());
        }

        private void UpdateTrayVisuals()
        {
            float vol = CoreAudio.GetVolume();
            bool muted = CoreAudio.GetMute();
            bool dark = ThemeHelper.IsDarkTaskbar();
            _popup.SyncCachedState(vol, muted, dark);

            int pct = (int)Math.Round(vol * 100);
            _trayIcon.Text = muted ? "Volume: Muted" : string.Format("Volume: {0}%", pct);
            _muteMenuItem.Text = muted ? "Unmute" : "Mute";

            int bucket = muted ? -1 : (vol <= 0.005f ? 0 : (vol < 0.34f ? 1 : (vol < 0.67f ? 2 : 3)));
            if (bucket != _lastIconBucket || dark != _lastDarkTheme)
            {
                _lastIconBucket = bucket;
                _lastDarkTheme = dark;
                Icon oldIcon = _trayIcon.Icon;
                _trayIcon.Icon = ThemeHelper.CreateVolumeIcon(vol, muted, dark);
                if (oldIcon != null) oldIcon.Dispose();
            }
        }

        private bool IsStartupEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(StartupRegKey, false))
                {
                    return key != null && key.GetValue(StartupValueName) != null;
                }
            }
            catch { return false; }
        }

        private void ToggleStartup(object sender, EventArgs e)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(StartupRegKey, true))
                {
                    if (key == null) return;
                    if (IsStartupEnabled())
                    {
                        key.DeleteValue(StartupValueName, false);
                        _startupMenuItem.Checked = false;
                    }
                    else
                    {
                        key.SetValue(StartupValueName, "\"" + Application.ExecutablePath + "\"");
                        _startupMenuItem.Checked = true;
                    }
                }
            }
            catch { }
        }

        private void ExitApplication()
        {
            _syncTimer.Stop();
            _popup.Close();
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            Application.Exit();
        }
    }
}
