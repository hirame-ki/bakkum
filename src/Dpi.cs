// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 화면 배율. 바꿈은 창이 뜬 모니터의 배율로 직접 그린다(모니터별 배율, Per-Monitor V2).
// 예전에는 주 화면 배율 하나로 그려서, 배율이 다른 모니터에 뜬 창은 윈도우가 그림처럼 늘이거나 줄여 흐렸다(125% → 100%는 0.8배).
// 근거: Microsoft Learn "High DPI Desktop Application Development on Windows", "Mixed-Mode DPI Scaling and DPI-aware APIs",
//       WPF의 Switch.System.Windows.DoNotScaleForDpiChanges.
//
// 창 자리를 손으로 정하는 코드가 지킬 것:
// - 창 좌표(Left·Top·Width·Height)는 '그 창이 있는 모니터의 배율로 나눈 픽셀'이다. 모니터마다 한 점의 픽셀 수가 다르다.
// - 새 창을 어느 모니터에 띄울 때는 그 모니터의 배율(Dpi.At)로 자리를 셈하고, Show 앞에 Dpi.Put을 부른다.
// - 떠 있는 창에서는 그 창의 배율(Dpi.Of)로 셈한다.
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Box = System.Drawing.Rectangle;

namespace Bakkum
{
    /// 프로그램의 배율 방식. WPF를 하나도 쓰기 전에(Main 맨 앞) Enable을 부른다. 그래서 이 클래스는 WPF 형식을 쓰지 않는다.
    static class DpiMode
    {
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] static extern IntPtr GetThreadDpiAwarenessContext();
        [DllImport("user32.dll")] static extern bool AreDpiAwarenessContextsEqual(IntPtr a, IntPtr b);

        static bool perMonitor;

        /// 이 프로세스가 모니터별 배율로 도는가. 아니면 예전처럼 주 화면 배율 하나로 돈다(윈도우 10 1703보다 옛 판, 또는 켜지 못했을 때).
        public static bool PerMonitor
        {
            get { return perMonitor; }
        }

