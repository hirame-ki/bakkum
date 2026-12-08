// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 화면 캡처 엔진: 단축키를 누른 그 순간의 모든 화면을 그림으로 얼리고, 그때 떠 있던 창과 창 안의 칸 자리를 모은다.
// 고르는 동안 화면이 바뀌어도(메뉴가 닫혀도) 누른 순간 그대로 찍힌다.
// 좌표는 모두 실제 픽셀(배율을 거치지 않은 화면 좌표, 모니터 여럿을 한 판으로 본 것)이다.
// 근거: Microsoft Learn의 Capturing an Image(GDI BitBlt), EnumWindows·EnumChildWindows, DWMWA_EXTENDED_FRAME_BOUNDS·DWMWA_CLOAKED.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Box = System.Drawing.Rectangle;

namespace Bakkum
{
    /// 모니터 하나: 실제 픽셀 범위, 창을 놓을 WPF 좌표 범위, 얼린 그림
    sealed class CaptureScreen
    {
        public string Device = "";
        public Box Real;
        public Rect Dip;
        public bool Primary;
        /// 얼린 그림(파랑·초록·빨강·빈칸 순서, 위쪽 줄부터). 크기는 Real과 같다.
        public byte[] Pixels;
        BitmapSource image;

        /// 화면에 깔아 보여 줄 그림(투명 값은 쓰지 않는다)
        public BitmapSource Image
        {
            get
            {
                if (image == null)
                {
                    image = BitmapSource.Create(Real.Width, Real.Height, 96, 96, PixelFormats.Bgr32, null, Pixels, Real.Width * 4);
                    image.Freeze();
                }
                return image;
            }
        }

        /// 실제 픽셀 → 이 모니터 창 안의 WPF 좌표
        public Point ToDip(Point p)
        {
            return new Point((p.X - Real.X) * Dip.Width / Real.Width, (p.Y - Real.Y) * Dip.Height / Real.Height);
        }

        public Rect ToDip(Rect r)
        {
            Point a = ToDip(r.TopLeft), b = ToDip(r.BottomRight);
            return new Rect(a, b);
        }

        /// 이 모니터의 WPF 좌표 한 칸이 실제 픽셀 몇 칸인지
        public double Scale
        {
            get { return Dip.Width > 0 ? Real.Width / Dip.Width : 1; }
        }
    }

    /// 찍을 때 떠 있던 창 하나(또는 창 안의 칸)
    sealed class CaptureWin
    {
        public IntPtr Hwnd;
        /// 화면에서 보이는 범위(맨 위 창은 그림자를 뺀 테두리, 칸은 감싸는 창 안으로 자른 범위)
        public Box Real;
        /// GetWindowRect 그대로(UI 자동화 좌표를 맞출 때 쓴다)
        public Box Raw;
        public string Class = "";
        public string Title = "";
        public int Pid;
        /// 바탕 화면(Progman·WorkerW): 창 자리는 쓰지 않고 바탕 화면 아이콘만 찾는다
        public bool Desktop;
        public CaptureWin Parent;
        /// 안에 든 칸(위에 있는 것부터)
        public readonly List<CaptureWin> Kids = new List<CaptureWin>();
    }

    /// 찾은 자리 하나와 그 자리를 찾은 곳
    struct CapturePart
    {
        public Box Real;
        /// window(맨 위 창) · child(창 안 칸) · ui(UI 자동화) · screen(모니터)
        public string Kind;

        public CapturePart(Box real, string kind)
        {
            Real = real;
            Kind = kind;
        }
    }

    /// 얼린 화면 전체: 모니터들 + 그때의 창들
    sealed class CaptureDesk
    {
        public readonly List<CaptureScreen> Screens = new List<CaptureScreen>();
        /// 맨 위 창들(위에 있는 것부터)
        public readonly List<CaptureWin> Windows = new List<CaptureWin>();
        /// 모든 모니터를 감싸는 범위
        public Box Bounds;
        /// 얼린 순간 마우스 자리
        public Point Cursor;
        public DateTime Time = DateTime.Now;

        // ── 얼리기 ──

