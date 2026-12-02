// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// draw 묶음: 그림 위 표시 부품(CapInk)과 고정한 그림의 표시 도구.
// 진짜 화면은 건드리지 않는다: 계산은 창 없이, 고정 창은 화면 밖(-20000)에 띄우고 막대 자리도 가짜 화면으로 셈한다.
// 클립보드는 쓰지 않고(복사 가로채기), 전역 단축키도 걸지 않는다. 창 그림은 시험 폴더에 draw_*.png로 남긴다.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Box = System.Drawing.Rectangle;

namespace Bakkum
{
    static partial class ToolTest
    {
        static void DrawTests()
        {
            Cli.Print("[화면에 그리기·표시]");
            var st = AppSettings.Current;
            string folder0 = st.CaptureFolder;
            // 화면 밖 시험 창의 글자 칸이 사용자의 창 포커스를 가져가지 않게
            CapInk.NoFocusForTest = true;
            try
            {
                InkChecks();
                InkTextChecks();
                PinBarPlaceChecks();
                PinMarkChecks();
                PinGripChecks();
                PinTextChecks();
                ZoomMathChecks();
                ZoomWindowChecks();
                ZoomDrawChecks();
                ZoomTextChecks();
                ZoomSettingChecks();
                HotkeyTakerChecks();
                ZoomReviewChecks();
                DrawPictures();
            }
            finally
            {
                CapInk.NoFocusForTest = false;
                st.CaptureFolder = folder0;
                st.CaptureKeys = null;
                CaptureZoom.CopyHookForTest = null;
                CaptureZoom.MoveCursorHookForTest = null;
                CaptureZoom.FailForTest = false;
                CaptureKeys.ActiveForTest = null;
                CaptureKeys.StartHookForTest = null;
                CapturePin.CopyHookForTest = null;
                CapturePin.ScreenForTest = null;
                CapturePin.CloseAll();
            }
        }

        static string InkR(Rect r)
        {
            return Math.Round(r.X) + "," + Math.Round(r.Y) + " " + Math.Round(r.Width) + "×" + Math.Round(r.Height);
        }

        static bool Near(Rect r, double x, double y, double w, double h)
        {
            return Math.Abs(r.X - x) < 0.01 && Math.Abs(r.Y - y) < 0.01 && Math.Abs(r.Width - w) < 0.01 && Math.Abs(r.Height - h) < 0.01;
        }

        /// 표시 부품: 끌기 → 표시, 손잡이, 옮기기, 번호, 되돌리기(창 없이)
        static void InkChecks()
        {
            var ink = new CapInk(400, 300) { Tool = "rect", Size = 4 };
            ink.Press(new Point(10, 10), 8);
            ink.DragTo(new Point(110, 60), false);
            bool live = ink.Drawing != null && ink.Busy;
            ink.Release(new Point(110, 60));
            var m = ink.State.Marks.FirstOrDefault();
            Check("표시 부품: 네모 도구로 끌면 네모가 생기고 고른 채로 남는다(되돌리기 하나)", live && ink.State.Marks.Count == 1 && m.Kind == CapKind.Rect && Near(m.Area, 10, 10, 100, 50) && ink.Selected == m && ink.UndoCount == 1 && !ink.Busy, m == null ? "없음" : InkR(m.Area));

            ink.Press(new Point(200, 200), 8);
            ink.DragTo(new Point(202, 201), false);
            ink.Release(new Point(202, 201));
            Check("표시 부품: 조금만 끈 것(화면 4점보다 작은 것)은 버린다", ink.State.Marks.Count == 1 && ink.UndoCount == 1, ink.State.Marks.Count + "개");

            // 손잡이(오른쪽 아래)로 크기 바꾸기
            ink.Selected = m;
            int h = ink.HandleAt(new Point(111, 61), 8);
            ink.Press(new Point(111, 61), 8);
            ink.DragTo(new Point(150, 90), false);
            ink.Release(new Point(150, 90));
            bool resized = h == 4 && Near(m.Area, 10, 10, 140, 80) && ink.UndoCount == 2;
            // 왼쪽 위 손잡이를 오른쪽 아래 너머로 끌어도 바른 네모가 된다
            ink.Press(new Point(10, 10), 8);
            ink.DragTo(new Point(200, 120), false);
            ink.Release(new Point(200, 120));
            bool flipped = Near(m.Area, 150, 90, 50, 30);
            Check("표시 부품: 손잡이로 크기를 바꾸고, 뒤집혀도 바른 네모로 남는다", resized && flipped, h + " · " + InkR(m.Area));
            ink.Undo();
            ink.Undo();
            var back = ink.State.Marks[0];
            Check("표시 부품: 되돌리기는 한 번에 한 걸음씩(크기 바꾸기 두 번 → 처음 네모)", Near(back.Area, 10, 10, 100, 50) && ink.Selected == null && ink.UndoCount == 1, InkR(back.Area));

            // 옮기기: 도구가 켜져 있어도 있는 표시의 테두리를 누르면 옮긴다(고정한 그림)
            ink.Press(new Point(10, 30), 8);
            bool picked = ink.Selected == back;
            ink.DragTo(new Point(60, 80), false);
            ink.Release(new Point(60, 80));
            bool movedOk = picked && Near(back.Area, 60, 60, 100, 50);
            // 그림 밖으로 멀리 끌어도 4픽셀은 그림 안에 남는다
            ink.Press(new Point(60, 70), 8);
            ink.DragTo(new Point(5000, 5000), false);
            ink.Release(new Point(5000, 5000));
            var b = back.Bounds;
            Check("표시 부품: 표시를 눌러 끌면 옮기고, 그림 밖으로 다 나가지는 않는다", movedOk && b.Left <= 396 && b.Top <= 296 && b.Left > 300, InkR(b));
            ink.Undo();

            // 번호: 누를 때마다 1 · 2 · 3, 끌면 그대로 옮긴다
            ink.Tool = "step";
            ink.Size = 28;
            ink.Selected = null;
            ink.Press(new Point(300, 40), 8);
            ink.Release(new Point(300, 40));
            ink.Press(new Point(340, 40), 8);
            ink.DragTo(new Point(350, 90), false);
            ink.Release(new Point(350, 90));
            var steps = ink.State.Marks.Where(x => x.Kind == CapKind.Step).ToList();
            Check("표시 부품: 번호는 누르는 곳에 1·2로 찍히고, 찍으며 끌면 옮겨진다(되돌리기 하나씩)", steps.Count == 2 && steps[0].Number == 1 && steps[1].Number == 2 && Math.Abs(steps[1].X1 - 350) < 0.01 && Math.Abs(steps[1].Y1 - 90) < 0.01 && ink.StepNext == 3 && ink.UndoCount == 4,
                string.Join(",", steps.Select(x => x.Number + "@" + x.X1 + "," + x.Y1)));
            ink.Undo();
            Check("표시 부품: 번호를 되돌리면 다음 번호도 돌아간다", ink.StepNext == 2 && ink.State.Marks.Count(x => x.Kind == CapKind.Step) == 1, "다음 " + ink.StepNext);

            // 고른 표시의 색·크기 바꾸기(되돌릴 수 있다)
            var one = ink.State.Marks.First(x => x.Kind == CapKind.Step);
            ink.Selected = one;
            int u0 = ink.UndoCount;
            bool changed = ink.ChangeSelected(delegate (CapMark x) { x.Rgb = 0x228BE6; x.Size = 48; });
            bool recolored = changed && one.Rgb == 0x228BE6 && one.Size == 48 && ink.UndoCount == u0 + 1;
            ink.Undo();
            var again = ink.State.Marks.First(x => x.Kind == CapKind.Step);
            Check("표시 부품: 고른 번호의 색·크기를 바꾸고 되돌린다", recolored && again.Rgb == CaptureEditor.Palette[0] && again.Size == 28, again.Rgb.ToString("X6") + " " + again.Size);

            // 화살표: Shift로 15도씩, 그림 밖으로는 안 나간다
            ink.Tool = "arrow";
            ink.Size = 4;
            ink.Press(new Point(20, 250), 8);
            ink.DragTo(new Point(220, 262), true);
            ink.Release(new Point(220, 262));
            var arrow = ink.State.Marks.Last();
            bool level = arrow.Kind == CapKind.Arrow && Math.Abs(arrow.Y2 - 250) < 0.5 && arrow.X2 > 210;
            ink.Press(new Point(30, 150), 8);
            ink.DragTo(new Point(-500, 900), false);
            ink.Release(new Point(-500, 900));
            var clamped = ink.State.Marks.Last();
            Check("표시 부품: 화살표는 Shift로 반듯하게, 그리는 끝은 그림 안에 머문다", level && clamped.X2 == 0 && clamped.Y2 == 300, arrow.X2.ToString("0") + "," + arrow.Y2.ToString("0") + " / " + clamped.X2 + "," + clamped.Y2);

            // 지우기 · 고른 것 지우기 · 끌다가 그만두기
            int before = ink.State.Marks.Count;
            ink.Selected = clamped;
            bool del = ink.DeleteSelected();
            bool deleted = del && ink.State.Marks.Count == before - 1 && !ink.State.Marks.Contains(clamped);
            ink.Press(new Point(30, 250), 8);
            var holding = ink.Selected;
            ink.DragTo(new Point(130, 150), false);
            ink.Cancel();
            bool cancelled = holding != null && ink.State.Marks.Count == before - 1 && Math.Abs(ink.State.Marks.First(x => x.Kind == CapKind.Arrow).X1 - 20) < 0.01;
            bool cleared = ink.Clear() && ink.State.Marks.Count == 0 && ink.StepNext == 1;
            bool restored = ink.Undo() && ink.State.Marks.Count == before - 1;
            Check("표시 부품: 고른 표시 지우기 · 끌다가 그만두면 그대로 · 모두 지우기도 되돌린다", deleted && cancelled && cleared && restored, before + " → " + ink.State.Marks.Count);

            // 화면에 그리기처럼 고르지 않는 판: 있는 표시 위를 눌러도 새로 그린다
            var plain = new CapInk(200, 200) { Tool = "pen", Size = 4, Editable = false };
            plain.Press(new Point(10, 10), 8);
            plain.DragTo(new Point(50, 50), false);
            plain.DragTo(new Point(90, 20), false);
            plain.Release(new Point(90, 20));
            plain.Press(new Point(50, 50), 8);
            plain.DragTo(new Point(80, 120), false);
            plain.Release(new Point(80, 120));
            Check("표시 부품: 고르지 않는 판(화면에 그리기)은 있는 표시 위에서도 새로 그리고, 펜은 지나간 점을 남긴다", plain.State.Marks.Count == 2 && plain.Selected == null && plain.State.Marks[0].Points.Count == 3, plain.State.Marks.Count + "개");

            // 되돌리기는 100번까지만 쌓는다(오래 그려도 메모리가 늘지 않게)
            var many = new CapInk(100, 100) { Tool = "rect", Size = 2, Editable = false };
            for (int i = 0; i < 130; i++)
            {
                many.Press(new Point(1, 1), 1);
                many.DragTo(new Point(50, 50), false);
                many.Release(new Point(50, 50));
            }
            Check("표시 부품: 되돌리기는 100걸음까지 남긴다", many.UndoCount == 100 && many.State.Marks.Count == 130, many.UndoCount + "걸음");

            // 다시(Ctrl+Shift+Z · Ctrl+Y): 되돌린 것을 다시, 새로 그리면 '다시'는 비운다
            var re = new CapInk(200, 200) { Tool = "rect", Size = 2, Editable = false };
            for (int i = 0; i < 3; i++)
            {
                re.Press(new Point(10 + i * 30, 10), 8);
                re.DragTo(new Point(30 + i * 30, 40), false);
                re.Release(new Point(30 + i * 30, 40));
            }
            re.Undo();
            re.Undo();
            bool back2 = re.State.Marks.Count == 1 && re.RedoCount == 2;
            bool again1 = re.Redo() && re.State.Marks.Count == 2 && re.RedoCount == 1 && re.UndoCount == 2;
            re.Press(new Point(150, 150), 8);
            re.DragTo(new Point(190, 190), false);
            re.Release(new Point(190, 190));
            Check("표시 부품: 되돌린 것을 다시 하고, 새로 그리면 '다시'할 것은 비운다", back2 && again1 && re.RedoCount == 0 && !re.Redo() && re.State.Marks.Count == 3, re.State.Marks.Count + "개 · 다시 " + re.RedoCount);

            // 번호를 찍으며 끌다가 그만두면 다음 번호가 건너뛰지 않는다
            var st2 = new CapInk(200, 200) { Tool = "step", Size = 20 };
            st2.Press(new Point(20, 20), 8);
            st2.Release(new Point(20, 20));
            st2.Press(new Point(100, 100), 8);
            st2.DragTo(new Point(120, 120), false);
            st2.Cancel();
            st2.Press(new Point(150, 50), 8);
            st2.Release(new Point(150, 50));
            var nums = st2.State.Marks.Select(x => x.Number).ToList();
            Check("표시 부품: 번호를 찍다 그만두면 그 번호도 없던 일(1 다음은 2)", nums.Count == 2 && nums[0] == 1 && nums[1] == 2, string.Join(",", nums));

            // 다 그린 표시는 한 번 그린 그림을 다시 쓴다(마우스가 움직일 때마다 다시 셈하지 않게). 옮기면 그것만 새로.
            var paint = new CapInk(300, 300) { Tool = "pen", Size = 6, Editable = true };
            for (int i = 0; i < 3; i++)
            {
                paint.Press(new Point(20, 20 + i * 60), 8);
                for (int x = 30; x < 280; x += 10) paint.DragTo(new Point(x, 20 + i * 60 + (x % 20)), false);
                paint.Release(new Point(280, 20 + i * 60));
            }
            Action draw = delegate
            {
                var dv = new DrawingVisual();
                using (var dc = dv.RenderOpen()) paint.Paint(dc, 1, null);
            };
            draw();
            int first = paint.BuildsForTest;
            draw();
            draw();
            int same = paint.BuildsForTest;
            paint.State.Marks[1].Offset(5, 5);
            draw();
            Check("표시 부품: 다 그린 표시는 한 번만 그려 두고 다시 쓰며, 옮긴 표시만 새로 그린다", first == 3 && same == 3 && paint.BuildsForTest == 4, first + " → " + same + " → " + paint.BuildsForTest);
        }

