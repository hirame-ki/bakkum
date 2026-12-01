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
            try
            {
                InkChecks();
                PinBarPlaceChecks();
                PinMarkChecks();
                DrawPictures();
            }
            finally
            {
                st.CaptureFolder = folder0;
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

        static void DrawPictures()
        {
            DrawPicture("draw_pin_tools.png", delegate { return CapturePin.Preview("tools"); });
        }
    }
}