        [StructLayout(LayoutKind.Sequential)] struct Edges { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct PointXY { public int X, Y; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct MonitorInfoEx
        {
            public int Size;
            public Edges Monitor, Work;
            public int Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BitmapHeader
        {
            public int Size, Width, Height;
            public short Planes, BitCount;
            public int Compression, SizeImage, XPels, YPels, ClrUsed, ClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct CursorData
        {
            public int Size, Flags;
            public IntPtr Cursor;
            public int X, Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct IconData
        {
            [MarshalAs(UnmanagedType.Bool)] public bool IsIcon;
            public int HotX, HotY;
            public IntPtr Mask, Color;
        }

        delegate bool MonitorProc(IntPtr monitor, IntPtr hdc, ref Edges rect, IntPtr data);
        delegate bool WindowProc(IntPtr hwnd, IntPtr data);

        [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorProc proc, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out PointXY p);
        [DllImport("user32.dll")] static extern bool GetWindowDisplayAffinity(IntPtr hwnd, out uint affinity);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapHeader info, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dest, int x, int y, int w, int h, IntPtr source, int sx, int sy, uint op);
        [DllImport("gdi32.dll")] static extern bool GdiFlush();
        [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CursorData info);
        [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr icon, out IconData info);
        [DllImport("user32.dll")] static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr icon, int w, int h, uint step, IntPtr brush, uint flags);
        [DllImport("user32.dll")] static extern bool EnumWindows(WindowProc proc, IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, WindowProc proc, IntPtr data);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out Edges r);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] static extern bool GetLayeredWindowAttributes(IntPtr hwnd, out uint key, out byte alpha, out uint flags);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int InternalGetWindowText(IntPtr hwnd, StringBuilder text, int max);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out Edges value, int size);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);

        const uint SrcCopy = 0x00CC0020, CaptureBlt = 0x40000000;
        /// 창 하나에서 모을 칸의 가장 큰 수(아주 큰 프로그램에서 오래 걸리지 않게)
        const int MostKids = 4000;