        /// 막대 자리: 그림 위 → 아래 → 안쪽, 가로는 화면 안으로. 모니터 여럿(왼쪽 모니터는 음수 좌표).
        static void PinBarPlaceChecks()
        {
            var bar = new Size(420, 64);
            const double shade = 10;
            var screen = new Rect(0, 0, 1280, 720);
            Rect a = CapturePin.BarPlace(new Rect(300, 300, 400, 200), bar, screen, shade);
            Check("막대 자리: 보통은 그림 바로 위, 그림 왼쪽에 맞춘다", Math.Abs(a.X + shade - 300) < 0.01 && Math.Abs(a.Bottom - shade + 6 - 300) < 0.01, InkR(a));
            Rect top = CapturePin.BarPlace(new Rect(300, 10, 400, 200), bar, screen, shade);
            Check("막대 자리: 그림이 화면 위에 붙어 있으면 그림 아래로", Math.Abs(top.Y + shade - 216) < 0.01, InkR(top));
            Rect tall = CapturePin.BarPlace(new Rect(300, 4, 400, 712), bar, screen, shade);
            Check("막대 자리: 위·아래 다 자리가 없으면 그림 안 위쪽에(화면 밖으로 나가지 않는다)", tall.Y + shade >= 0 && tall.Bottom - shade <= 720 && Math.Abs(tall.Y + shade - 10) < 0.01, InkR(tall));
            Rect small = CapturePin.BarPlace(new Rect(1200, 300, 60, 40), bar, screen, shade);
            Check("막대 자리: 그림이 막대보다 좁고 화면 오른쪽에 붙어 있어도 막대는 화면 안에", small.Right - shade <= 1278.01 && small.X + shade >= 2, InkR(small));
            Rect edge = CapturePin.BarPlace(new Rect(-150, 300, 300, 200), bar, screen, shade);
            Check("막대 자리: 그림이 화면 왼쪽 밖에 걸쳐 있어도 막대는 화면 안에서 시작한다", Math.Abs(edge.X + shade - 2) < 0.01, InkR(edge));
            // 모니터 둘: 왼쪽 모니터는 음수 좌표(125% 배율이면 창 좌표로 1536×864)
            var screens = new List<Rect> { new Rect(0, 0, 1280, 720), new Rect(-1536, 100, 1536, 864) };
            Rect pic = new Rect(-900, 110, 300, 200);
            Rect on = CapturePin.ScreenFor(pic, screens);
            Rect at = CapturePin.BarPlace(pic, bar, on, shade);
            Check("막대 자리: 모니터가 여럿이면 그림이 있는 모니터(음수 좌표)에서 셈한다", on == screens[1] && Math.Abs(at.Y + shade - (pic.Bottom + 6)) < 0.01 && at.X + shade >= -1536, InkR(on) + " · " + InkR(at));
            Rect between = CapturePin.ScreenFor(new Rect(1290, 200, 20, 20), screens);
            Check("막대 자리: 모니터 사이 빈 곳이면 가장 가까운 모니터", between == screens[0], InkR(between));
        }

