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

namespace MacVolumeMinimal
{
    static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main()
        {
            bool created;
            using (new Mutex(true, "MacVolumeMinimal_SingleInstance", out created))
            {
                if (!created) return;
                try { SetProcessDPIAware(); } catch { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayApp());
            }
        }
    }

    internal struct DeviceInfo { public string Id, Name; public bool IsDefault; }

    internal static class Audio
    {
        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant pv);
        [StructLayout(LayoutKind.Sequential)] struct PropKey { public Guid g; public uint p; }
        [StructLayout(LayoutKind.Sequential)] struct PropVariant { public ushort vt, r1, r2, r3; public IntPtr p1, p2; }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }
        [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")] class PolicyConfigClient { }

        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            int EnumAudioEndpoints(int flow, int state, out IMMDeviceCollection col);
            int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice dev);
        }

        [Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceCollection { int GetCount(out uint n); int Item(uint i, out IMMDevice dev); }

        [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            int Activate(ref Guid iid, uint clsCtx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
            int OpenPropertyStore(uint access, out IPropertyStore props);
            int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }

        [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            int GetCount(out uint c); int GetAt(uint i, out PropKey k);
            int GetValue(ref PropKey k, out PropVariant pv);
        }

        [Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            int _1(IntPtr a); int _2(IntPtr a); int _3(out uint a); int _4(float a, ref Guid b);
            int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
            int _5(out float a);
            int GetMasterVolumeLevelScalar(out float level);
            int _6(uint a, float b, ref Guid c); int _7(uint a, float b, ref Guid c);
            int _8(uint a, out float b); int _9(uint a, out float b);
            int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
            int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }

        [Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPolicyConfig
        {
            int _1(string a, IntPtr b); int _2(string a, bool b, IntPtr c); int _3(string a);
            int _4(string a, IntPtr b, IntPtr c); int _5(string a, bool b, IntPtr c, IntPtr d);
            int _6(string a, IntPtr b); int _7(string a, IntPtr b); int _8(string a, IntPtr b);
            int _9(string a, ref PropKey b, out PropVariant c); int _10(string a, ref PropKey b, ref PropVariant c);
            int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
        }

        static readonly PropKey FriendlyNameKey = new PropKey { g = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), p = 14 };

        static IAudioEndpointVolume Endpoint()
        {
            IMMDeviceEnumerator en = null; IMMDevice dev = null;
            try
            {
                en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                if (en.GetDefaultAudioEndpoint(0, 1, out dev) != 0 || dev == null) return null;
                Guid iid = typeof(IAudioEndpointVolume).GUID;
                object o;
                return dev.Activate(ref iid, 23, IntPtr.Zero, out o) == 0 ? (IAudioEndpointVolume)o : null;
            }
            catch { return null; }
            finally { if (dev != null) Marshal.ReleaseComObject(dev); if (en != null) Marshal.ReleaseComObject(en); }
        }

        public static float GetVolume()
        {
            var v = Endpoint(); if (v == null) return 0f;
            try { float l; v.GetMasterVolumeLevelScalar(out l); return Math.Max(0f, Math.Min(1f, l)); }
            catch { return 0f; } finally { Marshal.ReleaseComObject(v); }
        }

        public static void SetVolume(float level)
        {
            level = Math.Max(0f, Math.Min(1f, level));
            var v = Endpoint(); if (v == null) return;
            try
            {
                Guid ctx = Guid.Empty;
                v.SetMasterVolumeLevelScalar(level, ref ctx);
                bool m; v.GetMute(out m);
                if (level > 0.001f && m) v.SetMute(false, ref ctx);
            }
            catch { } finally { Marshal.ReleaseComObject(v); }
        }

        public static bool GetMute()
        {
            var v = Endpoint(); if (v == null) return false;
            try { bool m; v.GetMute(out m); return m; }
            catch { return false; } finally { Marshal.ReleaseComObject(v); }
        }

        public static void SetMute(bool mute)
        {
            var v = Endpoint(); if (v == null) return;
            try { Guid ctx = Guid.Empty; v.SetMute(mute, ref ctx); }
            catch { } finally { Marshal.ReleaseComObject(v); }
        }

        public static List<DeviceInfo> GetDevices()
        {
            var list = new List<DeviceInfo>();
            IMMDeviceEnumerator en = null; IMMDevice def = null; IMMDeviceCollection col = null;
            try
            {
                en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                string defId = null;
                if (en.GetDefaultAudioEndpoint(0, 1, out def) == 0 && def != null) def.GetId(out defId);
                if (en.EnumAudioEndpoints(0, 1, out col) == 0 && col != null)
                {
                    uint count; col.GetCount(out count);
                    for (uint i = 0; i < count; i++)
                    {
                        IMMDevice d = null; IPropertyStore st = null;
                        try
                        {
                            if (col.Item(i, out d) != 0 || d == null) continue;
                            string id; d.GetId(out id);
                            string name = id;
                            if (d.OpenPropertyStore(0, out st) == 0 && st != null)
                            {
                                var k = FriendlyNameKey; PropVariant pv;
                                if (st.GetValue(ref k, out pv) == 0)
                                {
                                    try { if (pv.vt == 31 && pv.p1 != IntPtr.Zero) name = Marshal.PtrToStringUni(pv.p1); }
                                    finally { PropVariantClear(ref pv); }
                                }
                            }
                            list.Add(new DeviceInfo { Id = id, Name = name, IsDefault = string.Equals(id, defId, StringComparison.OrdinalIgnoreCase) });
                        }
                        finally { if (st != null) Marshal.ReleaseComObject(st); if (d != null) Marshal.ReleaseComObject(d); }
                    }
                }
            }
            catch { }
            finally
            {
                if (col != null) Marshal.ReleaseComObject(col);
                if (def != null) Marshal.ReleaseComObject(def);
                if (en != null) Marshal.ReleaseComObject(en);
            }
            return list;
        }

        public static void SetDefaultDevice(string id)
        {
            IPolicyConfig p = null;
            try { p = (IPolicyConfig)new PolicyConfigClient(); p.SetDefaultEndpoint(id, 0); p.SetDefaultEndpoint(id, 1); p.SetDefaultEndpoint(id, 2); }
            catch { } finally { if (p != null) Marshal.ReleaseComObject(p); }
        }
    }

    internal static class PopSound
    {
        static readonly byte[] Wav = GeneratePopWav();
        static byte[] GeneratePopWav()
        {
            const int sr = 44100; int n = (int)(sr * 0.042), data = n * 2;
            using (var ms = new MemoryStream(44 + data))
            using (var bw = new BinaryWriter(ms))
            {
                bw.Write(System.Text.Encoding.ASCII.GetBytes("RIFF")); bw.Write(36 + data);
                bw.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt ")); bw.Write(16);
                bw.Write((short)1); bw.Write((short)1); bw.Write(sr); bw.Write(sr * 2); bw.Write((short)2); bw.Write((short)16);
                bw.Write(System.Text.Encoding.ASCII.GetBytes("data")); bw.Write(data);
                double phase = 0;
                for (int i = 0; i < n; i++)
                {
                    double t = (double)i / sr;
                    double env = Math.Sin(Math.Min(1.0, t / 0.004) * Math.PI * 0.5) * Math.Exp(-t * 95.0);
                    phase += 2.0 * Math.PI * (460.0 + 260.0 * Math.Exp(-t * 80.0)) / sr;
                    bw.Write((short)Math.Max(short.MinValue, Math.Min(short.MaxValue, Math.Sin(phase) * env * 0.32 * 32767.0)));
                }
                return ms.ToArray();
            }
        }
        public static void Play()
        {
            if ((Control.ModifierKeys & Keys.Shift) == Keys.Shift) return;
            try { new SoundPlayer(new MemoryStream(Wav, false)).Play(); } catch { }
        }
    }

    internal static class WinTheme
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Auto)] static extern IntPtr LoadLibraryEx(string f, IntPtr h, uint fl);
        [DllImport("kernel32.dll")] static extern bool FreeLibrary(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Auto)] static extern IntPtr LoadImage(IntPtr h, IntPtr id, uint t, int cx, int cy, uint fl);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

        public static bool IsDark()
        {
            try { using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")) return k == null || !(k.GetValue("SystemUsesLightTheme") is int) || (int)k.GetValue("SystemUsesLightTheme") == 0; }
            catch { return true; }
        }

        public static bool UseAccentBg()
        {
            try { using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")) return k != null && (k.GetValue("ColorPrevalence") is int) && (int)k.GetValue("ColorPrevalence") == 1 && IsDark(); }
            catch { return false; }
        }

        public static Color FlyoutBg(bool dark, Color accent, bool accentBg)
        {
            if (accentBg) return Color.FromArgb(14 + (int)(accent.R * 0.30), 14 + (int)(accent.G * 0.30), 14 + (int)(accent.B * 0.30));
            return dark ? Color.FromArgb(31, 31, 31) : Color.FromArgb(242, 242, 242);
        }

        public static Color Accent()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM"))
                {
                    object v = k != null ? k.GetValue("AccentColor") : null;
                    if (v is int) { uint c = unchecked((uint)(int)v); return Color.FromArgb((int)(c & 255), (int)((c >> 8) & 255), (int)((c >> 16) & 255)); }
                }
            }
            catch { }
            return Color.FromArgb(0, 120, 215);
        }

        public static Icon LoadTrayIcon(float vol, bool muted, bool dark)
        {
            int resId = muted ? 120 : (vol <= 0.005f ? 121 : (vol < 0.34f ? 122 : (vol < 0.67f ? 123 : 124)));
            Size s = SystemInformation.SmallIconSize;
            IntPtr mod = LoadLibraryEx(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "SndVolSSO.dll"), IntPtr.Zero, 2);
            if (mod == IntPtr.Zero) return SystemIcons.Application;
            try
            {
                IntPtr hi = LoadImage(mod, (IntPtr)resId, 1, Math.Max(16, s.Width), Math.Max(16, s.Height), 0);
                if (hi == IntPtr.Zero) return SystemIcons.Application;
                try
                {
                    if (dark) return (Icon)Icon.FromHandle(hi).Clone();
                    using (var ic = Icon.FromHandle(hi))
                    using (var bmp = ic.ToBitmap())
                    {
                        for (int y = 0; y < bmp.Height; y++)
                            for (int x = 0; x < bmp.Width; x++)
                            {
                                var c = bmp.GetPixel(x, y);
                                if (c.A > 0) bmp.SetPixel(x, y, Color.FromArgb(c.A, 24, 24, 24));
                            }
                        IntPtr hd = bmp.GetHicon();
                        try { return (Icon)Icon.FromHandle(hd).Clone(); } finally { DestroyIcon(hd); }
                    }
                }
                finally { DestroyIcon(hi); }
            }
            finally { FreeLibrary(mod); }
        }
    }

    internal class MenuRenderer : ToolStripProfessionalRenderer
    {
        readonly bool _dark; readonly Color _accent;
        public MenuRenderer(bool dark, Color accent) : base(new Colors(dark)) { _dark = dark; _accent = accent; RoundedEdges = false; }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            Color c = e.Item.Selected ? (_dark ? Color.FromArgb(58, 58, 58) : Color.FromArgb(222, 222, 222)) : (_dark ? Color.FromArgb(31, 31, 31) : Color.FromArgb(242, 242, 242));
            using (var b = new SolidBrush(c)) e.Graphics.FillRectangle(b, new Rectangle(Point.Empty, e.Item.Size));
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = !e.Item.Enabled ? Color.Gray : (_dark ? Color.White : Color.FromArgb(20, 20, 20));
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using (var p = new Pen(_dark ? Color.FromArgb(68, 68, 68) : Color.FromArgb(212, 212, 212)))
                e.Graphics.DrawLine(p, 10, e.Item.Height / 2, e.Item.Width - 10, e.Item.Height / 2);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = _dark ? Color.FromArgb(220, 220, 220) : Color.FromArgb(40, 40, 40);
            base.OnRenderArrow(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int cx = e.ImageRectangle.Left + e.ImageRectangle.Width / 2, cy = e.ImageRectangle.Top + e.ImageRectangle.Height / 2;
            using (var p = new Pen(_accent, 2f))
                e.Graphics.DrawLines(p, new[] { new Point(cx - 4, cy), new Point(cx - 1, cy + 3), new Point(cx + 5, cy - 4) });
        }

        class Colors : ProfessionalColorTable
        {
            readonly bool _d; public Colors(bool d) { _d = d; }
            public override Color ToolStripDropDownBackground { get { return _d ? Color.FromArgb(31, 31, 31) : Color.FromArgb(242, 242, 242); } }
            public override Color ImageMarginGradientBegin { get { return ToolStripDropDownBackground; } }
            public override Color ImageMarginGradientMiddle { get { return ToolStripDropDownBackground; } }
            public override Color ImageMarginGradientEnd { get { return ToolStripDropDownBackground; } }
            public override Color MenuBorder { get { return _d ? Color.FromArgb(58, 58, 58) : Color.FromArgb(204, 204, 204); } }
            public override Color MenuItemBorder { get { return Color.Transparent; } }
        }
    }

    internal class VolumeFlyout : Form
    {
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);

        float _vol; bool _muted, _drag, _hoverSlider, _hoverBtn, _menuOpen, _suppressMenuOpen, _dark, _accentBg; Color _accent;
        DateTime _lastShow = DateTime.MinValue, _lastPop = DateTime.MinValue, _lastMenuClose = DateTime.MinValue;
        const int BtnH = 24, TopY = 53, BotY = 167, ThumbW = 18, ThumbH = 8;
        public event Action Changed;

        public VolumeFlyout()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            DoubleBuffered = true;
            KeyPreview = true;
            Size = new Size(42, 183);
            _dark = WinTheme.IsDark(); _accent = WinTheme.Accent(); _accentBg = WinTheme.UseAccentBg();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { int off = 1; DwmSetWindowAttribute(Handle, 3, ref off, sizeof(int)); } catch { }
        }

        public void SyncState(float vol, bool muted, bool dark)
        {
            _vol = vol; _muted = muted; _dark = dark;
            if (Visible) Invalidate();
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; cp.ExStyle |= 0x88; return cp; }
        }

        public void ShowAt(Point anchor)
        {
            var scr = Screen.FromPoint(anchor); Rectangle w = scr.WorkingArea, f = scr.Bounds;
            int x = anchor.X - Width / 2, y = w.Bottom < f.Bottom ? w.Bottom - Height : (w.Top > f.Top ? w.Top : w.Bottom - Height);
            if (w.Right < f.Right) { x = w.Right - Width; y = anchor.Y - Height / 2; }
            else if (w.Left > f.Left) { x = w.Left; y = anchor.Y - Height / 2; }
            _lastShow = DateTime.UtcNow;
            Location = new Point(Math.Max(w.Left, Math.Min(w.Right - Width, x)), Math.Max(w.Top, Math.Min(w.Bottom - Height, y)));
            Invalidate(); Show(); Activate(); SetForegroundWindow(Handle);
            _accent = WinTheme.Accent(); _accentBg = WinTheme.UseAccentBg(); _vol = Audio.GetVolume(); _muted = Audio.GetMute();
            Invalidate();
        }

        void ShowDevices()
        {
            var devs = Audio.GetDevices(); if (devs.Count == 0) return;
            var menu = new ContextMenuStrip { Renderer = new MenuRenderer(_dark, _accent), Font = new Font("Segoe UI", 9.5f), ShowCheckMargin = false, Padding = new Padding(1, 3, 1, 3) };
            foreach (var d in devs)
            {
                var dev = d;
                var it = new ToolStripMenuItem(dev.Name) { Checked = dev.IsDefault, Padding = new Padding(2, 4, 10, 4) };
                it.Click += (s, e) => { Audio.SetDefaultDevice(dev.Id); _vol = Audio.GetVolume(); _muted = Audio.GetMute(); Invalidate(); if (Changed != null) Changed(); };
                menu.Items.Add(it);
            }
            _menuOpen = true;
            menu.Closed += (s, e) =>
            {
                _menuOpen = false;
                Point pt = PointToClient(Cursor.Position);
                bool insideFlyout = ClientRectangle.Contains(pt);
                _suppressMenuOpen = insideFlyout && pt.Y <= BtnH;
                _lastMenuClose = DateTime.UtcNow;
                if (!Visible) return;
                if (!insideFlyout && (e.CloseReason == ToolStripDropDownCloseReason.AppFocusChange || e.CloseReason == ToolStripDropDownCloseReason.AppClicked))
                {
                    _drag = _hoverSlider = _hoverBtn = false;
                    Hide();
                    return;
                }
                Activate();
                Invalidate();
            };
            Size ps = menu.GetPreferredSize(Size.Empty); Rectangle w = Screen.FromControl(this).WorkingArea;
            int mx = Math.Max(w.Left + 2, Math.Min(w.Right - ps.Width - 2, Left + Width / 2 - ps.Width / 2));
            int my = Top - ps.Height - 2; if (my < w.Top + 2) my = Top + BtnH;
            menu.Show(new Point(mx, my));
        }

        void SetVol(float v, bool pop)
        {
            _vol = Math.Max(0f, Math.Min(1f, v)); _muted = _vol <= 0.002f;
            Audio.SetVolume(_vol); if (_muted) Audio.SetMute(true);
            Invalidate(); if (Changed != null) Changed();
            if (pop && !_muted && (DateTime.UtcNow - _lastPop).TotalMilliseconds > 80) { _lastPop = DateTime.UtcNow; PopSound.Play(); }
        }

        void SetFromY(int y, bool pop) { SetVol(1f - (Math.Max(TopY, Math.Min(BotY, y)) - TopY) / (float)(BotY - TopY), pop); }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (_menuOpen) return;
            if ((DateTime.UtcNow - _lastShow).TotalMilliseconds < 150) { Activate(); return; }
            _drag = _hoverSlider = _hoverBtn = false; Hide();
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hoverSlider = _hoverBtn = false; Invalidate(); }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); SetVol(_vol + (e.Delta > 0 ? 0.04f : -0.04f), true); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (_drag && e.Button == MouseButtons.Left) { _drag = false; Capture = false; SetFromY(e.Y, true); } }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); if (e.Button != MouseButtons.Left) return;
            if (e.Y <= BtnH)
            {
                if (_suppressMenuOpen && (DateTime.UtcNow - _lastMenuClose).TotalMilliseconds < 400) { _suppressMenuOpen = false; return; }
                _suppressMenuOpen = false;
                ShowDevices();
                return;
            }
            _drag = true; Capture = true; SetFromY(e.Y, false);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_drag) { SetFromY(e.Y, false); return; }
            bool b = e.Y <= BtnH, s = !b;
            if (b != _hoverBtn || s != _hoverSlider) { _hoverBtn = b; _hoverSlider = s; Cursor = b ? Cursors.Hand : Cursors.Default; Invalidate(); }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) Hide();
            else if (e.KeyCode == Keys.Up) SetVol(_vol + 0.05f, true);
            else if (e.KeyCode == Keys.Down) SetVol(_vol - 0.05f, true);
            else if (e.KeyCode == Keys.M) { _muted = !_muted; Audio.SetMute(_muted); Invalidate(); if (Changed != null) Changed(); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            Color bg = WinTheme.FlyoutBg(_dark, _accent, _accentBg);
            Color border = _accentBg ? Color.FromArgb(Math.Min(255, bg.R + 28), Math.Min(255, bg.G + 28), Math.Min(255, bg.B + 28)) : (_dark ? Color.FromArgb(58, 58, 58) : Color.FromArgb(204, 204, 204));
            Color fill = _muted ? (_dark ? Color.FromArgb(118, 118, 118) : Color.FromArgb(153, 153, 153)) : _accent;
            Color thumb = (_drag || _hoverSlider) ? (_dark ? Color.White : Color.FromArgb(23, 23, 23)) : fill;

            using (var b = new SolidBrush(bg)) g.FillRectangle(b, 0, 0, Width, Height);
            using (var p = new Pen(border)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);

            if (_hoverBtn || _menuOpen)
                using (var b = new SolidBrush(_dark ? Color.FromArgb(52, 52, 52) : Color.FromArgb(224, 224, 224)))
                    g.FillRectangle(b, 1, 1, Width - 2, BtnH - 1);
            using (var p = new Pen(_dark ? Color.FromArgb(48, 48, 48) : Color.FromArgb(218, 218, 218)))
                g.DrawLine(p, 6, BtnH, Width - 7, BtnH);

            int cx = Width / 2, cy = BtnH / 2;
            using (var p = new Pen(_dark ? Color.FromArgb(220, 220, 220) : Color.FromArgb(40, 40, 40), 1.35f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            { g.DrawLine(p, cx - 4, cy + 2, cx, cy - 2); g.DrawLine(p, cx, cy - 2, cx + 4, cy + 2); }

            using (var f = new Font("Segoe UI", 10f))
            using (var b = new SolidBrush(_dark ? (_muted ? Color.Gray : Color.White) : (_muted ? Color.Gray : Color.FromArgb(20, 20, 20))))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString((_muted ? 0 : (int)Math.Round(_vol * 100)).ToString(), f, b, new RectangleF(0, BtnH + 1, Width, 23), sf);

            float dv = _muted ? 0f : _vol, ty = BotY - dv * (BotY - TopY);
            g.SmoothingMode = SmoothingMode.None;
            using (var p = new Pen(_dark ? Color.FromArgb(102, 102, 102) : Color.FromArgb(153, 153, 153), 2f)) g.DrawLine(p, cx, TopY, cx, BotY);
            if (dv > 0.005f) using (var p = new Pen(fill, 2f)) g.DrawLine(p, cx, BotY, cx, ty);

            g.SmoothingMode = SmoothingMode.AntiAlias;
            float rx = cx - ThumbW / 2f, ry = ty - ThumbH / 2f, d = ThumbH;
            using (var path = new GraphicsPath())
            using (var b = new SolidBrush(thumb))
            {
                path.AddArc(rx, ry, d, d, 180, 90); path.AddArc(rx + ThumbW - d, ry, d, d, 270, 90);
                path.AddArc(rx + ThumbW - d, ry + ThumbH - d, d, d, 0, 90); path.AddArc(rx, ry + ThumbH - d, d, d, 90, 90);
                path.CloseFigure(); g.FillPath(b, path);
            }
        }
    }

    internal class TrayApp : ApplicationContext
    {
        [StructLayout(LayoutKind.Sequential)] struct NOTIFYICONIDENTIFIER { public uint cbSize; public IntPtr hWnd; public uint uID; public Guid guid; }
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [DllImport("shell32.dll")] static extern int Shell_NotifyIconGetRect(ref NOTIFYICONIDENTIFIER id, out RECT rc);

        readonly NotifyIcon _tray; readonly VolumeFlyout _flyout; readonly System.Windows.Forms.Timer _timer;
        readonly ToolStripMenuItem _muteItem, _startItem;
        int _lastBucket = -999; bool _lastDark, _suppressOpen; DateTime _lastDeact = DateTime.MinValue;

        public TrayApp()
        {
            _flyout = new VolumeFlyout();
            _flyout.Changed += RefreshIcon;
            _flyout.Deactivate += (s, e) => { _lastDeact = DateTime.UtcNow; var rc = IconRect(); if (!rc.IsEmpty) { rc.Inflate(4, 4); _suppressOpen = rc.Contains(Cursor.Position); } else _suppressOpen = true; };

            var menu = new ContextMenuStrip { Font = new Font("Segoe UI", 9.5f), ShowCheckMargin = false, Padding = new Padding(1, 4, 1, 4) };
            var devsItem = new ToolStripMenuItem("Playback Device");
            devsItem.DropDownOpening += (s, e) =>
            {
                devsItem.DropDown.Renderer = new MenuRenderer(WinTheme.IsDark(), WinTheme.Accent());
                devsItem.DropDown.Font = menu.Font; devsItem.DropDownItems.Clear();
                foreach (var d in Audio.GetDevices())
                {
                    var dev = d;
                    var it = new ToolStripMenuItem(dev.Name) { Checked = dev.IsDefault, Padding = new Padding(2, 4, 10, 4) };
                    it.Click += (s2, e2) => { Audio.SetDefaultDevice(dev.Id); RefreshIcon(); };
                    devsItem.DropDownItems.Add(it);
                }
            };

            _muteItem = new ToolStripMenuItem("Mute", null, (s, e) => { Audio.SetMute(!Audio.GetMute()); RefreshIcon(); });
            _startItem = new ToolStripMenuItem("Start with Windows", null, ToggleStartup) { Checked = IsStartup() };
            menu.Items.AddRange(new ToolStripItem[]
            {
                devsItem, new ToolStripSeparator(), _muteItem, new ToolStripSeparator(),
                new ToolStripMenuItem("Sound Settings...", null, (s, e) => { try { System.Diagnostics.Process.Start("ms-settings:sound"); } catch { } }),
                new ToolStripMenuItem("Volume Mixer...", null, (s, e) => { try { System.Diagnostics.Process.Start("sndvol.exe"); } catch { } }),
                new ToolStripSeparator(), _startItem, new ToolStripSeparator(),
                new ToolStripMenuItem("Exit", null, (s, e) => { _timer.Stop(); _flyout.Close(); _tray.Visible = false; _tray.Dispose(); Application.Exit(); })
            });
            menu.Opening += (s, e) =>
            {
                menu.Renderer = new MenuRenderer(WinTheme.IsDark(), WinTheme.Accent());
                foreach (ToolStripItem it in menu.Items) if (it is ToolStripMenuItem) it.Padding = new Padding(2, 4, 12, 4);
            };

            _tray = new NotifyIcon { ContextMenuStrip = menu, Visible = true };
            _tray.MouseDown += (s, e) =>
            {
                if (e.Button != MouseButtons.Left) return;
                if (_flyout.Visible) { _suppressOpen = false; _flyout.Hide(); return; }
                if (_suppressOpen && (DateTime.UtcNow - _lastDeact).TotalMilliseconds < 600) { _suppressOpen = false; return; }
                _suppressOpen = false;
                var rc = IconRect();
                _flyout.ShowAt(rc.IsEmpty ? Cursor.Position : new Point((rc.Left + rc.Right) / 2, (rc.Top + rc.Bottom) / 2));
            };

            _lastDark = WinTheme.IsDark(); RefreshIcon();
            _timer = new System.Windows.Forms.Timer { Interval = 450 };
            _timer.Tick += (s, e) => RefreshIcon();
            _timer.Start();
        }

        Rectangle IconRect()
        {
            try
            {
                var f = BindingFlags.NonPublic | BindingFlags.Instance;
                var w = typeof(NotifyIcon).GetField("window", f).GetValue(_tray) as NativeWindow;
                int id = (int)typeof(NotifyIcon).GetField("id", f).GetValue(_tray);
                if (w != null && w.Handle != IntPtr.Zero)
                {
                    var ni = new NOTIFYICONIDENTIFIER { cbSize = (uint)Marshal.SizeOf(typeof(NOTIFYICONIDENTIFIER)), hWnd = w.Handle, uID = (uint)id };
                    RECT r;
                    if (Shell_NotifyIconGetRect(ref ni, out r) == 0 && r.R > r.L && r.B > r.T) return Rectangle.FromLTRB(r.L, r.T, r.R, r.B);
                }
            }
            catch { }
            return Rectangle.Empty;
        }

        void RefreshIcon()
        {
            float vol = Audio.GetVolume(); bool muted = Audio.GetMute(), dark = WinTheme.IsDark();
            _flyout.SyncState(vol, muted, dark);
            _tray.Text = muted ? "Volume: Muted" : "Volume: " + (int)Math.Round(vol * 100) + "%";
            _muteItem.Text = muted ? "Unmute" : "Mute";
            int bucket = muted ? -1 : (vol <= 0.005f ? 0 : (vol < 0.34f ? 1 : (vol < 0.67f ? 2 : 3)));
            if (bucket != _lastBucket || dark != _lastDark)
            {
                _lastBucket = bucket; _lastDark = dark;
                var old = _tray.Icon; _tray.Icon = WinTheme.LoadTrayIcon(vol, muted, dark); if (old != null) old.Dispose();
            }
        }

        bool IsStartup()
        {
            try { using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run")) return k != null && k.GetValue("MacVolumeMinimal") != null; }
            catch { return false; }
        }

        void ToggleStartup(object s, EventArgs e)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (IsStartup()) { k.DeleteValue("MacVolumeMinimal", false); _startItem.Checked = false; }
                    else { k.SetValue("MacVolumeMinimal", "\"" + Application.ExecutablePath + "\""); _startItem.Checked = true; }
                }
            }
            catch { }
        }
    }
}
