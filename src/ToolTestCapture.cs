// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 화면 캡처 시험: tools\run_tests.ps1 -Suites capture (또는 Bakkum.exe /selftest-tools 시험폴더 capture)
// 창을 화면에 띄우지 않는다. 고르기는 지어낸 가짜 화면(CaptureDesk.Fake)에서 마우스·키를 그대로 넣어 보고,
// 진짜 화면은 얼리기가 되는지와 걸린 시간만 잰다(그림은 어디에도 남기지 않는다). 클립보드도 건드리지 않는다.
// 창 모습은 화면 밖에서 그림으로 찍어 시험 폴더에 capture_*.png로 남긴다(사람이 눈으로 본다).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Box = System.Drawing.Rectangle;

namespace Bakkum
{
    static partial class ToolTest
    {
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);

        [DllImport("user32.dll")]
        static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll")]
        static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        struct WinEdges
        {
            public int Left, Top, Right, Bottom;
        }

        [DllImport("user32.dll")]
        static extern bool GetWindowRect(IntPtr hWnd, out WinEdges r);

        const ModifierKeys NoMods = ModifierKeys.None, Ctrl = ModifierKeys.Control, Shift = ModifierKeys.Shift, Alt = ModifierKeys.Alt;

        static void CaptureTests()
        {
            Cli.Print("[화면 캡처]");
            // 시험이 바꾸는 설정은 시험용 임시 설정에만 남는다(실행기가 설정 폴더를 따로 둔다). 그래도 끝에 처음 값으로 돌린다.
            var st = AppSettings.Current;
            var keys0 = st.CaptureKeys;
            string after0 = st.CaptureAfter, folder0 = st.CaptureFolder, format0 = st.CaptureFormat, last0 = st.CaptureLast;
            bool quick0 = st.CaptureQuick, auto0 = st.CaptureAutoSave, all0 = st.CaptureAllScreens, magnifier0 = st.CaptureMagnifier, scrollAuto0 = st.CaptureScrollAuto;
            int fw0 = st.CaptureFixedW, fh0 = st.CaptureFixedH, delay0 = st.CaptureDelay;
            try
            {
                CapSelectChecks();
                CapSnapChecks();
                CapDeskChecks();
                CapSessionChecks();
                CapKeyChecks();
                CapHotkeyChecks();
                CapMarkChecks();
                CapStoreChecks();
                CapMenuChecks();
                CapEditorChecks();
                CapReadChecks();
                CapHistoryWindowChecks();
                CapShownWindowChecks();
                CapScrollChecks();
                CapScrollUiChecks();
                CapPinChecks();
                CapBundleChecks();
                CapSettingsChecks();
                CapRealScreenChecks();
                CapOverlayOnScreenChecks();
                CapSharpMonitorChecks();
                CapSharpZoomChecks();
                DpiChecks();
                CapScrollOnScreenChecks();
                CapPinOnScreenChecks();
                CapScrollBrowserChecks();
                CapPictures();
            }
            finally
            {
                st.CaptureKeys = keys0;
                st.CaptureAfter = after0;
                st.CaptureFolder = folder0;
                st.CaptureFormat = format0;
                st.CaptureLast = last0;
                st.CaptureQuick = quick0;
                st.CaptureAutoSave = auto0;
                st.CaptureAllScreens = all0;
                st.CaptureScrollAuto = scrollAuto0;
                st.CaptureMagnifier = magnifier0;
                st.CaptureFixedW = fw0;
                st.CaptureFixedH = fh0;
                st.CaptureDelay = delay0;
                SettingsWindow.Demo = false;
                CaptureStore.WaitIdle(15000);
            }
        }

        // ── 도우미 ──

        static string CapR(Rect? r)
        {
            if (r == null) return "없음";
            Rect v = r.Value;
            return v.X + "," + v.Y + " " + v.Width + "×" + v.Height;
        }

        static bool CapIs(Rect? r, double x, double y, double w, double h)
        {
            if (r == null) return false;
            Rect v = r.Value;
            return Math.Abs(v.X - x) < 0.001 && Math.Abs(v.Y - y) < 0.001 && Math.Abs(v.Width - w) < 0.001 && Math.Abs(v.Height - h) < 0.001;
        }

        static string CapPartText(CapturePart? p)
        {
            return p == null ? "없음" : p.Value.Kind + " " + p.Value.Real.X + "," + p.Value.Real.Y + " " + p.Value.Real.Width + "×" + p.Value.Real.Height;
        }