        /// 고정한 그림의 표시 도구(화면 밖에 띄운다)
        static void PinMarkChecks()
        {
            var st = AppSettings.Current;
            CapturePin.CloseAll();
            BitmapSource copied = null;
            CapturePin.CopyHookForTest = delegate (BitmapSource bmp)
            {
                copied = bmp;
                return true;
            };
            st.CaptureFolder = P("draw_saved");
            CapturePin.ScreenForTest = new Rect(-21000, -21000, 4000, 4000);
            var img = PinPattern(600, 300);
            // 150% 화면에서 찍은 그림(그림 한 픽셀 = 창 좌표 1/1.5)
            var p = CapturePin.ForTest(img, new DateTime(2026, 12, 2, 9, 30, 0), "시험 화면", new Rect(-20000, -20000, 400, 200), 1.5);
            try
            {
                p.Show();
                PumpUi(150);
                var ink = p.InkForTest;
                bool r = p.HandleKey(Key.R, NoMods);
                PumpUi(80);
                Check("고정 그림: R을 누르면 네모 도구가 켜지고 위쪽에 도구 막대가 뜬다", r && ink.Tool == "rect" && p.ToolOnForTest == "rect" && p.BarShownForTest, ink.Tool + " · 막대 " + p.BarShownForTest);
                Rect barAt = p.BarRectForTest, picAt = p.ImageRectForTest;
                Check("고정 그림: 도구 막대는 그림 바로 위, 그림 왼쪽에 맞춰 놓인다", Math.Abs(barAt.Bottom - 10 - (picAt.Top - 8)) < 1.5 && Math.Abs(barAt.X + 10 - (picAt.X - 2)) < 1.5, InkR(barAt) + " / 그림 " + InkR(picAt));
                Check("고정 그림: 굵기는 찍은 화면의 배율만큼(150% → 4 × 1.5 = 6픽셀)", Math.Abs(ink.Size - 6) < 0.01, ink.Size.ToString());

                p.PressAt(new Point(100, 60));
                p.DragAt(new Point(300, 160), false);
                p.ReleaseAt(new Point(300, 160));
                var rect = ink.State.Marks.FirstOrDefault();
                Check("고정 그림: 끌면 창을 옮기지 않고 네모를 그린다(그림 픽셀 그대로)", rect != null && Near(rect.Area, 100, 60, 200, 100) && Math.Abs(p.Left - (-20000 - 16)) < 0.01 && p.UndoEnabledForTest, rect == null ? "없음" : InkR(rect.Area));

                // 손잡이로 늘리고, 안쪽 테두리를 잡아 옮긴다
                p.PressAt(new Point(300, 160));
                p.DragAt(new Point(350, 200), false);
                p.ReleaseAt(new Point(350, 200));
                p.PressAt(new Point(100, 100));
                p.DragAt(new Point(120, 110), false);
                p.ReleaseAt(new Point(120, 110));
                Check("고정 그림: 그린 네모를 손잡이로 키우고 끌어서 옮긴다", Near(rect.Area, 120, 70, 250, 140), InkR(rect.Area));

                // 확대해도 표시는 그림에 붙어 있다(그림 픽셀 그대로)
                p.HandleWheel(120, false, new Point(16, 16));
                bool zoomed = Math.Abs(p.ZoomForTest - 1.1) < 0.001 && Near(rect.Area, 120, 70, 250, 140);
                p.HandleKey(Key.D1, NoMods);
                Check("고정 그림: 도구가 켜져 있어도 휠 확대는 그대로이고 표시는 그림에 붙어 있다", zoomed && p.ZoomForTest == 1, p.ZoomForTest.ToString("0.00"));

                // 번호 1·2, 색 바꾸기, 크기 바꾸기
                p.HandleKey(Key.N, NoMods);
                p.PressAt(new Point(450, 60));
                p.ReleaseAt(new Point(450, 60));
                p.PressAt(new Point(520, 60));
                p.ReleaseAt(new Point(520, 60));
                var steps = ink.State.Marks.Where(x => x.Kind == CapKind.Step).ToList();
                bool numbered = ink.Tool == "step" && steps.Count == 2 && steps[0].Number == 1 && steps[1].Number == 2 && Math.Abs(steps[0].Size - 28 * 1.5) < 0.01;
                p.PickColorForTest(0x228BE6);
                bool blue = steps[1].Rgb == 0x228BE6 && steps[0].Rgb == CaptureEditor.Palette[0] && ink.Rgb == 0x228BE6;
                p.NextSizeForTest();
                bool bigger = Math.Abs(steps[1].Size - 36 * 1.5) < 0.01 && p.TagForTest == "크기 4 / 5";
                p.PressAt(new Point(560, 200));
                p.ReleaseAt(new Point(560, 200));
                var third = ink.State.Marks.Last();
                Check("고정 그림: 번호는 1·2·3으로 찍히고, 색·크기를 바꾸면 고른 번호와 다음 번호에 같이 간다", numbered && blue && bigger && third.Number == 3 && third.Rgb == 0x228BE6 && Math.Abs(third.Size - 36 * 1.5) < 0.01,
                    string.Join(",", ink.State.Marks.Where(x => x.Kind == CapKind.Step).Select(x => x.Number + ":" + x.Rgb.ToString("X6") + ":" + x.Size)));

                // 화살표 · 펜
                p.HandleKey(Key.A, NoMods);
                p.PressAt(new Point(560, 280));
                p.DragAt(new Point(420, 200), false);
                p.ReleaseAt(new Point(420, 200));
                p.HandleKey(Key.P, NoMods);
                p.PressAt(new Point(20, 250));
                p.DragAt(new Point(60, 280), false);
                p.DragAt(new Point(100, 250), false);
                p.ReleaseAt(new Point(100, 250));
                int count = ink.State.Marks.Count;
                Check("고정 그림: 화살표(A)·펜(P)도 그린다", count == 6 && ink.State.Marks[4].Kind == CapKind.Arrow && ink.State.Marks[5].Kind == CapKind.Pen && ink.Tool == "pen", count + "개 · " + ink.Tool);

                // Ctrl+Z · Delete(고른 표시만) · 오른쪽 클릭 메뉴
                p.HandleKey(Key.Z, Ctrl);
                bool undone = ink.State.Marks.Count == 5;
                ink.Selected = ink.State.Marks[4];
                bool delOne = p.HandleKey(Key.Delete, NoMods) && ink.State.Marks.Count == 4 && CapturePin.Count == 1;
                string menu = string.Join(",", p.MenuForTest());
                Check("고정 그림: Ctrl+Z는 한 걸음 되돌리고, Delete는 고른 표시만 지우고(창은 그대로), 메뉴에 '표시 모두 지우기'가 생긴다", undone && delOne && menu.Contains("표시 모두 지우기"), menu);

                // 복사·저장에 표시가 들어간다
                bool c = p.HandleKey(Key.C, Ctrl);
                var outB = copied == null ? null : Bgra.From(copied);
                bool marked = false;
                if (outB != null)
                {
                    // 네모의 위 테두리 한가운데(245, 70) 픽셀이 빨강
                    int i = (70 * outB.W + 245) * 4;
                    marked = outB.P[i + 2] > 200 && outB.P[i + 1] < 90 && outB.P[i] < 90;
                }
                Check("고정 그림: Ctrl+C로 표시를 얹은 그림을 원래 크기 그대로 복사한다", c && copied != null && copied != img && copied.PixelWidth == 600 && copied.PixelHeight == 300 && marked, copied == null ? "없음" : copied.PixelWidth + "×" + copied.PixelHeight + " 빨강 " + marked);
                bool s = p.HandleKey(Key.S, Ctrl);
                bool savedMarked = false;
                if (s && p.LastSavedForTest != null && File.Exists(p.LastSavedForTest))
                {
                    BitmapSource f;
                    using (var fs = File.OpenRead(p.LastSavedForTest)) f = BitmapDecoder.Create(fs, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
                    var sb = Bgra.From(f);
                    int i = (70 * sb.W + 245) * 4;
                    savedMarked = sb.W == 600 && sb.P[i + 2] > 200 && sb.P[i + 1] < 90;
                }
                Check("고정 그림: Ctrl+S로 저장한 파일에도 표시가 들어간다", savedMarked, p.LastSavedForTest == null ? "없음" : Path.GetFileName(p.LastSavedForTest));

                // 결과 창으로: 고칠 수 있는 표시 그대로(창은 띄우지 않고 담기만)
                var r2 = p.ForEditor();
                var ed = CaptureEditor.ForTest(r2);
                try
                {
                    var es = ed.StateForTest;
                    bool same = es.Marks.Count == 4 && es.Marks[0].Kind == CapKind.Rect && Near(es.Marks[0].Area, 120, 70, 250, 140) && es.Marks.Count(x => x.Kind == CapKind.Step) == 3;
                    // 결과 창에서 고쳐도 고정한 그림의 표시는 그대로(따로 복사해 넘긴다)
                    es.Marks.Clear();
                    Check("고정 그림 → 결과 창: 표시를 고칠 수 있는 그대로 넘긴다(고정 쪽은 따로 남는다)", same && r2.Marks != null && ink.State.Marks.Count == 4 && r2.Region.Width == 600, same + " · 고정 쪽 " + ink.State.Marks.Count + "개");
                }
                finally
                {
                    ed.Close();
                }

                // 모두 지우기 → 되돌리기, Esc는 도구만 끄고 다음 Esc에 닫는다
                p.ClearForTest();
                bool empty = !ink.HasMarks && p.TagForTest.StartsWith("표시를 모두 지웠어요", StringComparison.Ordinal) && !p.MenuForTest().Contains("표시 모두 지우기");
                p.HandleKey(Key.Z, Ctrl);
                bool back = ink.State.Marks.Count == 4;
                bool esc1 = p.HandleKey(Key.Escape, NoMods);
                PumpUi(80);
                bool toolOff = esc1 && ink.Tool == "" && CapturePin.Count == 1 && ink.Selected == null && !p.BarShownForTest;
                Check("고정 그림: 모두 지우기도 되돌리고, Esc 한 번은 도구만 끈다(막대도 숨는다)", empty && back && toolOff, ink.Tool + " · " + CapturePin.Count + "개");
                // 되돌린 것을 다시: Ctrl+Shift+Z · Ctrl+Y
                p.HandleKey(Key.Z, Ctrl);
                bool un = ink.State.Marks.Count == 5;
                p.HandleKey(Key.Z, Ctrl | Shift);
                bool re1 = ink.State.Marks.Count == 4 && p.TagForTest == "다시 했어요";
                p.HandleKey(Key.Z, Ctrl);
                p.HandleKey(Key.Y, Ctrl);
                Check("고정 그림: Ctrl+Shift+Z·Ctrl+Y로 되돌린 것을 다시 한다", un && re1 && ink.State.Marks.Count == 4, ink.State.Marks.Count + "개");
                // 도구를 끄면 누르기가 다시 창 옮기기: 표시 위를 눌러도 표시는 그대로
                p.PressAt(new Point(130, 70));
                bool stayed = !ink.Busy && Near(ink.State.Marks[0].Area, 120, 70, 250, 140);
                // 표시가 있으면 Esc·Delete·휠 단추 한 번은 알리기만(그린 것이 말없이 사라지지 않게)
                bool esc2 = p.HandleKey(Key.Escape, NoMods);
                PumpUi(80);
                string tagSeen = p.TagForTest;
                int nAfter = CapturePin.Count;
                bool warned = esc2 && CapturePin.Count == 1 && tagSeen.StartsWith("그린 표시가 있어요", StringComparison.Ordinal) && tagSeen.EndsWith("한 번 더 누르면 닫아요", StringComparison.Ordinal);
                p.HandleKey(Key.Escape, NoMods);
                PumpUi(80);
                Check("고정 그림: 표시가 있으면 Esc 한 번은 '한 번 더 누르면 닫아요'만, 두 번째에 닫는다", stayed && warned && CapturePin.Count == 0, CapturePin.Count + "개 · " + stayed + " " + esc2 + " " + warned + " " + nAfter);
            }
            catch (Exception ex)
            {
                Check("고정 그림에 표시 그리기", false, ex.GetType().Name + ": " + ex.Message + " @ " + ex.TargetSite);
            }
            finally
            {
                CapturePin.CloseAll();
            }

            // 125% 화면: 굵기 5, 번호 35
            var q = CapturePin.ForTest(PinPattern(200, 100), DateTime.Now, "", new Rect(-20000, -18000, 160, 80), 1.25);
            try
            {
                q.Show();
                PumpUi(80);
                q.HandleKey(Key.N, NoMods);
                q.PressAt(new Point(50, 50));
                q.ReleaseAt(new Point(50, 50));
                var st1 = q.InkForTest.State.Marks.FirstOrDefault();
                // 그림 밖을 눌러도 번호는 그림 안에
                q.PressAt(new Point(-40, 300));
                q.ReleaseAt(new Point(-40, 300));
                var st2 = q.InkForTest.State.Marks.LastOrDefault();
                Check("고정 그림(125%): 번호 지름은 28 × 1.25 = 35, 그림 밖을 눌러도 그림 안에 찍힌다", st1 != null && Math.Abs(st1.Size - 35) < 0.01 && st2 != null && st2.X1 == 0 && st2.Y1 == 100, st1 == null ? "없음" : st1.Size + " · " + st2.X1 + "," + st2.Y1);
                // 표시 없이 복사하면 찍은 그대로(그림을 새로 만들지 않는다)
                q.InkForTest.Clear();
                BitmapSource plainCopy = null;
                CapturePin.CopyHookForTest = delegate (BitmapSource bmp)
                {
                    plainCopy = bmp;
                    return true;
                };
                q.HandleKey(Key.C, Ctrl);
                Check("고정 그림: 표시가 없으면 찍은 그림 그대로 복사한다", plainCopy != null && q.OutputForTest() == plainCopy && q.ForEditor().Marks == null, null);

                // 진짜 키 누름 길(한글 입력 상태도 CaptureKeys.RealKey로 실제 키를 읽는다): N → 번호 도구
                var src = PresentationSource.FromVisual(q);
                var down = new KeyEventArgs(Keyboard.PrimaryDevice, src, 0, Key.N) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                q.RaiseEvent(down);
                bool keyed = down.Handled && q.InkForTest.Tool == "";
                Check("고정 그림: 창에 들어온 키 누름이 도구 키로 간다(N을 다시 누르면 번호 도구가 꺼진다)", keyed, q.InkForTest.Tool);
                // 도구 막대는 새 캡처·녹화에 찍히지 않고, 고르기 화면도 창으로 잡지 않는다
                q.HandleKey(Key.R, NoMods);
                PumpUi(80);
                IntPtr bh = q.BarHandleForTest;
                bool hidden = bh != IntPtr.Zero && CaptureDesk.HiddenFromCapture(bh);
                Check("고정 그림: 도구 막대는 캡처에서 빠진다(WDA_EXCLUDEFROMCAPTURE, 윈도우 10 2004 이상)", hidden, Environment.OSVersion.Version.ToString());
                // 표시가 없으면 Esc·Delete·휠 단추는 예전처럼 바로 닫는다
                q.HandleKey(Key.Escape, NoMods);
                q.AskClose();
                PumpUi(80);
                Check("고정 그림: 표시가 없으면 휠 단추·Esc는 바로 닫는다", CapturePin.Count == 0, CapturePin.Count + "개");
            }
            catch (Exception ex)
            {
                Check("고정 그림(125%)", false, ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                CapturePin.CloseAll();
                CapturePin.ScreenForTest = null;
                CapturePin.CopyHookForTest = null;
            }
        }

        /// 고정한 그림: 오른쪽 아래 모서리를 끌어 크기 바꾸기(셈은 창 없이, 끌기는 화면 밖 창으로)
        static void PinGripChecks()
        {
            var g = new Size(400, 200);
            bool inside = CapturePin.InGrip(g, new Point(395, 195)) && CapturePin.InGrip(g, new Point(382, 182)) && CapturePin.InGrip(g, new Point(400, 200));
            bool outside = !CapturePin.InGrip(g, new Point(381, 195)) && !CapturePin.InGrip(g, new Point(395, 181)) && !CapturePin.InGrip(g, new Point(401, 195)) && !CapturePin.InGrip(g, new Point(10, 10));
            // 아주 작은 그림(20×10)은 손잡이도 짧은 변의 반(5점)으로
            bool tiny = CapturePin.InGrip(new Size(20, 10), new Point(16, 6)) && !CapturePin.InGrip(new Size(20, 10), new Point(14, 6));
            Check("모서리 셈: 그림 오른쪽 아래 18점 네모 안만 손잡이(작은 그림은 짧은 변의 반)", inside && outside && tiny, inside + " " + outside + " " + tiny);
            Check("모서리 셈: 끈 자리 → 배율은 비율을 지켜 가로·세로 중 더 크게 나오는 쪽",
                Math.Abs(CapturePin.ZoomForCorner(400, 200, new Point(600, 200)) - 1.5) < 1e-9 && Math.Abs(CapturePin.ZoomForCorner(400, 200, new Point(400, 400)) - 2) < 1e-9 && Math.Abs(CapturePin.ZoomForCorner(400, 200, new Point(100, 20)) - 0.25) < 1e-9,
                CapturePin.ZoomForCorner(400, 200, new Point(600, 200)).ToString());

            CapturePin.CloseAll();
            CapturePin.ScreenForTest = new Rect(-21000, -21000, 4000, 4000);
            // 150% 화면에서 찍은 600×300 그림 → 창 좌표 400×200. 그림은 창 안 (16,16)에서 시작한다.
            var p = CapturePin.ForTest(PinPattern(600, 300), new DateTime(2026, 12, 2, 11, 0, 0), "", new Rect(-20000, -20000, 400, 200), 1.5);
            try
            {
                p.Show();
                PumpUi(120);
                double left0 = p.Left, top0 = p.Top;
                string did = p.PressWindow(new Point(411, 211), 1);
                bool shown = p.GripShownForTest;
                p.GripTo(new Point(611, 211));
                double z1 = p.ZoomForTest;
                string tag1 = p.TagForTest;
                Rect r1 = p.ImageRectForTest;
                Check("고정 그림 모서리: 오른쪽 아래를 끌면 왼쪽 위는 그대로 두고 비율대로 커진다(휠처럼 배율을 알린다)",
                    did == "grip" && shown && Math.Abs(z1 - 1.5) < 1e-9 && p.Left == left0 && p.Top == top0 && Math.Abs(r1.Width - 600) < 0.01 && Math.Abs(r1.Height - 300) < 0.01 && tag1 == "150%",
                    did + " · " + z1 + " · " + tag1 + " · " + InkR(r1));
                p.GripTo(new Point(9000, 9000));
                double most = p.ZoomForTest;
                p.HandleKey(Key.Escape, NoMods);
                PumpUi(40);
                Check("고정 그림 모서리: 멀리 끌어도 가장 큰 배율(6배)에서 멈추고, 끄는 중 Esc는 끌기 전 크기로(창은 닫지 않는다)",
                    Math.Abs(most - 6) < 1e-9 && p.ZoomForTest == 1 && p.Left == left0 && p.Top == top0 && CapturePin.Count == 1 && p.TagForTest == "100%",
                    most + " → " + p.ZoomForTest + " · " + CapturePin.Count + "개");

                p.PressWindow(new Point(411, 211), 1);
                p.GripTo(new Point(-500, -500));
                p.GripEnd(false);
                double least = p.ZoomForTest;
                // 끝낸 뒤 마우스를 움직여도 그대로(더는 끄는 중이 아니다)
                p.GripTo(new Point(611, 211));
                Check("고정 그림 모서리: 줄이면 짧은 변 24점(200점 → 0.12배)에서 멈추고, 놓으면 그 크기로 끝난다", Math.Abs(least - 0.12) < 1e-9 && p.ZoomForTest == least, least.ToString());
                p.HandleKey(Key.D1, NoMods);

                // 도구가 켜져 있어도 모서리는 크기 바꾸기, 단 고른 표시의 손잡이가 모서리에 있으면 손잡이가 먼저
                p.HandleKey(Key.R, NoMods);
                var ink = p.InkForTest;
                string onGrip = p.PressWindow(new Point(410, 210), 1);
                p.GripEnd(false);
                bool noRect = ink.State.Marks.Count == 0 && !ink.Busy;
                p.PressAt(new Point(450, 200));
                p.DragAt(new Point(597, 297), false);
                p.ReleaseAt(new Point(597, 297));
                // 네모의 오른쪽 아래 손잡이 = 그림 (597,297) = 창 (414,214)
                string onHandle = p.PressWindow(new Point(414, 214), 1);
                bool handleDrag = ink.Busy;
                p.DragAt(new Point(560, 280), false);
                p.ReleaseAt(new Point(560, 280));
                var rect = ink.State.Marks.FirstOrDefault();
                string beside = p.PressWindow(new Point(400, 200), 1);
                p.GripEnd(false);
                Check("고정 그림 모서리: 도구가 켜져 있어도 모서리는 크기 바꾸기, 고른 표시의 손잡이가 있으면 손잡이가 먼저",
                    onGrip == "grip" && noRect && onHandle == "ink" && handleDrag && rect != null && Near(rect.Area, 450, 200, 110, 80) && beside == "grip" && p.ZoomForTest == 1,
                    onGrip + " " + onHandle + " " + beside + " · " + (rect == null ? "없음" : InkR(rect.Area)));
                Check("고정 그림: 창은 입력기를 끈다(한글 상태의 도구 키가 조합으로 새지 않게)", !InputMethod.GetIsInputMethodEnabled(p), null);
            }
            catch (Exception ex)
            {
                Check("고정 그림 모서리 끌기", false, ex.GetType().Name + ": " + ex.Message + " @ " + ex.TargetSite);
            }
            finally
            {
                CapturePin.CloseAll();
            }

            // 화면 왼쪽 밖에 걸친 그림을 모서리로 줄일 때: 끄는 동안은 창을 밀지 않아 한 번 움직인 만큼만 줄고, 놓을 때 한 번 안으로 민다
            var q = CapturePin.ForTest(PinPattern(600, 300), new DateTime(2026, 12, 2, 11, 10, 0), "", new Rect(-21300, -20000, 400, 200), 1.5);
            try
            {
                q.Show();
                PumpUi(80);
                double qx = q.Left, qy = q.Top;
                // 진짜 마우스처럼 화면의 한 점을 붙들고 있다(창이 옮겨지면 창 기준 좌표가 바뀐다)
                Point screenAt = new Point(qx + 411 - 200, qy + 211 - 100);
                q.PressWindow(new Point(411, 211), 1);
                q.GripTo(new Point(screenAt.X - q.Left, screenAt.Y - q.Top));
                double z1 = q.ZoomForTest;
                for (int i = 0; i < 3; i++) q.GripTo(new Point(screenAt.X - q.Left, screenAt.Y - q.Top));
                double z2 = q.ZoomForTest, during = q.Left;
                q.GripEnd(false);
                Rect after = q.ImageRectForTest;
                Check("고정 그림 모서리: 화면 밖에 걸친 그림을 줄여도 끄는 동안은 한 번 움직인 만큼만(되풀이로 더 줄지 않는다), 놓을 때 화면 안으로 한 번 민다",
                    Math.Abs(z1 - 0.5) < 1e-9 && z2 == z1 && during == qx && Math.Abs(q.ZoomForTest - 0.5) < 1e-9 && Math.Abs(after.X - (-21000 + 32 - 200)) < 0.01,
                    z1 + " → " + z2 + " · 끄는 중 " + during + " · 놓은 뒤 " + InkR(after));
            }
            catch (Exception ex)
            {
                Check("고정 그림 모서리 끌기(화면 밖)", false, ex.GetType().Name + ": " + ex.Message + " @ " + ex.TargetSite);
            }
            finally
            {
                CapturePin.CloseAll();
                CapturePin.ScreenForTest = null;
            }
        }

        /// 표시 부품의 글자: 새 글 · 빈 글 버림 · 고치기 · 지우기 · 되돌리기/다시(창 없이)
        static void InkTextChecks()
        {
            var ink = new CapInk(400, 300) { Rgb = 0x228BE6, Tool = "text" };
            var m = ink.NewText(new Point(50, 100), 30);
            double px, py;
            CapPaint.Pads(m, out px, out py);
            var box = CapPaint.TextBox(m);
            Check("글자 부품: 새 글자 표시는 지금 색·plain·굵게, 누른 곳이 첫 줄 가운데 왼쪽", m.Kind == CapKind.Text && m.Style == "plain" && m.Bold && m.Rgb == 0x228BE6 && m.Size == 30
                && Math.Abs(m.X1 - (50 - px)) < 1e-9 && Math.Abs(m.Y1 - (100 - box.Height / 2)) < 1e-9 && CapInk.KindOf("text") == CapKind.Text, m.X1 + "," + m.Y1);
            var edSizes = (double[])typeof(CaptureEditor).GetField("TextSizes", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).GetValue(null);
            Check("글자 부품: 글자 크기 다섯 단계는 결과 창과 같다", edSizes.SequenceEqual(CapInk.TextSizes), string.Join(",", CapInk.TextSizes));
            ink.Press(new Point(10, 10), 8);
            ink.DragTo(new Point(100, 100), false);
            ink.Release(new Point(100, 100));
            Check("글자 부품: 글자 도구로 끌어도 표시를 그리지 않는다(글은 칸으로 쓴다)", ink.State.Marks.Count == 0 && !ink.Busy, ink.State.Marks.Count + "개");
            var tl = ink.NewText(new Point(-30, -30), 30);
            var br = ink.NewText(new Point(400, 300), 30);
            double brH = CapPaint.TextBox(br).Height;
            Check("글자 부품: 새 글자 자리는 그림 안(위·왼쪽은 0부터, 오른쪽·아래 끝에서는 한 글자·한 줄만큼 안쪽)",
                tl.X1 == 0 && tl.Y1 == 0 && br.X1 <= 400 - 30 && br.X1 > 300 && Math.Abs(br.Y1 - (300 - brH)) < 1e-9, tl.X1 + "," + tl.Y1 + " / " + br.X1 + "," + br.Y1);

            ink.BeginWrite(m, true);
            bool writing = ink.IsWriting && ink.Writing == m && ink.State.Marks.Count == 0;
            bool empty = !ink.EndWrite("  \r\n ", true) && ink.State.Marks.Count == 0 && ink.UndoCount == 0 && !ink.IsWriting;
            ink.BeginWrite(m, true);
            bool added = ink.EndWrite("안녕\r\n둘째 줄\r\n", true) && ink.State.Marks.Count == 1 && m.Text == "안녕\n둘째 줄" && ink.UndoCount == 1 && ink.Selected == m;
            var m2 = ink.NewText(new Point(200, 200), 30);
            ink.BeginWrite(m2, true);
            bool dropped = !ink.EndWrite("버릴 글", false) && ink.State.Marks.Count == 1 && ink.UndoCount == 1;
            Check("글자 부품: 새 글은 빈 글이면 버리고, 쓴 글은 한 걸음으로 남고(끝 줄바꿈은 뺀다), Esc는 쓰던 것만 버린다", writing && empty && added && dropped, m.Text.Replace("\n", "/"));

            ink.BeginWrite(m, false);
            m.Rgb = 0xF03E3E;
            bool same = ink.Writing == m;
            bool edited = ink.EndWrite("고친 글", true) && m.Text == "고친 글" && m.Rgb == 0xF03E3E && ink.UndoCount == 2;
            ink.Undo();
            var back = ink.State.Marks[0];
            bool undone = back.Text == "안녕\n둘째 줄" && back.Rgb == 0x228BE6;
            ink.Redo();
            var again = ink.State.Marks[0];
            bool redone = again.Text == "고친 글" && again.Rgb == 0xF03E3E;
            Check("글자 부품: 있던 글을 고치면(쓰는 중 바꾼 색도) 한 걸음, 되돌리기·다시", same && edited && undone && redone, again.Text + " " + again.Rgb.ToString("X6"));

            ink.BeginWrite(again, false);
            bool nothing = !ink.EndWrite("고친 글", true) && ink.UndoCount == 2;
            ink.BeginWrite(again, false);
            again.Size = 60;
            bool escBack = !ink.EndWrite("다른 글", false) && again.Size == 30 && again.Text == "고친 글" && ink.UndoCount == 2;
            ink.BeginWrite(again, false);
            bool removed = ink.EndWrite("", true) && ink.State.Marks.Count == 0 && ink.UndoCount == 3;
            ink.Undo();
            Check("글자 부품: 그대로 마치면 걸음이 늘지 않고, Esc는 바꾼 크기까지 되돌리고, 글을 다 지우면 표시를 지운다(되돌릴 수 있다)", nothing && escBack && removed && ink.State.Marks.Count == 1, ink.UndoCount + "걸음");

            // 쓰는 중인 글은 판에 그리지 않는다(칸이 대신 보인다)
            var w = new CapInk(200, 100);
            var t = w.NewText(new Point(20, 50), 40);
            w.BeginWrite(t, true);
            w.EndWrite("가나다", true);
            Action<CapInk> paint = delegate (CapInk k)
            {
                var dv = new DrawingVisual();
                using (var dc = dv.RenderOpen()) k.Paint(dc, 1, null);
            };
            paint(w);
            int built = w.BuildsForTest;
            w.BeginWrite(t, false);
            t.Rgb = 0x40C057;
            paint(w);
            int whileWriting = w.BuildsForTest;
            w.EndWrite("가나다", true);
            paint(w);
            Check("글자 부품: 고치는 중인 글자는 판에 그리지 않고, 마치면 다시 그린다", built == 1 && whileWriting == 1 && w.BuildsForTest == 2, built + " " + whileWriting + " " + w.BuildsForTest);
        }

        static bool KeyOn(UIElement target, Key k)
        {
            var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target), 0, k) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            target.RaiseEvent(e);
            return e.Handled;
        }

