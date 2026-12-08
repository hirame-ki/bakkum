// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 화면 배율(모니터별 배율) 시험: tools\run_tests.ps1 -Suites dpi (capture 묶음도 같이 돌린다)
// 창은 만들기만 하고 화면에 띄우지 않는다(자리는 창 손잡이에서 픽셀로 읽는다). 진짜 화면은 모니터 배치와 배율만 읽는다.
// 모니터가 하나뿐인 PC에서는 '배율이 다른 모니터'를 지어낸 배율로 흉내 낸다: 창을 그 배율로 셈한 픽셀 자리에 놓는지까지 본다.
// 윈도우가 배율이 다른 모니터에서 창을 실제로 어떻게 그리는지는 그런 모니터가 있어야 볼 수 있다(capture 묶음의 CapSharp* 시험).
using System;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Box = System.Drawing.Rectangle;

namespace Bakkum
{
    static partial class ToolTest
    {
        [StructLayout(LayoutKind.Sequential)] struct DpiEdges { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out DpiEdges r);

        static Box DpiRectOf(Window w)
        {
            DpiEdges r;
            GetWindowRect(new WindowInteropHelper(w).Handle, out r);
            return new Box(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
        }

        static Window DpiPlainWindow(double left, double top, double width, double height)
        {
            return new Window
            {
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = left,
                Top = top,
                Width = width,
                Height = height
            };
        }

        [DllImport("user32.dll", EntryPoint = "SendMessageW")] static extern IntPtr DpiSend(IntPtr hwnd, uint msg, IntPtr wp, IntPtr lp);

        /// 창이 배율이 다른 모니터로 옮겨 갔을 때 윈도우가 보내는 알림(WM_DPICHANGED)을 흉내 낸다: 새 배율과, 윈도우가 권하는 자리·크기(픽셀).
        /// 모니터가 하나뿐이어도 WPF와 바꿈이 그 알림에 어떻게 움직이는지 볼 수 있다(진짜 모니터에서 그려지는 모습은 못 본다).
        static void DpiTell(Window w, double scale, Box suggested)
        {
            var r = new DpiEdges { Left = suggested.Left, Top = suggested.Top, Right = suggested.Right, Bottom = suggested.Bottom };
            IntPtr p = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(DpiEdges)));
            try
            {
                Marshal.StructureToPtr(r, p, false);
                int d = (int)Math.Round(96 * scale);
                DpiSend(new WindowInteropHelper(w).Handle, 0x02E0, new IntPtr(d | (d << 16)), p);
            }
            finally
            {
                Marshal.FreeHGlobal(p);
            }
        }

        static Box DpiGrown(Box b, double ratio)
        {
            return new Box(b.X, b.Y, (int)Math.Round(b.Width * ratio), (int)Math.Round(b.Height * ratio));
        }

        static string DpiNum(double v)
        {
            return v.ToString("0.###", CultureInfo.InvariantCulture);
        }