        /// 모니터별 배율을 켠다. 이미 다른 방식으로 정해진 프로세스에서는 켜지지 않고 false.
        public static bool Enable()
        {
            try
            {
                // 대상 프레임워크를 밝히지 않은 프로그램에서는 WPF의 이 두 값이 '옛 방식'으로 켜져 있다(이 PC에서 둘 다 True로 확인). 끈다.
                // 첫째: 창마다 그 모니터의 배율로 그린다. 둘째: 새 창과 풍선·메뉴(Popup)를 띄울 모니터의 배율로 처음 자리를 잡는다(.NET 4.8).
                // WPF는 이 값을 처음 읽을 때 굳히므로 창을 하나도 만들기 전에 정한다.
                AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges", false);
                AppContext.SetSwitch("Switch.System.Windows.DoNotUsePresentationDpiCapabilityTier2OrGreater", false);
                var v2 = new IntPtr(-4);
                SetProcessDpiAwarenessContext(v2);
                perMonitor = AreDpiAwarenessContextsEqual(GetThreadDpiAwarenessContext(), v2);
            }
            catch (EntryPointNotFoundException)
            {
                perMonitor = false;
            }
            catch (DllNotFoundException)
            {
                perMonitor = false;
            }
            return perMonitor;
        }
    }

    /// 모니터와 창의 배율(WPF 한 점이 몇 픽셀인지), 그리고 창을 픽셀 자리에 놓는 일
    static class Dpi
    {
        [StructLayout(LayoutKind.Sequential)] struct PointXY { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct Edges { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(PointXY p, int flags);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out Edges r);

        /// 시험용: 픽셀 자리 → 배율을 지어낸 모니터 배치로 답한다(null이면 진짜 화면)
        internal static Func<int, int, double> AtForTest = null;
        /// 시험용: 모니터가 하나뿐인 PC에서도 Put이 창을 픽셀로 놓는 길을 타게 한다
        internal static bool PutAlwaysForTest = false;

        /// 실제 픽셀 한 점이 있는 모니터의 배율. 모니터별 배율로 돌지 않으면 어디서나 주 화면 배율이다.
        public static double At(int x, int y)
        {
            var fake = AtForTest;
            if (fake != null) return fake(x, y);
            if (!DpiMode.PerMonitor) return MenuWindow.DpiScale();
            try
            {
                IntPtr m = MonitorFromPoint(new PointXY { X = x, Y = y }, 2);
                uint dx, dy;
                if (m != IntPtr.Zero && GetDpiForMonitor(m, 0, out dx, out dy) == 0 && dx > 0) return dx / 96.0;
            }
            catch (EntryPointNotFoundException) { }
            catch (DllNotFoundException) { }
            return MenuWindow.DpiScale();
        }

        public static double At(System.Drawing.Point px)
        {
            return At(px.X, px.Y);
        }

        /// 실제 픽셀 네모의 가운데가 있는 모니터의 배율
        public static double At(Box real)
        {
            return At(real.X + real.Width / 2, real.Y + real.Height / 2);
        }

        /// 떠 있는 창(또는 그 안의 것)에서 WPF 한 점이 몇 픽셀인지. 아직 만들지 않은 창이면 주 화면 배율.
        /// 손잡이만 만들고 아직 띄우지 않은 창(EnsureHandle, Put)은 WPF가 창을 그림 뿌리에 걸기 전이라 PresentationSource.FromVisual이 null을 준다.
        /// 그때 주 화면 배율로 답하면 배율이 다른 모니터에 놓인 창을 틀리게 보므로(2026-12-08: 캡처 고르기 창이 80%로 줄어들 뻔했다), 손잡이로 찾는다.
        public static double Of(Visual v)
        {
            try
            {
                var src = v == null ? null : PresentationSource.FromVisual(v);
                if (src == null)
                {
                    var win = v as Window;
                    IntPtr h = win == null ? IntPtr.Zero : new WindowInteropHelper(win).Handle;
                    if (h != IntPtr.Zero) src = HwndSource.FromHwnd(h);
                }
                if (src != null && src.CompositionTarget != null)
                {
                    double k = src.CompositionTarget.TransformToDevice.M11;
                    if (k > 0) return k;
                }
            }
            catch (InvalidOperationException) { }
            return MenuWindow.DpiScale();
        }

        /// 주 화면의 작업 영역(창 좌표). 모니터별 배율로 돌 때 SystemParameters.WorkArea는 프로그램이 켜질 때의 주 화면 배율로 나눈 값이라,
        /// 켜 둔 채로 배율을 바꾸면 창 좌표와 어긋난다. 그래서 지금의 주 화면 배율로 셈한다.
        public static Rect PrimaryWorkArea
        {
            get
            {
                if (!DpiMode.PerMonitor) return SystemParameters.WorkArea;
                try
                {
                    var wa = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
                    return ToDip(wa, At(wa));
                }
                catch (Exception)
                {
                    return SystemParameters.WorkArea;
                }
            }
        }

        /// 실제 픽셀 한 점이 있는 모니터의 작업 영역(그 모니터의 창 좌표)과 그 모니터의 배율
        public static Rect WorkAreaAt(System.Drawing.Point px, out double scale)
        {
            scale = At(px);
            var wa = System.Windows.Forms.Screen.FromPoint(px).WorkingArea;
            return new Rect(wa.Left / scale, wa.Top / scale, wa.Width / scale, wa.Height / scale);
        }

        /// 창 좌표(창이 있는 모니터의 배율로 나눈 픽셀) → 실제 픽셀
        public static Box ToReal(Rect dip, double scale)
        {
            return new Box(Px(dip.X * scale), Px(dip.Y * scale), Math.Max(1, Px(dip.Width * scale)), Math.Max(1, Px(dip.Height * scale)));
        }

        /// 실제 픽셀 → 그 배율의 창 좌표
        public static Rect ToDip(Box real, double scale)
        {
            return new Rect(real.X / scale, real.Y / scale, real.Width / scale, real.Height / scale);
        }

        /// 아직 띄우지 않은 창을, 창에 적어 둔 Left·Top(·Width·Height)대로 배율이 scale인 모니터에 놓는다. Show 바로 앞에 부른다.
        /// WPF도 새 창의 Left·Top을 '그 값을 품은 모니터의 배율로 나눈 픽셀'로 읽지만(WindowStartupTopLeftPointHelper),
        /// 모니터마다 한 점의 픽셀 수가 달라 두 모니터의 범위가 겹치거나 비는 배치가 있고, 그때는 엉뚱한 모니터에 놓인다.
        /// (보기: 100% 주 화면 오른쪽에 150% 노트북 화면. 노트북의 범위 1280~2987이 주 화면의 0~1920과 겹친다.)
        /// 그래서 띄울 모니터를 아는 쪽이 창을 만든 뒤 픽셀로 한 번 더 놓는다. 모니터별 배율로 돌지 않으면 아무것도 하지 않는다.
        public static void Put(Window w, double scale)
        {
            if (w == null || !DpiMode.PerMonitor || scale <= 0) return;
            if (PresentationSource.FromVisual(w) != null) return;
            // 모니터가 하나뿐이면 헷갈릴 것이 없다: WPF가 놓는 그대로 둔다(예전과 똑같은 길)
            if (!PutAlwaysForTest && System.Windows.Forms.Screen.AllScreens.Length < 2 && Math.Abs(scale - MenuWindow.DpiScale()) < 0.001) return;
            double left = w.Left, top = w.Top, width = w.Width, height = w.Height;
            if (double.IsNaN(left) || double.IsNaN(top)) return;
            bool sized = w.SizeToContent == SizeToContent.Manual && !double.IsNaN(width) && !double.IsNaN(height);
            IntPtr h = new WindowInteropHelper(w).EnsureHandle();
            if (!sized)
            {
                Place(h, Px(left * scale), Px(top * scale), -1, -1);
                return;
            }
            int cx = Math.Max(1, Px(width * scale)), cy = Math.Max(1, Px(height * scale));
            Place(h, Px(left * scale), Px(top * scale), cx, cy);
            // 숨은 창은 띄우는 순간에야 그 모니터의 배율을 받는 일이 있을 수 있다. 그러면 WPF가 창 크기를 배율 비만큼 다시 잡아
            // 방금 맞춘 픽셀 크기가 틀어진다. 처음 그려지기 전에 그 배율로 바뀌면 픽셀 크기를 되돌린다(그 뒤에 모니터를 옮기는 것은 WPF에 맡긴다).
            // 띄우기 전의 창은 Window.DpiChanged가 오지 않으므로(그림 뿌리에 걸리기 전) 손잡이 쪽(HwndSource)의 알림을 듣는다.
            HwndSource source = HwndSource.FromHwnd(h);
            if (source == null) return;
            HwndDpiChangedEventHandler fix = null;
            EventHandler done = null;
            fix = delegate (object s, HwndDpiChangedEventArgs e)
            {
                if (Math.Abs(e.NewDpi.DpiScaleX - scale) > 0.001) return;
                w.Dispatcher.BeginInvoke(new Action(delegate
                {
                    IntPtr now = new WindowInteropHelper(w).Handle;
                    if (now != IntPtr.Zero) SetWindowPos(now, IntPtr.Zero, 0, 0, cx, cy, 0x0002 | 0x0004 | 0x0010);
                }));
            };
            done = delegate
            {
                source.DpiChanged -= fix;
                w.ContentRendered -= done;
            };
            source.DpiChanged += fix;
            w.ContentRendered += done;
        }

        /// 픽셀로 반올림(WPF가 창 자리를 픽셀로 바꿀 때와 같은 방식)
        static int Px(double v)
        {
            return v > 0 ? (int)(v + 0.5) : (int)(v - 0.5);
        }

        /// 창 w의 왼쪽 위를 (left, top)에 둔다. 좌표는 배율 scale로 나눈 픽셀(= 그 배율인 모니터의 창 좌표)이다.
        /// 다른 창(주인 창)의 좌표로 셈한 자리에 딸린 창을 놓을 때 쓴다: 딸린 창이 배율이 다른 모니터에 숨어 있었으면
        /// Left·Top에 그대로 적었을 때 WPF가 그 창의 옛 배율로 셈해 엉뚱한 곳에 놓기 때문이다.
        public static void SetPlace(Window w, double left, double top, double scale)
        {
            if (w == null) return;
            IntPtr h = DpiMode.PerMonitor && scale > 0 ? new WindowInteropHelper(w).Handle : IntPtr.Zero;
            if (h == IntPtr.Zero)
            {
                w.Left = left;
                w.Top = top;
                return;
            }
            Place(h, Px(left * scale), Px(top * scale), -1, -1);
        }

        /// 모든 모니터를 아우른 네모를 배율 scale의 창 좌표로(어느 창의 자리가 화면에 걸쳐 있는지 볼 때, 그 창의 배율로 부른다)
        public static Rect VirtualScreen(double scale)
        {
            if (!DpiMode.PerMonitor || scale <= 0)
                return new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            return ToDip(System.Windows.Forms.SystemInformation.VirtualScreen, scale);
        }

        /// 떠 있는 창을 실제 픽셀 자리로 옮긴다(다른 모니터로 건너갈 수 있을 때. 같은 모니터 안에서는 Left·Top으로 충분하다). 크기는 그대로.
        public static void MoveTo(Window w, int x, int y)
        {
            if (w == null) return;
            IntPtr h = new WindowInteropHelper(w).Handle;
            if (h == IntPtr.Zero) return;
            Place(h, x, y, -1, -1);
        }

        /// 창을 실제 픽셀 자리(w·h가 0보다 작으면 크기는 그대로)에 놓는다.
        /// 배율이 다른 모니터로 건너가면 윈도우가 '배율이 바뀌었다'고 알리고 WPF가 창 크기를 새 배율로 다시 잡으므로, 한 번 더 놓아 맞춘다.
        internal static void Place(IntPtr hwnd, int x, int y, int w, int h)
        {
            const uint NoSize = 0x0001, NoZOrder = 0x0004, NoActivate = 0x0010;
            uint flags = NoZOrder | NoActivate | (w < 0 || h < 0 ? NoSize : 0);
            for (int i = 0; i < 3; i++)
            {
                SetWindowPos(hwnd, IntPtr.Zero, x, y, w, h, flags);
                Edges r;
                if (!GetWindowRect(hwnd, out r)) return;
                bool at = r.Left == x && r.Top == y;
                bool size = w < 0 || h < 0 || (r.Right - r.Left == w && r.Bottom - r.Top == h);
                if (at && size) return;
            }
        }

        /// 창이 지금 있는 모니터의 배율(창 손잡이로). 모니터별 배율로 돌지 않으면 주 화면 배율.
        public static double OfHandle(IntPtr hwnd)
        {
            if (!DpiMode.PerMonitor || hwnd == IntPtr.Zero) return MenuWindow.DpiScale();
            try
            {
                IntPtr m = MonitorFromWindow(hwnd, 2);
                uint dx, dy;
                if (m != IntPtr.Zero && GetDpiForMonitor(m, 0, out dx, out dy) == 0 && dx > 0) return dx / 96.0;
            }
            catch (EntryPointNotFoundException) { }
            catch (DllNotFoundException) { }
            return MenuWindow.DpiScale();
        }
    }
}