        /// 그림 a와 b가 네모 r(그림 픽셀) 안에서 다른 픽셀 수
        static int Differ(BitmapSource a, BitmapSource b, Rect r)
        {
            var x = Bgra.From(a);
            var y = Bgra.From(b);
            int n = 0;
            for (int j = Math.Max(0, (int)r.Top); j < Math.Min(x.H, (int)r.Bottom); j++)
            {
                for (int i = Math.Max(0, (int)r.Left); i < Math.Min(x.W, (int)r.Right); i++)
                {
                    int o = (j * x.W + i) * 4;
                    if (Math.Abs(x.P[o] - y.P[o]) + Math.Abs(x.P[o + 1] - y.P[o + 1]) + Math.Abs(x.P[o + 2] - y.P[o + 2]) > 60) n++;
                }
            }
            return n;
        }

        /// 고정한 그림의 글자 도구(화면 밖 창)
        static void PinTextChecks()
        {
            CapturePin.CloseAll();
            BitmapSource copied = null;
            CapturePin.CopyHookForTest = delegate (BitmapSource bmp)
            {
                copied = bmp;
                return true;
            };
            CapturePin.ScreenForTest = new Rect(-21000, -21000, 4000, 4000);
            var img = PinPattern(600, 300);
            var p = CapturePin.ForTest(img, new DateTime(2026, 12, 2, 11, 30, 0), "", new Rect(-20000, -20000, 400, 200), 1.5);
            try
            {
                p.Show();
                PumpUi(120);
                var ink = p.InkForTest;
                p.HandleKey(Key.T, NoMods);
                Check("고정 그림 글자: T를 누르면 글자 도구, 크기는 결과 창 표의 가운데 × 배율(20 × 1.5)", ink.Tool == "text" && p.ToolOnForTest == "text" && Math.Abs(ink.Size - 30) < 1e-9, ink.Tool + " " + ink.Size);

                p.PressAt(new Point(100, 100));
                PumpUi(80);
                var tb = p.TextBoxForTest;
                var m = ink.Writing;
                bool opened = tb != null && m != null && m.Kind == CapKind.Text && Math.Abs(m.Size - 30) < 1e-9;
                // 쓰는 칸 자리·크기 = 다 쓴 글자 자리·크기(창 좌표)
                string fit = "";
                bool fits = false;
                if (opened)
                {
                    tb.Text = "준비물";
                    PumpUi(60);
                    Point at = tb.TranslatePoint(new Point(0, 0), p);
                    double k = 1 / 1.5;
                    var size = CapPaint.TextBox(new CapMark { Kind = CapKind.Text, Text = "준비물", Size = m.Size, Bold = true, Style = "plain" });
                    double wantX = 16 + m.X1 * k, wantY = 16 + m.Y1 * k, wantH = size.Height * k, gotH = tb.ActualHeight * k;
                    fits = Math.Abs(at.X - wantX) < 0.5 && Math.Abs(at.Y - wantY) < 0.5 && Math.Abs(gotH - wantH) <= wantH * 0.2 && tb.FontSize == m.Size;
                    fit = "칸 " + at.X.ToString("0.0") + "," + at.Y.ToString("0.0") + " 높이 " + gotH.ToString("0.0") + " / 글자 " + wantX.ToString("0.0") + "," + wantY.ToString("0.0") + " 높이 " + wantH.ToString("0.0");
                }
                Check("고정 그림 글자: 그림을 누르면 그 자리에 글자 칸이 생기고, 칸의 자리·높이가 다 쓴 글자와 맞는다(150%)", opened && fits, fit);

                // 쓰는 중: 도구 키·Delete·Esc가 창의 일이 되지 않는다
                bool rKey = !KeyOn(tb, Key.R) && ink.Tool == "text";
                bool fns = !p.HandleKey(Key.N, NoMods) && !p.HandleKey(Key.Delete, NoMods) && !p.HandleKey(Key.Left, NoMods) && ink.Tool == "text" && CapturePin.Count == 1;
                Check("고정 그림 글자: 쓰는 중에는 도구 키(R·N)·Delete·방향키가 글자 칸으로 간다(도구가 바뀌지 않는다)", rKey && fns, ink.Tool);
                tb.Select(0, 2);
                bool selCopy = !p.HandleKey(Key.C, Ctrl) && p.TextBoxForTest == tb && !p.HandleKey(Key.X, Ctrl) && !p.HandleKey(Key.V, Ctrl) && !p.HandleKey(Key.A, Ctrl);
                tb.Select(tb.Text.Length, 0);
                Check("고정 그림 글자: 칸에 고른 글자가 있으면 Ctrl+C는 칸의 글자 복사(글을 마치지 않는다), Ctrl+X·V·A도 칸의 일, 입력기는 칸에서만 켠다",
                    selCopy && InputMethod.GetIsInputMethodEnabled(tb) && !InputMethod.GetIsInputMethodEnabled(p), null);
                bool enterKey = KeyOn(tb, Key.Enter);
                PumpUi(80);
                var made = ink.State.Marks.FirstOrDefault();
                var outImg = p.OutputForTest();
                int diff = made == null ? 0 : Differ(img, outImg, made.Bounds);
                Check("고정 그림 글자: Enter로 마치면 글자 표시가 생기고 복사할 그림에 들어간다", enterKey && p.TextBoxForTest == null && made != null && made.Text == "준비물" && outImg != img && diff > 30 && ink.UndoCount == 1,
                    (made == null ? "없음" : made.Text) + " · 바뀐 픽셀 " + diff);

                p.PressAt(new Point(100, 240));
                PumpUi(60);
                var tb2 = p.TextBoxForTest;
                tb2.Text = "버릴 글";
                bool escKey = KeyOn(tb2, Key.Escape);
                PumpUi(40);
                Check("고정 그림 글자: Esc는 쓰던 글만 버린다(창은 닫지 않고 도구도 그대로)", escKey && p.TextBoxForTest == null && ink.State.Marks.Count == 1 && CapturePin.Count == 1 && ink.Tool == "text", CapturePin.Count + "개 · " + ink.State.Marks.Count);


                // 글자 도구로 있던 글자를 누르면 고친다 · 다른 곳을 누르면 마친다
                Point inMade = new Point(made.X1 + 10, made.Y1 + 10);
                p.PressAt(inMade);
                var tb3 = p.TextBoxForTest;
                bool editing = tb3 != null && tb3.Text == "준비물" && ink.Writing == made;
                tb3.Text = "준비물 챙기기";
                p.PressAt(new Point(500, 250));
                bool ended = p.TextBoxForTest == null && made.Text == "준비물 챙기기" && ink.State.Marks.Count == 1 && ink.UndoCount == 2;
                Check("고정 그림 글자: 글자 도구로 있던 글을 누르면 고치고, 그림의 다른 곳을 누르면 쓴 글을 남기고 마치기만 한다", editing && ended, made.Text + " · " + ink.State.Marks.Count + "개");

                // 도구를 끄고 두 번 누르기 → 고치기. 쓰는 중 색·크기 단추, Ctrl+C는 쓴 글을 마치고 복사
                p.HandleKey(Key.T, NoMods);
                Point win = new Point(16 + inMade.X / 1.5, 16 + inMade.Y / 1.5);
                string did = p.PressWindow(win, 2);
                bool reopened = did == "text" && p.TextBoxForTest != null && ink.Tool == "";
                p.PickColorForTest(0x40C057);
                p.NextSizeForTest();
                var tb4 = p.TextBoxForTest;
                bool styled = tb4 != null && Math.Abs(tb4.FontSize - 28 * 1.5) < 1e-9 && ink.Writing.Rgb == 0x40C057;
                tb4.Text = "챙겨 오세요";
                copied = null;
                bool c = p.HandleKey(Key.C, Ctrl);
                bool copiedText = c && p.TextBoxForTest == null && made.Text == "챙겨 오세요" && made.Rgb == 0x40C057 && Math.Abs(made.Size - 42) < 1e-9 && copied != null && Differ(img, copied, made.Bounds) > 30;
                p.HandleKey(Key.Z, Ctrl);
                bool undoOne = ink.State.Marks[0].Text == "준비물 챙기기" && ink.State.Marks[0].Rgb == CaptureEditor.Palette[0] && Math.Abs(ink.State.Marks[0].Size - 30) < 1e-9;
                Check("고정 그림 글자: 두 번 누르면 도구 없이도 고치고, 쓰는 중 색·크기 단추는 그 글에, Ctrl+C는 마치고 복사, Ctrl+Z는 한 걸음",
                    reopened && styled && copiedText && undoOne, did + " " + reopened + " " + styled + " " + copiedText + " · " + ink.State.Marks[0].Text);

                // 쓰는 중 휠로 크기가 바뀌면 먼저 마친다 · 결과 창으로 보낼 때도 마친다
                p.PressWindow(new Point(16 + 110 / 1.5, 16 + 110 / 1.5), 2);
                bool reopen2 = p.TextBoxForTest != null;
                p.TextBoxForTest.Text = "휠 전에";
                p.HandleWheel(120, false, new Point(16, 16));
                bool wheelEnd = p.TextBoxForTest == null && ink.State.Marks[0].Text == "휠 전에" && Math.Abs(p.ZoomForTest - 1.1) < 1e-9;
                p.HandleKey(Key.D1, NoMods);
                p.HandleKey(Key.T, NoMods);
                p.PressAt(new Point(400, 60));
                p.TextBoxForTest.Text = "보낼 글";
                var r = p.ForEditor();
                bool sent = p.TextBoxForTest == null && r.Marks != null && r.Marks.Marks.Any(x => x.Kind == CapKind.Text && x.Text == "보낼 글");
                Check("고정 그림 글자: 쓰는 중 휠로 키우면 먼저 마치고, 결과 창으로 보낼 때도 쓴 글이 들어간다", reopen2 && wheelEnd && sent, reopen2 + " " + wheelEnd + " " + sent);

                // 키운 그림(2배)에서도 칸의 글자 크기가 그림 위 글자와 같다
                p.HandleKey(Key.T, NoMods);
                for (int i = 0; i < 8; i++) p.HandleWheel(120, false, new Point(16, 16));
                double z = p.ZoomForTest;
                p.HandleKey(Key.T, NoMods);
                p.PressAt(new Point(300, 200));
                PumpUi(60);
                var tb5 = p.TextBoxForTest;
                var wm = ink.Writing;
                Point at5 = tb5.TranslatePoint(new Point(0, 0), p);
                Point far = tb5.TranslatePoint(new Point(0, 100), p);
                double kz = z / 1.5;
                bool zoomFit = Math.Abs(at5.X - (16 + wm.X1 * kz)) < 0.5 && Math.Abs(at5.Y - (16 + wm.Y1 * kz)) < 0.5 && Math.Abs((far.Y - at5.Y) - 100 * kz) < 0.01;
                Check("고정 그림 글자: 키운 그림에서도 칸이 그림과 같은 배율로 얹힌다", zoomFit && tb5 != null, z.ToString("0.00") + " · " + at5.X.ToString("0.0") + "," + at5.Y.ToString("0.0"));
                KeyOn(tb5, Key.Escape);
                // 칸 위에서 굴린 휠(칸이 먼저 받는다)도 창이 받아 글을 마치고 키운다
                p.HandleKey(Key.D1, NoMods);
                p.PressAt(new Point(100, 240));
                PumpUi(60);
                var tbw = p.TextBoxForTest;
                tbw.Text = "휠";
                int n1 = ink.State.Marks.Count;
                var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, 120) { RoutedEvent = UIElement.MouseWheelEvent };
                tbw.RaiseEvent(wheel);
                bool wheeled = p.TextBoxForTest == null && Math.Abs(p.ZoomForTest - 1.1) < 1e-9 && ink.State.Marks.Count == n1 + 1;
                Check("고정 그림 글자: 칸 위의 휠도 창이 받아 글을 마치고 키운다", wheeled, p.ZoomForTest.ToString("0.00") + " · " + ink.State.Marks.Count + "개");
            }
            catch (Exception ex)
            {
                Check("고정 그림 글자 도구", false, ex.GetType().Name + ": " + ex.Message + " @ " + ex.TargetSite);
            }
            finally
            {
                CapturePin.CloseAll();
                CapturePin.ScreenForTest = null;
                CapturePin.CopyHookForTest = null;
            }
        }