        static void DpiChecks()
        {
            Cli.Print("[화면 배율]");
            double sys = MenuWindow.DpiScale();
            var entry = typeof(App).Assembly.EntryPoint;
            Check("프로그램은 WPF보다 먼저 배율 방식을 정하는 곳(Program.Main)에서 시작한다", entry != null && entry.DeclaringType == typeof(Program), entry == null ? "없음" : entry.DeclaringType.Name + "." + entry.Name);

            // 셈
            Box real = Dpi.ToReal(new Rect(100.4, -80.4, 300, 200), 1.25);
            Check("창 좌표 → 픽셀: 배율을 곱해 반올림한다(음수도)", real.X == 126 && real.Y == -101 && real.Width == 375 && real.Height == 250, real.ToString());
            Rect back = Dpi.ToDip(new Box(1920, 0, 1920, 1080), 1.5);
            Check("픽셀 → 창 좌표: 그 모니터의 배율로 나눈다", Math.Abs(back.X - 1280) < 0.001 && Math.Abs(back.Width - 1280) < 0.001 && Math.Abs(back.Height - 720) < 0.001, DpiNum(back.X) + "," + DpiNum(back.Y) + " " + DpiNum(back.Width) + "×" + DpiNum(back.Height));

            if (!DpiMode.PerMonitor)
            {
                // 옛 방식(윈도우가 옛 판이거나 -SystemDpi로 돌린 시험): 어디서나 주 화면 배율이고, 창 자리는 WPF에 맡긴다
                Cli.Print("       참고: 이 실행은 주 화면 배율 하나로 돈다(모니터별 배율이 꺼져 있음). 옛 방식의 약속만 본다.");
                Check("옛 방식: 어느 자리의 배율을 물어도 주 화면 배율이다", Math.Abs(Dpi.At(-5000, 40) - sys) < 0.001 && Math.Abs(Dpi.At(100, 100) - sys) < 0.001, DpiNum(sys));
                var w0 = DpiPlainWindow(120, 90, 300, 200);
                try
                {
                    Dpi.Put(w0, sys * 0.8);
                    Check("옛 방식: Put은 창을 만들지도 옮기지도 않는다", PresentationSource.FromVisual(w0) == null && w0.Left == 120 && w0.Top == 90, "");
                    Rect v0 = Dpi.VirtualScreen(sys);
                    Check("옛 방식: 모든 모니터를 아우른 네모는 WPF가 주는 값 그대로다", Math.Abs(v0.Width - SystemParameters.VirtualScreenWidth) < 0.001 && Math.Abs(v0.X - SystemParameters.VirtualScreenLeft) < 0.001, DpiNum(v0.Width) + "×" + DpiNum(v0.Height));
                }
                finally
                {
                    w0.Close();
                }
                return;
            }

            // WPF가 실제로 모니터별 배율로 그리는지: 두 설정이 꺼져 있어야 한다(대상 프레임워크를 밝히지 않은 프로그램의 처음 값은 켜짐)
            bool a = true, b = true;
            bool gotA = AppContext.TryGetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges", out a);
            bool gotB = AppContext.TryGetSwitch("Switch.System.Windows.DoNotUsePresentationDpiCapabilityTier2OrGreater", out b);
            Check("WPF가 창마다 그 모니터의 배율로 그리게 켜져 있다", gotA && !a && gotB && !b, "배율 변화 따르기 " + (gotA && !a) + " · 새 창·풍선의 처음 자리 " + (gotB && !b));

            var screens = CaptureDesk.Layout();
            bool dipOk = screens.Count > 0;
            string list = "";
            foreach (var sc in screens)
            {
                double m = Dpi.At(sc.Real);
                if (Math.Abs(sc.Dip.X * m - sc.Real.X) > 0.6 || Math.Abs(sc.Dip.Y * m - sc.Real.Y) > 0.6 || Math.Abs(sc.Dip.Width * m - sc.Real.Width) > 0.6 || Math.Abs(sc.Scale - m) > 0.001) dipOk = false;
                list += (list == "" ? "" : " · ") + sc.Real.Width + "×" + sc.Real.Height + " " + Math.Round(m * 100) + "%";
            }
            Check("모니터마다 창 좌표 범위는 실제 픽셀을 그 모니터의 배율로 나눈 값이다", dipOk, list);
            var primary = screens.FirstOrDefault(x => x.Primary);
            Rect work = Dpi.PrimaryWorkArea;
            Check("주 화면의 작업 영역은 지금의 주 화면 배율로 셈한다", primary != null && work.Width > 0 && work.Width <= primary.Dip.Width + 0.01 && work.Height <= primary.Dip.Height + 0.01, DpiNum(work.Width) + "×" + DpiNum(work.Height));

            // 창을 픽셀 자리에 놓기. 창은 띄우지 않는다.
            bool always = Dpi.PutAlwaysForTest;
            Dpi.PutAlwaysForTest = true;
            Window w1 = null, w2 = null, w3 = null, w5 = null, w6 = null, w7 = null, pinA = null, pinB = null;
            try
            {
                double m = primary == null ? sys : primary.Scale;
                int ox = primary == null ? 0 : primary.Real.X, oy = primary == null ? 0 : primary.Real.Y;
                // ① 그 모니터의 배율로: WPF가 놓았을 자리와 같다
                w1 = DpiPlainWindow(ox / m + 120, oy / m + 90, 300, 200);
                Dpi.Put(w1, m);
                Box r1 = DpiRectOf(w1);
                Box want1 = Dpi.ToReal(new Rect(ox / m + 120, oy / m + 90, 300, 200), m);
                Check("Put: 창을 만들어 그 모니터의 배율로 셈한 픽셀 자리에 놓는다", r1 == want1, r1 + " (바라는 값 " + want1 + ")");
                Check("Put 뒤 창의 배율은 그 모니터의 배율이다", Math.Abs(Dpi.Of(w1) - m) < 0.001, DpiNum(Dpi.Of(w1)));
                Check("Put 뒤에도 창에 적힌 자리·크기는 그대로다", Math.Abs(w1.Left - (ox / m + 120)) < 0.51 / m && Math.Abs(w1.Width - 300) < 0.51 / m && Math.Abs(w1.Height - 200) < 0.51 / m, DpiNum(w1.Left) + "," + DpiNum(w1.Top) + " " + DpiNum(w1.Width) + "×" + DpiNum(w1.Height));

                // ② 다른 배율로 셈한 자리(배율이 다른 모니터에 띄울 창 흉내): WPF는 이 창을 제 배율로 놓았겠지만, Put이 준 배율의 픽셀로 다시 놓는다
                double f = m > 1.01 ? 1.0 : 1.5;
                w2 = DpiPlainWindow(ox / f + 160, oy / f + 110, 320, 180);
                Dpi.Put(w2, f);
                Box r2 = DpiRectOf(w2);
                Box want2 = Dpi.ToReal(new Rect(ox / f + 160, oy / f + 110, 320, 180), f);
                Check("Put: 지어낸 배율(" + Math.Round(f * 100) + "%)로 셈한 자리도 그 배율의 픽셀에 놓는다", r2 == want2, r2 + " (바라는 값 " + want2 + ")");

                // ③ 떠 있는(손잡이가 있는) 창을 다른 창의 좌표로 셈한 자리에 놓기
                w3 = DpiPlainWindow(ox / m + 40, oy / m + 40, 200, 120);
                new WindowInteropHelper(w3).EnsureHandle();
                Dpi.SetPlace(w3, ox / f + 300, oy / f + 210, f);
                Box r3 = DpiRectOf(w3);
                Check("SetPlace: 손잡이가 있는 창은 준 배율의 픽셀 자리로 옮기고 크기는 그대로 둔다", r3.X == ox + (int)Math.Round(300 * f) && r3.Y == oy + (int)Math.Round(210 * f) && r3.Width == (int)Math.Round(200 * m) && r3.Height == (int)Math.Round(120 * m), r3.ToString());
                var w4 = DpiPlainWindow(0, 0, 100, 100);
                Dpi.SetPlace(w4, 77, 66, f);
                Check("SetPlace: 아직 만들지 않은 창은 자리만 적어 둔다", PresentationSource.FromVisual(w4) == null && w4.Left == 77 && w4.Top == 66, "");
                w4.Close();

                // 배율이 다른 모니터로 옮겨 갔다는 윈도우의 알림을 흉내 낸다
                // ④ 보통 창: WPF가 새 배율로 그리고 권한 크기로 바꾼다(흉내가 진짜 알림처럼 먹는지 보는 기준)
                w5 = DpiPlainWindow(ox / m + 60, oy / m + 60, 240, 160);
                new WindowInteropHelper(w5).EnsureHandle();
                Box s5 = DpiGrown(DpiRectOf(w5), f / m);
                DpiTell(w5, f, s5);
                PumpUi(60);
                Check("배율 바뀜 알림(흉내): 보통 창은 새 배율로 그리고 권한 크기가 된다", Math.Abs(Dpi.Of(w5) - f) < 0.001 && DpiRectOf(w5) == s5, DpiNum(Dpi.Of(w5)) + " · " + DpiRectOf(w5) + " (바라는 값 " + s5 + ")");

                // ⑤ Put으로 놓은 창이 띄우기 전에 그 모니터의 배율을 뒤늦게 받으면: WPF가 키운 크기를 맞춰 둔 픽셀 크기로 되돌린다
                w6 = DpiPlainWindow(ox / f + 200, oy / f + 150, 320, 180);
                Dpi.Put(w6, f);
                Box want6 = DpiRectOf(w6);
                DpiTell(w6, f, DpiGrown(want6, f / m));
                PumpUi(80);
                Check("Put: 띄우기 전에 그 모니터의 배율을 뒤늦게 받아도 맞춰 둔 픽셀 크기 그대로다", Math.Abs(Dpi.Of(w6) - f) < 0.001 && DpiRectOf(w6) == want6 && Math.Abs(w6.Width - 320) < 0.51 / f, DpiNum(Dpi.Of(w6)) + " · " + DpiRectOf(w6) + " (바라는 값 " + want6 + ") · 창에 적힌 너비 " + DpiNum(w6.Width));

                // ⑥ 고정한 그림: 자리 잡은 뒤에는 배율 바뀜을 받지 않는다(그림 1픽셀 = 화면 1픽셀을 지킨다). 자리 잡기 전에는 받는다.
                var dots = BitmapSource.Create(200, 120, 96, 96, PixelFormats.Bgra32, null, new byte[200 * 120 * 4], 800);
                dots.Freeze();
                pinA = CapturePin.ForTest(dots, DateTime.Now, "배율 시험", new Rect(ox / m + 240, oy / m + 200, 200 / m, 120 / m), m);
                new WindowInteropHelper(pinA).EnsureHandle();
                Box a0 = DpiRectOf(pinA);
                ((CapturePin)pinA).SettleForTest();
                DpiTell(pinA, f, DpiGrown(a0, f / m));
                PumpUi(60);
                Rect picA = ((CapturePin)pinA).ImageRectForTest;
                Check("고정한 그림: 다른 배율의 모니터로 옮겨도 창의 픽셀 크기와 그리는 배율이 그대로다", DpiRectOf(pinA) == a0 && Math.Abs(Dpi.Of(pinA) - m) < 0.001, DpiNum(Dpi.Of(pinA)) + " · " + DpiRectOf(pinA) + " (처음 " + a0 + ")");
                Check("고정한 그림: 옮긴 뒤에도 그림 1픽셀이 화면 1픽셀이다", Math.Abs(picA.Width * Dpi.Of(pinA) - 200) < 0.01 && Math.Abs(picA.Height * Dpi.Of(pinA) - 120) < 0.01, DpiNum(picA.Width * Dpi.Of(pinA)) + "×" + DpiNum(picA.Height * Dpi.Of(pinA)) + " 픽셀 (그림 200×120)");
                pinB = CapturePin.ForTest(dots, DateTime.Now, "배율 시험", new Rect(ox / m + 240, oy / m + 200, 200 / m, 120 / m), m);
                new WindowInteropHelper(pinB).EnsureHandle();
                DpiTell(pinB, f, DpiGrown(DpiRectOf(pinB), f / m));
                PumpUi(60);
                Check("고정한 그림: 자리 잡기 전의 배율 바뀜은 받는다(띄울 모니터의 배율을 받는 길)", Math.Abs(Dpi.Of(pinB) - f) < 0.001, DpiNum(Dpi.Of(pinB)));

                // ⑦ 모니터를 가득 덮는 창(캡처 고르기 창): 창이 실제로 그리는 배율에 맞춰 내용을 맞추고, 그 모니터의 배율을 받으면 맞춤을 푼다
                var area = new Box(ox + 40, oy + 40, 400, 300);
                var made = new CaptureScreen { Real = area, Dip = Dpi.ToDip(area, f) };
                var layer = new System.Windows.Controls.Grid { Width = made.Dip.Width, Height = made.Dip.Height };
                w7 = DpiPlainWindow(made.Dip.X, made.Dip.Y, made.Dip.Width, made.Dip.Height);
                w7.Content = layer;
                bool fitted = SharpWindow.Fill(w7, layer, made);
                double k7 = layer.LayoutTransform.Value.M11;
                Check("가득 덮는 창: 띄우기 전에도 창이 실제로 그리는 배율을 읽어 내용을 맞춘다", DpiRectOf(w7) == area && fitted && Math.Abs(k7 - f / m) < 0.002, DpiRectOf(w7) + " · 맞춤 " + DpiNum(k7) + " (바라는 값 " + DpiNum(f / m) + ")");
                DpiTell(w7, f, DpiGrown(area, f / m));
                PumpUi(80);
                Check("가득 덮는 창: 그 모니터의 배율을 받으면 맞춤을 풀고 픽셀 자리를 지킨다", DpiRectOf(w7) == area && Math.Abs(Dpi.Of(w7) - f) < 0.001 && Math.Abs(layer.LayoutTransform.Value.M11 - 1) < 0.002, DpiRectOf(w7) + " · 배율 " + DpiNum(Dpi.Of(w7)) + " · 맞춤 " + DpiNum(layer.LayoutTransform.Value.M11));

                // 모든 모니터를 아우른 네모: 묻는 창의 배율로
                var vs = System.Windows.Forms.SystemInformation.VirtualScreen;
                Rect v = Dpi.VirtualScreen(f);
                Check("모든 모니터를 아우른 네모는 묻는 창의 배율로 나눈 픽셀이다", Math.Abs(v.X * f - vs.X) < 0.01 && Math.Abs(v.Width * f - vs.Width) < 0.01 && Math.Abs(v.Height * f - vs.Height) < 0.01, DpiNum(v.Width) + "×" + DpiNum(v.Height) + " (" + vs.Width + "×" + vs.Height + " 픽셀)");

                // 지어낸 배율로 모니터 배치를 읽으면, 창 좌표 범위도 그 배율을 따른다(100% 주 화면 오른쪽의 150% 모니터처럼 범위가 겹치는 배치의 셈)
                Dpi.AtForTest = delegate (int x, int y) { return f; };
                try
                {
                    var faked = CaptureDesk.Layout();
                    bool ok = faked.Count > 0;
                    foreach (var sc in faked) if (Math.Abs(sc.Dip.Width * f - sc.Real.Width) > 0.6 || Math.Abs(sc.Scale - f) > 0.001) ok = false;
                    Check("지어낸 배율: 모니터의 창 좌표 범위가 그 배율로 바뀐다", ok, faked.Count + "개 · " + Math.Round(f * 100) + "%");
                    double there;
                    Rect wa = Dpi.WorkAreaAt(new System.Drawing.Point(ox + 50, oy + 50), out there);
                    var fwa = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(ox + 50, oy + 50)).WorkingArea;
                    Check("지어낸 배율: 작업 영역도 그 모니터의 배율로 나눈다", Math.Abs(there - f) < 0.001 && Math.Abs(wa.Width * f - fwa.Width) < 0.01, DpiNum(wa.Width) + "×" + DpiNum(wa.Height));
                }
                finally
                {
                    Dpi.AtForTest = null;
                }
            }
            catch (Exception ex)
            {
                Check("화면 배율 시험이 끝까지 돈다", false, ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                Dpi.PutAlwaysForTest = always;
                if (w1 != null) w1.Close();
                if (w2 != null) w2.Close();
                if (w3 != null) w3.Close();
                if (w5 != null) w5.Close();
                if (w6 != null) w6.Close();
                if (w7 != null) w7.Close();
                if (pinA != null) pinA.Close();
                if (pinB != null) pinB.Close();
            }
        }

        /// 배율이 다른 모니터에서 창이 또렷하게 뜨는 두 가지 길: 프로그램이 모니터별 배율로 돌아 WPF가 그 모니터 배율로 직접 그리거나(보통),
        /// 옛 방식에서 그 창만 모니터별 배율 창으로 만들어 내용을 맞추거나(sharp).
        static bool DpiSharpOrNative(Window w, CaptureScreen sc, bool sharp)
        {
            return sharp || (DpiMode.PerMonitor && Math.Abs(Dpi.Of(w) - sc.Scale) < 0.01);
        }
    }
}