        /// 지금 모든 화면을 얼린다. cursor면 마우스 포인터도 그려 넣는다. hide: 모으지 않을 창(이 프로그램의 떠 있는 막대 등).
        public static CaptureDesk Grab(bool cursor, ICollection<IntPtr> hide)
        {
            var desk = new CaptureDesk();
            // WPF 창 좌표(배율이 다른 모니터는 윈도우가 늘여 보여 준다)는 이 스레드의 원래 방식으로 읽는다.
            var forms = System.Windows.Forms.Screen.AllScreens;
            double s = MenuWindow.DpiScale();
            IntPtr old = ScreenArea.UseRealPixels();
            try
            {
                PointXY cp;
                GetCursorPos(out cp);
                desk.Cursor = new Point(cp.X, cp.Y);
                var found = new List<CaptureScreen>();
                MonitorProc proc = delegate (IntPtr monitor, IntPtr hdc, ref Edges rect, IntPtr data)
                {
                    var info = new MonitorInfoEx { Size = Marshal.SizeOf(typeof(MonitorInfoEx)) };
                    if (!GetMonitorInfo(monitor, ref info)) return true;
                    var sc = new CaptureScreen
                    {
                        Device = info.Device ?? "",
                        Real = new Box(info.Monitor.Left, info.Monitor.Top, info.Monitor.Right - info.Monitor.Left, info.Monitor.Bottom - info.Monitor.Top),
                        Primary = (info.Flags & 1) != 0
                    };
                    if (sc.Real.Width > 0 && sc.Real.Height > 0) found.Add(sc);
                    return true;
                };
                EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, proc, IntPtr.Zero);
                GC.KeepAlive(proc);
                if (found.Count == 0) throw new UserFacingException("화면을 찾지 못했어요.");
                foreach (var sc in found)
                {
                    sc.Dip = DipFor(sc, forms, s);
                    sc.Pixels = Shoot(sc.Real, cursor);
                    desk.Screens.Add(sc);
                }
                desk.Bounds = Union(desk.Screens.Select(x => x.Real));
                CollectWindows(desk, hide);
            }
            finally
            {
                ScreenArea.Back(old);
            }
            return desk;
        }

        /// 지금의 모니터 배치만(그림 없이): 실제 픽셀 범위와 창 좌표 범위
        internal static List<CaptureScreen> Layout()
        {
            var found = new List<CaptureScreen>();
            var forms = System.Windows.Forms.Screen.AllScreens;
            double s = MenuWindow.DpiScale();
            IntPtr old = ScreenArea.UseRealPixels();
            try
            {
                MonitorProc proc = delegate (IntPtr monitor, IntPtr hdc, ref Edges rect, IntPtr data)
                {
                    var info = new MonitorInfoEx { Size = Marshal.SizeOf(typeof(MonitorInfoEx)) };
                    if (!GetMonitorInfo(monitor, ref info)) return true;
                    var sc = new CaptureScreen
                    {
                        Device = info.Device ?? "",
                        Real = new Box(info.Monitor.Left, info.Monitor.Top, info.Monitor.Right - info.Monitor.Left, info.Monitor.Bottom - info.Monitor.Top),
                        Primary = (info.Flags & 1) != 0
                    };
                    if (sc.Real.Width > 0 && sc.Real.Height > 0) found.Add(sc);
                    return true;
                };
                EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, proc, IntPtr.Zero);
                GC.KeepAlive(proc);
            }
            finally
            {
                ScreenArea.Back(old);
            }
            foreach (var sc in found) sc.Dip = DipFor(sc, forms, s);
            return found;
        }

        /// 모니터의 창 좌표 범위.
        /// 모니터별 배율로 돌 때: 실제 픽셀을 그 모니터의 배율로 나눈 값(그 모니터에 뜬 창의 Left·Top이 바로 이 값이다).
        /// 주 화면 배율 하나로 돌 때: 이 프로세스가 보는 범위(배율이 다른 모니터는 윈도우가 늘여 보여 준다)를 주 화면 배율로 나눈 값.
        static Rect DipFor(CaptureScreen sc, System.Windows.Forms.Screen[] forms, double s)
        {
            if (DpiMode.PerMonitor) return Bakkum.Dpi.ToDip(sc.Real, Bakkum.Dpi.At(sc.Real));
            var f = forms.FirstOrDefault(x => string.Equals(x.DeviceName, sc.Device, StringComparison.OrdinalIgnoreCase));
            var b = f != null ? f.Bounds : sc.Real;
            return new Rect(b.Left / s, b.Top / s, b.Width / s, b.Height / s);
        }

        /// 실제 픽셀의 한 곳이 창 좌표로 어디인지. 그 곳의 가운데가 있는 모니터로 셈하고, 그 모니터의 배율과 범위(창 좌표)도 알려 준다.
        internal static Rect DipOf(Box real, out double scale, out Rect screenDip)
        {
            var screens = Layout();
            scale = MenuWindow.DpiScale();
            screenDip = Dpi.PrimaryWorkArea;
            if (screens.Count == 0) return new Rect(real.X / scale, real.Y / scale, real.Width / scale, real.Height / scale);
            double cx = real.X + real.Width / 2.0, cy = real.Y + real.Height / 2.0;
            CaptureScreen at = null;
            double best = double.MaxValue;
            foreach (var sc in screens)
            {
                double dx = Math.Max(Math.Max(sc.Real.Left - cx, 0), cx - (sc.Real.Right - 1)), dy = Math.Max(Math.Max(sc.Real.Top - cy, 0), cy - (sc.Real.Bottom - 1));
                double d = dx * dx + dy * dy;
                if (d < best)
                {
                    best = d;
                    at = sc;
                }
            }
            scale = at.Scale;
            screenDip = at.Dip;
            Rect local = at.ToDip(new Rect(real.X, real.Y, real.Width, real.Height));
            return new Rect(at.Dip.X + local.X, at.Dip.Y + local.Y, local.Width, local.Height);
        }

        /// 지금 화면의 한 곳을 읽는다(스크롤 캡처가 내려 가며 되풀이해 부른다). 마우스 포인터는 넣지 않는다.
        internal static ScrollFrame GrabFrame(Box r)
        {
            IntPtr old = ScreenArea.UseRealPixels();
            try
            {
                return ScrollFrame.FromBgra(r.Width, r.Height, Shoot(r, false));
            }
            finally
            {
                ScreenArea.Back(old);
            }
        }

        /// 실제 화면의 한 곳을 찍는다(실제 픽셀 스레드에서 부른다)
        static byte[] Shoot(Box r, bool cursor)
        {
            IntPtr screen = GetDC(IntPtr.Zero);
            if (screen == IntPtr.Zero) throw new UserFacingException("화면을 읽을 수 없어요.");
            IntPtr memory = IntPtr.Zero, bitmap = IntPtr.Zero, oldBitmap = IntPtr.Zero;
            try
            {
                memory = CreateCompatibleDC(screen);
                var head = new BitmapHeader { Size = Marshal.SizeOf(typeof(BitmapHeader)), Width = r.Width, Height = -r.Height, Planes = 1, BitCount = 32 };
                IntPtr bits;
                bitmap = CreateDIBSection(screen, ref head, 0, out bits, IntPtr.Zero, 0);
                if (bitmap == IntPtr.Zero) throw new UserFacingException("캡처할 메모리가 모자라요. 다른 프로그램을 닫고 다시 해 주세요.");
                oldBitmap = SelectObject(memory, bitmap);
                // 잠금 화면·관리자 확인 창처럼 읽을 수 없는 화면이면 검게 남는다
                BitBlt(memory, 0, 0, r.Width, r.Height, screen, r.X, r.Y, SrcCopy | CaptureBlt);
                if (cursor) DrawCursor(memory, r);
                GdiFlush();
                var data = new byte[(long)r.Width * r.Height * 4];
                Marshal.Copy(bits, data, 0, data.Length);
                return data;
            }
            finally
            {
                if (memory != IntPtr.Zero)
                {
                    if (oldBitmap != IntPtr.Zero) SelectObject(memory, oldBitmap);
                    DeleteDC(memory);
                }
                if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
                ReleaseDC(IntPtr.Zero, screen);
            }
        }

        static void DrawCursor(IntPtr dc, Box r)
        {
            var info = new CursorData { Size = Marshal.SizeOf(typeof(CursorData)) };
            if (!GetCursorInfo(ref info) || (info.Flags & 1) == 0 || info.Cursor == IntPtr.Zero) return;
            IconData icon;
            if (!GetIconInfo(info.Cursor, out icon)) return;
            if (icon.Mask != IntPtr.Zero) DeleteObject(icon.Mask);
            if (icon.Color != IntPtr.Zero) DeleteObject(icon.Color);
            DrawIconEx(dc, info.X - icon.HotX - r.X, info.Y - icon.HotY - r.Y, info.Cursor, 0, 0, 0, IntPtr.Zero, 3);
        }

        static void CollectWindows(CaptureDesk desk, ICollection<IntPtr> hide)
        {
            var tops = new List<IntPtr>();
            WindowProc proc = delegate (IntPtr h, IntPtr data)
            {
                tops.Add(h);
                return true;
            };
            EnumWindows(proc, IntPtr.Zero);
            GC.KeepAlive(proc);
            foreach (IntPtr h in tops)
            {
                if (hide != null && hide.Contains(h)) continue;
                if (!Shown(h, true)) continue;
                // 캡처에서 뺀 창(고정한 그림의 도구 막대·스크롤 캡처 막대 등)은 찍힌 그림에 없으니 창으로도 잡지 않는다
                if (HiddenFromCapture(h)) continue;
                Edges e;
                if (DwmGetWindowAttribute(h, 9, out e, Marshal.SizeOf(typeof(Edges))) != 0 && !GetWindowRect(h, out e)) continue;
                var real = new Box(e.Left, e.Top, e.Right - e.Left, e.Bottom - e.Top);
                // 화면에 고정한 그림: 창에는 그림자 자리가 둘러 있으니 그림만 창으로 잡는다(다시 찍으면 그 그림 그대로)
                Box? pinned = CapturePin.PictureOf(h, real);
                if (pinned != null) real = pinned.Value;
                Edges raw;
                if (!GetWindowRect(h, out raw)) raw = e;
                var w = new CaptureWin
                {
                    Hwnd = h,
                    Real = Box.Intersect(real, desk.Bounds),
                    Raw = new Box(raw.Left, raw.Top, raw.Right - raw.Left, raw.Bottom - raw.Top),
                    Class = ClassOf(h)
                };
                if (w.Real.Width <= 0 || w.Real.Height <= 0) continue;
                w.Desktop = w.Class == "Progman" || w.Class == "WorkerW";
                w.Title = TitleOf(h);
                int pid;
                GetWindowThreadProcessId(h, out pid);
                w.Pid = pid;
                CollectKids(w);
                // 바탕 화면 창은 아이콘이 든 칸이 있을 때만 쓴다(빈 WorkerW는 모니터 전체를 덮는다)
                if (w.Desktop && w.Kids.Count == 0) continue;
                desk.Windows.Add(w);
            }
        }

        /// 캡처에서 빼 둔 창인지(WDA_EXCLUDEFROMCAPTURE)
        internal static bool HiddenFromCapture(IntPtr h)
        {
            uint a;
            return GetWindowDisplayAffinity(h, out a) && a == 0x11;
        }

        /// 보이는 창인지: 숨김·최소화·감춤(다른 가상 데스크톱 등)·클릭이 지나가는 투명 막·완전히 투명한 창은 뺀다
        static bool Shown(IntPtr h, bool top)
        {
            if (!IsWindowVisible(h)) return false;
            if (top)
            {
                if (IsIconic(h)) return false;
                int cloaked;
                if (DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) return false;
            }
            int ex = GetWindowLong(h, -20);
            bool layered = (ex & 0x00080000) != 0;
            if (layered && (ex & 0x00000020) != 0) return false;
            if (layered)
            {
                uint key, flags;
                byte alpha;
                if (GetLayeredWindowAttributes(h, out key, out alpha, out flags) && (flags & 2) != 0 && alpha == 0) return false;
            }
            return true;
        }

        static void CollectKids(CaptureWin top)
        {
            var all = new List<IntPtr>();
            WindowProc proc = delegate (IntPtr h, IntPtr data)
            {
                all.Add(h);
                return all.Count < MostKids;
            };
            EnumChildWindows(top.Hwnd, proc, IntPtr.Zero);
            GC.KeepAlive(proc);
            var map = new Dictionary<IntPtr, CaptureWin>();
            map[top.Hwnd] = top;
            foreach (IntPtr h in all)
            {
                if (!Shown(h, false)) continue;
                CaptureWin parent;
                if (!map.TryGetValue(GetAncestor(h, 1), out parent)) continue;
                Edges e;
                if (!GetWindowRect(h, out e)) continue;
                var raw = new Box(e.Left, e.Top, e.Right - e.Left, e.Bottom - e.Top);
                var real = Box.Intersect(raw, parent.Real);
                if (real.Width <= 0 || real.Height <= 0) continue;
                var w = new CaptureWin { Hwnd = h, Real = real, Raw = raw, Class = ClassOf(h), Pid = top.Pid, Parent = parent };
                parent.Kids.Add(w);
                map[h] = w;
            }
        }

        static string ClassOf(IntPtr h)
        {
            var sb = new StringBuilder(256);
            GetClassName(h, sb, sb.Capacity);
            return sb.ToString();
        }

        static string TitleOf(IntPtr h)
        {
            // 다른 프로그램에 메시지를 보내지 않는 방식(멈춘 프로그램에 걸리지 않는다)
            var sb = new StringBuilder(256);
            InternalGetWindowText(h, sb, sb.Capacity);
            return sb.ToString();
        }

        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);

        /// 지금 마우스 자리(실제 픽셀)
        public static Point CursorNow()
        {
            IntPtr old = ScreenArea.UseRealPixels();
            try
            {
                PointXY p;
                GetCursorPos(out p);
                return new Point(p.X, p.Y);
            }
            finally
            {
                ScreenArea.Back(old);
            }
        }

        /// 마우스를 옮긴다(실제 픽셀). 방향키로 한 픽셀씩 맞출 때 쓴다.
        public static void MoveCursor(Point p)
        {
            IntPtr old = ScreenArea.UseRealPixels();
            try { SetCursorPos((int)Math.Round(p.X), (int)Math.Round(p.Y)); }
            finally { ScreenArea.Back(old); }
        }

        /// 시험용: 그림 여러 장을 모니터로 둔 가짜 화면
        internal static CaptureDesk Fake(IList<Box> reals, IList<byte[]> pixels, double scale)
        {
            var desk = new CaptureDesk();
            for (int i = 0; i < reals.Count; i++)
            {
                Box r = reals[i];
                desk.Screens.Add(new CaptureScreen { Device = "TEST" + i, Real = r, Dip = new Rect(r.X / scale, r.Y / scale, r.Width / scale, r.Height / scale), Pixels = pixels[i], Primary = i == 0 });
            }
            desk.Bounds = Union(reals);
            return desk;
        }

        static Box Union(IEnumerable<Box> boxes)
        {
            Box u = Box.Empty;
            foreach (var b in boxes) u = u.IsEmpty ? b : Box.Union(u, b);
            return u;
        }

        // ── 찾기 ──

        public CaptureScreen ScreenAt(Point p)
        {
            foreach (var s in Screens)
            {
                if (p.X >= s.Real.Left && p.X < s.Real.Right && p.Y >= s.Real.Top && p.Y < s.Real.Bottom) return s;
            }
            // 모니터 사이 빈 곳이면 가장 가까운 모니터
            CaptureScreen best = Screens[0];
            double bestD = double.MaxValue;
            foreach (var s in Screens)
            {
                double dx = Math.Max(Math.Max(s.Real.Left - p.X, 0), p.X - (s.Real.Right - 1));
                double dy = Math.Max(Math.Max(s.Real.Top - p.Y, 0), p.Y - (s.Real.Bottom - 1));
                double d = dx * dx + dy * dy;
                if (d < bestD)
                {
                    bestD = d;
                    best = s;
                }
            }
            return best;
        }

        static bool Has(Box b, Point p)
        {
            return p.X >= b.Left && p.X < b.Right && p.Y >= b.Top && p.Y < b.Bottom;
        }

        /// p 아래 맨 위 창(바탕 화면 포함). 없으면 null.
        public CaptureWin TopAt(Point p)
        {
            foreach (var w in Windows)
            {
                if (Has(w.Real, p)) return w;
            }
            return null;
        }

        /// p를 덮는 창 → 칸 → 더 안쪽 칸의 차례(맨 위 창부터). 바탕 화면이면 아이콘 칸까지.
        public List<CaptureWin> PathAt(Point p)
        {
            var path = new List<CaptureWin>();
            var cur = TopAt(p);
            while (cur != null)
            {
                path.Add(cur);
                CaptureWin next = null;
                foreach (var k in cur.Kids)
                {
                    if (Has(k.Real, p))
                    {
                        next = k;
                        break;
                    }
                }
                cur = next;
            }
            return path;
        }

        /// p에서 고를 수 있는 자리들(작은 것부터). mode: smart(칸·창·모니터) · unit(칸·창) · window(창만).
        /// extra: UI 자동화로 더 찾은 자리(바깥쪽부터). 같은 자리·아주 작은 자리는 뺀다.
        public List<CapturePart> PartsAt(Point p, string mode, IList<Box> extra)
        {
            var parts = new List<CapturePart>();
            var path = PathAt(p);
            var screen = ScreenAt(p);
            if (mode != "window" && extra != null)
            {
                for (int i = extra.Count - 1; i >= 0; i--) parts.Add(new CapturePart(extra[i], "ui"));
            }
            for (int i = path.Count - 1; i >= 0; i--)
            {
                var w = path[i];
                if (w.Desktop) continue;
                bool top = w.Parent == null;
                if (mode == "window" && !top) continue;
                parts.Add(new CapturePart(w.Real, top ? "window" : "child"));
            }
            // 새 캡처는 휠로 모니터 전체까지 넓힐 수 있다. 다른 방식은 아무것도 없을 때(바탕 화면)만 모니터 전체.
            if (mode == "smart" || parts.Count == 0) parts.Add(new CapturePart(screen.Real, "screen"));
            return Tidy(parts, Bounds);
        }

        /// 화면 밖은 자르고, 아주 작거나 앞의 것과 거의 같은 자리는 뺀다. 작은 것부터 둔다.
        internal static List<CapturePart> Tidy(List<CapturePart> parts, Box bounds)
        {
            var clipped = new List<CapturePart>();
            foreach (var x in parts)
            {
                var r = Box.Intersect(x.Real, bounds);
                if (r.Width < 4 || r.Height < 4) continue;
                clipped.Add(new CapturePart(r, x.Kind));
            }
            // 넓이 차례(같으면 들어온 차례)
            var sorted = clipped.Select((x, i) => new { x, i }).OrderBy(a => (long)a.x.Real.Width * a.x.Real.Height).ThenBy(a => a.i).Select(a => a.x).ToList();
            var result = new List<CapturePart>();
            foreach (var x in sorted)
            {
                if (result.Any(y => Near(y.Real, x.Real, 2))) continue;
                result.Add(x);
            }
            return result;
        }

        static bool Near(Box a, Box b, int tol)
        {
            return Math.Abs(a.Left - b.Left) <= tol && Math.Abs(a.Top - b.Top) <= tol && Math.Abs(a.Right - b.Right) <= tol && Math.Abs(a.Bottom - b.Bottom) <= tol;
        }

        /// 끌 때 붙을 선: p 둘레 창·칸의 가장자리
        public List<Box> SnapBoxesNear(Point p)
        {
            var list = new List<Box>();
            foreach (var w in Windows)
            {
                if (w.Desktop) continue;
                list.Add(w.Real);
            }
            foreach (var w in PathAt(p))
            {
                foreach (var k in w.Kids) list.Add(k.Real);
            }
            foreach (var s in Screens) list.Add(s.Real);
            return list;
        }

        // ── 픽셀 ──

        /// 한 곳을 그림으로(모니터 여럿에 걸쳐도 된다). 모니터가 없는 빈 곳은 투명하게 둔다.
        public BitmapSource Crop(Box r)
        {
            return Pixels(r).ToBitmap();
        }

        public Bgra Pixels(Box r)
        {
            var b = new Bgra(Math.Max(1, r.Width), Math.Max(1, r.Height));
            foreach (var s in Screens)
            {
                var part = Box.Intersect(r, s.Real);
                if (part.Width <= 0 || part.Height <= 0) continue;
                for (int y = 0; y < part.Height; y++)
                {
                    long from = ((long)(part.Y - s.Real.Y + y) * s.Real.Width + (part.X - s.Real.X)) * 4;
                    long to = ((long)(part.Y - r.Y + y) * b.W + (part.X - r.X)) * 4;
                    Buffer.BlockCopy(s.Pixels, (int)from, b.P, (int)to, part.Width * 4);
                    // 화면에서 읽은 빈칸 값은 쓰지 않고 불투명하게
                    for (long i = to + 3, end = to + part.Width * 4L; i < end; i += 4) b.P[i] = 255;
                }
            }
            return b;
        }

        /// p 자리의 색(모니터 밖이면 검정)
        public Color ColorAt(Point p)
        {
            int x = (int)Math.Floor(p.X), y = (int)Math.Floor(p.Y);
            foreach (var s in Screens)
            {
                if (x < s.Real.Left || x >= s.Real.Right || y < s.Real.Top || y >= s.Real.Bottom) continue;
                long i = ((long)(y - s.Real.Y) * s.Real.Width + (x - s.Real.X)) * 4;
                return Color.FromRgb(s.Pixels[i + 2], s.Pixels[i + 1], s.Pixels[i]);
            }
            return Colors.Black;
        }

        /// 내용에 맞추기: 가장자리의 바탕색(가장 많은 색)만 있는 줄을 네 변에서 걷어 낸다.
        /// 모두 바탕색이면 그대로 둔다. tol은 한 색 성분의 허용 차이.
        public Box Trim(Box r, int tol)
        {
            if (r.Width < 3 || r.Height < 3) return r;
            Box t = TrimPixels(Pixels(r), tol);
            return new Box(r.X + t.X, r.Y + t.Y, t.Width, t.Height);
        }

        /// 픽셀 묶음 안에서 내용만 남긴 곳(묶음 기준 좌표). 결과 창의 자르기에서도 쓴다.
        internal static Box TrimPixels(Bgra b, int tol)
        {
            var all = new Box(0, 0, b.W, b.H);
            if (b.W < 3 || b.H < 3) return all;
            int bg = Background(b);
            int top = 0, bottom = b.H - 1, left = 0, right = b.W - 1;
            while (top <= bottom && RowIs(b, top, left, right, bg, tol)) top++;
            if (top > bottom) return all;
            while (bottom > top && RowIs(b, bottom, left, right, bg, tol)) bottom--;
            while (left < right && ColIs(b, left, top, bottom, bg, tol)) left++;
            while (right > left && ColIs(b, right, top, bottom, bg, tol)) right--;
            return new Box(left, top, right - left + 1, bottom - top + 1);
        }

        /// 네 변의 픽셀에서 가장 많은 색(0xRRGGBB)
        static int Background(Bgra b)
        {
            var count = new Dictionary<int, int>();
            Action<int, int> add = delegate (int x, int y)
            {
                long i = ((long)y * b.W + x) * 4;
                int c = (b.P[i + 2] << 16) | (b.P[i + 1] << 8) | b.P[i];
                int n;
                count.TryGetValue(c, out n);
                count[c] = n + 1;
            };
            for (int x = 0; x < b.W; x++)
            {
                add(x, 0);
                add(x, b.H - 1);
            }
            for (int y = 1; y < b.H - 1; y++)
            {
                add(0, y);
                add(b.W - 1, y);
            }
            int best = 0, bestN = -1;
            foreach (var kv in count)
            {
                if (kv.Value > bestN)
                {
                    best = kv.Key;
                    bestN = kv.Value;
                }
            }
            return best;
        }

        static bool Same(Bgra b, long i, int bg, int tol)
        {
            return Math.Abs(b.P[i + 2] - ((bg >> 16) & 255)) <= tol && Math.Abs(b.P[i + 1] - ((bg >> 8) & 255)) <= tol && Math.Abs(b.P[i] - (bg & 255)) <= tol;
        }

        static bool RowIs(Bgra b, int y, int x0, int x1, int bg, int tol)
        {
            for (int x = x0; x <= x1; x++)
            {
                if (!Same(b, ((long)y * b.W + x) * 4, bg, tol)) return false;
            }
            return true;
        }

        static bool ColIs(Bgra b, int x, int y0, int y1, int bg, int tol)
        {
            for (int y = y0; y <= y1; y++)
            {
                if (!Same(b, ((long)y * b.W + x) * 4, bg, tol)) return false;
            }
            return true;
        }

        /// 마우스 아래 창의 이름(캡처 목록에 보일 이름). 없으면 빈 글.
        public string TitleAt(Point p)
        {
            var w = TopAt(p);
            return w == null || w.Desktop ? "" : w.Title;
        }
    }

    /// 배율이 주 화면과 다른 모니터에서 창을 픽셀 그대로 띄우는 일.
    /// 프로그램이 모니터별 배율로 돌면(DpiMode.PerMonitor, 보통의 경우) WPF가 그 모니터 배율로 직접 그리므로 창을 픽셀 자리에 놓기만 한다.
    /// 아래는 그렇게 돌지 못할 때(옛 윈도우, 시험)의 길이다.
    /// 주 화면 배율 하나로 그리는 프로그램에서는, 배율이 다른 모니터에 뜬 창을 윈도우가 통째로 늘이거나 줄여 보여 준다.
    /// 얼린 화면을 그렇게 띄우면 글자가 뭉개진다(주 화면 125%·옆 모니터 100%에서 1픽셀 무늬의 57%가 달라졌다).
    /// 그 모니터에 뜨는 창만 '모니터별 배율 창'으로 만들면 윈도우가 손대지 않는다.
    /// 근거: Microsoft Learn의 Mixed-Mode DPI Scaling and DPI-aware APIs(SetThreadDpiAwarenessContext로 창마다 방식을 정한다).
    static class SharpWindow
    {
        [DllImport("user32.dll")] static extern IntPtr GetWindowDpiAwarenessContext(IntPtr hwnd);
        [DllImport("user32.dll")] static extern int GetAwarenessFromDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);

        /// 윈도우가 창을 늘이거나 줄여 보여 주는 모니터인가(창 좌표로 본 크기 × 배율이 실제 픽셀과 다르다)
        public static bool Needed(CaptureScreen sc)
        {
            double s = MenuWindow.DpiScale();
            return Math.Abs(sc.Dip.Width * s - sc.Real.Width) > 1.5 || Math.Abs(sc.Dip.Height * s - sc.Real.Height) > 1.5;
        }

        /// WPF가 이 창을 이 모니터의 배율로 그리면 맞춤이 필요 없다(k = 1, false). 다른 배율로 그리면 내용(layer)을 맞춰 주고 true.
        static bool Fit(Window w, FrameworkElement layer, CaptureScreen sc)
        {
            double k = sc.Real.Width / (sc.Dip.Width * Bakkum.Dpi.Of(w));
            if (Math.Abs(k - 1) < 0.002)
            {
                if (layer.LayoutTransform != Transform.Identity) layer.LayoutTransform = Transform.Identity;
                return false;
            }
            Log.Write("모니터별 배율 창인데 그리는 배율이 달라 내용을 맞춤: " + k.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
            var fit = new ScaleTransform(k, k);
            fit.Freeze();
            layer.LayoutTransform = fit;
            return true;
        }

        /// 아직 띄우지 않은 창 w를 모니터 sc에 실제 픽셀 그대로 가득 놓는다. layer는 창 내용의 뿌리이고, 그 안의 좌표는 지금처럼 sc.Dip 크기를 쓴다.
        /// 모니터별 배율 창으로 만들었으면 true(layer에 배율 맞춤을 걸어 둔다). 필요 없거나 할 수 없으면 창을 그대로 두고 false.
        public static bool Fill(Window w, FrameworkElement layer, CaptureScreen sc)
        {
            if (PresentationSource.FromVisual(w) != null) return false;
            IntPtr h = IntPtr.Zero;
            if (DpiMode.PerMonitor)
            {
                // 모니터가 여럿이면 어느 모니터든 픽셀로 놓는다(창 좌표만으로는 모니터를 헷갈릴 수 있는 배치가 있다: Dpi.Put의 설명)
                if (!Needed(sc) && CaptureDesk.Layout().Count < 2) return false;
                // 창에 적힌 자리(sc.Dip)는 이 모니터의 배율로 나눈 픽셀이라 WPF가 이 모니터에 만든다. 만든 뒤 픽셀로 한 번 더 맞춘다.
                h = new WindowInteropHelper(w).EnsureHandle();
                Bakkum.Dpi.Place(h, sc.Real.X, sc.Real.Y, sc.Real.Width, sc.Real.Height);
                // 이 창은 늘 이 모니터를 가득 덮는다. 창의 배율이 나중에 바뀌면(숨은 창이 띄우는 순간에야 그 모니터의 배율을 받는 경우)
                // WPF가 창 크기를 다시 잡으므로, 자리와 내용 맞춤을 다시 잡는다. 띄우기 전에는 Window.DpiChanged가 오지 않아 손잡이 쪽 알림을 듣는다.
                var heard = HwndSource.FromHwnd(h);
                if (heard != null) heard.DpiChanged += delegate
                {
                    w.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        IntPtr now = new WindowInteropHelper(w).Handle;
                        if (now == IntPtr.Zero) return;
                        Bakkum.Dpi.Place(now, sc.Real.X, sc.Real.Y, sc.Real.Width, sc.Real.Height);
                        Fit(w, layer, sc);
                    }));
                };
                return Fit(w, layer, sc);
            }
            if (!Needed(sc)) return false;
            double s = MenuWindow.DpiScale();
            double left = w.Left, top = w.Top, width = w.Width, height = w.Height;
            bool made = false;
            IntPtr old = ScreenArea.UseRealPixels();
            if (old == IntPtr.Zero) return false;
            try
            {
                // 창 손잡이를 이 스레드가 '모니터별 배율'일 때 만들면 그 창은 끝까지 모니터별 배율 창이다
                w.Left = sc.Real.X / s;
                w.Top = sc.Real.Y / s;
                w.Width = sc.Real.Width / s;
                w.Height = sc.Real.Height / s;
                h = new WindowInteropHelper(w).EnsureHandle();
                made = GetAwarenessFromDpiAwarenessContext(GetWindowDpiAwarenessContext(h)) == 2;
                if (made) SetWindowPos(h, IntPtr.Zero, sc.Real.X, sc.Real.Y, sc.Real.Width, sc.Real.Height, 0x0014);
            }
            catch (EntryPointNotFoundException)
            {
                made = false;
            }
            finally
            {
                ScreenArea.Back(old);
            }
            if (!made)
            {
                w.Left = left;
                w.Top = top;
                w.Width = width;
                w.Height = height;
                return false;
            }
            // 이 창 안에서는 WPF의 한 점이 주 화면 배율만큼의 픽셀이다. 내용을 모니터 배율로 맞춰 그리면 크기는 그대로이고 그림은 픽셀 그대로다.
            var source = HwndSource.FromHwnd(h);
            double drawn = source != null && source.CompositionTarget != null ? source.CompositionTarget.TransformToDevice.M11 : s;
            double k = sc.Real.Width / (sc.Dip.Width * drawn);
            var fit = new ScaleTransform(k, k);
            fit.Freeze();
            layer.LayoutTransform = fit;
            return true;
        }
    }
}