        /// 화면에 그리기의 T(창은 띄우지 않는다)
        static void ZoomTextChecks()
        {
            BitmapSource copied = null;
            CaptureZoom.CopyHookForTest = delegate (BitmapSource b)
            {
                copied = b;
                return true;
            };
            // 150% 모니터, 2배로 크게 본 채 그리기로
            var sc = ZoomScreen(new System.Drawing.Rectangle(0, 0, 1920, 1080), 1.5);
            var z = CaptureZoom.ForTest(sc, new Point(640, 360), "zoom", 2, false);
            try
            {
                bool zoomT = !z.HandleKey(Key.T, NoMods) && z.TextBoxForTest == null;
                z.PressAt(new Point(100, 100), NoMods, false);
                z.ReleaseAt(new Point(100, 100));
                int n0 = z.InkForTest.State.Marks.Count;
                Check("화면에 그리기 글자: 확대 중 T는 아무 일도 하지 않는다", zoomT && z.ModeForTest == "draw", null);

                z.MovedTo(new Point(400, 300), false);
                bool t = z.HandleKey(Key.T, NoMods);
                var tb = z.TextBoxForTest;
                var m = z.InkForTest.Writing;
                double k = 1280.0 / 960;
                string title = z.HintTitle(), text = z.HintText();
                bool hint = title.StartsWith("글자 쓰기", StringComparison.Ordinal) && text.Contains("Enter 마침") && text.Contains("Shift+Enter 줄 바꿈") && text.Contains("Esc 취소") && text.Split('\n').Length <= 4;
                // 마우스 자리 = 글자 첫 줄 가운데 왼쪽(칸을 얹는 변환으로 셈한다)
                double px, py;
                CapPaint.Pads(m, out px, out py);
                Point mid = tb == null ? new Point() : ((UIElement)tb.Parent).RenderTransform.Transform(new Point(m.X1 + px, m.Y1 + CapPaint.TextBox(m).Height / 2));
                bool placed = Math.Abs(mid.X - 400) < 0.01 && Math.Abs(mid.Y - 300) < 0.01 && System.Windows.Controls.Canvas.GetLeft(tb) == m.X1;
                Check("화면에 그리기 글자: T를 누르면 마우스 자리에서 바로 쓰고(지금 색, 굵기 3단계 = 화면 22점), 안내가 바뀐다",
                    t && tb != null && Math.Abs(m.Size - 22 / k) < 1e-9 && m.Rgb == 0xF03E3E && hint && placed, title + " · " + mid + " · " + m.Size.ToString("0.00"));

                bool keys = !z.HandleKey(Key.G, NoMods) && !z.HandleKey(Key.E, NoMods) && !z.HandleKey(Key.N, NoMods) && !z.HandleKey(Key.X, NoMods) && !z.HandleKey(Key.Space, NoMods) && !z.HandleKey(Key.T, NoMods);
                bool esc = !z.HandleKey(Key.Escape, NoMods);
                Check("화면에 그리기 글자: 쓰는 중 색 키·E·N·X·Space·Esc는 글자 칸으로 간다(색이 바뀌지 않고 끝나지 않는다)",
                    keys && esc && z.ColorForTest == 0xF03E3E && z.PenForTest == "pen" && !z.FinishedForTest && z.TextBoxForTest == tb && z.InkForTest.State.Marks.Count == n0, z.ColorForTest.ToString("X6"));
                tb.Text = "고른 글";
                tb.Select(0, 2);
                bool selCopy = !z.HandleKey(Key.C, Ctrl) && z.TextBoxForTest == tb && !z.HandleKey(Key.V, Ctrl) && !z.HandleKey(Key.A, Ctrl);
                tb.Text = "";
                Check("화면에 그리기 글자: 고른 글자가 있으면 Ctrl+C는 칸의 일, 입력기는 창은 끄고 칸에서만 켠다",
                    selCopy && InputMethod.GetIsInputMethodEnabled(tb) && !InputMethod.GetIsInputMethodEnabled(z), null);
                z.HandleKey(Key.Up, Ctrl);
                z.Wheel(120, Ctrl);
                bool bigger = Math.Abs(m.Size - 36 / k) < 1e-9 && tb.FontSize == m.Size && z.WidthForTest == 4;
                z.HandleKey(Key.Down, Ctrl);
                z.HandleKey(Key.Down, Ctrl);
                Check("화면에 그리기 글자: Ctrl+↑↓·Ctrl+휠은 쓰는 중인 글자 크기를 바로 바꾼다", bigger && Math.Abs(m.Size - 22 / k) < 1e-9, m.Size.ToString("0.00"));

                z.TextDoneForTest(false);
                Check("화면에 그리기 글자: Esc는 쓰던 글만 버리고 그리기는 계속", z.TextBoxForTest == null && z.InkForTest.State.Marks.Count == n0 && !z.FinishedForTest && z.ModeForTest == "draw" && z.HintTitle().StartsWith("화면에 그리기", StringComparison.Ordinal), z.HintTitle());

                var before = z.SnapshotForTest();
                z.HandleKey(Key.T, NoMods);
                z.TextBoxForTest.Text = "중요해요";
                z.TextDoneForTest(true);
                var made = z.InkForTest.State.Marks.Last();
                var after = z.SnapshotForTest();
                // 스냅숏은 모니터 픽셀, 보는 곳은 2배: 그림 픽셀 → 출력 픽셀 = (x - view.X) × 2
                Rect v = z.ViewForTest;
                Rect b = made.Bounds;
                var outRect = new Rect((b.X - v.X) * 2, (b.Y - v.Y) * 2, b.Width * 2, b.Height * 2);
                int diff = Differ(before, after, outRect);
                Check("화면에 그리기 글자: Enter로 마친 글은 표시로 남고 복사·저장할 화면에 들어간다", made.Kind == CapKind.Text && made.Text == "중요해요" && z.InkForTest.State.Marks.Count == n0 + 1 && diff > 50, "바뀐 픽셀 " + diff);
                z.HandleKey(Key.Z, Ctrl);
                Check("화면에 그리기 글자: Ctrl+Z로 다 쓴 글을 되돌린다", z.InkForTest.State.Marks.Count == n0, z.InkForTest.State.Marks.Count + "개");

                // 쓰는 중 다른 곳 누르기 · 오른쪽 클릭 · Ctrl+C · 그리기 키
                z.HandleKey(Key.T, NoMods);
                z.TextBoxForTest.Text = "하나";
                z.PressAt(new Point(800, 500), NoMods, false);
                bool pressEnd = z.TextBoxForTest == null && !z.InkForTest.Busy && z.InkForTest.State.Marks.Count == n0 + 1;
                z.ReleaseAt(new Point(800, 500));
                z.HandleKey(Key.T, NoMods);
                z.TextBoxForTest.Text = "둘";
                z.RightClick();
                bool rightEnd = z.TextBoxForTest == null && z.ModeForTest == "draw" && z.InkForTest.State.Marks.Count == n0 + 2;
                z.HandleKey(Key.T, NoMods);
                z.TextBoxForTest.Text = "셋";
                copied = null;
                z.HandleKey(Key.C, Ctrl);
                bool copyEnd = z.TextBoxForTest == null && copied != null && z.InkForTest.State.Marks.Count == n0 + 3;
                z.HandleKey(Key.T, NoMods);
                z.TextBoxForTest.Text = "넷";
                z.FromHotkey("draw");
                bool asked = z.TextBoxForTest == null && !z.FinishedForTest && z.InkForTest.State.Marks.Count == n0 + 4 && z.TagForTest.StartsWith("그린 것이 있어요", StringComparison.Ordinal);
                Check("화면에 그리기 글자: 쓰는 중 다른 곳 누르기(그리지 않음)·오른쪽 클릭·Ctrl+C·그리기 키는 쓴 글을 먼저 남긴다", pressEnd && rightEnd && copyEnd && asked, pressEnd + " " + rightEnd + " " + copyEnd + " " + asked);
                Check("화면에 그리기 글자: 키 안내에 'T 글자'가 있고 줄 수는 그대로(4줄)", z.HintText().Contains("T 글자") && z.HintText().Split('\n').Length == 4, z.HintText());
            }
            catch (Exception ex)
            {
                Check("화면에 그리기 글자", false, ex.GetType().Name + ": " + ex.Message + " @ " + ex.TargetSite);
            }
            finally
            {
                try { z.Close(); }
                catch (InvalidOperationException) { }
                CaptureZoom.CopyHookForTest = null;
            }
        }