        /// 자리마다 색이 다른 그림(파랑 = x, 초록 = y, 빨강 = 60): 잘린 자리·가린 자리를 픽셀로 알아본다
        static BitmapSource CapGradient(int w, int h)
        {
            var px = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int i = (y * w + x) * 4;
                    px[i] = (byte)(x & 255);
                    px[i + 1] = (byte)(y & 255);
                    px[i + 2] = 60;
                    px[i + 3] = 255;
                }
            }
            var b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
            b.Freeze();
            return b;
        }

        /// 그림의 (x, y) 픽셀이 그 색인지(파랑·초록·빨강, 차이 tol까지)
        static bool CapPixel(Bgra b, int x, int y, int blue, int green, int red, int tol)
        {
            long i = ((long)y * b.W + x) * 4;
            return Math.Abs(b.P[i] - blue) <= tol && Math.Abs(b.P[i + 1] - green) <= tol && Math.Abs(b.P[i + 2] - red) <= tol;
        }

        static string CapPixelText(Bgra b, int x, int y)
        {
            long i = ((long)y * b.W + x) * 4;
            return "(" + x + "," + y + ")=" + b.P[i] + "," + b.P[i + 1] + "," + b.P[i + 2] + "," + b.P[i + 3];
        }

        static CaptureResult CapShot(int w, int h, DateTime t, string title)
        {
            return new CaptureResult { Image = CapGradient(w, h), Region = new Box(10, 20, w, h), Title = title, Time = t, Mode = "smart", Scale = 1.5 };
        }

        /// 지어낸 화면: 모니터 A(0,0 400×300, 밝은 회색 바탕에 파란 덩어리) + 100픽셀 빈 틈 + 모니터 B(500,50 300×200, 초록).
        /// A에는 창 하나(안에 칸, 그 안에 더 작은 칸)와 바탕 화면이 있다.
        static CaptureDesk CapFakeDesk()
        {
            int aw = 400, ah = 300, bw = 300, bh = 200;
            var a = new byte[aw * ah * 4];
            // 화면에서 읽은 넷째 값(빈칸)은 0이다
            for (int i = 0; i < a.Length; i += 4)
            {
                a[i] = 240;
                a[i + 1] = 240;
                a[i + 2] = 240;
            }
            for (int y = 80; y < 120; y++)
            {
                for (int x = 100; x < 150; x++)
                {
                    int i = (y * aw + x) * 4;
                    a[i] = 200;
                    a[i + 1] = 20;
                    a[i + 2] = 20;
                }
            }
            var b = new byte[bw * bh * 4];
            for (int i = 0; i < b.Length; i += 4)
            {
                b[i] = 10;
                b[i + 1] = 200;
                b[i + 2] = 10;
            }
            var desk = CaptureDesk.Fake(new List<Box> { new Box(0, 0, aw, ah), new Box(500, 50, bw, bh) }, new List<byte[]> { a, b }, 1.25);
            var win = new CaptureWin { Hwnd = new IntPtr(1), Real = new Box(50, 40, 300, 200), Raw = new Box(50, 40, 300, 200), Title = "가정통신문 초안 - 메모장", Class = "Test" };
            var kid = new CaptureWin { Hwnd = new IntPtr(2), Real = new Box(60, 80, 200, 100), Raw = new Box(60, 80, 200, 100), Parent = win, Class = "Test" };
            var inner = new CaptureWin { Hwnd = new IntPtr(3), Real = new Box(70, 90, 50, 30), Raw = new Box(70, 90, 50, 30), Parent = kid, Class = "Test" };
            kid.Kids.Add(inner);
            win.Kids.Add(kid);
            desk.Windows.Add(win);
            desk.Windows.Add(new CaptureWin { Hwnd = new IntPtr(9), Real = new Box(0, 0, aw, ah), Raw = new Box(0, 0, aw, ah), Class = "Progman", Desktop = true });
            return desk;
        }

        // ── 고르기 계산 ──

        static void CapSelectChecks()
        {
            // 모니터 두 대를 나란히 둔 판(왼쪽 모니터는 x가 음수다)
            var bounds = new Box(-1920, 0, 3840, 1080);
            var child = new CapturePart(new Box(200, 200, 100, 50), "child");
            var win = new CapturePart(new Box(150, 150, 400, 300), "window");
            var screen = new CapturePart(new Box(0, 0, 1920, 1080), "screen");
            Func<List<CapturePart>> parts = () => new List<CapturePart> { child, win, screen };

            // 끌어서 그리기
            var s = new CaptureSelect(bounds, "smart");
            s.Press(new Point(100, 100), 10);
            bool small = s.Move(new Point(101, 102), 3, null);
            Check("3픽셀 밑 움직임은 끌기로 보지 않는다", !small && s.Phase == CapturePhase.Pick, s.Phase.ToString());
            bool drew = s.Move(new Point(400, 300), 3, null);
            var rel = s.Release(new Point(400, 300));
            Check("끌면 그 네모가 고른 곳이 된다", drew && rel == CaptureRelease.Drawn && s.Phase == CapturePhase.Adjust && CapIs(s.Chosen, 100, 100, 300, 200), rel + " " + CapR(s.Chosen));
            s = new CaptureSelect(bounds, "area");
            s.Press(new Point(-100, 500), 10);
            s.Move(new Point(-700, 200), 3, null);
            rel = s.Release(new Point(-700, 200));
            Check("왼쪽 모니터(음수 좌표)에서 거꾸로 끌어도 맞다", rel == CaptureRelease.Drawn && CapIs(s.Chosen, -700, 200, 600, 300), CapR(s.Chosen));
            s = new CaptureSelect(bounds, "area");
            s.Press(new Point(1800, 1000), 10);
            s.Move(new Point(2500, 1500), 3, null);
            s.Release(new Point(2500, 1500));
            Check("화면 밖으로 끌면 화면 끝까지만 고른다", CapIs(s.Chosen, 1800, 1000, 120, 80), CapR(s.Chosen));
            s = new CaptureSelect(bounds, "area");
            s.Press(new Point(300, 300), 10);
            s.Move(new Point(500, 500), 3, null);
            s.Abort();
            Check("그리다 그만두면 고른 곳이 없다", s.Chosen == null && s.Phase == CapturePhase.Pick && !s.Pressed, CapR(s.Chosen));

            // 누르기(자동 인식한 자리)
            s = new CaptureSelect(bounds, "smart");
            s.SetParts(parts());
            Check("마우스 아래 가장 작은 칸부터 잡는다", s.Hover != null && s.Hover.Value.Real == child.Real, CapPartText(s.Hover));
            s.Press(new Point(210, 210), 10);
            s.Move(new Point(211, 211), 3, null);
            rel = s.Release(new Point(211, 211));
            Check("누르면 인식한 칸을 고른다", rel == CaptureRelease.Clicked && s.FromParts && CapIs(s.Chosen, 200, 200, 100, 50), rel + " " + CapR(s.Chosen));
            s = new CaptureSelect(bounds, "smart");
            s.SetParts(parts());
            s.Press(new Point(210, 210), 10);
            s.Move(new Point(216, 211), 3, null);
            rel = s.Release(new Point(216, 211));
            Check("점만큼만 그린 것은 누르기로 본다", rel == CaptureRelease.Clicked && CapIs(s.Chosen, 200, 200, 100, 50), rel + " " + CapR(s.Chosen));

            // 휠: 넓게·좁게
            s = new CaptureSelect(bounds, "smart");
            s.SetParts(parts());
            bool up1 = s.Wheel(1);
            var afterUp = s.Hover;
            bool up2 = s.Wheel(1), up3 = s.Wheel(1);
            Check("휠을 올리면 칸 → 창 → 화면으로 넓어지고 끝에서 멈춘다", up1 && afterUp.Value.Kind == "window" && up2 && !up3 && s.Hover.Value.Kind == "screen", CapPartText(afterUp) + " → " + CapPartText(s.Hover));
            bool down = s.Wheel(-9);
            Check("휠을 내리면 가장 작은 칸으로 돌아온다", down && s.Hover.Value.Kind == "child" && s.Level == 0, CapPartText(s.Hover));
            s.Wheel(1);
            s.SetParts(new List<CapturePart> { new CapturePart(new Box(260, 260, 40, 30), "child"), win, screen });
            Check("넓혀 둔 창은 그 창 안에서 마우스를 옮겨도 그대로", s.Hover.Value.Real == win.Real, CapPartText(s.Hover));
            s.SetParts(new List<CapturePart> { new CapturePart(new Box(900, 100, 300, 300), "window"), screen });
            Check("다른 창으로 가면 같은 종류(창)를 잡는다", s.Hover.Value.Kind == "window" && s.Hover.Value.Real.X == 900, CapPartText(s.Hover));
            s.SetParts(new List<CapturePart> { screen });
            s.SetParts(parts());
            Check("넓혀 둔 것이 풀리면 다시 가장 작은 칸부터", s.Hover.Value.Kind == "child", CapPartText(s.Hover));
            s = new CaptureSelect(bounds, "smart");
            s.SetParts(parts());
            s.Press(new Point(210, 210), 10);
            s.Release(new Point(210, 210));
            bool wide = s.Wheel(1);
            Check("눌러 고른 뒤에도 휠로 창까지 넓힌다", wide && CapIs(s.Chosen, 150, 150, 400, 300), CapR(s.Chosen));
            s.Nudge(1, 0);
            Check("손으로 다듬은 뒤에는 휠이 고른 곳을 바꾸지 않는다", !s.Wheel(1) && !s.FromParts && CapIs(s.Chosen, 151, 150, 400, 300), CapR(s.Chosen));

            // 고른 뒤 다른 곳을 누르면 그 자리의 것을 새로 고른다(앞서 고른 칸이 다시 잡히면 안 된다)
            s = new CaptureSelect(bounds, "smart");
            s.SetParts(parts());
            s.Press(new Point(210, 210), 10);
            s.Release(new Point(210, 210));
            s.Press(new Point(1500, 900), 10);
            bool askedParts = s.PressedOutside;
            s.SetParts(new List<CapturePart> { new CapturePart(new Box(1400, 800, 300, 200), "window"), screen });
            rel = s.Release(new Point(1500, 900));
            Check("고른 뒤 다른 곳을 누르면 그 자리의 창을 새로 고른다", askedParts && rel == CaptureRelease.Clicked && s.FromParts && CapIs(s.Chosen, 1400, 800, 300, 200), rel + " " + CapR(s.Chosen));
            s.Press(new Point(1500, 900), 10);
            bool insidePress = !s.PressedOutside && s.Held == AreaGrip.Inside;
            s.Release(new Point(1500, 900));
            Check("고른 곳 안을 누르면 그대로 둔다", insidePress && CapIs(s.Chosen, 1400, 800, 300, 200), CapR(s.Chosen));
            s.Press(new Point(100, 100), 10);
            s.SetParts(parts());
            s.Abort();
            Check("밖을 누르다 그만두면 고른 곳은 그대로, 휠은 엉뚱한 칸으로 바꾸지 않는다", CapIs(s.Chosen, 1400, 800, 300, 200) && !s.Wheel(1) && CapIs(s.Chosen, 1400, 800, 300, 200), CapR(s.Chosen));

            // 방식마다
            s = new CaptureSelect(bounds, "area");
            s.SetParts(parts());
            s.Press(new Point(210, 210), 10);
            rel = s.Release(new Point(210, 210));
            Check("직접 지정은 누르기만으로는 고르지 않는다", s.Hover == null && rel == CaptureRelease.Nothing && s.Chosen == null, rel.ToString());
            s = new CaptureSelect(bounds, "window");
            s.SetParts(new List<CapturePart> { win });
            s.Press(new Point(160, 160), 10);
            bool dragged = s.Move(new Point(500, 400), 3, null);
            rel = s.Release(new Point(500, 400));
            Check("창 방식은 끌어도 그리지 않고 누른 창을 고른다", !dragged && rel == CaptureRelease.Clicked && CapIs(s.Chosen, 150, 150, 400, 300), rel + " " + CapR(s.Chosen));
            Check("모르는 방식은 새 캡처로 본다", new CaptureSelect(bounds, "없는방식").Mode == "smart", null);

            // 크기 지정
            s = new CaptureSelect(bounds, "fixed");
            s.SetFixed(800, 600);
            s.Place(new Point(-1900, 10));
            Check("크기 지정 틀은 화면 안으로 밀린다", CapIs(s.Chosen, -1920, 0, 800, 600), CapR(s.Chosen));
            s.Place(new Point(500, 500));
            Check("크기 지정 틀은 마우스를 가운데로", CapIs(s.Chosen, 100, 200, 800, 600), CapR(s.Chosen));
            s.SetFixed(99999, 5);
            Check("크기 지정은 화면보다 클 수 없다", s.FixedW == 3840 && s.FixedH == 5 && s.Chosen.Value.Width == 3840 && s.Chosen.Value.Height == 5 && s.Chosen.Value.X == -1920, s.FixedW + "×" + s.FixedH + " " + CapR(s.Chosen));
            s.SetFixed(640, 480);
            s.Press(new Point(1000, 500), 10);
            rel = s.Release(new Point(1000, 500));
            Check("크기 지정은 누른 곳에 놓는다", rel == CaptureRelease.Clicked && s.Phase == CapturePhase.Adjust && CapIs(s.Chosen, 680, 260, 640, 480), rel + " " + CapR(s.Chosen));
            s.Nudge(-3, 2);
            s.Press(new Point(700, 300), 10);
            rel = s.Release(new Point(700, 300));
            Check("방향키로 다듬은 틀 안을 누르면 그 자리 그대로", rel == CaptureRelease.Clicked && CapIs(s.Chosen, 677, 262, 640, 480), CapR(s.Chosen));

            // 방향키: 옮기기·늘리기·줄이기
            s = new CaptureSelect(bounds, "smart");
            Check("고른 곳이 없으면 옮기기·늘리기·크기 적기가 듣지 않는다", !s.Nudge(1, 0) && !s.Grow(1, 1, 1, 1) && !s.Resize(10, 10) && s.Chosen == null, null);
            s.Choose(new Rect(1900, 1070, 20, 10), false);
            s.Nudge(10, 10);
            Check("옮기기는 화면 끝에서 멈춘다", CapIs(s.Chosen, 1900, 1070, 20, 10), CapR(s.Chosen));
            s.Nudge(-5, -5);
            Check("옮겨도 크기는 그대로", CapIs(s.Chosen, 1895, 1065, 20, 10), CapR(s.Chosen));
            s.Choose(new Rect(100, 100, 300, 200), false);
            s.Grow(0, 0, 10, 0);
            bool g1 = CapIs(s.Chosen, 100, 100, 310, 200);
            s.Grow(0, 0, -10, 5);
            bool g2 = CapIs(s.Chosen, 100, 100, 300, 205);
            s.Grow(5, 5, 0, 0);
            Check("한 변씩 늘리고 줄인다", g1 && g2 && CapIs(s.Chosen, 95, 95, 305, 210), CapR(s.Chosen));
            s.Grow(-999, -999, -999, -999);
            Check("네 변을 함께 줄이면 가운데 1픽셀까지만 줄어든다", CapIs(s.Chosen, 247, 199, 1, 1), CapR(s.Chosen));
            s.Choose(new Rect(100, 100, 5, 5), false);
            s.Grow(0, 0, -10, -10);
            bool right1 = CapIs(s.Chosen, 100, 100, 1, 1);
            s.Choose(new Rect(100, 100, 5, 5), false);
            s.Grow(-10, -10, 0, 0);
            Check("한 변만 줄이면 그 변만 멈춘다(반대쪽은 제자리)", right1 && CapIs(s.Chosen, 104, 104, 1, 1), CapR(s.Chosen));
            s.Choose(new Rect(-1920, 0, 5, 5), false);
            s.Grow(-10, -10, -10, -10);
            Check("화면 구석에서 줄여도 화면 밖으로 나가지 않는다", s.Chosen.Value.X >= -1920 && s.Chosen.Value.Y >= 0 && s.Chosen.Value.Right <= -1915 && s.Chosen.Value.Bottom <= 5 && s.Chosen.Value.Width == 1, CapR(s.Chosen));
            s.Choose(new Rect(-1920, 0, 100, 100), false);
            s.Grow(50, 50, 0, 0);
            Check("화면 끝에서는 더 늘어나지 않는다", CapIs(s.Chosen, -1920, 0, 100, 100), CapR(s.Chosen));
            s.Choose(new Rect(1800, 1000, 100, 50), false);
            s.Resize(500, 400);
            Check("크기를 적으면 화면 안으로 밀어 맞춘다", CapIs(s.Chosen, 1420, 680, 500, 400), CapR(s.Chosen));
            s.Resize(0, 99999);
            Check("적은 크기는 1픽셀부터 화면 크기까지", s.Chosen.Value.Width == 1 && s.Chosen.Value.Height == 1080 && s.Chosen.Value.Y == 0, CapR(s.Chosen));
            s.Choose(new Rect(-5000, -5000, 20000.4, 20000.6), false);
            Check("정해 둔 곳은 화면 안 정수 픽셀로 맞춘다", CapIs(s.Chosen, -1920, 0, 3840, 1080), CapR(s.Chosen));

            // 손잡이로 다듬기
            s = new CaptureSelect(bounds, "smart");
            s.Choose(new Rect(100, 100, 300, 200), false);
            s.Press(new Point(400, 300), 10);
            var corner = s.Held;
            s.Move(new Point(450, 360), 3, null);
            rel = s.Release(new Point(450, 360));
            Check("귀퉁이 손잡이로 크기를 바꾼다", corner == AreaGrip.BottomRight && rel == CaptureRelease.Nothing && s.Phase == CapturePhase.Adjust && CapIs(s.Chosen, 100, 100, 350, 260), corner + " " + CapR(s.Chosen));
            s.Press(new Point(250, 200), 10);
            var mid = s.Held;
            s.Move(new Point(270, 190), 3, null);
            s.Release(new Point(270, 190));
            Check("안쪽을 끌면 옮긴다", mid == AreaGrip.Inside && CapIs(s.Chosen, 120, 90, 350, 260), mid + " " + CapR(s.Chosen));
            s.Press(new Point(120, 200), 10);
            var side = s.Held;
            s.Move(new Point(60, 500), 3, null);
            bool widened = CapIs(s.Chosen, 60, 90, 410, 260);
            s.Abort();
            Check("변 손잡이는 그 변만 움직이고, 끌다 그만두면 끌기 전으로", side == AreaGrip.Left && widened && s.Phase == CapturePhase.Adjust && CapIs(s.Chosen, 120, 90, 350, 260), side + " " + CapR(s.Chosen));
            s.Reset();
            Check("다시 고르기로 돌아가면 고른 곳이 없다", s.Chosen == null && s.Phase == CapturePhase.Pick, null);
        }

        static void CapSnapChecks()
        {
            var boxes = new List<Box> { new Box(100, 100, 200, 100) };
            Point a = CaptureSnap.Apply(new Point(105, 150), boxes, 8);
            Point b = CaptureSnap.Apply(new Point(296, 204), boxes, 8);
            Point c = CaptureSnap.Apply(new Point(120, 150), boxes, 8);
            Point d = CaptureSnap.Apply(new Point(103, 500), boxes, 8);
            Check("가장자리 가까이에서는 붙는다", a == new Point(100, 150) && b == new Point(300, 200), a + " / " + b);
            Check("멀면 붙지 않는다", c == new Point(120, 150) && d == new Point(103, 500), c + " / " + d);
            boxes.Add(new Box(104, 100, 50, 100));
            Point e = CaptureSnap.Apply(new Point(103, 150), boxes, 8);
            Check("여럿이면 더 가까운 가장자리에 붙는다", e.X == 104, e.ToString());
            var s = new CaptureSelect(new Box(0, 0, 1920, 1080), "area");
            var win = new List<Box> { new Box(150, 120, 1000, 700) };
            Func<Point, Point> snap = p => CaptureSnap.Apply(p, win, 12);
            s.Press(new Point(153, 123), 10);
            s.Move(new Point(600, 500), 4.5, snap);
            s.Move(new Point(1147, 817), 4.5, snap);
            s.Release(new Point(1147, 817));
            Check("창 가장자리 가까이에서 끌면 창에 딱 맞는다", CapIs(s.Chosen, 150, 120, 1000, 700), CapR(s.Chosen));
        }

        // ── 얼린 화면에서 찾기·자르기 ──

        static void CapDeskChecks()
        {
            var desk = CapFakeDesk();
            Check("모니터를 모두 감싸는 범위", desk.Bounds == new Box(0, 0, 800, 300), desk.Bounds.ToString());
            Check("점이 있는 모니터를 찾는다", desk.ScreenAt(new Point(10, 10)).Device == "TEST0" && desk.ScreenAt(new Point(799, 249)).Device == "TEST1", null);
            Check("모니터 사이 빈 곳은 가까운 모니터로", desk.ScreenAt(new Point(420, 100)).Device == "TEST0" && desk.ScreenAt(new Point(480, 100)).Device == "TEST1", null);
            var screenA = desk.Screens[0];
            Point dip = screenA.ToDip(new Point(125, 250));
            Check("실제 픽셀을 화면 배율로 나눈 창 좌표로 바꾼다", Math.Abs(screenA.Scale - 1.25) < 0.001 && Math.Abs(dip.X - 100) < 0.001 && Math.Abs(dip.Y - 200) < 0.001, screenA.Scale + " " + dip);

            // 모니터 둘과 빈 틈에 걸친 그림
            var px = desk.Pixels(new Box(350, 0, 200, 100));
            bool onA = CapPixel(px, 10, 10, 240, 240, 240, 0) && px.P[(10 * 200 + 10) * 4 + 3] == 255;
            bool gap = px.P[(10 * 200 + 100) * 4 + 3] == 0;
            bool onB = CapPixel(px, 160, 60, 10, 200, 10, 0) && px.P[(60 * 200 + 160) * 4 + 3] == 255;
            bool aboveB = px.P[(10 * 200 + 160) * 4 + 3] == 0;
            Check("모니터에 걸쳐 찍으면 모니터 자리는 불투명, 빈 틈은 투명", px.W == 200 && px.H == 100 && onA && gap && onB && aboveB, CapPixelText(px, 10, 10) + " " + CapPixelText(px, 100, 10) + " " + CapPixelText(px, 160, 60) + " " + CapPixelText(px, 160, 10));
            var img = desk.Crop(new Box(100, 80, 50, 40));
            var block = Bgra.From(img);
            Check("고른 곳만 그대로 잘라 낸다", img.PixelWidth == 50 && img.PixelHeight == 40 && img.IsFrozen && CapPixel(block, 0, 0, 200, 20, 20, 0) && CapPixel(block, 49, 39, 200, 20, 20, 0), CapPixelText(block, 0, 0));
            Color onBlock = desk.ColorAt(new Point(100.5, 80.5)), off = desk.ColorAt(new Point(450, 100));
            Check("점의 색을 읽는다(모니터 밖은 검정)", onBlock == Color.FromRgb(20, 20, 200) && off == Colors.Black, onBlock + " " + off);

            // 창 → 칸 → 더 안쪽 칸
            var at = new Point(75, 95);
            var path = desk.PathAt(at);
            Check("점을 덮는 창과 칸을 바깥부터 따라 내려간다", path.Count == 3 && path[0].Title == "가정통신문 초안 - 메모장" && path[2].Real == new Box(70, 90, 50, 30), path.Count + "단계");
            var smart = desk.PartsAt(at, "smart", null);
            Check("새 캡처: 작은 칸 → 칸 → 창 → 모니터", string.Join(",", smart.Select(x => x.Kind)) == "child,child,window,screen" && smart[0].Real == new Box(70, 90, 50, 30) && smart[3].Real == new Box(0, 0, 400, 300), string.Join(",", smart.Select(x => x.Kind)));
            var unit = desk.PartsAt(at, "unit", null);
            var window = desk.PartsAt(at, "window", null);
            Check("단위 영역은 칸·창만, 창 방식은 창만", string.Join(",", unit.Select(x => x.Kind)) == "child,child,window" && window.Count == 1 && window[0].Kind == "window" && window[0].Real == new Box(50, 40, 300, 200), string.Join(",", unit.Select(x => x.Kind)) + " / " + string.Join(",", window.Select(x => x.Kind)));
            var bare = new Point(380, 290);
            Check("바탕 화면에서는 어느 방식이든 모니터 하나", desk.PartsAt(bare, "smart", null).Count == 1 && desk.PartsAt(bare, "unit", null)[0].Kind == "screen" && desk.PartsAt(bare, "window", null)[0].Real == new Box(0, 0, 400, 300), null);
            // UI 자동화로 더 찾은 칸(바깥쪽부터 온다)
            var extra = new List<Box> { new Box(62, 82, 100, 60), new Box(72, 92, 20, 10) };
            var withUi = desk.PartsAt(at, "smart", extra);
            Check("더 찾은 칸을 넓이 차례로 끼워 넣는다", string.Join(",", withUi.Select(x => x.Kind)) == "ui,child,ui,child,window,screen" && withUi[0].Real == new Box(72, 92, 20, 10), string.Join(",", withUi.Select(x => x.Kind)));
            Check("창 방식은 더 찾은 칸을 쓰지 않는다", desk.PartsAt(at, "window", extra).Count == 1, null);
            Check("찍은 곳의 창 이름을 안다(바탕 화면은 이름 없음)", desk.TitleAt(new Point(60, 50)) == "가정통신문 초안 - 메모장" && desk.TitleAt(bare) == "" && desk.TitleAt(new Point(600, 100)) == "", desk.TitleAt(new Point(60, 50)));
            var snaps = desk.SnapBoxesNear(at);
            Check("끌 때 붙을 가장자리: 창·칸·모니터(바탕 화면 창은 빼고)", snaps.Contains(new Box(50, 40, 300, 200)) && snaps.Contains(new Box(60, 80, 200, 100)) && snaps.Contains(new Box(70, 90, 50, 30)) && snaps.Contains(new Box(500, 50, 300, 200)) && snaps.Count == 5, snaps.Count + "개");

            // 자리 다듬기
            var raw = new List<CapturePart>
            {
                new CapturePart(new Box(60, 80, 200, 100), "child"),
                new CapturePart(new Box(61, 81, 199, 99), "ui"),
                new CapturePart(new Box(0, 0, 3, 50), "ui"),
                new CapturePart(new Box(-50, -50, 100, 100), "window"),
                new CapturePart(new Box(900, 900, 50, 50), "window")
            };
            var tidy = CaptureDesk.Tidy(raw, new Box(0, 0, 800, 300));
            Check("자리 다듬기: 화면 밖은 자르고, 아주 작거나 거의 같은 자리는 뺀다", tidy.Count == 2 && tidy[0].Real == new Box(0, 0, 50, 50) && tidy[1].Real == new Box(61, 81, 199, 99), string.Join(" | ", tidy.Select(x => x.Kind + " " + x.Real)));

            // 내용에 맞추기
            Box trimmed = desk.Trim(new Box(50, 40, 300, 200), 10);
            Check("내용에 맞추기: 둘레의 한 가지 바탕색을 걷어 낸다", trimmed == new Box(100, 80, 50, 40), trimmed.ToString());
            Check("모두 바탕색이면 그대로 둔다", desk.Trim(new Box(200, 150, 100, 100), 10) == new Box(200, 150, 100, 100) && desk.Trim(new Box(100, 80, 50, 40), 10) == new Box(100, 80, 50, 40), null);
            var noisy = new Bgra(40, 30);
            for (int y = 0; y < 30; y++)
            {
                for (int x = 0; x < 40; x++)
                {
                    // 바탕에 눈에 안 띄는 얼룩(JPEG 자국 같은 것): 어느 줄·칸도 한 가지 색이 아니다
                    int i = (y * 40 + x) * 4;
                    byte v = (byte)(250 + (x * 7 + y * 3) % 5);
                    noisy.P[i] = v;
                    noisy.P[i + 1] = 252;
                    noisy.P[i + 2] = v;
                    noisy.P[i + 3] = 255;
                }
            }
            for (int y = 5; y < 15; y++)
            {
                for (int x = 10; x < 20; x++)
                {
                    int i = (y * 40 + x) * 4;
                    noisy.P[i] = noisy.P[i + 1] = noisy.P[i + 2] = 30;
                }
            }
            Box content = CaptureDesk.TrimPixels(noisy, 6);
            Check("바탕에 옅은 얼룩이 있어도 내용만 남긴다", content == new Box(10, 5, 10, 10), content.ToString());
            Check("얼룩보다 엄격하게 보면 걷어 내지 않는다", CaptureDesk.TrimPixels(noisy, 0) == new Box(0, 0, 40, 30), CaptureDesk.TrimPixels(noisy, 0).ToString());
            Check("아주 작은 그림은 그대로", CaptureDesk.TrimPixels(new Bgra(2, 2), 6) == new Box(0, 0, 2, 2), null);

            // 지난 영역 글
            Box parsed;
            bool okBox = CaptureUi.TryParseBox(CaptureUi.FormatBox(new Box(-1920, 30, 640, 480)), out parsed) && parsed == new Box(-1920, 30, 640, 480);
            Box none;
            Check("지난 영역을 글로 적고 다시 읽는다(음수 좌표도)", okBox && CaptureUi.FormatBox(new Box(1, 2, 3, 4)) == "1,2,3,4", parsed.ToString());
            Check("잘못된 영역 글은 읽지 않는다", !CaptureUi.TryParseBox("", out none) && !CaptureUi.TryParseBox(null, out none) && !CaptureUi.TryParseBox("1,2,3", out none) && !CaptureUi.TryParseBox("1,2,0,5", out none) && !CaptureUi.TryParseBox("a,b,c,d", out none) && !CaptureUi.TryParseBox("1,2,3,-4", out none), null);

            // 찍은 뒤 할 일
            bool copy, edit, save;
            CaptureUi.Plan("", "both", false, out copy, out edit, out save);
            bool both = copy && edit && !save;
            CaptureUi.Plan(null, "copy", true, out copy, out edit, out save);
            bool copyOnly = copy && !edit && save;
            CaptureUi.Plan("", "editor", false, out copy, out edit, out save);
            bool editOnly = !copy && edit && !save;
            Check("찍은 뒤: 설정대로 복사·결과 창·파일 저장을 정한다", both && copyOnly && editOnly, both + " " + copyOnly + " " + editOnly);
            CaptureUi.Plan("copy", "editor", true, out copy, out edit, out save);
            bool barCopy = copy && !edit && !save;
            CaptureUi.Plan("save", "both", false, out copy, out edit, out save);
            bool barSave = !copy && !edit && save;
            CaptureUi.Plan("edit", "copy", true, out copy, out edit, out save);
            bool barEdit = !copy && edit && !save;
            Check("고르기 막대에서 [복사]·[저장]을 누르면 그것만 한다", barCopy && barSave && barEdit, barCopy + " " + barSave + " " + barEdit);
            Check("저장 파일 이름은 찍은 때", CaptureUi.FileName(new DateTime(2026, 11, 30, 14, 5, 32), ".png") == "캡처 2026-11-30 14.05.32.png", CaptureUi.FileName(new DateTime(2026, 11, 30, 14, 5, 32), ".png"));
            var jpg = CaptureUi.Encode(desk.Crop(new Box(350, 0, 200, 100)), "jpg");
            var png = CaptureUi.Encode(desk.Crop(new Box(350, 0, 200, 100)), "png");
            Check("PNG·JPG로 저장할 바이트를 만든다", png.Length > 8 && png[0] == 0x89 && png[1] == 0x50 && jpg.Length > 4 && jpg[0] == 0xFF && jpg[1] == 0xD8, png.Length + " / " + jpg.Length);
        }

        // ── 고르기 한 번(가짜 화면에서 마우스·키를 그대로) ──

        static void CapSessionChecks()
        {
            var st = AppSettings.Current;
            st.CaptureQuick = false;
            st.CaptureFixedW = 640;
            st.CaptureFixedH = 480;
            st.CaptureLast = "100,100,300,200";
            // 예시 화면(1920×1080, 150%): 위에 '학급 시간표' 창(980,420 760×520, 안에 칸 1004,504 712×180),
            // 아래에 '가정통신문 초안 - 메모장' 창(150,120 1000×700, 안에 칸 174,204 952×300), 맨 아래 작업 표시줄
            var desk = CaptureUi.DemoDesk();
            CaptureResult got = null;
            int ended = 0;
            Action<CaptureResult> done = delegate (CaptureResult r)
            {
                got = r;
                ended++;
            };

            var ses = new CaptureSession(desk, "smart", true);
            ses.Done = done;
            ses.MoveTo(new Point(700, 300));
            Check("마우스를 올리면 그 아래 칸을 잡는다", ses.Select.Hover != null && ses.Select.Hover.Value.Real == new Box(174, 204, 952, 300) && ses.Select.Hover.Value.Kind == "child", CapPartText(ses.Select.Hover));
            ses.HandleKey(Key.Left, NoMods);
            bool one = ses.Mouse == new Point(699, 300);
            ses.HandleKey(Key.Down, Shift);
            Check("고르기 전 방향키는 마우스를 1픽셀(Shift는 10픽셀)씩 옮긴다", one && ses.Mouse == new Point(699, 310), ses.Mouse.ToString());
            ses.HandleKey(Key.PageUp, NoMods);
            bool toWindow = ses.Select.Hover.Value.Kind == "window";
            ses.HandleKey(Key.PageDown, NoMods);
            Check("PageUp·PageDown으로 넓게·좁게", toWindow && ses.Select.Hover.Value.Kind == "child", CapPartText(ses.Select.Hover));
            ses.PressAt(new Point(700, 300), 1);
            ses.ReleaseAt(new Point(700, 300), null);
            Check("누르면 그 칸을 고르고, 다듬을 수 있게 기다린다", ended == 0 && ses.Select.Phase == CapturePhase.Adjust && CapIs(ses.Select.Chosen, 174, 204, 952, 300), CapR(ses.Select.Chosen));
            ses.PressAt(new Point(1300, 600), 1);
            ses.ReleaseAt(new Point(1300, 600), null);
            Check("고른 뒤 다른 창의 칸을 누르면 그 칸으로 바뀐다", ended == 0 && CapIs(ses.Select.Chosen, 1004, 504, 712, 180), CapR(ses.Select.Chosen));

            // 키로 다듬기
            ses.HandleKey(Key.Right, Ctrl);
            bool growRight = CapIs(ses.Select.Chosen, 1004, 504, 713, 180);
            ses.HandleKey(Key.Left, Ctrl | Shift);
            bool shrinkRight = CapIs(ses.Select.Chosen, 1004, 504, 703, 180);
            ses.HandleKey(Key.Down, Ctrl);
            Check("Ctrl+방향키: 오른쪽·아래 변을 늘리고 줄인다(Shift는 10픽셀)", growRight && shrinkRight && CapIs(ses.Select.Chosen, 1004, 504, 703, 181), CapR(ses.Select.Chosen));
            ses.HandleKey(Key.Up, Alt);
            bool growTop = CapIs(ses.Select.Chosen, 1004, 503, 703, 182);
            ses.HandleKey(Key.Right, Alt | Shift);
            Check("Alt+방향키: 왼쪽·위 변을 늘리고 줄인다", growTop && CapIs(ses.Select.Chosen, 1014, 503, 693, 182), CapR(ses.Select.Chosen));
            ses.HandleKey(Key.Left, NoMods);
            bool moved1 = CapIs(ses.Select.Chosen, 1013, 503, 693, 182);
            ses.HandleKey(Key.Down, Shift);
            Check("방향키: 크기는 그대로 옮긴다", moved1 && CapIs(ses.Select.Chosen, 1013, 513, 693, 182), CapR(ses.Select.Chosen));
            ses.HandleKey(Key.OemPlus, NoMods);
            bool plus = CapIs(ses.Select.Chosen, 1012, 512, 695, 184);
            ses.HandleKey(Key.OemMinus, Shift);
            Check("+ · - : 네 변을 함께 늘리고 줄인다", plus && CapIs(ses.Select.Chosen, 1022, 522, 675, 164), CapR(ses.Select.Chosen));
            ses.HandleKey(Key.L, NoMods);
            Check("L: 지난번에 찍은 곳", CapIs(ses.Select.Chosen, 100, 100, 300, 200), CapR(ses.Select.Chosen));
            ses.HandleKey(Key.A, Ctrl);
            Check("Ctrl+A: 마우스가 있는 모니터 전체", CapIs(ses.Select.Chosen, 0, 0, 1920, 1080), CapR(ses.Select.Chosen));
            ses.RightPressed();
            Check("오른쪽 단추: 고른 곳을 버리고 다시 고르기", ended == 0 && ses.Select.Chosen == null && ses.Select.Phase == CapturePhase.Pick, null);
            ses.HandleKey(Key.Tab, NoMods);
            bool area = ses.Select.Mode == "area";
            ses.HandleKey(Key.Tab, Shift);
            Check("Tab: 방식을 차례로 바꾼다", area && ses.Select.Mode == "smart", ses.Select.Mode);
            // 인식한 칸에서 바로 키로 늘리기(누르지 않고)
            ses.MoveTo(new Point(700, 300));
            ses.HandleKey(Key.Right, Ctrl);
            Check("고르기 전에 Ctrl+방향키를 누르면 잡힌 칸에서 바로 늘린다", ses.Select.Phase == CapturePhase.Adjust && CapIs(ses.Select.Chosen, 174, 204, 953, 300), CapR(ses.Select.Chosen));
            ses.HandleKey(Key.Left, Ctrl);
            ses.HandleKey(Key.Enter, NoMods);
            bool finished = ended == 1 && got != null && got.Region == new Box(174, 204, 952, 300) && got.Image.PixelWidth == 952 && got.Image.PixelHeight == 300;
            Check("Enter: 고른 곳을 찍는다", finished && got.How == "" && got.Mode == "smart", got == null ? "없음" : got.Region + " " + got.How);
            Check("찍은 창 이름과 그 모니터 배율을 함께 넘긴다", got != null && got.Title == "가정통신문 초안 - 메모장" && Math.Abs(got.Scale - 1.5) < 0.001 && got.Image.IsFrozen, got == null ? "없음" : got.Title + " " + got.Scale);
            Check("끝난 뒤에는 키가 듣지 않는다", !ses.HandleKey(Key.Enter, NoMods) && ended == 1, null);

            // 끌어서 그리기: 창 가장자리에 붙는다
            got = null;
            ended = 0;
            ses = new CaptureSession(desk, "smart", true);
            ses.Done = done;
            ses.MoveTo(new Point(153, 123));
            ses.PressAt(new Point(153, 123), 1);
            ses.MoveTo(new Point(600, 500));
            ses.MoveTo(new Point(1147, 817));
            ses.ReleaseAt(new Point(1147, 817), null);
            Check("창 가장자리 가까이에서 끌면 창에 딱 맞는다(고르기 화면)", ended == 0 && CapIs(ses.Select.Chosen, 150, 120, 1000, 700), CapR(ses.Select.Chosen));
            ses.PressAt(new Point(600, 400), 2);
            Check("고른 곳을 두 번 누르면 찍는다", ended == 1 && got != null && got.Region == new Box(150, 120, 1000, 700), got == null ? "없음" : got.Region.ToString());

            // 고르기 막대의 [복사]·[저장]에 해당하는 키
            got = null;
            ended = 0;
            ses = new CaptureSession(desk, "area", true);
            ses.Done = done;
            ses.MoveTo(new Point(300, 300));
            bool nothingYet = !ses.HandleKey(Key.F5, NoMods);
            ses.HandleKey(Key.Enter, NoMods);
            bool noPick = ended == 0;
            ses.PressAt(new Point(300, 300), 1);
            ses.MoveTo(new Point(500, 450));
            ses.ReleaseAt(new Point(500, 450), null);
            ses.HandleKey(Key.C, Ctrl);
            Check("직접 지정: 고르기 전 Enter는 아무것도 찍지 않고, 끌고 Ctrl+C면 복사로 찍는다", nothingYet && noPick && ended == 1 && got != null && got.How == "copy" && got.Region.Width == 200 && got.Region.Height == 150, got == null ? "없음" : got.Region + " " + got.How);
            got = null;
            ended = 0;
            ses = new CaptureSession(desk, "smart", true);
            ses.Done = done;
            ses.MoveTo(new Point(700, 300));
            ses.HandleKey(Key.S, Ctrl);
            Check("Ctrl+S: 잡힌 칸을 파일로 찍는다", ended == 1 && got != null && got.How == "save" && got.Region == new Box(174, 204, 952, 300), got == null ? "없음" : got.Region + " " + got.How);

            // 바로 찍는 방식
            got = null;
            ended = 0;
            ses = new CaptureSession(desk, "window", true);
            ses.Done = done;
            ses.MoveTo(new Point(700, 300));
            bool onlyWindow = ses.Select.Parts.Count == 1 && ses.Select.Hover.Value.Kind == "window";
            ses.PressAt(new Point(700, 300), 1);
            ses.ReleaseAt(new Point(700, 300), null);
            Check("창 방식: 누르면 그 창을 바로 찍는다", onlyWindow && ended == 1 && got != null && got.Region == new Box(150, 120, 1000, 700) && got.Mode == "window", got == null ? "없음" : got.Region.ToString());
            got = null;
            ended = 0;
            ses = new CaptureSession(desk, "fixed", true);
            ses.Done = done;
            ses.MoveTo(new Point(960, 540));
            bool placed = CapIs(ses.Select.Chosen, 640, 300, 640, 480);
            ses.HandleKey(Key.Right, NoMods);
            ses.HandleKey(Key.Up, Shift);
            bool nudged = CapIs(ses.Select.Chosen, 641, 290, 640, 480);
            ses.HandleKey(Key.Enter, NoMods);
            Check("크기 지정: 정한 크기의 틀이 마우스를 따라오고, 방향키로 다듬어 찍는다", placed && nudged && ended == 1 && got != null && got.Region == new Box(641, 290, 640, 480), got == null ? "없음" : got.Region.ToString());
            st.CaptureQuick = true;
            got = null;
            ended = 0;
            ses = new CaptureSession(desk, "smart", true);
            ses.Done = done;
            ses.MoveTo(new Point(300, 900));
            ses.PressAt(new Point(300, 900), 1);
            ses.MoveTo(new Point(400, 960));
            ses.ReleaseAt(new Point(400, 960), null);
            Check("'고르자마자 바로 찍기'를 켜면 끌기를 마치는 순간 찍는다", ended == 1 && got != null && got.Region.Width > 90 && got.Region.Height > 50, got == null ? "없음" : got.Region.ToString());
            st.CaptureQuick = false;

            // 그만두기
            got = new CaptureResult();
            ended = 0;
            ses = new CaptureSession(desk, "smart", true);
            ses.Done = done;
            ses.MoveTo(new Point(700, 300));
            ses.PressAt(new Point(700, 300), 1);
            ses.MoveTo(new Point(900, 500));
            ses.HandleKey(Key.Escape, NoMods);
            bool stillOn = ended == 0 && ses.Select.Chosen == null && !ses.Select.Pressed;
            ses.HandleKey(Key.Escape, NoMods);
            Check("Esc: 끄는 중이면 끌기만 그만두고, 한 번 더 누르면 캡처를 그만둔다", stillOn && ended == 1 && got == null, ended + "번");
            got = new CaptureResult();
            ended = 0;
            ses = new CaptureSession(desk, "smart", true);
            ses.Done = done;
            ses.MoveTo(new Point(700, 300));
            ses.RightPressed();
            Check("고르기 전 오른쪽 단추: 캡처를 그만둔다", ended == 1 && got == null, null);

            // 내용에 맞추기(F)
            got = null;
            ended = 0;
            ses = new CaptureSession(CapFakeDesk(), "smart", true);
            ses.Done = done;
            ses.MoveTo(new Point(300, 200));
            ses.Select.Choose(new Rect(50, 40, 300, 200), false);
            ses.HandleKey(Key.F, NoMods);
            bool fit = CapIs(ses.Select.Chosen, 100, 80, 50, 40);
            ses.HandleKey(Key.F, NoMods);
            Check("F: 둘레의 빈 바탕을 걷어 내고, 더 걷을 것이 없으면 그대로 둔다", fit && CapIs(ses.Select.Chosen, 100, 80, 50, 40), CapR(ses.Select.Chosen));
            ses.Select.Choose(new Rect(350, 0, 200, 100), false);
            ses.HandleKey(Key.Enter, NoMods);
            var span = got == null ? null : Bgra.From(got.Image);
            Check("모니터 둘에 걸쳐 고르면 걸친 대로 찍는다", ended == 1 && span != null && span.W == 200 && span.H == 100 && span.P[(10 * 200 + 100) * 4 + 3] == 0 && CapPixel(span, 160, 60, 10, 200, 10, 0), span == null ? "없음" : CapPixelText(span, 100, 10));
        }

        // ── 단축키 ──

        static void CapKeyChecks()
        {
            Check("키 글을 바른 꼴로 고친다", CaptureKeys.Normalize("ctrl + shift + x") == "Ctrl+Shift+X" && CaptureKeys.Normalize("Shift+Ctrl+x") == "Ctrl+Shift+X" && CaptureKeys.Normalize("win+alt+f9") == "Alt+Win+F9" && CaptureKeys.Normalize("PrtScn") == "PrtSc",
                CaptureKeys.Normalize("ctrl + shift + x") + " " + CaptureKeys.Normalize("win+alt+f9") + " " + CaptureKeys.Normalize("PrtScn"));
            Check("쓸 수 없는 키 글은 버린다", CaptureKeys.Normalize("Ctrl+C") == null && CaptureKeys.Normalize("X") == null && CaptureKeys.Normalize("Shift+A") == null && CaptureKeys.Normalize("Ctrl+Alt+") == null && CaptureKeys.Normalize("Foo+X") == null && CaptureKeys.Normalize("") == null && CaptureKeys.Normalize("Ctrl+없는키") == null, null);
            Check("늘 쓰는 키(Ctrl+C 등)와 Alt+F4는 고를 수 없다", CaptureKeys.Problem(Ctrl, Key.C) != null && CaptureKeys.Problem(Ctrl, Key.V) != null && CaptureKeys.Problem(Ctrl, Key.S) != null && CaptureKeys.Problem(Alt, Key.F4) != null, null);
            Check("글자·숫자 하나만은 고를 수 없다(Shift만 붙여도)", CaptureKeys.Problem(NoMods, Key.A) != null && CaptureKeys.Problem(Shift, Key.A) != null && CaptureKeys.Problem(NoMods, Key.D1) != null && CaptureKeys.Problem(NoMods, Key.Space) != null, null);
            Check("F키·PrtSc는 하나만으로도, 글자는 Ctrl·Alt·Win과 함께면 고를 수 있다", CaptureKeys.Problem(NoMods, Key.F9) == null && CaptureKeys.Problem(NoMods, Key.PrintScreen) == null && CaptureKeys.Problem(Ctrl | Shift, Key.X) == null && CaptureKeys.Problem(Ctrl | Shift, Key.C) == null && CaptureKeys.Problem(Alt, Key.A) == null && CaptureKeys.Problem(ModifierKeys.Windows | Shift, Key.S) == null, null);
            Check("Ctrl·Shift만 누른 것은 키가 아니다", CaptureKeys.Problem(Ctrl, Key.LeftCtrl) != null && CaptureKeys.Problem(Ctrl | Shift, Key.LeftShift) != null && CaptureKeys.Problem(NoMods, Key.None) != null && CaptureKeys.IsModifier(Key.ImeProcessed), null);
            uint mods, vk;
            bool parsed = CaptureKeys.TryParse("Ctrl+Shift+X", out mods, out vk);
            Check("윈도우에 걸 값으로 바꾼다", parsed && mods == 6 && vk == 0x58, mods + " " + vk);
            Check("보기 좋게 띄운 글", CaptureKeys.Pretty("Ctrl+Shift+X") == "Ctrl + Shift + X" && CaptureKeys.Pretty("") == "" && CaptureKeys.Format(Ctrl | Alt, Key.OemPlus) == "Ctrl+Alt+=" && CaptureKeys.Normalize("Ctrl+Alt+=") == "Ctrl+Alt+=", CaptureKeys.Format(Ctrl | Alt, Key.OemPlus));
            Check("단축키 방식과 시작 방식의 차례가 같다", CaptureKeys.Modes.SequenceEqual(CaptureUi.StartIds) && CaptureUi.StartLabels.Length == CaptureUi.StartIds.Length && CaptureUi.LabelOf("smart") == "새 캡처", null);

            var st = AppSettings.Current;
            st.CaptureKeys = null;
            Check("처음에는 새 캡처 Ctrl+Alt+S · 화면 확대 Ctrl+Alt+Z · 화면에 그리기 Ctrl+Alt+D · 대신 말하기 Ctrl+Alt+M", CaptureKeys.Current().Count == 4 && CaptureKeys.TextOf("smart") == "Ctrl+Alt+S" && CaptureKeys.TextOf("zoom") == "Ctrl+Alt+Z" && CaptureKeys.TextOf("draw") == "Ctrl+Alt+D" && CaptureKeys.TextOf("say") == "Ctrl+Alt+M" && CaptureKeys.TextOf("area") == "" && CaptureKeys.TextOf(null) == "" && CaptureKeys.Signature(null) == "(기본)", CaptureKeys.TextOf("smart"));
            string moved;
            var map = CaptureKeys.With("area", "ctrl+alt+s", out moved);
            Check("다른 방식이 쓰던 키를 고르면 그쪽은 끄고 알려 준다", map != null && map["area"] == "Ctrl+Alt+S" && map["smart"] == "" && moved == "smart" && map.Count == CaptureKeys.All.Length, moved);
            string none;
            Check("쓸 수 없는 키·모르는 방식은 받지 않는다", CaptureKeys.With("area", "Ctrl+C", out none) == null && CaptureKeys.With("없는방식", "F9", out none) == null, null);
            var off = CaptureKeys.With("smart", "", out moved);
            st.CaptureKeys = off;
            Check("끄면 꺼진 채로 남는다(처음 키가 되살아나지 않는다)", off != null && moved == null && CaptureKeys.Current().Count == 3 && CaptureKeys.TextOf("smart") == "" && off["zoom"] == "Ctrl+Alt+Z", null);
            Check("표를 한 줄 글로(열 때 값과 견준다)", CaptureKeys.Signature(map) == "smart=|area=Ctrl+Alt+S|window=|unit=|full=|fixed=|scroll=|pin=|zoom=Ctrl+Alt+Z|draw=Ctrl+Alt+D|last=|delay=|history=|say=Ctrl+Alt+M" && CaptureKeys.Signature(map) != CaptureKeys.Signature(off), CaptureKeys.Signature(map));
            st.CaptureKeys = new Dictionary<string, string> { { "smart", "Ctrl+Shift+X" }, { "area", "ctrl+shift+x" }, { "window", "Ctrl+C" }, { "없는방식", "F9" }, { "full", "f9" } };
            var cur = CaptureKeys.Current();
            Check("설정 파일의 겹친 키·잘못된 키·모르는 방식은 뺀다(화면 확대·그리기·대신 말하기는 처음 키)", cur.Count == 5 && cur["smart"] == "Ctrl+Shift+X" && cur["full"] == "F9" && cur["zoom"] == "Ctrl+Alt+Z", string.Join(",", cur.Select(kv => kv.Key + "=" + kv.Value)));
            st.CaptureKeys = null;
        }

        static void CapHotkeyChecks()
        {
            var st = AppSettings.Current;
            // 시험용으로 아무도 안 쓸 만한 키 두 개를 고른다(이미 누가 쓰고 있으면 다음 것)
            var free = new List<string>();
            for (int f = 24; f >= 13 && free.Count < 2; f--)
            {
                string k = "Ctrl+Alt+Shift+F" + f;
                uint m, v;
                if (!CaptureKeys.TryParse(k, out m, out v)) continue;
                if (!RegisterHotKey(IntPtr.Zero, 0x7A00, m, v)) continue;
                UnregisterHotKey(IntPtr.Zero, 0x7A00);
                free.Add(k);
            }
            if (free.Count < 2)
            {
                Check("시험에 쓸 빈 단축키를 찾는다", false, "Ctrl+Alt+Shift+F13~F24를 모두 다른 프로그램이 쓰고 있음");
                return;
            }
            string keyA = free[0], keyB = free[1];
            var fired = new List<string>();
            CaptureKeys.StartHookForTest = delegate (string mode) { fired.Add(mode); };
            uint mods, vk;
            CaptureKeys.TryParse(keyB, out mods, out vk);
            // 다른 프로그램이 keyB를 먼저 쓰고 있는 것처럼
            bool other = RegisterHotKey(IntPtr.Zero, 0x7A01, mods, vk);
            try
            {
                st.CaptureKeys = new Dictionary<string, string> { { "smart", keyA }, { "area", keyB }, { "zoom", "" }, { "draw", "" }, { "say", "" } };
                CaptureKeys.Apply(false);
                Check("자동 시험에서는 진짜 단축키를 걸지 않는다", CaptureKeys.RegisteredCountForTest == 0 && CaptureKeys.SinkForTest == IntPtr.Zero, CaptureKeys.RegisteredCountForTest + "개");
                CaptureKeys.ForceForTest = true;
                CaptureKeys.Apply(false);
                Check("단축키를 윈도우에 건다", CaptureKeys.RegisteredCountForTest == 1 && CaptureKeys.IdForTest("smart") >= 0 && CaptureKeys.FailedOf("smart") == null, keyA + " · " + CaptureKeys.RegisteredCountForTest + "개");
                Check("다른 프로그램이 쓰는 키는 못 건 것으로 알린다", other && CaptureKeys.FailedOf("area") == keyB && CaptureKeys.IdForTest("area") < 0, CaptureKeys.FailedOf("area"));
                PostMessage(CaptureKeys.SinkForTest, 0x0312, new IntPtr(CaptureKeys.IdForTest("smart")), IntPtr.Zero);
                Pump(delegate { return fired.Count > 0; }, 3000);
                Check("단축키가 눌리면 그 방식으로 캡처를 시작한다", fired.Count == 1 && fired[0] == "smart", string.Join(",", fired));
                CaptureKeys.Pause();
                CaptureKeys.Pause();
                bool paused = CaptureKeys.RegisteredCountForTest == 0;
                CaptureKeys.Resume();
                bool half = CaptureKeys.RegisteredCountForTest == 0;
                CaptureKeys.Resume();
                CaptureKeys.Resume();
                Check("키를 고르는 동안은 풀었다가, 다 끝나면 다시 건다", paused && half && CaptureKeys.RegisteredCountForTest == 1 && CaptureKeys.PausedForTest == 0, CaptureKeys.RegisteredCountForTest + "개, 멈춤 " + CaptureKeys.PausedForTest);
                st.CaptureKeys = new Dictionary<string, string> { { "smart", "" }, { "history", keyA }, { "zoom", "" }, { "draw", "" }, { "say", "" } };
                CaptureKeys.Apply(false);
                Check("설정을 바꾸면 새 키로 다시 건다", CaptureKeys.IdForTest("smart") < 0 && CaptureKeys.IdForTest("history") >= 0 && CaptureKeys.FailedOf("area") == null && CaptureKeys.RegisteredCountForTest == 1, CaptureKeys.RegisteredCountForTest + "개");
                fired.Clear();
                PostMessage(CaptureKeys.SinkForTest, 0x0312, new IntPtr(CaptureKeys.IdForTest("history")), IntPtr.Zero);
                Pump(delegate { return fired.Count > 0; }, 3000);
                Check("바꾼 뒤에는 새 방식으로 시작한다", fired.Count == 1 && fired[0] == "history", string.Join(",", fired));
            }
            finally
            {
                CaptureKeys.Stop();
                CaptureKeys.ForceForTest = false;
                CaptureKeys.StartHookForTest = null;
                if (other) UnregisterHotKey(IntPtr.Zero, 0x7A01);
                st.CaptureKeys = null;
            }
            Check("끝낼 때 단축키를 모두 푼다", CaptureKeys.RegisteredCountForTest == 0 && CaptureKeys.SinkForTest == IntPtr.Zero, null);
        }

        // ── 표시(네모·화살표·글자·가리기)와 저장할 그림 ──

        static void CapMarkChecks()
        {
            var rect = new CapMark { Kind = CapKind.Rect, X1 = 100, Y1 = 100, X2 = 300, Y2 = 200, Size = 4 };
            Check("빈 네모는 테두리를 눌러야 잡힌다", rect.Hit(new Point(100, 150), 3) && rect.Hit(new Point(200, 203), 3) && !rect.Hit(new Point(200, 150), 3) && !rect.Hit(new Point(350, 150), 3), null);
            rect.Fill = 1;
            Check("속을 칠한 네모는 안쪽도 잡힌다", rect.Hit(new Point(200, 150), 3), null);
            var oval = new CapMark { Kind = CapKind.Oval, X1 = 100, Y1 = 100, X2 = 300, Y2 = 200, Size = 4 };
            Check("빈 동그라미도 테두리만", oval.Hit(new Point(100, 150), 3) && oval.Hit(new Point(200, 100), 3) && !oval.Hit(new Point(200, 150), 3) && !oval.Hit(new Point(102, 102), 3), null);
            var line = new CapMark { Kind = CapKind.Line, X1 = 0, Y1 = 0, X2 = 100, Y2 = 0, Size = 4 };
            var arrow = new CapMark { Kind = CapKind.Arrow, X1 = 0, Y1 = 0, X2 = 100, Y2 = 0, Size = 4 };
            Check("선·화살표는 선 가까이를 눌러야 잡힌다", line.Hit(new Point(50, 4), 3) && !line.Hit(new Point(50, 8), 3) && !line.Hit(new Point(120, 0), 3) && arrow.Hit(new Point(50, 6), 3) && line.TwoPoint && !line.Boxed, null);
            var pen = new CapMark { Kind = CapKind.Pen, Points = new List<Point> { new Point(0, 0), new Point(10, 10), new Point(20, 0) }, Size = 2 };
            Check("펜은 지나간 길 가까이", pen.Hit(new Point(10, 8), 2) && !pen.Hit(new Point(10, 0), 2) && pen.Bounds.Width >= 20, pen.Bounds.ToString());
            var step = new CapMark { Kind = CapKind.Step, X1 = 200, Y1 = 200, Size = 40, Number = 3 };
            var text = new CapMark { Kind = CapKind.Text, X1 = 10, Y1 = 10, Text = "여기를 고쳐요", Size = 20, Style = "plain" };
            var blur = new CapMark { Kind = CapKind.Blur, X1 = 100, Y1 = 10, X2 = 150, Y2 = 40, Style = "fill", Rgb = 0x22252F };
            Size tb = CapPaint.TextBox(text);
            Check("번호·글자·가리기는 차지한 곳을 누르면 잡힌다", step.Hit(new Point(200, 200), 2) && step.Hit(new Point(215, 200), 2) && !step.Hit(new Point(240, 200), 2) && tb.Width > 60 && tb.Height > 15 && text.Hit(new Point(10 + tb.Width / 2, 10 + tb.Height / 2), 2) && !text.Hit(new Point(10 + tb.Width + 30, 10), 2) && blur.Hit(new Point(120, 20), 2) && blur.Boxed, tb.ToString());
            var moved = rect.Copy();
            moved.Offset(5, -5);
            var penMoved = pen.Copy();
            penMoved.Offset(1, 1);
            Check("표시를 복사해 옮겨도 원래 것은 그대로", moved.X1 == 105 && moved.Y2 == 195 && rect.X1 == 100 && penMoved.Points[0] == new Point(1, 1) && pen.Points[0] == new Point(0, 0), null);
            var flipped = new CapMark { Kind = CapKind.Rect, X1 = 300, Y1 = 200, X2 = 100, Y2 = 100 };
            flipped.Normalize();
            var arrowBack = new CapMark { Kind = CapKind.Arrow, X1 = 300, Y1 = 200, X2 = 100, Y2 = 100 };
            arrowBack.Normalize();
            Check("거꾸로 그린 네모는 바로 놓고, 화살표의 방향은 지킨다", flipped.X1 == 100 && flipped.Y1 == 100 && flipped.X2 == 300 && flipped.Y2 == 200 && arrowBack.X1 == 300 && arrowBack.X2 == 100, null);
            Check("다음 번호는 가장 큰 번호 + 1", CapPaint.NextNumber(new List<CapMark>()) == 1 && CapPaint.NextNumber(new List<CapMark> { step, new CapMark { Kind = CapKind.Step, Number = 5 }, rect }) == 6, null);
            Check("밝은 색 위에는 잉크색 글자", CapPaint.IsLight(0xFFFFFF) && CapPaint.IsLight(0xFAB005) && !CapPaint.IsLight(0x212529) && !CapPaint.IsLight(0x7950F2), null);
            Check("테두리 글자: 노랑·흰색처럼 아주 밝은 글자만 어두운 테두리(빨강·파랑은 흰 테두리)", CapPaint.DarkHalo(0xFFFFFF) && CapPaint.DarkHalo(0xFAB005) && !CapPaint.DarkHalo(0xF03E3E) && !CapPaint.DarkHalo(0x228BE6) && !CapPaint.DarkHalo(0x212529), null);

            // 저장할 그림
            var src = CapGradient(200, 100);
            var srcPx = Bgra.From(src);
            var plain = new CapState();
            Check("손대지 않았으면 찍은 그대로", plain.IsPlain && !plain.HasCrop && ReferenceEquals(CapPaint.Render(src, plain, null), src), null);
            var st = new CapState { Crop = new Int32Rect(10, 20, 50, 40) };
            var cropped = CapPaint.Render(src, st, null);
            var cp = Bgra.From(cropped);
            Check("자르면 그 자리만 남는다", cropped.PixelWidth == 50 && cropped.PixelHeight == 40 && CapPixel(cp, 0, 0, 10, 20, 60, 0) && CapPixel(cp, 49, 39, 59, 59, 60, 0) && !st.IsPlain, CapPixelText(cp, 0, 0));
            var far = new CapState { Crop = new Int32Rect(150, 80, 500, 500) };
            Int32Rect inside = CapPaint.CropIn(far, 200, 100);
            Check("그림 밖으로 나간 자르기는 그림 안으로 줄인다", inside.X == 150 && inside.Y == 80 && inside.Width == 50 && inside.Height == 20, inside.ToString());
            bool sizesMatch = true;
            string wrong = "";
            foreach (string frame in new[] { "none", "line", "shadow" })
            {
                foreach (int percent in new[] { 100, 50, 200, 33, 75, 25, 1, 150, 300 })
                {
                    var one = new CapState { Crop = new Int32Rect(10, 20, 50, 40), Frame = frame, Percent = percent };
                    int ow, oh;
                    CapPaint.OutputSize(200, 100, one, out ow, out oh);
                    var img = CapPaint.Render(src, one, null);
                    if (img.PixelWidth != ow || img.PixelHeight != oh)
                    {
                        sizesMatch = false;
                        wrong += frame + " " + percent + "%: 적힌 " + ow + "×" + oh + " / 그림 " + img.PixelWidth + "×" + img.PixelHeight + "  ";
                    }
                }
            }
            Check("화면에 적힌 저장 크기와 저장한 그림의 크기가 같다(테두리·% 모두)", sizesMatch, wrong);
            int lw, lh, sw2, sh2;
            CapPaint.OutputSize(200, 100, new CapState { Frame = "line" }, out lw, out lh);
            CapPaint.OutputSize(200, 100, new CapState { Frame = "shadow", Percent = 50 }, out sw2, out sh2);
            Check("얇은 선은 1픽셀씩, 그림자는 둘레 여백만큼 커진다", lw == 202 && lh == 102 && sw2 == 112 && sh2 == 62, lw + "×" + lh + " " + sw2 + "×" + sh2);

            // 표시를 얹은 그림
            var marked = new CapState();
            marked.Marks.Add(new CapMark { Kind = CapKind.Rect, X1 = 20, Y1 = 20, X2 = 60, Y2 = 60, Rgb = 0xF03E3E, Size = 4, Fill = 2 });
            marked.Marks.Add(new CapMark { Kind = CapKind.Text, X1 = 100, Y1 = 60, Text = "가나다", Size = 20, Rgb = 0x228BE6, Style = "plain" });
            var withMarks = Bgra.From(CapPaint.Render(src, marked, null));
            bool textDrawn = false;
            Size ts = CapPaint.TextBox(marked.Marks[1]);
            for (int y = 60; y < Math.Min(100, 60 + (int)ts.Height) && !textDrawn; y++)
            {
                for (int x = 100; x < Math.Min(200, 100 + (int)ts.Width); x++)
                {
                    if (!CapPixel(withMarks, x, y, x, y, 60, 12))
                    {
                        textDrawn = true;
                        break;
                    }
                }
            }
            Check("표시를 그림에 그려 넣는다(표시 밖은 그대로)", withMarks.W == 200 && CapPixel(withMarks, 40, 40, 0x3E, 0x3E, 0xF0, 6) && CapPixel(withMarks, 150, 20, 150, 20, 60, 0) && textDrawn, CapPixelText(withMarks, 40, 40));
            var copy = marked.Copy();
            copy.Marks[0].X1 = 0;
            copy.Marks.RemoveAt(1);
            Check("손질 내용을 통째로 복사한다(되돌리기용)", marked.Marks.Count == 2 && marked.Marks[0].X1 == 20 && copy.Marks.Count == 1, null);

            // 가리기: 픽셀을 새로 쓴다
            var hide = new List<CapMark> { blur };
            var redacted = CapPaint.Redact(src, hide, null, null);
            var rp = Bgra.From(redacted);
            bool outsideSame = true;
            for (int y = 0; y < 100 && outsideSame; y++)
            {
                for (int x = 0; x < 200; x++)
                {
                    bool inBlur = x >= 100 && x < 150 && y >= 10 && y < 40;
                    if (!inBlur && !CapPixel(rp, x, y, x, y, 60, 0))
                    {
                        outsideSame = false;
                        break;
                    }
                }
            }
            Check("칠해 가리면 그 자리의 원래 그림이 남지 않고, 밖은 그대로다", CapPixel(rp, 100, 10, 0x2F, 0x25, 0x22, 0) && CapPixel(rp, 149, 39, 0x2F, 0x25, 0x22, 0) && outsideSame && CapPixel(srcPx, 120, 20, 120, 20, 60, 0), CapPixelText(rp, 120, 20));
            Check("가리기가 없거나 끄는 중인 가리기만 있으면 그림을 다시 만들지 않는다", ReferenceEquals(CapPaint.Redact(src, new List<CapMark> { rect }, null, null), src) && ReferenceEquals(CapPaint.Redact(src, hide, null, blur), src), null);
            // 흐림은 고르게 변하는 그림에서는 티가 안 나므로, 글자처럼 촘촘한 줄무늬 그림으로 본다
            var stripes = new Bgra(200, 100);
            for (int y = 0; y < 100; y++)
            {
                for (int x = 0; x < 200; x++)
                {
                    int i = (y * 200 + x) * 4;
                    stripes.P[i] = (byte)(x % 8 < 4 ? 255 : 0);
                    stripes.P[i + 1] = (byte)(y % 8 < 4 ? 255 : 0);
                    stripes.P[i + 2] = 60;
                    stripes.P[i + 3] = 255;
                }
            }
            var stripesImg = stripes.ToBitmap();
            foreach (string style in new[] { "mosaic", "blur" })
            {
                var m = new CapMark { Kind = CapKind.Blur, X1 = 40, Y1 = 20, X2 = 160, Y2 = 80, Style = style };
                var out1 = Bgra.From(CapPaint.Redact(stripesImg, new List<CapMark> { m }, stripes, null));
                int changed = 0, leaked = 0, readable = 0;
                for (int y = 0; y < 100; y++)
                {
                    for (int x = 0; x < 200; x++)
                    {
                        int i = (y * 200 + x) * 4;
                        bool inBlur = x >= 40 && x < 160 && y >= 20 && y < 80;
                        bool same = out1.P[i] == stripes.P[i] && out1.P[i + 1] == stripes.P[i + 1] && out1.P[i + 2] == stripes.P[i + 2];
                        if (inBlur && !same) changed++;
                        if (!inBlur && !same) leaked++;
                        // 가린 곳 한가운데에 줄무늬가 그대로 읽히면 안 된다
                        if (x >= 60 && x < 140 && y >= 35 && y < 65 && (out1.P[i] < 40 || out1.P[i] > 215)) readable++;
                    }
                }
                Check((style == "mosaic" ? "모자이크" : "흐림") + "는 가린 곳만 바꾸고, 가린 곳의 무늬는 읽을 수 없다", changed > 120 * 60 * 9 / 10 && leaked == 0 && readable == 0 && stripes.P[(50 * 200 + 100) * 4] == 0,
                    "바뀐 픽셀 " + changed + "/" + 120 * 60 + " · 밖에서 바뀐 픽셀 " + leaked + " · 무늬가 남은 픽셀 " + readable);
            }
            var both = new CapState { Crop = new Int32Rect(90, 0, 80, 60) };
            both.Marks.Add(blur);
            var bp = Bgra.From(CapPaint.Render(src, both, srcPx));
            Check("가리고 자른 그림: 자른 뒤에도 가린 자리가 맞다", bp.W == 80 && bp.H == 60 && CapPixel(bp, 10, 10, 0x2F, 0x25, 0x22, 0) && CapPixel(bp, 9, 10, 99, 10, 60, 0) && CapPixel(bp, 60, 40, 150, 40, 60, 0), CapPixelText(bp, 10, 10) + " " + CapPixelText(bp, 9, 10));
        }

        // ── 최근 캡처 목록(파일) ──

        static void CapStoreChecks()
        {
            CaptureStore.Reset();
            CaptureStore.Clear();
            CaptureStore.WaitIdle(15000);
            string folder = CaptureStore.Folder;
            int changed = 0;
            Action onChanged = delegate { changed++; };
            CaptureStore.Changed += onChanged;
            try
            {
                var t0 = new DateTime(2026, 11, 30, 14, 5, 32, 123);
                string id0 = "20261130-140532-123";
                CaptureStore.Add(CapShot(120, 80, t0, "시험 창\n둘째 줄"));
                var list = CaptureStore.List();
                var first = list.Count == 1 ? list[0] : null;
                Check("찍으면 목록 맨 앞에 바로 들어간다", first != null && first.Id == id0 && first.W == 120 && first.H == 80 && first.Title == "시험 창 둘째 줄" && first.Region == "10,20,120,80" && first.Scale == 1.5 && first.Mode == "smart" && changed == 1,
                    first == null ? list.Count + "장" : first.Id + " " + first.Title + " " + first.Region + " 알림 " + changed);
                if (first == null) return;
                var early = CaptureStore.Load(first);
                Check("파일로 쓰기 전에도 바로 열 수 있다", early != null && early.PixelWidth == 120 && CaptureStore.Thumb(first) != null, null);
                bool idle = CaptureStore.WaitIdle(15000);
                string png = Path.Combine(folder, id0 + ".png"), thumb = Path.Combine(folder, id0 + ".thumb.jpg"), index = Path.Combine(folder, "list.json");
                Check("뒤에서 그림·목록 그림·목록 파일을 쓴다", idle && File.Exists(png) && File.Exists(thumb) && File.Exists(index) && first.Bytes == new FileInfo(png).Length && CaptureStore.ImagePath(id0) == png && CaptureStore.ThumbPath(id0) == thumb, folder);
                Check("캡처 목록은 바꿈 자료 폴더 아래에 둔다(지울 때 같이 지워진다)", folder.StartsWith(AppInfo.CacheDir, StringComparison.OrdinalIgnoreCase), folder);
                var fromFile = CaptureStore.Load(first);
                var px = fromFile == null ? null : Bgra.From(fromFile);
                Check("쓴 그림은 찍은 그대로다", px != null && px.W == 120 && px.H == 80 && CapPixel(px, 50, 30, 50, 30, 60, 0) && CapPixel(px, 119, 79, 119, 79, 60, 0), px == null ? "없음" : CapPixelText(px, 50, 30));
                var back = CaptureStore.ToResult(first, fromFile);
                Check("목록에서 다시 열면 찍은 곳·때·배율을 안다", back.Region == new Box(10, 20, 120, 80) && back.Time == new DateTime(2026, 11, 30, 14, 5, 32) && back.Scale == 1.5 && back.Title == "시험 창 둘째 줄" && back.Mode == "smart", back.Region + " " + back.Time);

                CaptureStore.Add(CapShot(60, 40, t0, ""));
                list = CaptureStore.List();
                Check("같은 때에 찍어도 이름이 겹치지 않는다", list.Count == 2 && list[0].Id == id0 + "-1" && list[1].Id == id0, string.Join(",", list.Select(x => x.Id)));
                CaptureStore.Add(CapShot(1200, 800, t0.AddSeconds(1), "큰 그림"));
                CaptureStore.WaitIdle(15000);
                var big = CaptureStore.List()[0];
                var th = CaptureStore.Thumb(big);
                Check("목록 그림은 긴 쪽 360으로 줄여 둔다", th != null && Math.Abs(Math.Max(th.PixelWidth, th.PixelHeight) - 360) <= 1 && File.Exists(CaptureStore.ThumbPath(big.Id)), th == null ? "없음" : th.PixelWidth + "×" + th.PixelHeight);

                // 다시 켰을 때
                CaptureStore.Reset();
                list = CaptureStore.List();
                Check("다시 켜도 목록이 그대로다", list.Count == 3 && list[0].Id == big.Id && list[1].Id == id0 + "-1" && list[2].Id == id0 && list[2].Title == "시험 창 둘째 줄" && list[2].Taken() == new DateTime(2026, 11, 30, 14, 5, 32), string.Join(",", list.Select(x => x.Id)));
                CaptureStore.WaitIdle(15000);

                // 목록에 없는 파일 치우기
                string orphan = Path.Combine(folder, "20200101-000000-000.png"), orphanThumb = Path.Combine(folder, "20200101-000000-000.thumb.jpg"), tmp = Path.Combine(folder, "list.json.tmp"), note = Path.Combine(folder, "메모.txt");
                File.Copy(png, orphan, true);
                File.Copy(thumb, orphanThumb, true);
                File.WriteAllText(tmp, "x");
                File.WriteAllText(note, "x");
                string dragDir = Path.Combine(folder, "drag");
                Directory.CreateDirectory(dragDir);
                string dragFile = Path.Combine(dragDir, "끌어 넣던 그림.png");
                File.Copy(png, dragFile, true);
                CaptureStore.Reset();
                int n = CaptureStore.Count;
                CaptureStore.WaitIdle(15000);
                Check("목록에 없는 그림·쓰다 만 파일은 치우고, 다른 파일과 끌기 폴더는 둔다", n == 3 && !File.Exists(orphan) && !File.Exists(orphanThumb) && !File.Exists(tmp) && File.Exists(note) && File.Exists(dragFile) && File.Exists(png) && File.Exists(index),
                    n + "장 · " + string.Join(",", Directory.GetFiles(folder).Select(Path.GetFileName)));
                File.Delete(note);

                // 목록 파일이 깨졌거나 없을 때: 그림을 지우지 않고 목록을 다시 만든다
                File.WriteAllText(index, "{깨진 목록");
                CaptureStore.Reset();
                list = CaptureStore.List();
                CaptureStore.WaitIdle(15000);
                Check("목록 파일이 깨져도 남은 그림으로 목록을 다시 만든다", list.Count == 3 && list[0].Id == big.Id && list[0].W == 1200 && list[0].H == 800 && list[1].Id == id0 + "-1" && list[2].Id == id0 && list[2].Taken() == new DateTime(2026, 11, 30, 14, 5, 32) && list[2].Bytes > 0 && File.Exists(png),
                    string.Join(",", list.Select(x => x.Id + " " + x.W + "×" + x.H)));
                File.Delete(index);
                CaptureStore.Reset();
                list = CaptureStore.List();
                CaptureStore.WaitIdle(15000);
                Check("목록 파일이 없어져도 그림을 지우지 않고 목록 파일을 다시 쓴다", list.Count == 3 && File.Exists(png) && File.Exists(index) && File.ReadAllText(index).Contains(id0), list.Count + "장");

                // 100장을 넘기면
                CaptureStore.Clear();
                CaptureStore.WaitIdle(15000);
                Check("모두 지우면 그림 파일도 지워지고 빈 목록이 남는다", CaptureStore.Count == 0 && Directory.GetFiles(folder, "*.png").Length == 0 && Directory.GetFiles(folder, "*.jpg").Length == 0 && File.ReadAllText(index).Trim() == "[]", string.Join(",", Directory.GetFiles(folder).Select(Path.GetFileName)));
                var t1 = new DateTime(2026, 11, 30, 9, 0, 0);
                var clock = Stopwatch.StartNew();
                for (int i = 0; i < CaptureStore.MaxItems + 5; i++) CaptureStore.Add(CapShot(24, 16, t1.AddSeconds(i), "장 " + i));
                long addMs = clock.ElapsedMilliseconds;
                list = CaptureStore.List();
                bool idle2 = CaptureStore.WaitIdle(60000);
                int pngs = Directory.GetFiles(folder, "*.png").Length, thumbs = Directory.GetFiles(folder, "*.thumb.jpg").Length;
                Check("100장을 넘기면 오래된 것부터 빠지고 파일도 지워진다", idle2 && list.Count == 100 && list[0].Title == "장 104" && list[99].Title == "장 5" && pngs == 100 && thumbs == 100, list.Count + "장 · 그림 " + pngs + " · 목록 그림 " + thumbs);
                Check("목록에 넣는 일은 찍는 쪽을 기다리게 하지 않는다(105장 넣기 1초 안)", addMs < 1000, addMs + "ms");
                var gone = new List<string> { list[0].Id, list[50].Id, "없는-이름" };
                CaptureStore.Remove(gone);
                CaptureStore.WaitIdle(15000);
                Check("고른 것만 지운다", CaptureStore.Count == 98 && !File.Exists(CaptureStore.ImagePath(list[0].Id)) && !File.Exists(CaptureStore.ThumbPath(list[50].Id)) && File.Exists(CaptureStore.ImagePath(list[1].Id)), CaptureStore.Count + "장");

                // 여러 장 저장
                string outDir = P("capture_export");
                if (Directory.Exists(outDir)) Directory.Delete(outDir, true);
                Directory.CreateDirectory(outDir);
                var five = CaptureStore.List().Take(5).ToList();
                int fail;
                string last;
                int ok = CaptureStore.SaveAll(five, outDir, out fail, out last);
                var names = Directory.GetFiles(outDir).Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal).ToList();
                Check("여러 장을 폴더에 저장한다(파일 이름은 찍은 때, 찍은 차례대로)", ok == 5 && fail == 0 && names.Count == 5 && names[0] == "캡처 2026-11-30 09.01.39.png" && names[4] == "캡처 2026-11-30 09.01.43.png" && Path.GetFileName(last) == names[4]
                    && new FileInfo(Path.Combine(outDir, names[0])).Length == five[4].Bytes, string.Join(" | ", names));
                int ok2 = CaptureStore.SaveAll(five, outDir, out fail, out last);
                Check("같은 폴더에 다시 저장해도 덮어쓰지 않는다", ok2 == 5 && fail == 0 && Directory.GetFiles(outDir).Length == 10, Directory.GetFiles(outDir).Length + "개");
                File.Delete(CaptureStore.ImagePath(five[0].Id));
                int ok3 = CaptureStore.SaveAll(five, outDir, out fail, out last);
                Check("그림 파일이 없어진 장은 건너뛰고 몇 장인지 알린다", ok3 == 4 && fail == 1 && Directory.GetFiles(outDir).Length == 14, ok3 + "장 저장 · " + fail + "장 실패");

                // 이름·그림 확인
                Check("그림 파일 이름은 숫자와 -만 받는다", CaptureStore.SafeId(id0) && CaptureStore.SafeId(id0 + "-12") && !CaptureStore.SafeId("..\\..\\x") && !CaptureStore.SafeId("") && !CaptureStore.SafeId(null) && !CaptureStore.SafeId(new string('1', 41)) && !CaptureStore.SafeId("2026 1130") && !CaptureStore.SafeId("a.png"), null);
                int before = CaptureStore.Count, beforeChanged = changed;
                CaptureStore.Add(null);
                CaptureStore.Add(new CaptureResult { Image = null });
                Check("그림이 없으면 넣지 않는다", CaptureStore.Count == before && changed == beforeChanged, null);
                // 누가 목록 파일을 고쳐 다른 폴더를 가리키게 해도
                CaptureStore.WaitIdle(15000);
                string keep = CaptureStore.List()[3].Id;
                string outside = Path.Combine(Path.GetDirectoryName(folder), "남의 그림.png");
                File.Copy(CaptureStore.ImagePath(keep), outside, true);
                File.WriteAllText(index, "[{\"Id\":\"..\\\\남의 그림\",\"Time\":\"2026-11-30 10:00:00\",\"W\":24,\"H\":16},{\"Id\":\"" + keep + "\",\"Time\":\"2026-11-30 09:00:00\",\"W\":24,\"H\":16},{\"Id\":\"" + keep + "\",\"W\":1,\"H\":1},null]");
                CaptureStore.Reset();
                list = CaptureStore.List();
                CaptureStore.Clear();
                CaptureStore.WaitIdle(15000);
                Check("고친 목록 파일의 이상한 이름·겹친 이름은 버리고, 폴더 밖 파일은 건드리지 않는다", list.Count == 1 && list[0].Id == keep && File.Exists(outside), list.Count + "장");
                File.Delete(outside);

                // 목록 창 시험에 쓸 다섯 장
                var t2 = new DateTime(2026, 11, 30, 14, 0, 0);
                for (int i = 0; i < 5; i++) CaptureStore.Add(CapShot(160 + i * 20, 90, t2.AddMinutes(i), i % 2 == 0 ? "가정통신문 초안 - 메모장" : "학급 시간표"));
                Check("목록이 바뀔 때마다 알린다(목록 창이 다시 그린다)", changed > beforeChanged && CaptureStore.Count == 5, changed + "번");
            }
            finally
            {
                CaptureStore.Changed -= onChanged;
                CaptureStore.WaitIdle(15000);
            }
        }

        // ── 메뉴 ──

        static void CapMenuChecks()
        {
            var st = AppSettings.Current;
            var a = ActionOf("record");
            st.CaptureKeys = new Dictionary<string, string> { { "smart", "Ctrl+Shift+X" }, { "full", "F9" } };
            st.CaptureFixedW = 1280;
            st.CaptureFixedH = 720;
            st.CaptureDelay = 5;
            st.CaptureAllScreens = true;
            var opts = a.OptionsFor(new List<string>());
            string ids = string.Join(",", opts.Select(o => o.Id));
            Check("메뉴 칸 이름은 '화면 캡처·녹화'(칸 수는 그대로)", a.Label == "화면 캡처·녹화" && MenuAction.All.Count(x => x.Id == "record") == 1 && MenuAction.All.Count(x => x.Id == "capture") == 0, a.Label);
            Check("칸을 누르면 캡처 방식 열 가지·화면 확대·화면에 그리기·캡처 목록·화면 녹화가 나온다", ids == "smart,area,window,unit,full,fixed,scroll,pin,zoom,draw,last,delay,history,record" && opts.First(o => o.Id == "scroll").Label == "스크롤 캡처" && opts.First(o => o.Id == "pin").Label == "찍어서 고정" && opts.First(o => o.Id == "zoom").Label == "화면 확대" && opts.First(o => o.Id == "draw").Label == "화면에 그리기", ids);
            Func<string, ActionOption> of = id => opts.First(o => o.Id == id);
            Check("단축키를 정한 방식은 그 키를, 아니면 설명을 보여 준다", of("smart").Sub == "Ctrl+Shift+X" && of("full").Sub == "F9" && of("area").Sub == "끌어서 고르기" && of("smart").Label == "새 캡처", of("smart").Sub + " / " + of("area").Sub);
            Check("크기 지정·시간 두고는 설정한 값을 보여 준다", of("fixed").Sub == "1280 × 720" && of("delay").Sub == "5초 뒤에" && of("history").Sub == "최근 100장" && of("record").Label == "화면 녹화", of("fixed").Sub + " / " + of("delay").Sub);
            st.CaptureKeys = new Dictionary<string, string> { { "smart", "" } };
            st.CaptureAllScreens = false;
            st.CaptureDelay = 999;
            var opts2 = a.OptionsFor(new List<string>());
            Check("단축키를 끄면 설명으로 돌아간다(이상한 값은 처음 값으로)", opts2.First(o => o.Id == "smart").Sub == "저절로 맞춰서" && opts2.First(o => o.Id == "full").Sub == "모니터 하나" && opts2.First(o => o.Id == "delay").Sub == "3초 뒤에", opts2.First(o => o.Id == "smart").Sub);
            st.CaptureKeys = null;
            st.CaptureFixedW = 800;
            st.CaptureFixedH = 600;
            st.CaptureDelay = 3;
        }

        // ── 결과 창(화면에 띄우지 않고 마우스·키를 그대로 넣는다) ──

        static void CapEditorChecks()
        {
            var st = AppSettings.Current;
            string saveDir = P("capture_saved");
            if (Directory.Exists(saveDir)) Directory.Delete(saveDir, true);
            st.CaptureFolder = saveDir;
            st.CaptureFormat = "png";
            var src = CapGradient(400, 300);
            var srcPx = Bgra.From(src);
            var w = CaptureEditor.ForTest(new CaptureResult { Image = src, Region = new Box(0, 0, 400, 300), Title = "시험 화면", Time = new DateTime(2026, 11, 30, 14, 5, 32), Mode = "smart", Scale = 1 });
            try
            {
                Check("찍은 그대로면 닫을 때 묻지 않는다", w.StateForTest.IsPlain && !w.Dirty && w.UndoCountForTest == 0, null);
                // 네모
                w.HandleKey(Key.R, NoMods);
                w.PressAt(new Point(40, 40), false);
                w.DragTo(new Point(140, 100), false);
                w.DragTo(new Point(240, 160), false);
                w.ReleaseAt(new Point(240, 160));
                var marks = w.StateForTest.Marks;
                var rect = marks.Count == 1 ? marks[0] : null;
                Check("R을 누르고 끌면 네모가 생긴다", w.ToolForTest == "rect" && rect != null && rect.Kind == CapKind.Rect && rect.X1 == 40 && rect.Y1 == 40 && rect.X2 == 240 && rect.Y2 == 160 && w.SelectedForTest == rect && w.UndoCountForTest == 1 && w.Dirty,
                    w.ToolForTest + " " + marks.Count + "개");
                w.PressAt(new Point(380, 280), false);
                w.DragTo(new Point(330, 250), false);
                w.ReleaseAt(new Point(330, 250));
                var back = w.StateForTest.Marks.Count == 2 ? w.StateForTest.Marks[1] : null;
                Check("거꾸로 끌어도 바로 놓인다", back != null && back.X1 == 330 && back.Y1 == 250 && back.X2 == 380 && back.Y2 == 280, back == null ? "없음" : back.X1 + "," + back.Y1);
                w.PressAt(new Point(300, 30), false);
                w.DragTo(new Point(300.4, 30.4), false);
                w.ReleaseAt(new Point(300.4, 30.4));
                Check("그리다 만 것처럼 작은 것은 버린다", w.StateForTest.Marks.Count == 2 && w.UndoCountForTest == 2, w.StateForTest.Marks.Count + "개");
                w.PressAt(new Point(350, 20), false);
                w.DragTo(new Point(900, -50), false);
                w.ReleaseAt(new Point(900, -50));
                var clipped = w.StateForTest.Marks.Count == 3 ? w.StateForTest.Marks[2] : null;
                Check("그림 밖으로 끌면 그림 끝까지만 그린다", clipped != null && clipped.X1 == 350 && clipped.Y1 == 0 && clipped.X2 == 400 && clipped.Y2 == 20, clipped == null ? "없음" : clipped.X1 + "," + clipped.Y1 + " ~ " + clipped.X2 + "," + clipped.Y2);

                // 되돌리기·다시
                w.HandleKey(Key.Z, Ctrl);
                w.HandleKey(Key.Z, Ctrl);
                bool undone = w.StateForTest.Marks.Count == 1 && w.RedoCountForTest == 2 && w.SelectedForTest == null;
                w.HandleKey(Key.Y, Ctrl);
                bool redone = w.StateForTest.Marks.Count == 2;
                w.HandleKey(Key.Z, Ctrl | Shift);
                Check("Ctrl+Z로 되돌리고 Ctrl+Y·Ctrl+Shift+Z로 다시 한다", undone && redone && w.StateForTest.Marks.Count == 3 && w.RedoCountForTest == 0, w.StateForTest.Marks.Count + "개");
                w.HandleKey(Key.Z, Ctrl);
                w.HandleKey(Key.Z, Ctrl);

                // 화살표·선·펜
                w.HandleKey(Key.A, NoMods);
                w.PressAt(new Point(300, 100), false);
                w.DragTo(new Point(260, 60), false);
                w.ReleaseAt(new Point(260, 60));
                var arrow = w.StateForTest.Marks[w.StateForTest.Marks.Count - 1];
                Check("화살표는 끈 방향대로(되돌린 뒤 새로 그리면 '다시'는 비운다)", w.ToolForTest == "arrow" && arrow.Kind == CapKind.Arrow && arrow.X1 == 300 && arrow.Y1 == 100 && arrow.X2 == 260 && arrow.Y2 == 60 && w.RedoCountForTest == 0, arrow.Kind + " " + arrow.X1 + "," + arrow.Y1);
                w.HandleKey(Key.L, NoMods);
                w.PressAt(new Point(20, 200), false);
                w.DragTo(new Point(120, 207), true);
                w.ReleaseAt(new Point(120, 207));
                var line = w.StateForTest.Marks[w.StateForTest.Marks.Count - 1];
                Check("Shift를 누른 채 끌면 선이 15도씩 반듯해진다", line.Kind == CapKind.Line && Math.Abs(line.Y2 - 200) < 0.001 && line.X2 > 110, line.X2 + "," + line.Y2);
                w.HandleKey(Key.P, NoMods);
                w.PressAt(new Point(20, 250), false);
                w.DragTo(new Point(50, 262), false);
                w.DragTo(new Point(90, 250), false);
                w.ReleaseAt(new Point(90, 250));
                var pen = w.StateForTest.Marks[w.StateForTest.Marks.Count - 1];
                Check("펜은 지나간 길을 그대로 남긴다", pen.Kind == CapKind.Pen && pen.Points != null && pen.Points.Count == 3 && pen.Points[1] == new Point(50, 262), pen.Kind + " " + (pen.Points == null ? 0 : pen.Points.Count) + "점");
                w.HandleKey(Key.H, NoMods);
                w.PressAt(new Point(150, 250), true);
                w.DragTo(new Point(250, 258), false);
                w.ReleaseAt(new Point(250, 258));
                var marker = w.StateForTest.Marks[w.StateForTest.Marks.Count - 1];
                Check("형광펜을 Shift로 시작하면 곧은 선 하나", marker.Kind == CapKind.Marker && marker.Points.Count == 2 && marker.Rgb == 0xFAB005, marker.Points.Count + "점");

                // 번호
                w.HandleKey(Key.N, NoMods);
                w.PressAt(new Point(300, 150), false);
                w.ReleaseAt(new Point(300, 150));
                w.PressAt(new Point(340, 150), false);
                w.ReleaseAt(new Point(340, 150));
                var steps = w.StateForTest.Marks.Where(m => m.Kind == CapKind.Step).ToList();
                bool two = steps.Count == 2 && steps[0].Number == 1 && steps[1].Number == 2 && steps[1].X1 == 340;
                w.HandleKey(Key.Z, Ctrl);
                w.PressAt(new Point(360, 190), false);
                w.ReleaseAt(new Point(360, 190));
                steps = w.StateForTest.Marks.Where(m => m.Kind == CapKind.Step).ToList();
                Check("번호는 누를 때마다 1, 2 … 되돌리면 그 번호부터 다시", two && steps.Count == 2 && steps[1].Number == 2 && steps[1].X1 == 360, string.Join(",", steps.Select(x => x.Number)));

                // 글자
                w.HandleKey(Key.T, NoMods);
                int beforeText = w.StateForTest.Marks.Count, undoBefore = w.UndoCountForTest;
                w.PressAt(new Point(150, 285), false);
                bool typing = w.TypingForTest;
                w.TypeForTest("여기를 고쳐요\n둘째 줄", true);
                var text = w.StateForTest.Marks[w.StateForTest.Marks.Count - 1];
                Check("글자 도구로 누르면 적는 칸이 뜨고, 적은 글이 표시가 된다", typing && !w.TypingForTest && w.StateForTest.Marks.Count == beforeText + 1 && text.Kind == CapKind.Text && text.Text == "여기를 고쳐요\n둘째 줄" && w.UndoCountForTest == undoBefore + 1, text.Kind + " " + text.Text);
                w.PressAt(new Point(200, 20), false);
                w.TypeForTest("   ", true);
                w.PressAt(new Point(200, 20), false);
                w.TypeForTest("버릴 글", false);
                Check("빈 글이나 Esc로 그만둔 글은 남지 않는다", w.StateForTest.Marks.Count == beforeText + 1 && w.UndoCountForTest == undoBefore + 1 && !w.TypingForTest, w.StateForTest.Marks.Count + "개");
                var textBox = CapPaint.TextBox(text);
                w.PressAt(new Point(text.X1 + textBox.Width / 2, text.Y1 + textBox.Height / 2), false);
                bool editing = w.TypingForTest;
                w.TypeForTest("고친 글", true);
                Check("있는 글자를 누르면 고쳐 쓴다(새로 만들지 않는다)", editing && w.StateForTest.Marks.Count == beforeText + 1 && text.Text == "고친 글" && w.UndoCountForTest == undoBefore + 2, text.Text);

                // 고르기·옮기기·크기 바꾸기·지우기
                w.HandleKey(Key.V, NoMods);
                w.PressAt(new Point(90, 40), false);
                w.ReleaseAt(new Point(90, 40));
                rect = w.StateForTest.Marks[0];
                bool picked = w.ToolForTest == "select" && w.SelectedForTest == rect;
                int undoPick = w.UndoCountForTest;
                w.HandleKey(Key.Right, NoMods);
                w.HandleKey(Key.Down, Shift);
                bool nudged = rect.X1 == 41 && rect.Y1 == 50 && rect.X2 == 241 && rect.Y2 == 170 && w.UndoCountForTest == undoPick + 1;
                w.HandleKey(Key.Z, Ctrl);
                rect = w.StateForTest.Marks[0];
                Check("고른 표시를 방향키로 옮긴다(이어 누른 것은 되돌리기 한 번)", picked && nudged && rect.X1 == 40 && rect.Y1 == 40, rect.X1 + "," + rect.Y1 + " 되돌리기 " + (w.UndoCountForTest - undoPick));
                w.PressAt(new Point(90, 40), false);
                w.DragTo(new Point(110, 70), false);
                w.ReleaseAt(new Point(110, 70));
                rect = w.StateForTest.Marks[0];
                Check("표시를 끌어 옮긴다", w.SelectedForTest == rect && rect.X1 == 60 && rect.Y1 == 70 && rect.X2 == 260 && rect.Y2 == 190, rect.X1 + "," + rect.Y1 + " ~ " + rect.X2 + "," + rect.Y2);
                w.PressAt(new Point(260, 190), false);
                w.DragTo(new Point(280, 200), false);
                w.ReleaseAt(new Point(280, 200));
                Check("귀퉁이 손잡이로 크기를 바꾼다", rect.X1 == 60 && rect.Y1 == 70 && rect.X2 == 280 && rect.Y2 == 200, rect.X2 + "," + rect.Y2);
                w.PressAt(new Point(60, 135), false);
                w.DragTo(new Point(300, 135), false);
                w.ReleaseAt(new Point(300, 135));
                Check("손잡이를 반대쪽 너머로 끌어도 네모가 뒤집히지 않고 바로 놓인다", rect.X1 == 280 && rect.X2 == 300 && rect.Y1 == 70 && rect.Y2 == 200, rect.X1 + " ~ " + rect.X2);
                w.HandleKey(Key.Z, Ctrl);
                int countBefore = w.StateForTest.Marks.Count;
                w.PressAt(new Point(170, 70), false);
                w.ReleaseAt(new Point(170, 70));
                bool pickedAgain = w.SelectedForTest != null && w.SelectedForTest.Kind == CapKind.Rect;
                w.HandleKey(Key.Delete, NoMods);
                bool deleted = w.StateForTest.Marks.Count == countBefore - 1 && w.SelectedForTest == null;
                w.HandleKey(Key.Z, Ctrl);
                Check("Delete로 지우고 Ctrl+Z로 살린다", pickedAgain && deleted && w.StateForTest.Marks.Count == countBefore, w.StateForTest.Marks.Count + "개");
                w.PressAt(new Point(395, 295), false);
                w.ReleaseAt(new Point(395, 295));
                bool noneSelected = w.SelectedForTest == null;
                bool passed = !w.HandleKey(Key.Delete, NoMods) && !w.HandleKey(Key.Left, NoMods) && !w.HandleKey(Key.Enter, NoMods);
                Check("빈 곳을 누르면 고른 것이 풀리고, 그때 Delete·방향키·Enter는 창이 삼키지 않는다", noneSelected && passed && w.StateForTest.Marks.Count == countBefore, null);

                // 가리기
                w.HandleKey(Key.B, NoMods);
                w.PressAt(new Point(250, 200), false);
                w.DragTo(new Point(330, 240), false);
                w.ReleaseAt(new Point(330, 240));
                var blur = w.StateForTest.Marks[w.StateForTest.Marks.Count - 1];
                var outPx = Bgra.From(w.OutputForTest());
                int hidden = 0;
                for (int y = 200; y < 240; y++)
                {
                    for (int x = 250; x < 330; x++)
                    {
                        if (!CapPixel(outPx, x, y, x & 255, y, 60, 0)) hidden++;
                    }
                }
                Check("가리기는 저장할 그림에서 그 자리의 픽셀을 바꾼다", blur.Kind == CapKind.Blur && hidden > 80 * 40 / 2 && outPx.W == 400 && outPx.H == 300 && CapPixel(outPx, 399, 150, 399 & 255, 150, 60, 0) && CapPixel(srcPx, 290, 220, 290 & 255, 220, 60, 0), "바뀐 픽셀 " + hidden);

                // 바로 저장(Ctrl+Shift+S)
                bool dirtyBefore = w.Dirty;
                w.HandleKey(Key.S, Ctrl | Shift);
                string saved = w.LastSavedForTest;
                bool savedOk = saved != null && File.Exists(saved) && Path.GetDirectoryName(saved) == saveDir && Path.GetFileName(saved) == "캡처 2026-11-30 14.05.32.png";
                BitmapSource savedImg = null;
                if (savedOk)
                {
                    using (var fs = File.OpenRead(saved))
                    {
                        var f = BitmapDecoder.Create(fs, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
                        f.Freeze();
                        savedImg = f;
                    }
                }
                var savedPx = savedImg == null ? null : Bgra.From(savedImg);
                Check("Ctrl+Shift+S: 캡처 폴더에 바로 저장하고, 그 뒤에는 닫을 때 묻지 않는다", dirtyBefore && savedOk && !w.Dirty && savedPx != null && savedPx.W == 400 && savedPx.H == 300 && !CapPixel(savedPx, 290, 220, 290 & 255, 220, 60, 0) && CapPixel(savedPx, 399, 150, 399 & 255, 150, 60, 0), saved ?? "저장 안 됨");
                w.HandleKey(Key.S, Ctrl | Shift);
                Check("같은 때의 그림을 또 저장해도 덮어쓰지 않는다", w.LastSavedForTest != saved && File.Exists(saved) && Directory.GetFiles(saveDir).Length == 2, Path.GetFileName(w.LastSavedForTest ?? ""));

                // 자르기
                w.HandleKey(Key.C, NoMods);
                bool cropTool = w.ToolForTest == "crop" && CapIs(w.CropDraftForTest, 0, 0, 400, 300);
                w.PressAt(new Point(100, 50), false);
                w.DragTo(new Point(200, 150), false);
                w.DragTo(new Point(300.4, 250.3), false);
                w.ReleaseAt(new Point(300.4, 250.3));
                bool drafted = CapIs(w.CropDraftForTest, 100, 50, 200, 200);
                int undoCrop = w.UndoCountForTest;
                w.HandleKey(Key.Enter, NoMods);
                var crop = w.StateForTest.Crop;
                var cropped = w.OutputForTest();
                var cropPx = Bgra.From(cropped);
                Check("C를 누르고 끌어 Enter를 누르면 잘린다", cropTool && drafted && w.ToolForTest != "crop" && crop.X == 100 && crop.Y == 50 && crop.Width == 200 && crop.Height == 200 && w.UndoCountForTest == undoCrop + 1 && cropped.PixelWidth == 200 && cropped.PixelHeight == 200 && CapPixel(cropPx, 0, 0, 100, 50, 60, 0) && w.Dirty,
                    crop.X + "," + crop.Y + " " + crop.Width + "×" + crop.Height + " · " + w.ToolForTest);
                w.HandleKey(Key.C, NoMods);
                bool reopened = CapIs(w.CropDraftForTest, 100, 50, 200, 200);
                w.PressAt(new Point(150, 100), false);
                w.DragTo(new Point(170, 110), false);
                w.ReleaseAt(new Point(170, 110));
                bool movedCrop = CapIs(w.CropDraftForTest, 120, 60, 200, 200);
                w.HandleKey(Key.Escape, NoMods);
                Check("자르기를 다시 열면 지난 자리부터, Esc로 그만두면 그대로", reopened && movedCrop && w.ToolForTest != "crop" && w.StateForTest.Crop.X == 100 && w.StateForTest.Crop.Width == 200, w.StateForTest.Crop.X + " " + w.ToolForTest);
                w.HandleKey(Key.Z, Ctrl);
                Check("자르기도 Ctrl+Z로 되돌린다", !w.StateForTest.HasCrop && w.OutputForTest().PixelWidth == 400, null);

                // 초기화
                w.ResetForTest();
                bool cleared = w.StateForTest.IsPlain && !w.Dirty && ReferenceEquals(w.OutputForTest(), src);
                w.HandleKey(Key.Z, Ctrl);
                Check("[초기화]는 찍은 그대로 돌리고, Ctrl+Z로 손질을 되찾는다", cleared && !w.StateForTest.IsPlain && w.StateForTest.Marks.Count > 5, w.StateForTest.Marks.Count + "개");

                // 되돌리기는 100번까지
                w.HandleKey(Key.R, NoMods);
                for (int i = 0; i < 110; i++)
                {
                    int x = 10 + (i % 10) * 30, y = 10 + (i / 10) * 20;
                    w.PressAt(new Point(x, y), false);
                    w.DragTo(new Point(x + 25, y + 15), false);
                    w.ReleaseAt(new Point(x + 25, y + 15));
                    // 고른 것을 풀어야 다음 네모가 앞 네모의 손잡이를 잡지 않는다
                    w.HandleKey(Key.Escape, NoMods);
                }
                Check("되돌리기는 100번까지 남긴다", w.UndoCountForTest == 100, w.UndoCountForTest + "번");
            }
            finally
            {
                w.Close();
            }

            // 내용에 맞추기(자르기)
            var px = new Bgra(120, 90);
            for (int i = 0; i < px.P.Length; i += 4)
            {
                px.P[i] = px.P[i + 1] = px.P[i + 2] = 255;
                px.P[i + 3] = 255;
            }
            for (int y = 30; y < 50; y++)
            {
                for (int x = 20; x < 80; x++)
                {
                    int i = (y * 120 + x) * 4;
                    px.P[i] = 200;
                    px.P[i + 1] = 60;
                    px.P[i + 2] = 20;
                }
            }
            var w2 = CaptureEditor.ForTest(new CaptureResult { Image = px.ToBitmap(), Region = new Box(0, 0, 120, 90), Time = new DateTime(2026, 11, 30, 14, 5, 33), Scale = 1.5 });
            try
            {
                w2.HandleKey(Key.C, NoMods);
                w2.TrimForTest();
                bool trimmed = CapIs(w2.CropDraftForTest, 20, 30, 60, 20);
                w2.HandleKey(Key.Enter, NoMods);
                Check("자르기의 [내용에 맞추기]는 둘레의 빈 바탕을 걷어 낸다", trimmed && w2.StateForTest.Crop.Width == 60 && w2.StateForTest.Crop.Height == 20 && w2.OutputForTest().PixelWidth == 60, CapR(w2.CropDraftForTest));
                w2.HandleKey(Key.R, NoMods);
                w2.PressAt(new Point(30, 35), false);
                w2.DragTo(new Point(70, 45), false);
                w2.ReleaseAt(new Point(70, 45));
                var m = w2.StateForTest.Marks.Count == 1 ? w2.StateForTest.Marks[0] : null;
                Check("150% 화면에서 찍은 그림은 표시 굵기도 그만큼 굵다", m != null && m.Size >= 4.5 - 0.001, m == null ? "없음" : m.Size.ToString());
            }
            finally
            {
                w2.Close();
            }
        }

        // ── 캡처 목록 창 ──

        static void CapHistoryWindowChecks()
        {
            CaptureStore.WaitIdle(15000);
            var w = CaptureHistoryWindow.LiveForTest();
            try
            {
                int n = CaptureStore.Count;
                var ids = CaptureStore.List().Select(x => x.Id).ToList();
                Check("목록 창이 캡처 목록을 보여 준다", n == 5 && w.ShownCountForTest == n && w.CountTextForTest == n + "장" && !w.SelectingForTest, w.ShownCountForTest + "장 · " + w.CountTextForTest);
                CaptureStore.Add(CapShot(200, 120, new DateTime(2026, 11, 30, 15, 0, 0), "새로 찍은 것"));
                Check("새로 찍으면 목록 창에도 바로 나온다", w.ShownCountForTest == n + 1, w.ShownCountForTest + "장");
                ids = CaptureStore.List().Select(x => x.Id).ToList();
                n = ids.Count;
                w.HandleKey(Key.A, Ctrl);
                Check("Ctrl+A: 고르기로 들어가 모두 고른다", w.SelectingForTest && w.ChosenForTest().Count == n && w.CountTextForTest == n + "장 중 " + n + "장 골랐어요", w.CountTextForTest);
                w.HandleKey(Key.Escape, NoMods);
                Check("Esc: 고르기만 끝낸다(창은 그대로)", !w.SelectingForTest && w.ChosenForTest().Count == 0 && w.ShownCountForTest == n, null);
                w.CtrlClickForTest(ids[1]);
                w.CtrlClickForTest(ids[2]);
                w.CtrlClickForTest(ids[1]);
                Check("Ctrl을 누른 채 누르면 하나씩 고르고 푼다", w.SelectingForTest && w.ChosenForTest().SequenceEqual(new[] { ids[2] }) && w.CountTextForTest == n + "장 중 1장 골랐어요", string.Join(",", w.ChosenForTest()) + " · " + w.CountTextForTest);
                CaptureStore.Remove(new[] { ids[2] });
                Check("지워진 캡처는 창에서도, 고른 것에서도 빠진다", w.ShownCountForTest == n - 1 && w.ChosenForTest().Count == 0, w.ShownCountForTest + "장");
                CaptureStore.Clear();
                Check("모두 지우면 고르기가 풀리고 빈 목록이 된다", w.ShownCountForTest == 0 && !w.SelectingForTest && w.CountTextForTest == "", w.CountTextForTest);
            }
            finally
            {
                w.Close();
                CaptureStore.WaitIdle(15000);
            }
        }

        /// 창을 화면 밖에 띄운다(진짜 배치·눌림을 볼 때)
        static void CapShowAway(Window w)
        {
            w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Left = -20000;
            w.Top = -20000;
            w.ShowActivated = false;
            w.ShowInTaskbar = false;
            w.Show();
            Pump(delegate { return false; }, 300);
        }

        static void CapButtonsIn(DependencyObject root, List<Button> found)
        {
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                var c = VisualTreeHelper.GetChild(root, i);
                var b = c as Button;
                if (b != null) found.Add(b);
                CapButtonsIn(c, found);
            }
        }

        /// 단추에 적힌 글(그림 + 글 단추면 그 안의 글)
        static string CapButtonText(Button b)
        {
            var s = b.Content as string;
            if (s != null) return s;
            var panel = b.Content as Panel;
            if (panel != null)
            {
                foreach (var t in panel.Children.OfType<TextBlock>()) return t.Text;
            }
            return "";
        }

        /// 창 안에서 그 단추의 한가운데를 눌렀을 때 정말 그 단추가 받는지(다른 것이 덮고 있지 않은지)
        static bool CapHits(Window w, Button b)
        {
            Point c = b.TranslatePoint(new Point(b.ActualWidth / 2, b.ActualHeight / 2), w);
            var hit = w.InputHitTest(c) as DependencyObject;
            while (hit != null)
            {
                if (hit == b) return true;
                hit = hit is Visual ? VisualTreeHelper.GetParent(hit) : LogicalTreeHelper.GetParent(hit);
            }
            return false;
        }

        /// 단추를 누르고, 그 바람에 뜨는 확인 창에서 answer라고 적힌 단추를 누른다. 확인 창 제목을 돌려준다(안 떴으면 null).
        /// 확인 창은 모달이라 누르는 동안 여기로 돌아오지 않는다. 그래서 타이머가 확인 창을 찾아 대신 누른다.
        static string CapClickThenAnswer(Button b, string answer)
        {
            string title = null;
            int ticks = 0;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
            timer.Tick += delegate
            {
                ticks++;
                var d = Application.Current.Windows.OfType<Dialog>().FirstOrDefault(x => x.IsVisible);
                if (d == null)
                {
                    if (ticks > 60) timer.Stop();
                    return;
                }
                timer.Stop();
                title = d.Title;
                var all = new List<Button>();
                CapButtonsIn(d, all);
                var pick = all.FirstOrDefault(x => CapButtonText(x) == answer);
                if (pick != null) pick.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, pick));
                else d.Close();
            };
            timer.Start();
            b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, b));
            timer.Stop();
            return title;
        }

        /// 진짜로 띄운 창에서: 캡처 목록의 머리 단추가 눌리고 확인 창이 뜨는지, 결과 창이 가장 좁을 때의 배치
        static void CapShownWindowChecks()
        {
            CaptureStore.WaitIdle(15000);
            var t0 = new DateTime(2026, 12, 1, 9, 0, 0);
            CaptureStore.Add(CapShot(200, 120, t0, "가정통신문 초안 - 메모장"));
            CaptureStore.Add(CapShot(220, 120, t0.AddMinutes(1), "학급 시간표"));
            var w = CaptureHistoryWindow.LiveForTest();
            try
            {
                CapShowAway(w);
                var head = w.HeadButtonsForTest();
                string names = string.Join(",", head.Select(CapButtonText));
                Check("캡처 목록 머리의 단추 셋이 모두 눌릴 수 있다(덮인 것이 없다)", names == "선택,모두 삭제,모두 저장" && head.All(b => b.IsEnabled && b.ActualWidth > 30 && CapHits(w, b)), names + " · " + string.Join(",", head.Select(b => CapHits(w, b))));
                var clear = head.First(b => CapButtonText(b) == "모두 삭제");
                string asked = CapClickThenAnswer(clear, "취소");
                Check("[모두 삭제]를 누르면 확인 창이 뜨고, 취소하면 그대로다", asked != null && asked.Contains("모두 지울까요") && CaptureStore.Count == 2 && w.ShownCountForTest == 2, asked ?? "확인 창이 안 뜸");
                head = w.HeadButtonsForTest();
                var pickButton = head.First(b => CapButtonText(b) == "선택");
                pickButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, pickButton));
                Pump(delegate { return false; }, 150);
                var selectHead = w.HeadButtonsForTest();
                string selectNames = string.Join(",", selectHead.Select(CapButtonText));
                var del = selectHead.FirstOrDefault(b => CapButtonText(b) == "지우기");
                Check("[선택]을 누르면 고르기 단추로 바뀌고, 고른 것이 없으면 [지우기]·[저장]은 쉰다", selectNames == "모두 고르기,지우기,끝내기,바꿈 메뉴로,저장" && del != null && !del.IsEnabled && !selectHead[3].IsEnabled && !selectHead[4].IsEnabled && CapHits(w, selectHead[0]) && CapHits(w, selectHead[2]), selectNames);
                string first = CaptureStore.List()[0].Id;
                w.CtrlClickForTest(first);
                del = w.HeadButtonsForTest().First(b => CapButtonText(b) == "지우기");
                string askedOne = CapClickThenAnswer(del, "지우기");
                Check("고른 한 장을 [지우기] → 확인 → 그 장만 지워지고 고르기가 끝난다", askedOne != null && askedOne.Contains("1장") && CaptureStore.Count == 1 && CaptureStore.List()[0].Id != first && !w.SelectingForTest, askedOne ?? "확인 창이 안 뜸");
                clear = w.HeadButtonsForTest().First(b => CapButtonText(b) == "모두 삭제");
                string askedAll = CapClickThenAnswer(clear, "모두 지우기");
                Check("[모두 삭제] → [모두 지우기]를 누르면 목록이 비고 단추가 쉰다", askedAll != null && CaptureStore.Count == 0 && w.ShownCountForTest == 0 && w.HeadButtonsForTest().All(b => !b.IsEnabled), askedAll ?? "확인 창이 안 뜸");
            }
            catch (Exception ex)
            {
                Check("캡처 목록 창을 띄워 단추 누르기", false, ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                w.Close();
                CaptureStore.WaitIdle(15000);
            }

            // 결과 창이 가장 좁을 때(도구 설정 줄이 가장 긴 글자 도구)
            var ed = (CaptureEditor)CaptureEditor.Preview("narrow");
            try
            {
                CapShowAway(ed);
                Check("결과 창이 가장 좁아도 도구 열두 칸이 한 줄에 들어가고 글이 잘리지 않는다", ed.ToolRowsForTest() == 1 && ed.ToolTabsFitForTest(), "줄 수 " + ed.ToolRowsForTest() + " · 너비 " + ed.ActualWidth);
                Check("도구 설정 줄이 바뀌어도 이름표는 자기 칩과 같은 줄에 있다", ed.OptionLabelsStayForTest(), null);
            }
            catch (Exception ex)
            {
                Check("결과 창을 좁게 띄워 배치 보기", false, ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                ed.Close();
            }
        }

        // ── 설정의 '화면 캡처' 쪽: 단축키 칸 ──

        static void CapSettingsChecks()
        {
            var st = AppSettings.Current;
            st.CaptureKeys = null;
            SettingsWindow.Demo = true;
            SettingsWindow.DemoState = "";
            var w = new SettingsWindow("capture");
            try
            {
                Check("처음에는 새 캡처 칸에 Ctrl + Alt + S", w.CaptureKeyTextForTest("smart") == "Ctrl + Alt + S" && w.CaptureKeyTextForTest("area") == "" && w.CaptureKeyNoteForTest("smart") == "", w.CaptureKeyTextForTest("smart"));
                bool ignored = !w.TakeKey("area", Key.A, NoMods, false) && !w.TakeKey("area", Key.X, Ctrl | Shift, false) && w.RecordingForTest == null && CaptureKeys.PausedForTest == 0;
                Check("칸에 들어온 것만으로는 키를 받지 않는다(Tab으로 지나갈 때 잘못 정해지지 않게)", ignored && CaptureKeys.TextOf("area") == "", CaptureKeys.TextOf("area"));
                bool start = w.TakeKey("area", Key.Enter, NoMods, false);
                bool waiting = w.RecordingForTest == "area" && CaptureKeys.PausedForTest == 1 && w.CaptureKeyTextForTest("area") == "";
                w.TakeKey("area", Key.LeftCtrl, Ctrl, false);
                w.TakeKey("area", Key.LeftShift, Ctrl | Shift, false);
                bool modsOnly = w.RecordingForTest == "area" && CaptureKeys.TextOf("area") == "";
                bool took = w.TakeKey("area", Key.A, Ctrl | Shift, false);
                Check("Enter를 누르고 쓸 키를 함께 누르면 그 키로 정한다", start && waiting && modsOnly && took && w.RecordingForTest == null && CaptureKeys.TextOf("area") == "Ctrl+Shift+A" && w.CaptureKeyTextForTest("area") == "Ctrl + Shift + A", w.CaptureKeyTextForTest("area"));
                bool held = CaptureKeys.PausedForTest == 1;
                w.TakeKey("area", Key.A, Ctrl | Shift, true);
                Check("정한 키에서 손을 뗄 때까지는 단축키를 걸지 않는다(누르고 있던 키가 바로 캡처를 띄우지 않게)", held && CaptureKeys.PausedForTest == 0, "멈춤 " + CaptureKeys.PausedForTest);
                w.TakeKey("area", Key.Enter, NoMods, false);
                bool again = w.RecordingForTest == "area";
                w.TakeKey("area", Key.Escape, NoMods, false);
                Check("정한 뒤 누른 Enter는 키를 끄지 않고, Esc는 고르기만 그만둔다", again && w.RecordingForTest == null && CaptureKeys.TextOf("area") == "Ctrl+Shift+A" && w.CaptureKeyTextForTest("area") == "Ctrl + Shift + A" && CaptureKeys.PausedForTest == 0, CaptureKeys.TextOf("area"));

                w.TakeKey("window", Key.Space, NoMods, false);
                w.TakeKey("window", Key.C, Ctrl, false);
                string everyday = w.CaptureKeyNoteForTest("window");
                w.TakeKey("window", Key.X, NoMods, false);
                string lone = w.CaptureKeyNoteForTest("window");
                Check("늘 쓰는 키·글자 하나만은 받지 않고 까닭을 알린다(계속 기다린다)", w.RecordingForTest == "window" && everyday.Contains("Ctrl+C") && lone.Contains("Ctrl") && CaptureKeys.TextOf("window") == "", everyday + " / " + lone);
                w.TakeKey("window", Key.S, Ctrl | Alt, false);
                string movedNote = w.CaptureKeyNoteForTest("window");
                w.TakeKey("window", Key.S, Ctrl | Alt, true);
                Check("다른 줄이 쓰던 키를 고르면 이 줄로 옮기고 알린다", CaptureKeys.TextOf("window") == "Ctrl+Alt+S" && CaptureKeys.TextOf("smart") == "" && w.CaptureKeyTextForTest("smart") == "" && movedNote.Contains("새 캡처") && w.CaptureKeyNoteForTest("window") == movedNote && CaptureKeys.PausedForTest == 0, movedNote);

                w.TakeKey("full", Key.Enter, NoMods, false);
                w.TakeKey("full", Key.F9, NoMods, false);
                w.TakeKey("full", Key.F9, NoMods, true);
                w.TakeKey("delay", Key.F2, NoMods, false);
                w.TakeKey("delay", Key.PrintScreen, NoMods, false);
                bool stillWaiting = w.RecordingForTest == "delay";
                w.TakeKey("delay", Key.PrintScreen, NoMods, true);
                Check("F9 하나, PrtSc(뗄 때 온다)도 받는다", CaptureKeys.TextOf("full") == "F9" && stillWaiting && CaptureKeys.TextOf("delay") == "PrtSc" && w.RecordingForTest == null && CaptureKeys.PausedForTest == 0, CaptureKeys.TextOf("full") + " " + CaptureKeys.TextOf("delay"));

                w.TakeKey("full", Key.Delete, NoMods, false);
                w.TakeKey("delay", Key.Enter, NoMods, false);
                w.TakeKey("delay", Key.Back, NoMods, false);
                w.ClearCaptureKeyForTest("window");
                Check("Delete·Backspace·[끄기] 단추로 끈다", CaptureKeys.TextOf("full") == "" && CaptureKeys.TextOf("delay") == "" && CaptureKeys.TextOf("window") == "" && w.CaptureKeyNoteForTest("window") == "" && w.RecordingForTest == null && CaptureKeys.PausedForTest == 0, "멈춤 " + CaptureKeys.PausedForTest);
                w.ClearCaptureKeyForTest("area");
                Check("모두 꺼도 처음 키가 되살아나지 않는다", !CaptureKeys.Current().ContainsKey("smart") && CaptureKeys.Current().Count == 3 && st.CaptureKeys != null && w.CaptureKeyTextForTest("smart") == "", null);
                w.TakeKey("smart", Key.Enter, NoMods, false);
                bool tab = w.TakeKey("smart", Key.Tab, NoMods, false);
                w.TakeKey("history", Key.Enter, NoMods, false);
                bool switched = w.RecordingForTest == "history" && CaptureKeys.PausedForTest == 1;
                w.LeaveCaptureKeyForTest("history");
                Check("Tab은 기다리는 중에도 지나가고, 다른 칸으로 가면 앞 칸은 기다리기를 그만둔다", !tab && switched && w.RecordingForTest == null && CaptureKeys.PausedForTest == 0, "멈춤 " + CaptureKeys.PausedForTest);

                // X로 닫으면 캡처 설정도 열 때 값으로
                w.TakeKey("smart", Key.Enter, NoMods, false);
                w.TakeKey("smart", Key.F8, Alt, false);
                st.CaptureAfter = "copy";
                st.CaptureFixedW = 1234;
                SettingsWindow.Demo = false;
                w.Close();
                Check("설정 창을 X로 닫으면 캡처 설정도 열 때 값으로 돌아가고, 단축키 멈춤이 남지 않는다", CaptureKeys.TextOf("smart") == "Ctrl+Alt+S" && CaptureKeys.Current().Count == 4 && st.CaptureAfter != "copy" && st.CaptureFixedW != 1234 && CaptureKeys.PausedForTest == 0, CaptureKeys.TextOf("smart") + " · 멈춤 " + CaptureKeys.PausedForTest);
            }
            finally
            {
                SettingsWindow.Demo = false;
                try { w.Close(); }
                catch (InvalidOperationException) { }
                st.CaptureKeys = null;
                st.CaptureAfter = "both";
            }

            // 진짜 창에 붙은 대로(화면 밖에 띄운다): 칸을 누르면 기다리고, 누른 키가 그 칸에 닿는다
            SettingsWindow.Demo = true;
            var shown = new SettingsWindow("capture");
            shown.WindowStartupLocation = WindowStartupLocation.Manual;
            shown.Left = -20000;
            shown.Top = -20000;
            shown.ShowActivated = false;
            shown.ShowInTaskbar = false;
            try
            {
                shown.Show();
                Pump(delegate { return false; }, 250);
                var box = shown.CaptureKeyBoxForTest("unit");
                var source = PresentationSource.FromVisual(box);
                Func<Key, bool, KeyEventArgs> press = delegate (Key k, bool up)
                {
                    var e = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, k) { RoutedEvent = up ? Keyboard.PreviewKeyUpEvent : Keyboard.PreviewKeyDownEvent };
                    box.RaiseEvent(e);
                    return e;
                };
                bool offHidden = !shown.CaptureKeyOffShownForTest("unit") && shown.CaptureKeyOffShownForTest("smart");
                var typed = press(Key.F9, false);
                bool notYet = !typed.Handled && CaptureKeys.TextOf("unit") == "";
                box.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent });
                bool clickStarts = shown.RecordingForTest == "unit" && CaptureKeys.PausedForTest == 1;
                var down = press(Key.F9, false);
                bool set = down.Handled && CaptureKeys.TextOf("unit") == "F9" && box.Text == "F9" && shown.RecordingForTest == null;
                press(Key.F9, true);
                Check("설정 창의 단축키 칸: 누르기 전에는 키를 받지 않고, 누르면 기다렸다가 누른 키를 단축키로 정한다", source != null && notYet && clickStarts && set && CaptureKeys.PausedForTest == 0 && shown.CaptureKeyOffShownForTest("unit"),
                    notYet + " " + clickStarts + " " + set + " · " + CaptureKeys.TextOf("unit") + " · 멈춤 " + CaptureKeys.PausedForTest);
                var tab = press(Key.Tab, false);
                var del = press(Key.Delete, false);
                Check("단축키 칸: Tab은 지나가고, Delete를 누르면 꺼지며 [끄기] 단추가 사라진다", offHidden && !tab.Handled && del.Handled && CaptureKeys.TextOf("unit") == "" && box.Text == "" && !shown.CaptureKeyOffShownForTest("unit"), CaptureKeys.TextOf("unit"));
            }
            catch (Exception ex)
            {
                Check("설정 창의 단축키 칸(화면 밖에 띄워 보기)", false, ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                shown.Close();
                SettingsWindow.Demo = false;
                st.CaptureKeys = null;
            }
        }

        // ── 진짜 화면: 얼리기가 되는지와 걸린 시간만 잰다(그림은 남기지 않는다) ──

        static void CapRealScreenChecks()
        {
            try
            {
                var clock = Stopwatch.StartNew();
                var desk = CaptureDesk.Grab(false, null);
                long ms = clock.ElapsedMilliseconds;
                bool sizes = desk.Screens.Count > 0 && desk.Screens.All(s => s.Pixels != null && s.Pixels.Length == (long)s.Real.Width * s.Real.Height * 4 && s.Dip.Width > 0 && s.Scale >= 0.99 && s.Scale <= 5.01);
                bool inside = desk.Screens.All(s => desk.Bounds.Contains(s.Real)) && desk.Screens.Count(s => s.Primary) == 1;
                Check("진짜 화면을 얼린다(모니터마다 크기·배율이 맞다)", sizes && inside, "모니터 " + desk.Screens.Count + "대");
                Check("얼리는 데 1.5초가 안 걸린다", ms < 1500, ms + "ms");
                Check("그때 떠 있던 창을 모은다", desk.Windows.Count > 0 && desk.Windows.All(w => w.Real.Width >= 0 && w.Real.Height >= 0), desk.Windows.Count + "개");
                Point p = desk.Cursor;
                clock.Restart();
                var parts = desk.PartsAt(p, "smart", null);
                var screen = desk.ScreenAt(p);
                var shot = desk.Crop(screen.Real);
                long ms2 = clock.ElapsedMilliseconds;
                Check("마우스 자리에서 고를 것을 찾고, 모니터 하나를 그림으로 만든다", parts.Count > 0 && parts.Any(x => x.Kind == "screen") && shot.PixelWidth == screen.Real.Width && shot.PixelHeight == screen.Real.Height && shot.IsFrozen, ms2 + "ms");
                Cli.Print("       참고: 화면 얼리기 " + ms + "ms · 모니터 " + desk.Screens.Count + "대(" + string.Join(", ", desk.Screens.Select(s => s.Real.Width + "×" + s.Real.Height + " " + Math.Round(s.Scale * 100) + "%")) + ") · 창 " + desk.Windows.Count + "개 · 찾기+자르기 " + ms2 + "ms");

                // 창 안의 칸 찾기(UI 자동화): 작업 표시줄에 물어 답이 제때 오는지 본다(몇 칸인지는 PC마다 다르다)
                var bar = desk.Windows.FirstOrDefault(w => w.Class == "Shell_TrayWnd" && w.Real.Width > 0 && w.Real.Height > 0);
                if (bar == null)
                {
                    Cli.Print("       참고: 작업 표시줄을 찾지 못해 칸 찾기(UI 자동화) 확인은 건너뜀");
                    return;
                }
                int answers = 0, most = 0;
                var done = new AutoResetEvent(false);
                using (var finder = new CaptureFinder(delegate (int ticket, Point at, List<Box> found)
                {
                    if (found.Count > most) most = found.Count;
                    Interlocked.Increment(ref answers);
                    done.Set();
                }))
                {
                    for (int i = 1; i <= 3; i++)
                    {
                        var at = new Point(bar.Real.X + bar.Real.Width * i / 4.0, bar.Real.Y + bar.Real.Height / 2.0);
                        finder.Ask(bar.Hwnd, bar.Raw, at, i);
                        done.WaitOne(4000);
                    }
                }
                Check("창 안의 칸을 물으면 제때 답이 온다(UI 자동화)", answers == 3, answers + "번 답함");
                Cli.Print("       참고: 작업 표시줄에서 찾은 칸 가장 많을 때 " + most + "개");
            }
            catch (Exception ex)
            {
                Check("진짜 화면을 얼린다", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        /// 진짜 화면에 고르기 창을 0.6초쯤 띄워(포커스는 건드리지 않는다) 얼린 그림이 화면에 픽셀 그대로 겹치는지 본다.
        /// 화면 배율(125%·150%)에서 한 픽셀이라도 밀리거나 흐려지면, 고르기 화면이 뜰 때 화면이 '덜컥' 움직여 보인다.
        /// 그림은 메모리에서 견주기만 하고 남기지 않는다.
        static void CapOverlayOnScreenChecks()
        {
            CaptureSession ses = null;
            try
            {
                var clock = Stopwatch.StartNew();
                var desk = CaptureDesk.Grab(false, null);
                long grabMs = clock.ElapsedMilliseconds;
                var screen = desk.Screens.FirstOrDefault(x => x.Primary) ?? desk.Screens[0];
                Box r = screen.Real;
                ses = new CaptureSession(desk, "area", true);
                // 왼쪽 절반을 고른 모습: 고른 곳은 얼린 그림 그대로 보이고, 오른쪽 절반은 어둡게 덮인다
                ses.MoveTo(new Point(r.X + r.Width * 0.75, r.Y + r.Height * 0.75));
                ses.Select.Choose(new Rect(r.X, r.Y, r.Width / 2, r.Height), false);
                int drawn = 0;
                foreach (var o in ses.Overlays) o.ContentRendered += delegate { drawn++; };
                ses.ShowQuietlyForTest();
                int want = ses.Overlays.Count;
                Pump(delegate { return drawn >= want; }, 5000);
                long shownMs = clock.ElapsedMilliseconds;
                Cli.Print("       참고: 단축키를 누른 뒤 고르기 화면이 다 그려지기까지 " + shownMs + "ms(화면 얼리기 " + grabMs + "ms 포함, 모니터 " + want + "대)");
                Check("단축키를 누르고 1.5초 안에 고르기 화면이 뜬다", drawn >= want && shownMs < 1500, shownMs + "ms");
                PumpUi(500);
                var shown = CaptureDesk.Grab(false, null);
                var before = desk.Screens.First(x => x.Device == screen.Device).Pixels;
                var after = shown.Screens.First(x => x.Device == screen.Device).Pixels;
                // 고른 곳 안에서 무늬(글자·테두리)가 가장 많은 칸을 골라 견준다(밋밋한 바탕은 밀려도 티가 안 난다)
                int bw = Math.Min(240, r.Width / 6), bh = Math.Min(160, r.Height / 6);
                int bestX = 0, bestY = 0, bestEdges = -1;
                for (int gy = 0; gy < 4; gy++)
                {
                    for (int gx = 0; gx < 3; gx++)
                    {
                        int x0 = (int)(r.Width * (0.04 + gx * 0.14)), y0 = (int)(r.Height * (0.10 + gy * 0.16));
                        int edges = 0;
                        for (int y = y0; y < y0 + bh; y += 2)
                        {
                            for (int x = x0; x < x0 + bw - 1; x++)
                            {
                                long i = ((long)y * r.Width + x) * 4;
                                if (Math.Abs(before[i] - before[i + 4]) + Math.Abs(before[i + 1] - before[i + 5]) + Math.Abs(before[i + 2] - before[i + 6]) > 40) edges++;
                            }
                        }
                        if (edges > bestEdges)
                        {
                            bestEdges = edges;
                            bestX = x0;
                            bestY = y0;
                        }
                    }
                }
                int same = 0, total = 0;
                for (int y = bestY; y < bestY + bh; y++)
                {
                    for (int x = bestX; x < bestX + bw; x++)
                    {
                        long i = ((long)y * r.Width + x) * 4;
                        total++;
                        if (Math.Abs(before[i] - after[i]) <= 2 && Math.Abs(before[i + 1] - after[i + 1]) <= 2 && Math.Abs(before[i + 2] - after[i + 2]) <= 2) same++;
                    }
                }
                // 덮인 쪽(오른쪽 절반)은 어두워져야 한다: 고르기 창이 정말 떠 있었다는 증거
                int darker = 0, dimTotal = 0;
                int dx0 = (int)(r.Width * 0.62), dy0 = (int)(r.Height * 0.12);
                for (int y = dy0; y < dy0 + bh; y++)
                {
                    for (int x = dx0; x < dx0 + bw; x++)
                    {
                        long i = ((long)y * r.Width + x) * 4;
                        dimTotal++;
                        int was = before[i] + before[i + 1] + before[i + 2], now = after[i] + after[i + 1] + after[i + 2];
                        // 아주 어두운 곳은 덮어도 거의 그대로다
                        if (was < 150 || now < was - 12) darker++;
                    }
                }
                double sameShare = total == 0 ? 0 : (double)same / total, dimShare = dimTotal == 0 ? 0 : (double)darker / dimTotal;
                Check("진짜 화면에 고르기 창이 뜨고, 고르지 않은 곳은 어둡게 덮인다", dimShare > 0.9, "어두워진 픽셀 " + dimShare.ToString("0.000"));
                if (bestEdges < 150) Cli.Print("       참고: 화면이 밋밋해서(무늬 " + bestEdges + ") 얼린 그림이 밀리는지는 볼 수 없었음. 같은 픽셀 " + sameShare.ToString("0.000"));
                else Check("얼린 그림이 화면에 픽셀 그대로 겹친다(배율 " + Math.Round(screen.Scale * 100) + "%)", sameShare > 0.99, "같은 픽셀 " + sameShare.ToString("0.0000") + " · 무늬 " + bestEdges);
                // 다른 모니터: 고른 곳이 없어 통째로 어둡게 덮인다. 덮는 색(반투명)을 셈에 넣어, 그 아래 얼린 그림이 픽셀 그대로 깔렸는지 본다.
                // 배율이 주 화면과 다른 모니터에서 윈도우가 창을 늘이거나 줄이면 무늬가 뭉개져 이 값이 떨어진다(주 화면 125% · 옆 모니터 100%에서 고치기 전 0.87, 고친 뒤 1.00).
                foreach (var other in desk.Screens)
                {
                    if (other.Device == screen.Device) continue;
                    var over = ses.Overlays.First(x => x.Screen == other);
                    bool need = SharpWindow.Needed(other);
                    if (need) Check("배율이 주 화면과 다른 모니터에서는 고르기 창이 모니터별 배율 창으로 뜬다", DpiSharpOrNative(over, other, over.SharpForTest), "주 화면 " + Math.Round(MenuWindow.DpiScale() * 100) + "% · 이 모니터 " + Math.Round(other.Scale * 100) + "%");
                    else Check("배율이 같은 모니터의 고르기 창은 그대로다(내용에 배율 맞춤을 걸지 않는다)", !over.SharpForTest, "");
                    Box q = other.Real;
                    byte[] was = other.Pixels, now = shown.Screens.First(x => x.Device == other.Device).Pixels;
                    int ow = Math.Min(240, q.Width / 6), oh = Math.Min(160, q.Height / 6);
                    int ox = 0, oy = 0, oEdges = -1;
                    for (int gy = 0; gy < 5; gy++)
                    {
                        for (int gx = 0; gx < 6; gx++)
                        {
                            int x0 = (int)(q.Width * (0.04 + gx * 0.15)), y0 = (int)(q.Height * (0.06 + gy * 0.16));
                            int edges = 0;
                            for (int y = y0; y < y0 + oh; y += 2)
                            {
                                for (int x = x0; x < x0 + ow - 1; x++)
                                {
                                    long i = ((long)y * q.Width + x) * 4;
                                    if (Math.Abs(was[i] - was[i + 4]) + Math.Abs(was[i + 1] - was[i + 5]) + Math.Abs(was[i + 2] - was[i + 6]) > 40) edges++;
                                }
                            }
                            if (edges > oEdges)
                            {
                                oEdges = edges;
                                ox = x0;
                                oy = y0;
                            }
                        }
                    }
                    // 덮는 색: 고른 뒤의 어두운 막(투명도 128, 파랑 0x2F · 초록 0x25 · 빨강 0x22)
                    int[] veil = { 0x2F, 0x25, 0x22 };
                    int fit = 0, all = 0;
                    for (int y = oy; y < oy + oh; y++)
                    {
                        for (int x = ox; x < ox + ow; x++)
                        {
                            long i = ((long)y * q.Width + x) * 4;
                            all++;
                            bool ok = true;
                            for (int c = 0; c < 3; c++)
                            {
                                int want1 = (was[i + c] * 127 + veil[c] * 128 + 127) / 255;
                                if (Math.Abs(now[i + c] - want1) > 3) ok = false;
                            }
                            if (ok) fit++;
                        }
                    }
                    double share = all == 0 ? 0 : (double)fit / all;
                    string title = "다른 모니터에서도 얼린 그림이 픽셀 그대로 깔린다(" + q.Width + "×" + q.Height + ", 배율 " + Math.Round(other.Scale * 100) + "%)";
                    if (oEdges < 150) Cli.Print("       참고: " + other.Device + " 화면이 밋밋해서(무늬 " + oEdges + ") 얼린 그림이 흐려지는지는 볼 수 없었음. 맞는 픽셀 " + share.ToString("0.000"));
                    else Check(title, share > 0.99, "맞는 픽셀 " + share.ToString("0.0000") + " · 무늬 " + oEdges);
                }
            }
            catch (Exception ex)
            {
                Check("진짜 화면에 고르기 창이 뜬다", false, ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                if (ses != null) ses.Cancel();
                PumpUi(150);
            }
        }

        /// 배율이 주 화면과 다른 모니터가 있으면, 지어낸 화면(1픽셀 무늬)을 그 모니터에 얼린 그림으로 깔고 고르기 막대까지 띄워
        /// 0.7초쯤 보여 준 뒤 그 모니터만 찍는다. 고른 곳 안이 무늬 그대로인지 재고, 찍은 모습은 capture_sharp_monitor.png로 남긴다
        /// (고르기 창이 그 모니터를 가득 덮으므로 진짜 화면 내용은 들어가지 않는다). 막대 글자가 또렷한지는 사람이 이 그림으로 본다.
        static void CapSharpMonitorChecks()
        {
            CaptureSession ses = null;
            try
            {
                var real = CaptureDesk.Layout().FirstOrDefault(x => SharpWindow.Needed(x));
                if (real == null)
                {
                    Cli.Print("       참고: 배율이 주 화면과 다른 모니터가 없어, 그런 모니터에서 고르기 화면이 또렷한지는 이 PC에서 볼 수 없었음");
                    return;
                }
                Box r = real.Real;
                var px = new byte[(long)r.Width * r.Height * 4];
                for (int y = 0; y < r.Height; y++)
                {
                    for (int x = 0; x < r.Width; x++)
                    {
                        int tile = (x / 160 + y / 120) % 3;
                        byte v = 240;
                        if (tile == 0) v = (byte)(((x + y) & 1) == 0 ? 255 : 0);
                        else if (tile == 1) v = (byte)(x % 3 == 0 ? 40 : 250);
                        long i = ((long)y * r.Width + x) * 4;
                        px[i] = v;
                        px[i + 1] = v;
                        px[i + 2] = v;
                        px[i + 3] = 255;
                    }
                }
                var desk = CaptureDesk.Fake(new[] { r }, new[] { px }, 1);
                desk.Screens[0].Dip = real.Dip;
                ses = new CaptureSession(desk, "area", true);
                var chosen = new Rect(r.X + Math.Floor(r.Width * 0.2), r.Y + Math.Floor(r.Height * 0.25), Math.Floor(r.Width * 0.4), Math.Floor(r.Height * 0.4));
                ses.MoveTo(new Point(chosen.Right - 30, chosen.Bottom - 30));
                ses.Select.Choose(chosen, false);
                ses.ShowQuietlyForTest();
                PumpUi(700);
                // 막대 단추의 설명 풍선: 모니터별 배율 창에서는 마우스 아래 자리를 직접 받는다(WPF가 셈한 자리는 그 모니터에서 어긋난다)
                var tipped = TipButtons(ses.Overlays[0].Layer);
                int placedN = 0;
                Point cur = real.ToDip(CaptureDesk.CursorNow());
                foreach (var tb in tipped)
                {
                    var opening = (ToolTipEventArgs)Activator.CreateInstance(typeof(ToolTipEventArgs), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null, new object[] { true }, null);
                    tb.RaiseEvent(opening);
                    if (ToolTipService.GetPlacement(tb) == System.Windows.Controls.Primitives.PlacementMode.Absolute && Math.Abs(ToolTipService.GetHorizontalOffset(tb) - (real.Dip.X + cur.X)) < 40 && Math.Abs(ToolTipService.GetVerticalOffset(tb) - (real.Dip.Y + cur.Y + 22)) < 40) placedN++;
                }
                // 프로그램이 모니터별 배율로 돌면 WPF가 풍선을 그 모니터에서 맞게 놓으므로 자리를 따로 주지 않는다
                if (!ses.Overlays[0].SharpForTest && DpiMode.PerMonitor) Check("배율이 다른 모니터: 고르기 창을 WPF가 그 모니터의 배율로 직접 그린다(풍선 자리도 WPF가 정한다)", DpiSharpOrNative(ses.Overlays[0], real, false) && placedN == 0, "창 배율 " + Math.Round(Dpi.Of(ses.Overlays[0]) * 100) + "% · 모니터 " + Math.Round(real.Scale * 100) + "%");
                else Check("배율이 다른 모니터: 막대 단추의 설명 풍선은 마우스 아래 자리를 직접 받는다", tipped.Count > 0 && placedN == tipped.Count, placedN + "/" + tipped.Count + "개");
                var shot = CaptureDesk.GrabFrame(r);
                ses.Cancel();
                ses = null;
                Check("배율이 다른 모니터: 고르기 창이 모니터별 배율 창으로 그 모니터를 가득 덮는다", shot.W == r.Width && shot.H == r.Height, r.Width + "×" + r.Height + " · 배율 " + Math.Round(real.Scale * 100) + "%");
                // 고른 곳 안쪽(테두리·손잡이·크기 글자를 피해 40픽셀 안)은 어둡게 덮이지 않으니 지어낸 무늬와 한 픽셀도 다르지 않아야 한다
                int x0 = (int)chosen.X - r.X + 40, y0 = (int)chosen.Y - r.Y + 40, x1 = (int)chosen.Right - r.X - 40, y1 = (int)chosen.Bottom - r.Y - 40;
                long same = 0, all = 0;
                for (int y = y0; y < y1; y++)
                {
                    for (int x = x0; x < x1; x++)
                    {
                        long i = ((long)y * r.Width + x) * 4;
                        int got = shot.Px[y * r.Width + x];
                        all++;
                        if (((got >> 16) & 255) == px[i + 2] && ((got >> 8) & 255) == px[i + 1] && (got & 255) == px[i]) same++;
                    }
                }
                double share = all == 0 ? 0 : (double)same / all;
                Check("배율이 다른 모니터: 고른 곳 안은 1픽셀 무늬까지 그대로 보인다", share > 0.999, "같은 픽셀 " + share.ToString("0.0000") + " · " + all + "픽셀");
                var bytes = new byte[shot.Px.Length * 4];
                Buffer.BlockCopy(shot.Px, 0, bytes, 0, bytes.Length);
                string path = P("capture_sharp_monitor.png");
                SavePng(path, shot.W, shot.H, bytes);
                Check("창 그림 capture_sharp_monitor.png(지어낸 화면 위의 고르기 화면)", new FileInfo(path).Length > 4000, shot.W + "×" + shot.H);
            }
            catch (Exception ex)
            {
                Check("배율이 다른 모니터에 고르기 창이 뜬다", false, ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                if (ses != null) ses.Cancel();
                PumpUi(150);
            }
        }

        /// 화면 확대·화면에 그리기 창이 화면에 픽셀 그대로 뜨는지 본다(창은 포커스를 건드리지 않고 0.5초쯤씩 띄운다).
        /// ① 주 화면(배율이 같은 모니터): 지금 화면을 얼려 1배로 띄우면 보통 창 그대로이고, 얼린 그림이 화면에 그대로 겹친다(메모리에서 견주기만 한다).
        /// ② 배율이 주 화면과 다른 모니터가 있으면: 지어낸 무늬를 얼린 그림으로 깔고 1배(화면에 그리기)로 띄워 무늬가 픽셀 그대로인지,
        ///    창의 실제 픽셀 자리에서 그린 네모가 그 픽셀에 놓이는지, 2배 확대가 픽셀마다 정확히 2×2로 보이는지 잰다.
        ///    찍은 모습은 capture_sharp_zoom.png로 남긴다(창이 그 모니터를 가득 덮으므로 진짜 화면 내용은 들어가지 않는다).
        static void CapSharpZoomChecks()
        {
            CaptureZoom z = null;
            try
            {
                var desk = CaptureDesk.Grab(false, null);
                var main = desk.Screens.FirstOrDefault(x => x.Primary) ?? desk.Screens[0];
                Box m = main.Real;
                z = CaptureZoom.ForTest(main, new Point(main.Dip.Width / 2, main.Dip.Height / 2), "draw", 2, false);
                z.OpenQuietlyForTest();
                PumpUi(500);
                bool plain = !z.SharpForTest && Math.Abs(z.Left - main.Dip.X) < 0.01 && Math.Abs(z.Top - main.Dip.Y) < 0.01 && Math.Abs(z.Width - main.Dip.Width) < 0.01 && Math.Abs(z.Height - main.Dip.Height) < 0.01;
                Point back = z.RootPointForTest(new Point(m.Width / 2, m.Height / 2));
                bool sameSpot = Math.Abs(back.X - main.Dip.Width / 2) < 0.6 && Math.Abs(back.Y - main.Dip.Height / 2) < 0.6;
                var onMain = CaptureDesk.GrabFrame(m);
                z.Close();
                z = null;
                PumpUi(100);
                Check("화면 확대: 배율이 같은 모니터(주 화면)에서는 보통 창 그대로 뜬다(자리·크기·마우스 자리 셈이 지금과 같다)", plain && sameSpot, "배율 " + Math.Round(main.Scale * 100) + "% · 가운데 픽셀 → " + Math.Round(back.X, 1) + "," + Math.Round(back.Y, 1));
                // 안내 카드(왼쪽 아래)를 피해 위쪽에서 무늬(글자·테두리)가 가장 많은 칸을 골라 견준다
                byte[] before = main.Pixels;
                int bw = Math.Min(240, m.Width / 6), bh = Math.Min(160, m.Height / 6);
                int bestX = 0, bestY = 0, bestEdges = -1;
                for (int gy = 0; gy < 4; gy++)
                {
                    for (int gx = 0; gx < 6; gx++)
                    {
                        int x0 = (int)(m.Width * (0.04 + gx * 0.15)), y0 = (int)(m.Height * (0.06 + gy * 0.14));
                        int edges = 0;
                        for (int y = y0; y < y0 + bh; y += 2)
                        {
                            for (int x = x0; x < x0 + bw - 1; x++)
                            {
                                long i = ((long)y * m.Width + x) * 4;
                                if (Math.Abs(before[i] - before[i + 4]) + Math.Abs(before[i + 1] - before[i + 5]) + Math.Abs(before[i + 2] - before[i + 6]) > 40) edges++;
                            }
                        }
                        if (edges > bestEdges)
                        {
                            bestEdges = edges;
                            bestX = x0;
                            bestY = y0;
                        }
                    }
                }
                int same = 0, total = 0;
                for (int y = bestY; y < bestY + bh; y++)
                {
                    for (int x = bestX; x < bestX + bw; x++)
                    {
                        long i = ((long)y * m.Width + x) * 4;
                        int got = onMain.Px[y * m.Width + x];
                        total++;
                        if (Math.Abs(before[i] - (got & 255)) <= 2 && Math.Abs(before[i + 1] - ((got >> 8) & 255)) <= 2 && Math.Abs(before[i + 2] - ((got >> 16) & 255)) <= 2) same++;
                    }
                }
                double mainShare = total == 0 ? 0 : (double)same / total;
                if (bestEdges < 150) Cli.Print("       참고: 주 화면이 밋밋해서(무늬 " + bestEdges + ") 화면 확대 창의 얼린 그림이 밀리는지는 볼 수 없었음. 같은 픽셀 " + mainShare.ToString("0.000"));
                else Check("화면 확대: 주 화면에서 1배로 띄운 얼린 그림이 화면에 픽셀 그대로 겹친다", mainShare > 0.99, "같은 픽셀 " + mainShare.ToString("0.0000") + " · 무늬 " + bestEdges);

                var real = CaptureDesk.Layout().FirstOrDefault(x => SharpWindow.Needed(x));
                // 그런 모니터가 없으면 주 화면을 '배율이 다른 모니터'인 것처럼 꾸며 같은 길(모니터별 배율 창 + 배율 맞춤)을 돌려 본다.
                // 그림·마우스 자리 셈은 똑같이 잴 수 있다. 윈도우가 창을 늘이거나 줄이는 일과 따로 뜨는 창(메뉴)의 자리는 진짜 모니터가 있어야 볼 수 있다.
                bool pretend = real == null;
                if (pretend)
                {
                    double t = MenuWindow.DpiScale() > 1.01 ? 1 : 1.25;
                    real = new CaptureScreen { Device = main.Device, Real = m, Dip = new Rect(m.X / t, m.Y / t, m.Width / t, m.Height / t), Primary = true };
                    Cli.Print("       참고: 배율이 주 화면과 다른 모니터가 없어, 주 화면을 배율 " + Math.Round(t * 100) + "% 모니터인 것처럼 꾸며 쟀음(진짜 그런 모니터에서의 모습과 메뉴 자리는 이 PC에서 볼 수 없었음)");
                }
                string tag = pretend ? "배율이 다른 모니터(주 화면에서 흉내): " : "배율이 다른 모니터: ";
                Box r = real.Real;
                byte[] px = SharpPattern(r.Width, r.Height);
                var sc = CaptureDesk.Fake(new[] { r }, new[] { px }, 1).Screens[0];
                sc.Dip = real.Dip;
                string where = r.Width + "×" + r.Height + " · 주 화면 " + Math.Round(MenuWindow.DpiScale() * 100) + "% · 이 모니터 " + Math.Round(real.Scale * 100) + "%";
                var mid = new Point(sc.Dip.Width / 2, sc.Dip.Height / 2);

                // 1배(화면에 그리기). 처음 설정대로 '확대한 그림을 부드럽게'를 켠 채.
                z = CaptureZoom.ForTest(sc, mid, "draw", 2, false);
                z.OpenQuietlyForTest();
                PumpUi(600);
                Check(tag + "화면 확대·그리기 창이 모니터별 배율 창으로 뜬다", DpiSharpOrNative(z, sc, z.SharpForTest), where);
                var shot = CaptureDesk.GrabFrame(r);
                // 안내 카드(아래쪽)를 피해 위쪽 70%를 통째로 견준다
                long all1;
                double share1 = PatternShare(shot, px, r.Width, 20, 20, r.Width - 20, (int)(r.Height * 0.7), new Rect(0, 0, r.Width, r.Height), 1, out all1);
                Check(tag + "1배(화면에 그리기)에서는 1픽셀 무늬까지 그대로 보인다", shot.W == r.Width && shot.H == r.Height && share1 > 0.999, "같은 픽셀 " + share1.ToString("0.0000") + " · " + all1 + "픽셀");

                // 마우스 자리: 창의 실제 픽셀 a → b를 Ctrl(네모)로 끈다. 1배이므로 그린 네모가 바로 그 픽셀에 놓여야 한다.
                var a = new Point(Math.Floor(r.Width * 0.30), Math.Floor(r.Height * 0.20));
                var b = new Point(Math.Floor(r.Width * 0.62), Math.Floor(r.Height * 0.52));
                z.PressAt(z.RootPointForTest(a), Ctrl, false);
                z.MovedTo(z.RootPointForTest(b), true);
                z.ReleaseAt(z.RootPointForTest(b));
                var marks = z.InkForTest.State.Marks;
                bool placed = false;
                string at = marks.Count + "개";
                if (marks.Count == 1)
                {
                    var k = marks[0];
                    double lx = Math.Min(k.X1, k.X2), ty = Math.Min(k.Y1, k.Y2), rx = Math.Max(k.X1, k.X2), by = Math.Max(k.Y1, k.Y2);
                    placed = Math.Abs(lx - a.X) < 0.6 && Math.Abs(ty - a.Y) < 0.6 && Math.Abs(rx - b.X) < 0.6 && Math.Abs(by - b.Y) < 0.6;
                    at = Math.Round(lx, 1) + "," + Math.Round(ty, 1) + " → " + Math.Round(rx, 1) + "," + Math.Round(by, 1) + " (바라는 값 " + a.X + "," + a.Y + " → " + b.X + "," + b.Y + ")";
                }
                Check(tag + "마우스로 끈 자리(실제 픽셀)에 그대로 그려진다", placed, at);
                PumpUi(300);
                shot = CaptureDesk.GrabFrame(r);
                // 네모의 네 변 가운데는 빨강, 변에서 15픽셀 바깥은 무늬 그대로(회색)
                int cx = (int)((a.X + b.X) / 2), cy = (int)((a.Y + b.Y) / 2);
                int[][] on = { new[] { cx, (int)a.Y }, new[] { cx, (int)b.Y }, new[] { (int)a.X, cy }, new[] { (int)b.X, cy } };
                int[][] off = { new[] { cx, (int)a.Y - 15 }, new[] { cx, (int)b.Y + 15 }, new[] { (int)a.X - 15, cy }, new[] { (int)b.X + 15, cy } };
                int reds = 0, clean = 0;
                foreach (var q in on) if (IsRed(shot.Px[q[1] * r.Width + q[0]])) reds++;
                foreach (var q in off) if (!IsRed(shot.Px[q[1] * r.Width + q[0]])) clean++;
                Check(tag + "그린 네모가 화면에서도 그 픽셀에 보인다", reds == 4 && clean == 4, "변 위 빨강 " + reds + "/4 · 바깥 깨끗 " + clean + "/4");
                var bytes = new byte[shot.Px.Length * 4];
                Buffer.BlockCopy(shot.Px, 0, bytes, 0, bytes.Length);
                string path = P("capture_sharp_zoom.png");
                SavePng(path, shot.W, shot.H, bytes);
                Check("창 그림 capture_sharp_zoom.png(지어낸 화면 위의 화면에 그리기)", new FileInfo(path).Length > 4000, shot.W + "×" + shot.H);

                // 글자 칸(T)의 오른쪽 클릭 메뉴: 따로 뜨는 창이라 모니터별 배율 창에서는 자리를 직접 받는다. 메뉴 창이 실제로 놓인 픽셀을 잰다.
                if (!pretend) ZoomMenuChecks(z, real);
                z.Close();
                z = null;
                PumpUi(100);

                // 2배 확대, '확대한 그림을 부드럽게'를 끈 모습: 그림의 한 픽셀이 화면에서 정확히 2×2로 보여야 한다
                z = CaptureZoom.ForTest(sc, mid, "zoom", 2, false, false);
                z.OpenQuietlyForTest();
                PumpUi(600);
                Rect v = z.ViewForTest;
                shot = CaptureDesk.GrabFrame(r);
                // 마우스가 마침 그 모니터에 있으면 보는 곳이 마우스를 따라간다. 보는 곳이 반 픽셀에 걸치면 어느 픽셀이 보일지 정해지지 않아 재지 않는다.
                bool whole = Math.Abs(v.X * 2 - Math.Round(v.X * 2)) < 0.001 && Math.Abs(v.Y * 2 - Math.Round(v.Y * 2)) < 0.001 && Math.Abs(v.Width * 2 - r.Width) < 0.001;
                if (!whole) Cli.Print("       참고: 보는 곳이 픽셀 사이에 걸쳐(" + v.X + "," + v.Y + ") 2배 확대가 픽셀마다 맞는지는 재지 않았음");
                else
                {
                    long all2;
                    double share2 = PatternShare(shot, px, r.Width, 20, 20, r.Width - 20, (int)(r.Height * 0.7), v, 2, out all2);
                    Check(tag + "2배 확대(또렷한 네모)는 그림 한 픽셀이 화면 2×2 픽셀로 보인다", share2 > 0.999, "같은 픽셀 " + share2.ToString("0.0000") + " · " + all2 + "픽셀 · 보는 곳 " + v.X + "," + v.Y);
                }
            }
            catch (Exception ex)
            {
                Check("화면 확대 창이 화면에 뜬다", false, ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                CapInk.NoFocusForTest = false;
                if (z != null)
                {
                    try { z.Close(); }
                    catch (InvalidOperationException) { }
                }
                PumpUi(150);
            }
        }

        /// 배율이 다른 모니터에 뜬 화면에 그리기 창 z에서 글자 칸(T)의 메뉴가 놓이는 자리를 잰다
        static void ZoomMenuChecks(CaptureZoom z, CaptureScreen real)
        {
            CapInk.NoFocusForTest = true;
            Box r = real.Real;
            z.MovedTo(z.RootPointForTest(new Point(Math.Floor(r.Width * 0.45), Math.Floor(r.Height * 0.60))), false);
            z.HandleKey(Key.T, NoMods);
            PumpUi(200);
            var box = z.TextBoxForTest;
            var layer = z.Content as UIElement;
            if (box == null || layer == null) Check("배율이 다른 모니터: 글자 칸이 열린다", false, null);
            else
            {
                box.Text = "abc";
                box.CaretIndex = 3;
                PumpUi(100);
                // 키로 열면 깜박이는 자리 바로 아래
                z.MenuByKeyForTest = true;
                Point caret = box.TranslatePoint(box.GetRectFromCharacterIndex(3).BottomLeft, layer);
                var wantKey = new Point(r.X + caret.X * real.Scale, r.Y + caret.Y * real.Scale);
                Point gotKey;
                bool openedKey = OpenBoxMenu(box, -1, -1, out gotKey);
                Check("배율이 다른 모니터: 글자 칸의 메뉴를 키로 열면 깜박이는 자리 바로 아래에 뜬다", openedKey && Math.Abs(gotKey.X - wantKey.X) <= 6 && Math.Abs(gotKey.Y - wantKey.Y) <= 6,
                    openedKey ? "메뉴 " + gotKey.X + "," + gotKey.Y + " · 바라는 자리 " + Math.Round(wantKey.X) + "," + Math.Round(wantKey.Y) : "메뉴가 열리지 않음");
                // 마우스로 열면 마우스 자리(마우스가 마침 이 모니터 안쪽에 있을 때만 잰다. 가장자리에서는 메뉴가 화면 안으로 밀린다)
                Point cur = CaptureDesk.CursorNow();
                if (cur.X >= r.X && cur.Y >= r.Y && cur.X < r.Right - 500 && cur.Y < r.Bottom - 300)
                {
                    z.MenuByKeyForTest = false;
                    Point gotMouse;
                    bool openedMouse = OpenBoxMenu(box, 1, 1, out gotMouse);
                    Check("배율이 다른 모니터: 글자 칸의 메뉴를 마우스로 열면 마우스 자리에 뜬다", openedMouse && Math.Abs(gotMouse.X - cur.X) <= 6 && Math.Abs(gotMouse.Y - cur.Y) <= 6,
                        openedMouse ? "메뉴 " + gotMouse.X + "," + gotMouse.Y + " · 마우스 " + cur.X + "," + cur.Y : "메뉴가 열리지 않음");
                }
                else Cli.Print("       참고: 마우스가 그 모니터 안쪽에 없어, 마우스로 연 메뉴의 자리는 재지 않았음(키로 연 자리만 잼)");
                z.MenuByKeyForTest = null;
                z.TextDoneForTest(false);
            }
        }

        /// 글자 칸의 메뉴를 열어(left·top이 -1이면 키로 연 것) 메뉴 창의 왼쪽 위(실제 픽셀)를 재고 닫는다
        static bool OpenBoxMenu(TextBox box, double left, double top, out Point at)
        {
            at = new Point();
            var opening = (ContextMenuEventArgs)Activator.CreateInstance(typeof(ContextMenuEventArgs), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null, new object[] { box, true, left, top }, null);
            opening.RoutedEvent = ContextMenuService.ContextMenuOpeningEvent;
            box.RaiseEvent(opening);
            PumpUi(300);
            ContextMenu menu = null;
            System.Windows.Interop.HwndSource host = null;
            foreach (PresentationSource src in PresentationSource.CurrentSources)
            {
                var hs = src as System.Windows.Interop.HwndSource;
                if (hs == null || hs.RootVisual == null) continue;
                var todo = new Stack<DependencyObject>();
                todo.Push(hs.RootVisual);
                while (todo.Count > 0 && menu == null)
                {
                    var d = todo.Pop();
                    var cm = d as ContextMenu;
                    if (cm != null && cm.PlacementTarget == box && cm.IsOpen)
                    {
                        menu = cm;
                        host = hs;
                        break;
                    }
                    int n = VisualTreeHelper.GetChildrenCount(d);
                    for (int i = 0; i < n && i < 4; i++) todo.Push(VisualTreeHelper.GetChild(d, i));
                }
                if (menu != null) break;
            }
            if (menu == null) return false;
            IntPtr old = ScreenArea.UseRealPixels();
            try
            {
                WinEdges e;
                if (GetWindowRect(host.Handle, out e)) at = new Point(e.Left, e.Top);
            }
            finally
            {
                ScreenArea.Back(old);
            }
            menu.IsOpen = false;
            PumpUi(100);
            return true;
        }

        /// 지어낸 화면: 1픽셀 바둑판 · 3픽셀마다 세로줄 · 밋밋한 칸이 번갈아 놓인 회색 무늬(늘이거나 줄이면 바로 뭉개진다)
        static byte[] SharpPattern(int w, int h)
        {
            var px = new byte[(long)w * h * 4];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int tile = (x / 160 + y / 120) % 3;
                    byte v = 240;
                    if (tile == 0) v = (byte)(((x + y) & 1) == 0 ? 255 : 0);
                    else if (tile == 1) v = (byte)(x % 3 == 0 ? 40 : 250);
                    long i = ((long)y * w + x) * 4;
                    px[i] = v;
                    px[i + 1] = v;
                    px[i + 2] = v;
                    px[i + 3] = 255;
                }
            }
            return px;
        }

        /// 찍은 화면의 (x0,y0)~(x1,y1)이 무늬 px(너비 w)를 view에서 zoom배로 본 모습과 같은 픽셀의 비율
        static double PatternShare(ScrollFrame shot, byte[] px, int w, int x0, int y0, int x1, int y1, Rect view, double zoom, out long all)
        {
            long same = 0;
            all = 0;
            for (int y = y0; y < y1; y++)
            {
                int sy = (int)Math.Floor(view.Y + (y + 0.5) / zoom);
                for (int x = x0; x < x1; x++)
                {
                    int sx = (int)Math.Floor(view.X + (x + 0.5) / zoom);
                    long i = ((long)sy * w + sx) * 4;
                    int got = shot.Px[y * shot.W + x];
                    all++;
                    if (((got >> 16) & 255) == px[i + 2] && ((got >> 8) & 255) == px[i + 1] && (got & 255) == px[i]) same++;
                }
            }
            return all == 0 ? 0 : (double)same / all;
        }

        static bool IsRed(int argb)
        {
            return ((argb >> 16) & 255) > 200 && ((argb >> 8) & 255) < 110 && (argb & 255) < 110;
        }

        /// 설명 풍선이 달린 단추들(보이는 것만)
        static List<Button> TipButtons(DependencyObject root)
        {
            var found = new List<Button>();
            var todo = new Stack<DependencyObject>();
            todo.Push(root);
            while (todo.Count > 0)
            {
                var d = todo.Pop();
                var b = d as Button;
                if (b != null && b.ToolTip != null && b.IsVisible) found.Add(b);
                int n = VisualTreeHelper.GetChildrenCount(d);
                for (int i = 0; i < n; i++) todo.Push(VisualTreeHelper.GetChild(d, i));
            }
            return found;
        }

        // ── 창 그림(사람이 눈으로 본다) ──

        static void CapPicture(string name, Func<Window> make)
        {
            string path = P(name);
            try
            {
                if (File.Exists(path)) File.Delete(path);
                Cli.Snap(make(), path, 0);
                int w = 0, h = 0;
                using (var fs = File.OpenRead(path))
                {
                    var f = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
                    w = f.PixelWidth;
                    h = f.PixelHeight;
                }
                Check("창 그림 " + name, w > 400 && h > 300 && new FileInfo(path).Length > 4000, w + "×" + h);
            }
            catch (Exception ex)
            {
                Check("창 그림 " + name, false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void CapPictures()
        {
            // 처음 깔았을 때의 모습으로
            AppSettings.Current.CaptureKeys = null;
            AppSettings.Current.CaptureFolder = "";
            AppSettings.Current.CaptureAfter = "both";
            foreach (string state in new[] { "marks", "crop", "plain", "narrow" })
            {
                string s = state;
                CapPicture("capture_editor_" + s + ".png", delegate { return CaptureEditor.Preview(s); });
            }
            foreach (string state in new[] { "list", "select", "empty" })
            {
                string s = state;
                CapPicture("capture_history_" + s + ".png", delegate { return CaptureHistoryWindow.Preview(s); });
            }
            foreach (string state in new[] { "pick", "window", "adjust", "fixed", "area", "scroll" })
            {
                string s = state;
                CapPicture("capture_overlay_" + s + ".png", delegate { return CaptureUi.PreviewOverlay(s); });
            }
            CapScrollPictures();
            CapPinPictures();
            // 설정의 '화면 캡처' 쪽: 스크롤 없이 끝까지 펼쳐서
            string path = P("capture_settings.png");
            try
            {
                if (File.Exists(path)) File.Delete(path);
                SettingsWindow.Demo = true;
                SettingsWindow.DemoState = "";
                var sw = new SettingsWindow("capture");
                Cli.SnapDetached(sw, sw.DetachForPreview(), path, sw.Width - 16);
                Check("창 그림 capture_settings.png", new FileInfo(path).Length > 4000, null);
            }
            catch (Exception ex)
            {
                Check("창 그림 capture_settings.png", false, ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                SettingsWindow.Demo = false;
            }
        }
    }
}