        static void DrawPicture(string name, Func<Window> make)
        {
            string path = P(name);
            try
            {
                if (File.Exists(path)) File.Delete(path);
                Cli.Snap(make(), path, 0);
                int w, h;
                using (var fs = File.OpenRead(path))
                {
                    var f = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
                    w = f.PixelWidth;
                    h = f.PixelHeight;
                }
                Check("창 그림 " + name, w > 400 && h > 200 && new FileInfo(path).Length > 4000, w + "×" + h);
            }
            catch (Exception ex)
            {
                Check("창 그림 " + name, false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        // ── 화면 확대 · 화면에 그리기 ──

        /// 가짜 모니터 그림: 파랑 = x, 초록 = y(256마다 되풀이), 빨강 = 4픽셀 바둑판(흐리게 칠하면 가운데 값이 된다)
        static byte[] ZoomPattern(int w, int h)
        {
            var px = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int i = (y * w + x) * 4;
                    px[i] = (byte)(x & 255);
                    px[i + 1] = (byte)(y & 255);
                    px[i + 2] = (byte)(((x / 4 + y / 4) & 1) * 255);
                    px[i + 3] = 255;
                }
            }
            return px;
        }

        static CaptureScreen ZoomScreen(System.Drawing.Rectangle real, double scale)
        {
            return CaptureDesk.Fake(new List<System.Drawing.Rectangle> { real }, new List<byte[]> { ZoomPattern(real.Width, real.Height) }, scale).Screens[0];
        }

        static void ZoomMathChecks()
        {
            Rect v = ZoomMath.View(1920, 1080, new Point(960, 540), 2);
            Check("화면 확대: 2배로 가운데를 보면 보이는 곳은 가운데 960×540", Near(v, 480, 270, 960, 540), InkR(v));
            bool stays = true;
            string bad = "";
            foreach (var m in new[] { new Point(0, 0), new Point(123, 987), new Point(1919, 5), new Point(1920, 1080), new Point(700.5, 300.25) })
            {
                foreach (double z in new[] { 1.25, 2, 3.7, 16 })
                {
                    Rect r = ZoomMath.View(1920, 1080, m, z);
                    double sx = (m.X - r.X) * z, sy = (m.Y - r.Y) * z;
                    bool inside = r.X >= -1e-9 && r.Y >= -1e-9 && r.Right <= 1920 + 1e-9 && r.Bottom <= 1080 + 1e-9;
                    if (Math.Abs(sx - m.X) > 1e-6 || Math.Abs(sy - m.Y) > 1e-6 || !inside)
                    {
                        stays = false;
                        bad = m + " " + z + " → " + InkR(r);
                    }
                }
            }
            Check("화면 확대: 마우스 아래 픽셀은 마우스 아래에 그대로 남고, 보이는 곳은 화면 밖으로 나가지 않는다(가장자리까지 볼 수 있다)", stays, bad);
            Rect outside = ZoomMath.View(1920, 1080, new Point(-50, 2000), 2);
            Rect one = ZoomMath.View(1920, 1080, new Point(500, 500), 1);
            Check("화면 확대: 마우스가 모니터 밖이면 가장자리로 맞추고, 1배는 화면 전체", Near(outside, 0, 540, 960, 540) && Near(one, 0, 0, 1920, 1080), InkR(outside));
            Check("화면 확대: 휠 한 칸 1.25배, 1배~16배 사이", Math.Abs(ZoomMath.Wheel(2, 1) - 2.5) < 1e-9 && ZoomMath.Wheel(16, 1) == 16 && ZoomMath.Wheel(1, -1) == 1 && ZoomMath.Wheel(1.25, -1) == 1 && ZoomMath.Clamp(double.NaN) == 1 && ZoomMath.Clamp(40) == 16,
                ZoomMath.Wheel(2, 1).ToString());
            Check("화면 확대: 처음 배율은 고를 수 있는 값만(모르는 값은 2배)", ZoomMath.StartOf(1.75) == 1.75 && ZoomMath.StartOf(4) == 4 && ZoomMath.StartOf(7) == 2 && ZoomMath.StartOf(0) == 2 && ZoomMath.Starts.Length == 6, null);
            Point img = ZoomMath.ToImage(new Rect(480, 270, 960, 540), 1280, new Point(640, 360));
            Check("화면 확대: 창의 점(150% 화면의 창 좌표) → 그림 픽셀", Math.Abs(img.X - 960) < 1e-9 && Math.Abs(img.Y - 540) < 1e-9, img.ToString());
            Check("화면 확대: 부드럽게 움직이는 곡선은 0에서 시작해 1에서 끝난다", ZoomMath.Ease(0) == 0 && ZoomMath.Ease(1) == 1 && Math.Abs(ZoomMath.Ease(0.5) - 0.5) < 1e-9 && ZoomMath.Ease(2) == 1, null);

            Check("화면에 그리기: 끌기 = 펜, Shift = 곧은 선, Ctrl = 네모, Tab = 동그라미, Ctrl+Shift = 화살표",
                DrawKeys.ToolFor(false, false, false) == "" && DrawKeys.ToolFor(false, true, false) == "line" && DrawKeys.ToolFor(true, false, false) == "rect" && DrawKeys.ToolFor(false, false, true) == "oval" && DrawKeys.ToolFor(true, true, false) == "arrow" && DrawKeys.ToolFor(true, true, true) == "arrow", null);
            string keys = string.Join(",", DrawKeys.Keys.Select(k => k.ToString() + "=" + DrawKeys.Names[DrawKeys.ColorIndex(k)]));
            Check("화면에 그리기: 색 키 R 빨강 · G 초록 · B 파랑 · O 주황 · Y 노랑 · P 분홍 · W 흰색 · K 검정(결과 창과 같은 색)", keys == "R=빨강,G=초록,B=파랑,O=주황,Y=노랑,P=분홍,W=흰색,K=검정" && DrawKeys.ColorIndex(Key.Q) < 0
                && DrawKeys.Colors[0] == CaptureEditor.Palette[0] && DrawKeys.Colors[3] == CaptureEditor.Palette[1] && DrawKeys.Colors[7] == CaptureEditor.Palette[6], keys);
            Check("화면에 그리기: 굵기는 여덟 단계 안에서", DrawKeys.Widen(0, -1) == 0 && DrawKeys.Widen(7, 1) == 7 && DrawKeys.Widen(2, 1) == 3, null);
        }

        static void ZoomWindowChecks()
        {
            var st = AppSettings.Current;
            BitmapSource copied = null;
            CaptureZoom.CopyHookForTest = delegate (BitmapSource b)
            {
                copied = b;
                return true;
            };
            st.CaptureFolder = P("draw_saved");
            // 150% 모니터(1920×1080 픽셀 = 창 좌표 1280×720)
            var sc = ZoomScreen(new System.Drawing.Rectangle(0, 0, 1920, 1080), 1.5);
            var z = CaptureZoom.ForTest(sc, new Point(640, 360), "zoom", 2, false);
            try
            {
                Check("화면 확대: 처음 배율(2배)로 마우스 자리를 크게 본다", z.ModeForTest == "zoom" && z.ZoomForTest == 2 && Near(z.ViewForTest, 480, 270, 960, 540) && z.HintTitle() == "화면 확대 · 2배", InkR(z.ViewForTest) + " · " + z.HintTitle());
                z.MovedTo(new Point(0, 0), false);
                Rect tl = z.ViewForTest;
                z.MovedTo(new Point(1280, 720), false);
                Rect br = z.ViewForTest;
                Check("화면 확대: 마우스를 움직이면 보는 곳이 따라가고, 구석까지 볼 수 있다", Near(tl, 0, 0, 960, 540) && Near(br, 960, 540, 960, 540), InkR(tl) + " / " + InkR(br));
                z.MovedTo(new Point(640, 360), false);
                z.Wheel(120, ModifierKeys.None);
                double w1 = z.ZoomForTest;
                z.HandleKey(Key.Up, NoMods);
                double up = z.ZoomForTest;
                z.HandleKey(Key.Down, NoMods);
                for (int i = 0; i < 30; i++) z.Wheel(120, ModifierKeys.None);
                double most = z.ZoomForTest;
                for (int i = 0; i < 30; i++) z.Wheel(-120, ModifierKeys.None);
                double least = z.ZoomForTest;
                Check("화면 확대: 휠·↑↓로 배율을 바꾸고 1배~16배에서 멈춘다", Math.Abs(w1 - 2.5) < 1e-9 && Math.Abs(up - 3.125) < 1e-9 && most == 16 && least == 1, w1 + " " + up + " " + most + " " + least);
                z.Wheel(120, ModifierKeys.None);
                z.Wheel(120, ModifierKeys.None);
                z.Wheel(120, ModifierKeys.None);
                // 1.25^3 = 1.953 → 가운데에서 복사
                copied = null;
                bool c = z.HandleKey(Key.C, Ctrl);
                var outB = copied == null ? null : Bgra.From(copied);
                Rect view = z.ViewForTest;
                bool right = false;
                string px = "";
                if (outB != null)
                {
                    // 복사한 그림의 (0,0)은 보이는 곳의 왼쪽 위 픽셀
                    int i = 0;
                    int wantB = (int)Math.Floor(view.X) & 255, wantG = (int)Math.Floor(view.Y) & 255;
                    right = Math.Abs(outB.P[i] - wantB) <= 3 && Math.Abs(outB.P[i + 1] - wantG) <= 3;
                    px = outB.P[i] + "," + outB.P[i + 1] + " (바라는 값 " + wantB + "," + wantG + ")";
                }
                Check("화면 확대: Ctrl+C로 크게 본 화면을 모니터 크기 그대로 복사한다", c && outB != null && outB.W == 1920 && outB.H == 1080 && right && z.TagForTest.StartsWith("복사했어요", StringComparison.Ordinal), px + " · " + z.TagForTest);
                bool s = z.HandleKey(Key.S, Ctrl);
                Check("화면 확대: Ctrl+S로 캡처 폴더에 저장한다", s && z.LastSavedForTest != null && File.Exists(z.LastSavedForTest) && Path.GetFileName(z.LastSavedForTest).StartsWith("캡처 ", StringComparison.Ordinal), z.LastSavedForTest == null ? "없음" : Path.GetFileName(z.LastSavedForTest));

                // Ctrl+Shift+C: 끌어서 고른 곳만. 고르는 동안 보는 곳은 그대로
                Rect before = z.ViewForTest;
                z.HandleKey(Key.C, Ctrl | Shift);
                bool picking = z.ModeForTest == "pick";
                copied = null;
                z.PressAt(new Point(100, 100), NoMods, false);
                z.MovedTo(new Point(400, 250), true);
                bool frozen = z.ViewForTest == before;
                z.ReleaseAt(new Point(400, 250));
                Check("화면 확대: Ctrl+Shift+C로 끌어서 고른 곳만 복사한다(고르는 동안 화면은 멈춰 있다)", picking && frozen && copied != null && copied.PixelWidth == 450 && copied.PixelHeight == 225 && z.ModeForTest == "zoom", copied == null ? "없음" : copied.PixelWidth + "×" + copied.PixelHeight);
                z.HandleKey(Key.S, Ctrl | Shift);
                bool savePick = z.ModeForTest == "pick" && z.HintTitle() == "저장할 곳 고르기";
                z.PressAt(new Point(10, 10), NoMods, false);
                z.ReleaseAt(new Point(12, 11));
                bool tooSmall = z.ModeForTest == "zoom";
                z.HandleKey(Key.S, Ctrl | Shift);
                z.HandleKey(Key.Escape, NoMods);
                Check("화면 확대: Ctrl+Shift+S도 고르기로, 너무 작게 고르거나 Esc면 그만두고 확대로 돌아간다(끝내지 않는다)", savePick && tooSmall && z.ModeForTest == "zoom" && !z.FinishedForTest, z.ModeForTest);
                bool f1 = z.HandleKey(Key.F1, NoMods) && !z.HintShownForTest;
                z.HandleKey(Key.F1, NoMods);
                Check("화면 확대: F1로 키 안내를 숨기고 다시 보인다", f1 && z.HintShownForTest, null);
                z.RightClick();
                Check("화면 확대: 오른쪽 클릭으로 끝낸다", z.FinishedForTest, null);
            }
            catch (Exception ex)
            {
                Check("화면 확대 창", false, ex.GetType().Name + ": " + ex.Message + " @ " + ex.TargetSite);
            }
            finally
            {
                try { z.Close(); }
                catch (InvalidOperationException) { }
            }

            // 부드럽게 움직이기: 1배에서 처음 배율까지 미끄러지듯
            var g = CaptureZoom.ForTest(sc, new Point(640, 360), "zoom", 3, true);
            double z0 = g.ZoomForTest;
            g.GlideForTest(ZoomMath.Glide / 2);
            double mid = g.ZoomForTest;
            g.GlideForTest(ZoomMath.Glide * 3);
            Check("화면 확대: '부드럽게 움직이기'면 1배에서 3배까지 천천히 커진다", z0 == 1 && mid > 1.5 && mid < 2.5 && g.ZoomForTest == 3 && g.HintTitle() == "화면 확대 · 3배", z0 + " → " + mid.ToString("0.00") + " → " + g.ZoomForTest);
            g.HandleKey(Key.Escape, NoMods);
            Check("화면 확대: Esc로 끝낸다", g.FinishedForTest, null);
            try { g.Close(); }
            catch (InvalidOperationException) { }
        }

        static void ZoomDrawChecks()
        {
            var st = AppSettings.Current;
            BitmapSource copied = null;
            CaptureZoom.CopyHookForTest = delegate (BitmapSource b)
            {
                copied = b;
                return true;
            };
            var moves = new List<Point>();
            CaptureZoom.MoveCursorHookForTest = delegate (Point p) { moves.Add(p); };
            var sc = ZoomScreen(new System.Drawing.Rectangle(0, 0, 1920, 1080), 1.5);
            var z = CaptureZoom.ForTest(sc, new Point(640, 360), "zoom", 2, false);
            try
            {
                // 확대한 채 누르면 그 모습 그대로 그리기로(바로 펜으로 그린다)
                z.PressAt(new Point(640, 360), NoMods, false);
                bool entered = z.ModeForTest == "draw" && z.InkForTest.Busy;
                z.MovedTo(new Point(700, 400), true);
                z.ReleaseAt(new Point(700, 400));
                var pen = z.InkForTest.State.Marks.FirstOrDefault();
                Check("화면에 그리기: 확대 중에 누르면 그 자리에서 그리기로 넘어가 펜으로 그린다(그림 픽셀, 화면에서 굵기 4점)", entered && pen != null && pen.Kind == CapKind.Pen && Math.Abs(pen.Points[0].X - 960) < 1e-6 && Math.Abs(pen.Points[0].Y - 540) < 1e-6 && Math.Abs(pen.Size - 3) < 1e-6 && pen.Rgb == 0xF03E3E,
                    pen == null ? "없음" : pen.Points[0] + " 굵기 " + pen.Size);
                Rect fixedView = z.ViewForTest;
                z.MovedTo(new Point(0, 0), false);
                z.Wheel(120, ModifierKeys.None);
                Check("화면에 그리기: 그리는 동안은 확대한 화면이 움직이지 않는다(휠도 배율을 바꾸지 않는다)", z.ViewForTest == fixedView && z.ZoomForTest == 2, InkR(z.ViewForTest));

                Func<ModifierKeys, bool, CapMark> drag = delegate (ModifierKeys mods, bool tab)
                {
                    z.PressAt(new Point(100, 100), mods, tab);
                    z.MovedTo(new Point(300, 200), true);
                    z.ReleaseAt(new Point(300, 200));
                    return z.InkForTest.State.Marks.Last();
                };
                var line = drag(Shift, false);
                var rect = drag(Ctrl, false);
                var oval = drag(NoMods, true);
                var arrow = drag(Ctrl | Shift, false);
                Check("화면에 그리기: Shift = 곧은 선, Ctrl = 네모, Tab = 동그라미, Ctrl+Shift = 화살표",
                    line.Kind == CapKind.Line && rect.Kind == CapKind.Rect && oval.Kind == CapKind.Oval && arrow.Kind == CapKind.Arrow && Near(rect.Area, 555, 345, 150, 75) && z.InkForTest.Selected == null,
                    line.Kind + " " + rect.Kind + " " + oval.Kind + " " + arrow.Kind + " · " + InkR(rect.Area));

                z.HandleKey(Key.G, NoMods);
                var green = drag(NoMods, false);
                z.HandleKey(Key.Y, Shift);
                var marker = drag(NoMods, false);
                bool hintMarker = z.HintTitle().Contains("형광펜 · 노랑");
                z.HandleKey(Key.P, NoMods);
                var pink = drag(NoMods, false);
                Check("화면에 그리기: 색 키로 펜 색을, Shift+색 키로 그 색의 형광펜을(색 키만 누르면 다시 펜)",
                    green.Kind == CapKind.Pen && green.Rgb == 0x40C057 && marker.Kind == CapKind.Marker && marker.Rgb == 0xFAB005 && Math.Abs(marker.Size - 9) < 1e-6 && pink.Kind == CapKind.Pen && pink.Rgb == 0xE64980 && hintMarker,
                    green.Rgb.ToString("X6") + " " + marker.Kind + ":" + marker.Rgb.ToString("X6") + ":" + marker.Size + " " + pink.Rgb.ToString("X6"));

                z.Wheel(120, Ctrl);
                int w1 = z.WidthForTest;
                z.HandleKey(Key.Up, Ctrl);
                int w2 = z.WidthForTest;
                var thick = drag(NoMods, false);
                for (int i = 0; i < 12; i++) z.HandleKey(Key.Down, Ctrl);
                Check("화면에 그리기: Ctrl+휠·Ctrl+↑↓로 굵기를 바꾼다(가장 가는 데서 멈춘다)", w1 == 3 && w2 == 4 && Math.Abs(thick.Size - 8 / (1280.0 / 960)) < 1e-6 && z.WidthForTest == 0, w1 + " " + w2 + " " + thick.Size);
                z.HandleKey(Key.Up, Ctrl);
                z.HandleKey(Key.Up, Ctrl);

                // 흐리게 칠하기: 지나간 자리의 바둑판(빨강 0·255)이 가운데 값이 된다
                var before = Bgra.From(z.SnapshotForTest());
                z.HandleKey(Key.X, NoMods);
                z.PressAt(new Point(200, 500), NoMods, false);
                z.MovedTo(new Point(400, 500), true);
                z.ReleaseAt(new Point(400, 500));
                var blur = z.InkForTest.State.Marks.Last();
                var after = Bgra.From(z.SnapshotForTest());
                // 창 (300,500) = 그림 (225+..)? 출력 그림은 모니터 크기: 창 좌표 × 1.5
                int ox = 450, oy = 750, oi = (oy * after.W + ox) * 4;
                int r0 = before.P[oi + 2], r1 = after.P[oi + 2];
                z.HandleKey(Key.X, Shift);
                string strong = z.PenForTest;
                Check("화면에 그리기: X는 지나간 자리를 흐리게, Shift+X는 더 세게(얼린 화면 픽셀을 흐린 것으로 칠한다)", blur.Kind == CapKind.Pen && blur.Style == "blur" && (r0 == 0 || r0 == 255) && r1 > 50 && r1 < 205 && strong == "blur2",
                    "빨강 " + r0 + " → " + r1 + " · " + strong);
                z.HandleKey(Key.R, NoMods);

                // 되돌리기 · 모두 지우기 · 번호
                int n = z.InkForTest.State.Marks.Count;
                z.HandleKey(Key.Z, Ctrl);
                bool undone = z.InkForTest.State.Marks.Count == n - 1;
                z.HandleKey(Key.E, NoMods);
                bool cleared = z.InkForTest.State.Marks.Count == 0;
                z.HandleKey(Key.Z, Ctrl);
                Check("화면에 그리기: Ctrl+Z 되돌리기, E 모두 지우기(이것도 되돌린다)", undone && cleared && z.InkForTest.State.Marks.Count == n - 1, n + " → " + z.InkForTest.State.Marks.Count);
                z.HandleKey(Key.E, NoMods);
                z.MovedTo(new Point(320, 180), false);
                z.HandleKey(Key.N, NoMods);
                z.MovedTo(new Point(420, 180), false);
                z.HandleKey(Key.N, NoMods);
                var steps = z.InkForTest.State.Marks.Where(x => x.Kind == CapKind.Step).ToList();
                Check("화면에 그리기: N을 누르면 마우스 자리에 번호 1·2", steps.Count == 2 && steps[0].Number == 1 && steps[1].Number == 2 && Math.Abs(steps[0].X1 - 720) < 1e-6 && Math.Abs(steps[0].Y1 - 405) < 1e-6, steps.Count + "개");

                z.HandleKey(Key.Space, NoMods);
                Check("화면에 그리기: Space로 마우스를 이 모니터 가운데로", moves.Count == 1 && moves[0] == new Point(960, 540), moves.Count > 0 ? moves[0].ToString() : "없음");

                // 그린 것이 복사에 들어간다
                copied = null;
                z.HandleKey(Key.C, Ctrl);
                Check("화면에 그리기: Ctrl+C로 그린 것까지 모니터 크기로 복사한다", copied != null && copied.PixelWidth == 1920 && copied.PixelHeight == 1080, copied == null ? "없음" : copied.PixelWidth + "×" + copied.PixelHeight);

                // 다른 단축키가 이 창으로 온다: 새 캡처 키(Ctrl+Shift+S로 정해 둔 경우)는 '골라서 저장'
                st.CaptureKeys = new Dictionary<string, string> { { "smart", "Ctrl+Shift+S" } };
                z.FromHotkey("smart");
                bool routed = z.ModeForTest == "pick" && z.HintTitle() == "저장할 곳 고르기";
                z.HandleKey(Key.Escape, NoMods);
                st.CaptureKeys = null;
                Check("화면에 그리기: 떠 있는 동안 새 캡처 키는 이 창의 키로 받는다(Ctrl+Shift+S = 골라서 저장)", routed && z.ModeForTest == "draw", z.ModeForTest);

                string text = z.HintText();
                Check("화면에 그리기: 키 안내에 쓰는 법이 다 있다", text.Contains("Shift 곧은 선") && text.Contains("Ctrl 네모") && text.Contains("Tab 동그라미") && text.Contains("Ctrl+Shift 화살표") && text.Contains("Shift+색 형광펜") && text.Contains("X 흐리게") && text.Contains("N 번호")
                    && text.Contains("Ctrl+Z 되돌리기") && text.Contains("E 모두 지우기") && text.Contains("Space 가운데로") && text.Contains("오른쪽 클릭 확대로"), text);

                // 오른쪽 클릭: 확대에서 왔으면 확대로(그린 것은 지운다)
                z.RightClick();
                Check("화면에 그리기: 확대에서 들어왔으면 오른쪽 클릭으로 확대로 돌아간다(그린 것은 지운다)", z.ModeForTest == "zoom" && !z.InkForTest.HasMarks && !z.FinishedForTest, z.ModeForTest);
                z.PressAt(new Point(640, 360), NoMods, false);
                z.ReleaseAt(new Point(640, 360));
                z.FromHotkey("draw");
                z.FromHotkey("draw");
                Check("화면에 그리기: 떠 있을 때 그리기 단축키를 다시 누르면 끝낸다(그린 것이 있으면 두 번)", z.FinishedForTest, null);
            }
            catch (Exception ex)
            {
                Check("화면에 그리기 창", false, ex.GetType().Name + ": " + ex.Message + " @ " + ex.TargetSite);
            }
            finally
            {
                try { z.Close(); }
                catch (InvalidOperationException) { }
            }

            // 바로 그리기(단축키): 1배, 125% 모니터가 왼쪽 위(음수 좌표)에 있을 때
            var left = ZoomScreen(new System.Drawing.Rectangle(-1920, -200, 1920, 1080), 1.25);
            var d = CaptureZoom.ForTest(left, new Point(100, 100), "draw", 2, false);
            try
            {
                moves.Clear();
                d.PressAt(new Point(100, 100), NoMods, false);
                d.ReleaseAt(new Point(100, 100));
                var dot = d.InkForTest.State.Marks.FirstOrDefault();
                d.HandleKey(Key.Space, NoMods);
                bool zoomKey = false;
                Check("화면에 그리기: 단축키로 바로 들어오면 1배 그대로, 125%·음수 좌표 모니터에서도 자리가 맞는다", d.ModeForTest == "draw" && d.ZoomForTest == 1 && Near(d.ViewForTest, 0, 0, 1920, 1080) && dot != null && Math.Abs(dot.Points[0].X - 125) < 1e-6 && Math.Abs(dot.Points[0].Y - 125) < 1e-6 && moves.Count == 1 && moves[0] == new Point(-960, 340) && !zoomKey && d.HintText().Contains("오른쪽 클릭 끝내기"),
                    (dot == null ? "없음" : dot.Points[0].ToString()) + " · " + (moves.Count > 0 ? moves[0].ToString() : "없음"));
                d.RightClick();
                Check("화면에 그리기: 바로 들어왔으면 오른쪽 클릭으로 끝낸다", d.FinishedForTest, null);
            }
            catch (Exception ex)
            {
                Check("바로 그리기", false, ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                try { d.Close(); }
                catch (InvalidOperationException) { }
                CaptureZoom.MoveCursorHookForTest = null;
                CaptureZoom.CopyHookForTest = null;
            }
        }

        static void ZoomSettingChecks()
        {
            var st = AppSettings.Current;
            var fresh = new AppSettings();
            Check("설정: 처음 값은 2배 · 부드럽게 움직이기 켬 · 부드러운 그림 켬", fresh.CaptureZoomStart == 2 && fresh.CaptureZoomSmooth && fresh.CaptureZoomSoft, null);
            var js = new System.Web.Script.Serialization.JavaScriptSerializer();
            var old = js.Deserialize<AppSettings>("{\"CaptureKeys\":{\"smart\":\"Ctrl+Shift+X\"},\"CaptureAfter\":\"copy\"}");
            st.CaptureKeys = old.CaptureKeys;
            bool oldKeys = CaptureKeys.TextOf("smart") == "Ctrl+Shift+X" && CaptureKeys.TextOf("zoom") == "Ctrl+Alt+Z" && CaptureKeys.TextOf("draw") == "Ctrl+Alt+D";
            Check("설정: 예전 설정 파일(Ctrl+Shift+X 저장)은 그 키 그대로 두고, 새 화면 확대·그리기 키만 처음 값으로 붙는다", old.CaptureZoomStart == 2 && old.CaptureZoomSmooth && old.CaptureAfter == "copy" && oldKeys,
                CaptureKeys.TextOf("smart") + " · " + CaptureKeys.TextOf("zoom") + " · " + CaptureKeys.TextOf("draw"));
            st.CaptureKeys = new Dictionary<string, string> { { "smart", "Ctrl+Shift+X" }, { "area", "Ctrl+Alt+Z" } };
            bool taken = CaptureKeys.TextOf("area") == "Ctrl+Alt+Z" && CaptureKeys.TextOf("zoom") == "" && CaptureKeys.TextOf("draw") == "Ctrl+Alt+D";
            string moved;
            var offMap = CaptureKeys.With("zoom", "", out moved);
            st.CaptureKeys = offMap;
            bool stayOff = CaptureKeys.TextOf("zoom") == "" && offMap.ContainsKey("zoom") && CaptureKeys.TextOf("draw") == "Ctrl+Alt+D";
            Check("설정: 다른 방식에 정해 둔 키가 먼저이고(처음 키는 붙지 않는다), 끈 화면 확대는 꺼진 채로 남는다", taken && stayOff, CaptureKeys.TextOf("area") + " / " + CaptureKeys.TextOf("zoom"));
            st.CaptureKeys = null;
            var round = js.Deserialize<AppSettings>(js.Serialize(new AppSettings { CaptureZoomStart = 1.75, CaptureZoomSmooth = false, CaptureZoomSoft = false }));
            Check("설정: 처음 배율·두 스위치를 저장하고 읽는다", round.CaptureZoomStart == 1.75 && !round.CaptureZoomSmooth && !round.CaptureZoomSoft, round.CaptureZoomStart.ToString());

            SettingsWindow.Demo = true;
            SettingsWindow.DemoState = "";
            var w = new SettingsWindow("capture");
            try
            {
                Check("설정 창: 단축키 칸에 화면 확대 Ctrl + Alt + Z · 화면에 그리기 Ctrl + Alt + D", w.CaptureKeyTextForTest("zoom") == "Ctrl + Alt + Z" && w.CaptureKeyTextForTest("draw") == "Ctrl + Alt + D" && w.CaptureKeyTextForTest("smart") == CaptureKeys.Pretty(CaptureKeys.DefaultSmart),
                    w.CaptureKeyTextForTest("zoom") + " · " + w.CaptureKeyTextForTest("draw"));
            }
            finally
            {
                SettingsWindow.Demo = false;
                w.Close();
            }
            Check("메뉴·알림 영역: 시작 방식에 화면 확대·화면에 그리기", CaptureUi.LabelOf("zoom") == "화면 확대" && CaptureUi.LabelOf("draw") == "화면에 그리기" && CaptureKeys.Modes.SequenceEqual(CaptureUi.StartIds) && CaptureUi.StartLabels.Length == CaptureUi.StartIds.Length, null);
        }

        /// 바꿈 창이 앞에 있을 때 그 창이 쓰는 조합의 전역 단축키는 그 창의 일로(캡처·확대를 켜지 않는다)
        static void HotkeyTakerChecks()
        {
            var st = AppSettings.Current;
            var fired = new List<string>();
            CaptureKeys.StartHookForTest = delegate (string mode) { fired.Add(mode); };
            st.CaptureFolder = P("draw_saved");
            st.CaptureKeys = new Dictionary<string, string> { { "smart", "Ctrl+Shift+S" }, { "zoom", "Ctrl+Shift+Z" }, { "draw", "Ctrl+Shift+D" } };
            var ed = CaptureEditor.ForTest(new CaptureResult { Image = PinPattern(300, 200), Region = new Box(0, 0, 300, 200), Title = "시험", Time = new DateTime(2026, 12, 2, 10, 0, 0), Mode = "smart", Scale = 1 });
            try
            {
                CaptureKeys.ActiveForTest = delegate { return ed; };
                CaptureKeys.Fire("smart");
                bool saved = ed.LastSavedForTest != null && File.Exists(ed.LastSavedForTest);
                CaptureKeys.Fire("zoom");
                bool redoTaken = fired.Count == 0;
                CaptureKeys.Fire("draw");
                Check("결과 창이 앞에 있으면 Ctrl+Shift+S는 그 창의 '바로 저장', Ctrl+Shift+Z는 '다시'(캡처·확대를 켜지 않는다). 결과 창이 안 쓰는 Ctrl+Shift+D는 그대로 그리기",
                    saved && redoTaken && fired.Count == 1 && fired[0] == "draw", string.Join(",", fired) + " · 저장 " + saved);
                // 설정에서 키를 바꿔도 같은 원칙: 결과 창의 Ctrl+Shift+Y(다시)로 바꾸면 그 창이 받고, 결과 창이 안 쓰는 Ctrl+Alt+F9는 그대로
                fired.Clear();
                st.CaptureKeys = new Dictionary<string, string> { { "smart", "Ctrl+Alt+F9" }, { "zoom", "Ctrl+Shift+Y" }, { "draw", "" } };
                CaptureKeys.Fire("zoom");
                CaptureKeys.Fire("smart");
                Check("단축키를 다른 키로 바꿔도 앞의 바꿈 창이 쓰는 조합이면 그 창이 받는다", fired.Count == 1 && fired[0] == "smart", string.Join(",", fired));
            }
            finally
            {
                ed.Close();
            }

            // 고정한 그림이 앞에 있을 때: Ctrl+Shift+S = 그 그림 저장, Ctrl+Shift+D는 그대로
            fired.Clear();
            st.CaptureKeys = new Dictionary<string, string> { { "smart", "Ctrl+Shift+S" }, { "zoom", "Ctrl+Shift+Z" }, { "draw", "Ctrl+Shift+D" } };
            CapturePin.ScreenForTest = new Rect(-21000, -21000, 4000, 4000);
            var p = CapturePin.ForTest(PinPattern(200, 100), new DateTime(2026, 12, 2, 10, 1, 0), "", new Rect(-20000, -20000, 200, 100), 1);
            try
            {
                p.Show();
                PumpUi(80);
                CaptureKeys.ActiveForTest = delegate { return p; };
                CaptureKeys.Fire("smart");
                CaptureKeys.Fire("draw");
                CaptureKeys.ActiveForTest = delegate { return null; };
                CaptureKeys.Fire("zoom");
                Check("고정한 그림이 앞에 있으면 Ctrl+Shift+S는 그 그림 저장, 쓰지 않는 조합·바꿈 창이 앞에 없을 때는 그대로 캡처·확대", p.LastSavedForTest != null && fired.Count == 2 && fired[0] == "draw" && fired[1] == "zoom", string.Join(",", fired));
            }
            finally
            {
                CaptureKeys.ActiveForTest = null;
                CapturePin.CloseAll();
                CapturePin.ScreenForTest = null;
            }
            Check("영상 편집·사진 손질도 겹치는 단축키를 받는 창이다", typeof(IHotkeyTaker).IsAssignableFrom(typeof(VideoEditor)) && typeof(IHotkeyTaker).IsAssignableFrom(typeof(PhotoEditor)) && typeof(IHotkeyTaker).IsAssignableFrom(typeof(CaptureEditor)), null);

            // 저절로 붙은 처음 키가 선점돼 못 걸렸으면 알림 없이 설정 줄 아래 경고만(직접 고른 키는 알림)
            st.CaptureKeys = new Dictionary<string, string> { { "smart", "Ctrl+Shift+S" } };
            var failedNow = new Dictionary<string, string> { { "smart", "Ctrl+Shift+S" }, { "zoom", "Ctrl+Shift+Z" }, { "draw", "Ctrl+Shift+D" } };
            var tell = CaptureKeys.ToTell(failedNow);
            st.CaptureKeys = new Dictionary<string, string> { { "smart", "Ctrl+Shift+S" }, { "zoom", "Ctrl+Shift+Z" } };
            var tell2 = CaptureKeys.ToTell(failedNow);
            Check("못 건 키 알림: 저절로 붙은 화면 확대·그리기 키는 알리지 않고, 설정에 있는 키만 알린다", tell.Count == 1 && tell[0].Key == "smart" && tell2.Count == 2 && !CaptureKeys.Chosen("draw") && CaptureKeys.Chosen("zoom"),
                string.Join(",", tell.Select(x => x.Key)) + " / " + string.Join(",", tell2.Select(x => x.Key)));
            st.CaptureKeys = null;
        }

        /// 화면 확대·그리기 검토 반영: 그린 것을 지키는 끝내기, 다시, 포커스, 실패해도 꺼지지 않기
        static void ZoomReviewChecks()
        {
            var st = AppSettings.Current;
            st.CaptureKeys = new Dictionary<string, string> { { "smart", "Ctrl+Shift+S" }, { "zoom", "Ctrl+Shift+Z" }, { "draw", "Ctrl+Shift+D" } };
            var sc = ZoomScreen(new System.Drawing.Rectangle(0, 0, 1920, 1080), 1.5);
            var z = CaptureZoom.ForTest(sc, new Point(640, 360), "zoom", 2, false);
            try
            {
                z.PressAt(new Point(100, 100), NoMods, false);
                z.MovedTo(new Point(200, 150), true);
                z.ReleaseAt(new Point(200, 150));
                z.PressAt(new Point(300, 100), NoMods, false);
                z.MovedTo(new Point(400, 150), true);
                z.ReleaseAt(new Point(400, 150));
                z.HandleKey(Key.Z, Ctrl);
                bool undone = z.InkForTest.State.Marks.Count == 1;
                // 그리기 중 확대 키(Ctrl+Shift+Z)는 '다시'
                z.FromHotkey("zoom");
                bool redone = z.InkForTest.State.Marks.Count == 2 && !z.FinishedForTest && z.ModeForTest == "draw";
                z.HandleKey(Key.Z, Ctrl);
                z.HandleKey(Key.Y, Ctrl);
                Check("화면에 그리기: Ctrl+Shift+Z(확대 키)·Ctrl+Y는 '다시', 그린 것이 사라지지 않는다", undone && redone && z.InkForTest.State.Marks.Count == 2, z.InkForTest.State.Marks.Count + "개");
                // 같은 그리기 키: 그린 것이 있으면 한 번은 알리기만, 두 번째에 끝낸다
                z.FromHotkey("draw");
                bool warned = !z.FinishedForTest && z.TagForTest.StartsWith("그린 것이 있어요", StringComparison.Ordinal);
                z.FromHotkey("draw");
                Check("화면에 그리기: 그린 것이 있으면 그리기 키 한 번은 '한 번 더 누르면 끝나요'만, 두 번째에 끝낸다", warned && z.FinishedForTest, z.TagForTest);
            }
            catch (Exception ex)
            {
                Check("그리기 단축키", false, ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                try { z.Close(); }
                catch (InvalidOperationException) { }
            }
            var e = CaptureZoom.ForTest(sc, new Point(640, 360), "draw", 2, false);
            e.FromHotkey("draw");
            Check("화면에 그리기: 그린 것이 없으면 그리기 키로 바로 끝낸다", e.FinishedForTest, null);
            try { e.Close(); }
            catch (InvalidOperationException) { }

            // 포커스를 못 얻었을 때: 한 번 더 앞으로, 그래도 안 되면 한 번 눌러 달라고
            var f = CaptureZoom.ForTest(sc, new Point(640, 360), "zoom", 2, false);
            try
            {
                f.CheckFocus(true, true);
                bool quiet = f.TagForTest == "";
                f.CheckFocus(false, true);
                Check("화면 확대: 포커스를 못 얻으면 '화면을 한 번 눌러 주세요'를 알린다", quiet && f.TagForTest.StartsWith("화면을 한 번 눌러 주세요", StringComparison.Ordinal), f.TagForTest);

                // 그림 만들기·흐리게 계산·화면 그리기가 실패해도 바꿈이 꺼지지 않는다
                CaptureZoom.FailForTest = true;
                f.OutputForTest("copy");
                string copyTag = f.TagForTest;
                var blurred = f.BlurredForTest("blur");
                string blurTag = f.TagForTest;
                f.PaintForTest();
                CaptureZoom.FailForTest = false;
                PumpUi(80);
                Check("화면 확대: 복사·흐리게·그리기가 실패해도 예외가 밖으로 나가지 않고 알린다(그리기 실패는 창을 끝낸다)",
                    copyTag.StartsWith("복사하지 못했어요", StringComparison.Ordinal) && blurred == null && blurTag.StartsWith("흐리게 칠하지 못해서", StringComparison.Ordinal) && f.PaintFailedForTest && f.FinishedForTest,
                    copyTag + " / " + blurTag);
            }
            catch (Exception ex)
            {
                Check("화면 확대 실패 처리", false, ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                CaptureZoom.FailForTest = false;
                try { f.Close(); }
                catch (InvalidOperationException) { }
            }
            Check("메뉴에서 연 확대: 캡처·녹화 준비 중이 아니면 연다(220ms 뒤에도 다시 확인)", !CaptureUi.ZoomBlocked() && !CaptureZoom.Active, null);

            // 처음 키(Ctrl+Alt+Z)로 그리기 중 확대 키를 누르면: 되돌리기로 받지 않고(Alt가 섞인 조합) 끝낼지 한 번 묻는다
            st.CaptureKeys = null;
            var dz = CaptureZoom.ForTest(sc, new Point(640, 360), "draw", 2, false);
            try
            {
                dz.PressAt(new Point(100, 100), NoMods, false);
                dz.MovedTo(new Point(200, 200), true);
                dz.ReleaseAt(new Point(200, 200));
                dz.FromHotkey("zoom");
                bool kept = !dz.FinishedForTest && dz.InkForTest.State.Marks.Count == 1 && dz.TagForTest.StartsWith("그린 것이 있어요", StringComparison.Ordinal);
                bool altKey = !dz.HandleKey(Key.Z, Ctrl | Alt) && dz.InkForTest.State.Marks.Count == 1;
                Check("화면에 그리기: 처음 키 Ctrl+Alt+Z(확대)를 누르면 그린 것을 되돌리지 않고 끝낼지 한 번 묻는다", kept && altKey, dz.TagForTest);
                // 이 창이 쓰지 않는 새 캡처 키(Ctrl+Alt+S)는 맡지 않는다 → 평소대로 캡처(확대·그린 화면이 얼려진 채 골라 찍는다)
                st.CaptureKeys = new Dictionary<string, string> { { "smart", "Ctrl+Alt+S" } };
                bool passOn = !dz.FromHotkey("smart") && dz.ModeForTest == "draw" && !dz.FinishedForTest;
                st.CaptureKeys = null;
                Check("화면에 그리기: 창이 쓰지 않는 새 캡처 키는 넘겨서 평소대로 찍게 한다", passOn, dz.ModeForTest);
            }
            finally
            {
                try { dz.Close(); }
                catch (InvalidOperationException) { }
            }
        }

        static void DrawPictures()
        {
            DrawPicture("draw_pin_tools.png", delegate { return CapturePin.Preview("tools"); });
            DrawPicture("draw_zoom.png", delegate { return CaptureZoom.Preview("zoom"); });
            DrawPicture("draw_draw.png", delegate { return CaptureZoom.Preview("draw"); });
            DrawPicture("draw_pin_text.png", delegate { return CapturePin.Preview("text"); });
            DrawPicture("draw_draw_text.png", delegate { return CaptureZoom.Preview("text"); });
            // 설정의 '화면 캡처' 쪽(단축키 · 화면 확대·그리기 카드), 스크롤 없이 끝까지
            AppSettings.Current.CaptureKeys = null;
            string path = P("draw_settings.png");
            try
            {
                if (File.Exists(path)) File.Delete(path);
                SettingsWindow.Demo = true;
                SettingsWindow.DemoState = "";
                var sw = new SettingsWindow("capture");
                Cli.SnapDetached(sw, sw.DetachForPreview(), path, sw.Width - 16);
                Check("창 그림 draw_settings.png", new FileInfo(path).Length > 4000, null);
            }
            catch (Exception ex)
            {
                Check("창 그림 draw_settings.png", false, ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                SettingsWindow.Demo = false;
            }
        }
    }
}
