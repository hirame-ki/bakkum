// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 그림 위에 표시를 그리는 가벼운 부품: 끌기 → 표시 만들기, 손잡이로 크기 바꾸기·옮기기, 번호 매기기, 되돌리기.
// 화면에 고정한 그림(CapturePin)과 화면에 그리기(CaptureZoom)가 같이 쓴다. 창을 모르므로 창 없이 시험한다.
// 자리는 모두 그림 픽셀이고, 그리기는 결과 창과 같은 CapPaint를 쓴다(화면과 복사·저장한 그림이 같다).
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Bakkum
{
    sealed class CapInk
    {
        const int MostUndo = 100;

        public CapState State = new CapState();
        readonly List<CapState> undo = new List<CapState>();
        readonly List<CapState> redo = new List<CapState>();
        /// 그림 크기(그림 픽셀). 그리는 것은 이 안을 벗어나지 않는다.
        public int ImgW, ImgH;
        /// "" 도구 없음 · rect · oval · arrow · line · pen · marker · step · blur(지나간 자리를 흐리게 칠하는 펜)
        public string Tool = "";
        public uint Rgb = CaptureEditor.Palette[0];
        /// 새 표시의 굵기·번호 지름(그림 픽셀)
        public double Size = 4;
        /// 흐리게 칠하는 펜의 세기: blur(보통) · blur2(세게)
        public string BlurStyle = "blur";
        /// 있는 표시를 눌러 고르고 옮기기(고정한 그림). 화면에 그리기는 끄고 쓴다(늘 새로 그린다).
        public bool Editable = true;
        public CapMark Selected;
        public CapMark Drawing;
        public int StepNext = 1;

        enum Drag { None, Draw, Move, Handle }
        Drag drag;
        int handle;
        Point start;
        double tol;
        bool moved, added;
        CapMark orig;
        CapState before;

        public CapInk(int w, int h)
        {
            ImgW = w;
            ImgH = h;
        }

        public bool Busy
        {
            get { return drag != Drag.None; }
        }

        public int UndoCount
        {
            get { return undo.Count; }
        }

        public int RedoCount
        {
            get { return redo.Count; }
        }

        public bool HasMarks
        {
            get { return State.Marks.Count > 0; }
        }

        /// 도구 이름 → 표시 종류
        internal static CapKind KindOf(string tool)
        {
            switch (tool)
            {
                case "oval": return CapKind.Oval;
                case "arrow": return CapKind.Arrow;
                case "line": return CapKind.Line;
                case "pen":
                case "blur": return CapKind.Pen;
                case "marker": return CapKind.Marker;
                case "step": return CapKind.Step;
                case "text": return CapKind.Text;
                default: return CapKind.Rect;
            }
        }

        /// 흐리게 칠한 펜 자국인지(펜 표시 + Style blur·blur2)
        internal static bool IsBlurPen(CapMark m)
        {
            return m.Kind == CapKind.Pen && (m.Style == "blur" || m.Style == "blur2");
        }

        CapMark NewMark(Point p)
        {
            var m = new CapMark { Kind = KindOf(Tool), X1 = p.X, Y1 = p.Y, X2 = p.X, Y2 = p.Y, Rgb = Rgb, Size = Size };
            if (m.Kind == CapKind.Pen || m.Kind == CapKind.Marker) m.Points = new List<Point> { p };
            if (Tool == "blur") m.Style = BlurStyle;
            if (m.Kind == CapKind.Step) m.Number = StepNext;
            return m;
        }

        /// 위에 그린 것부터 p를 잡는 표시(tol은 그림 픽셀)
        public CapMark MarkAt(Point p, double tolerance)
        {
            for (int i = State.Marks.Count - 1; i >= 0; i--)
            {
                if (State.Marks[i].Hit(p, tolerance)) return State.Marks[i];
            }
            return null;
        }

        /// 고른 표시의 손잡이 번호(없으면 -1)
        public int HandleAt(Point p, double tolerance)
        {
            if (Selected == null) return -1;
            var hs = CaptureEditor.Handles(Selected);
            for (int i = hs.Count - 1; i >= 0; i--)
            {
                if (Math.Abs(p.X - hs[i].X) <= tolerance && Math.Abs(p.Y - hs[i].Y) <= tolerance) return i;
            }
            return -1;
        }

        Point ClampIn(Point p)
        {
            return new Point(Math.Max(0, Math.Min(ImgW, p.X)), Math.Max(0, Math.Min(ImgH, p.Y)));
        }

        // ── 누르기 · 끌기 · 떼기 ──

        /// p(그림 픽셀)를 눌렀다. tolerance: 화면 8점쯤을 그림 픽셀로 바꾼 것(손잡이·표시를 잡는 너비).
        public void Press(Point p, double tolerance)
        {
            if (drag != Drag.None) return;
            start = p;
            tol = Math.Max(0.5, tolerance);
            moved = false;
            added = false;
            int h = HandleAt(p, tol);
            if (h >= 0)
            {
                drag = Drag.Handle;
                handle = h;
                BeginEdit(Selected);
                return;
            }
            if (Editable)
            {
                var m = MarkAt(p, tol);
                if (m != null)
                {
                    Selected = m;
                    drag = Drag.Move;
                    BeginEdit(m);
                    return;
                }
            }
            // 글자는 끌어서 그리지 않는다(NewText → BeginWrite로 쓴다)
            if (Tool == "" || Tool == "text") return;
            if (Tool == "step")
            {
                // 번호는 누르는 곳에 바로 찍고, 끌면 그대로 옮긴다
                var m = NewMark(ClampIn(p));
                before = State.Copy();
                State.Marks.Add(m);
                StepNext = m.Number + 1;
                added = true;
                Selected = Editable ? m : null;
                orig = m.Copy();
                drag = Drag.Move;
                Moving = m;
                return;
            }
            Selected = null;
            Drawing = NewMark(ClampIn(p));
            drag = Drag.Draw;
        }

        /// 옮기는 중인 표시(번호를 찍자마자 끌 때는 고르지 않아도 옮긴다)
        CapMark Moving;

        void BeginEdit(CapMark m)
        {
            before = State.Copy();
            orig = m.Copy();
            Moving = m;
        }

        /// 누른 채 p(그림 픽셀)까지 끌었다. shift: 화살표·선은 15도씩, 네모·동그라미는 정사각형·정원.
        public void DragTo(Point p, bool shift)
        {
            if (drag == Drag.None) return;
            if (!moved && (p - start).Length < tol * 0.25) return;
            moved = true;
            switch (drag)
            {
                case Drag.Draw:
                    Drawing1(p, shift);
                    break;
                case Drag.Move:
                    {
                        Restore(Moving, orig);
                        // 표시가 그림 밖으로 다 나가지 않게 옮기는 길이를 줄인다
                        Rect b = orig.Bounds;
                        double dx = p.X - start.X, dy = p.Y - start.Y;
                        if (!b.IsEmpty)
                        {
                            dx = Math.Max(-b.Right + 4, Math.Min(ImgW - 4 - b.Left, dx));
                            dy = Math.Max(-b.Bottom + 4, Math.Min(ImgH - 4 - b.Top, dy));
                        }
                        Moving.Offset(dx, dy);
                        break;
                    }
                case Drag.Handle:
                    {
                        Restore(Selected, orig);
                        Point q = ClampIn(p);
                        if (Selected.TwoPoint)
                        {
                            Point fixedEnd = handle == 0 ? new Point(orig.X2, orig.Y2) : new Point(orig.X1, orig.Y1);
                            if (shift) q = ClampIn(CaptureEditor.SnapAngle(fixedEnd, q, 15));
                            if (handle == 0)
                            {
                                Selected.X1 = q.X;
                                Selected.Y1 = q.Y;
                            }
                            else
                            {
                                Selected.X2 = q.X;
                                Selected.Y2 = q.Y;
                            }
                        }
                        else
                        {
                            Rect r = CaptureEditor.ResizeRect(orig.Area, handle, q);
                            Selected.X1 = r.Left;
                            Selected.Y1 = r.Top;
                            Selected.X2 = r.Right;
                            Selected.Y2 = r.Bottom;
                        }
                        break;
                    }
            }
        }

        void Drawing1(Point p, bool shift)
        {
            var m = Drawing;
            if (m.Kind == CapKind.Pen || m.Kind == CapKind.Marker)
            {
                p = ClampIn(p);
                if ((p - m.Points[m.Points.Count - 1]).Length >= tol * 0.18) m.Points.Add(p);
                return;
            }
            var a = new Point(m.X1, m.Y1);
            if (shift)
            {
                if (m.TwoPoint) p = CaptureEditor.SnapAngle(a, p, 15);
                else
                {
                    double dx = p.X - a.X, dy = p.Y - a.Y, s = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    p = new Point(a.X + (dx < 0 ? -s : s), a.Y + (dy < 0 ? -s : s));
                }
            }
            p = ClampIn(p);
            m.X2 = p.X;
            m.Y2 = p.Y;
        }

        static void Restore(CapMark m, CapMark from)
        {
            m.X1 = from.X1;
            m.Y1 = from.Y1;
            m.X2 = from.X2;
            m.Y2 = from.Y2;
            if (from.Points != null) m.Points = new List<Point>(from.Points);
        }

        /// 마우스를 뗐다. 표시가 늘거나 바뀌었으면 true(되돌리기에 남는다).
        public bool Release(Point p)
        {
            var d = drag;
            drag = Drag.None;
            bool changed = false;
            if (d == Drag.Draw)
            {
                var m = Drawing;
                Drawing = null;
                if (m != null && BigEnough(m))
                {
                    Push(State.Copy());
                    m.Normalize();
                    State.Marks.Add(m);
                    Selected = Editable ? m : null;
                    changed = true;
                }
                else if (!moved && Editable) Selected = MarkAt(p, tol);
            }
            else if (d == Drag.Move || d == Drag.Handle)
            {
                if (Moving != null) Moving.Normalize();
                if ((moved || added) && before != null)
                {
                    Push(before);
                    changed = true;
                }
            }
            before = null;
            orig = null;
            Moving = null;
            return changed;
        }

        /// 끌던 것을 없던 일로(Esc·마우스를 놓침)
        public void Cancel()
        {
            var d = drag;
            drag = Drag.None;
            if ((d == Drag.Move || d == Drag.Handle) && before != null)
            {
                State = before;
                Selected = null;
                // 찍자마자 끌던 번호를 그만두면 그 번호도 없던 일(다음 번호가 건너뛰지 않게)
                StepNext = CapPaint.NextNumber(State.Marks);
            }
            Drawing = null;
            before = null;
            orig = null;
            Moving = null;
        }

        /// 그리다 만 것처럼 작은 것은 버린다(화면 기준: 선 6점, 네모 4점)
        bool BigEnough(CapMark m)
        {
            if (m.Kind == CapKind.Pen || m.Kind == CapKind.Marker) return m.Points != null && m.Points.Count > 0;
            if (m.TwoPoint) return m.Length >= tol * 0.75;
            Rect r = m.Area;
            return r.Width >= tol * 0.5 && r.Height >= tol * 0.5;
        }

        // ── 되돌리기 · 바꾸기 ──

        /// 바꾸기 전 모습을 되돌리기에 쌓는다. 새로 바꾸면 '다시'는 비운다.
        void Push(CapState s)
        {
            undo.Add(s);
            if (undo.Count > MostUndo) undo.RemoveAt(0);
            redo.Clear();
        }

        public bool Undo()
        {
            if (drag != Drag.None) Cancel();
            if (undo.Count == 0) return false;
            redo.Add(State);
            State = undo[undo.Count - 1];
            undo.RemoveAt(undo.Count - 1);
            Selected = null;
            StepNext = CapPaint.NextNumber(State.Marks);
            return true;
        }

        /// 되돌린 것을 다시(Ctrl+Shift+Z · Ctrl+Y)
        public bool Redo()
        {
            if (drag != Drag.None) Cancel();
            if (redo.Count == 0) return false;
            undo.Add(State);
            State = redo[redo.Count - 1];
            redo.RemoveAt(redo.Count - 1);
            Selected = null;
            StepNext = CapPaint.NextNumber(State.Marks);
            return true;
        }

        /// 표시를 모두 지운다(되돌릴 수 있다). 번호는 1부터 다시.
        public bool Clear()
        {
            if (drag != Drag.None) Cancel();
            StepNext = 1;
            Selected = null;
            if (State.Marks.Count == 0) return false;
            Push(State.Copy());
            State.Marks.Clear();
            return true;
        }

        /// 고른 표시를 지운다
        public bool DeleteSelected()
        {
            if (Selected == null || drag != Drag.None) return false;
            int i = State.Marks.IndexOf(Selected);
            Selected = null;
            if (i < 0) return false;
            Push(State.Copy());
            State.Marks.RemoveAt(i);
            return true;
        }

        /// 고른 표시를 바꾼다(색·크기). 되돌릴 수 있다. 고른 것이 없으면 false.
        public bool ChangeSelected(Action<CapMark> change)
        {
            if (Selected == null || drag != Drag.None) return false;
            int i = State.Marks.IndexOf(Selected);
            if (i < 0) return false;
            var copy = State.Copy();
            change(Selected);
            Push(copy);
            return true;
        }

        // ── 글자 ──

        /// 글자 크기 다섯 단계(100% 화면 기준). 결과 창의 TextSizes와 같다.
        internal static readonly double[] TextSizes = { 12, 16, 20, 28, 40 };

        /// 쓰는 중인 글자 표시(새 글이면 아직 State에 없다). 그리는 동안은 글자 칸이 대신 보여 준다.
        public CapMark Writing;
        bool writingNew;
        CapMark writingOrig;
        CapState writingBefore;

        public bool IsWriting
        {
            get { return Writing != null; }
        }

        /// 새 글자 표시: 누른 곳 p(그림 픽셀)가 첫 줄 가운데 왼쪽이 되게(결과 창과 같다). 색은 지금 색.
        public CapMark NewText(Point p, double size)
        {
            p = ClampIn(p);
            var m = new CapMark { Kind = CapKind.Text, X1 = p.X, Y1 = p.Y, X2 = p.X, Y2 = p.Y, Rgb = Rgb, Size = size, Style = "plain", Bold = true };
            double px, py;
            CapPaint.Pads(m, out px, out py);
            var box = CapPaint.TextBox(m);
            // 칸이 그림 밖으로 나가지 않게: 위·왼쪽은 0부터, 오른쪽·아래 끝에서는 한 글자 너비·한 줄 높이만큼은 안쪽에
            double x = Math.Min(p.X - px, ImgW - size - px * 2), y = Math.Min(p.Y - box.Height / 2, ImgH - box.Height);
            m.X1 = m.X2 = Math.Max(0, x);
            m.Y1 = m.Y2 = Math.Max(0, y);
            return m;
        }

        /// 글 쓰기를 시작한다(isNew: NewText로 만든 새 글, 아니면 있던 글자 표시를 고친다)
        public void BeginWrite(CapMark m, bool isNew)
        {
            if (drag != Drag.None) Cancel();
            Writing = m;
            writingNew = isNew;
            writingOrig = m.Copy();
            writingBefore = isNew ? null : State.Copy();
            Selected = isNew ? null : m;
        }

        /// 다 쓴 글을 받는다. keep=false(Esc)면 쓰던 것만 버린다(있던 글은 그대로).
        /// 새 글: 빈 글이면 버림. 있던 글: 빈 글이면 지우고, 바뀌었으면 바꾼다. 늘거나 바뀌면 되돌리기 한 걸음이고 true.
        public bool EndWrite(string text, bool keep)
        {
            var m = Writing;
            if (m == null) return false;
            Writing = null;
            var before = writingBefore;
            var orig = writingOrig;
            writingBefore = null;
            writingOrig = null;
            string s = (text ?? "").Replace("\r\n", "\n").TrimEnd();
            bool changed = false;
            if (writingNew)
            {
                if (keep && s.Trim().Length > 0)
                {
                    Push(State.Copy());
                    m.Text = s;
                    State.Marks.Add(m);
                    Selected = Editable ? m : null;
                    changed = true;
                }
                return changed;
            }
            if (!State.Marks.Contains(m)) return false;
            if (!keep)
            {
                // 쓰는 동안 바꾼 색·크기도 되돌린다
                m.Rgb = orig.Rgb;
                m.Size = orig.Size;
                return false;
            }
            if (s.Trim().Length == 0)
            {
                State.Marks.Remove(m);
                Selected = null;
                Push(before);
                return true;
            }
            if (s != orig.Text || m.Rgb != orig.Rgb || m.Size != orig.Size)
            {
                m.Text = s;
                Push(before);
                changed = true;
            }
            Selected = Editable ? m : null;
            return changed;
        }

        /// 글자 칸에 쓰는 동안 이 부품이 남기는 글이 결과 창과 같은 모양이 되게 칸의 꼴을 맞춘다.
        /// k: 그림 한 픽셀이 화면 몇 점인지(칸은 그림 픽셀로 놓고 그림과 같은 배율로 키워 얹는다).
        internal static void StyleText(TextBox tb, CapMark m, double k)
        {
            double px, py;
            CapPaint.Pads(m, out px, out py);
            Color c = CapPaint.ColorOf(m.Rgb);
            bool box = m.Style == "box";
            bool light = CapPaint.IsLight(m.Rgb);
            Brush ink = box ? (light ? Theme.Frozen(Theme.Hex(0x22252F)) : Brushes.White) : CapPaint.BrushOf(c);
            k = Math.Max(0.01, k);
            tb.FontSize = Math.Max(4, m.Size);
            tb.FontWeight = m.Bold ? FontWeights.Bold : FontWeights.Normal;
            tb.Foreground = ink;
            tb.CaretBrush = ink;
            tb.Background = box ? CapPaint.BrushOf(c) : Theme.Frozen(Color.FromArgb(0xC8, 255, 255, 255));
            tb.BorderThickness = new Thickness(Math.Max(1, 1.5 / k));
            tb.Padding = new Thickness(Math.Max(0, px - 2), Math.Max(0, py - 1), Math.Max(0, px - 2), Math.Max(0, py - 1));
            tb.MinWidth = Math.Max(m.Size * 2, 24 / k);
        }

        /// 시험용: 글자 칸이 저절로 키보드 포커스를 가져가지 않게(화면 밖 창이 사용자의 창 포커스를 빼앗지 않게)
        internal static bool NoFocusForTest;

        /// 글자 표시를 쓰는 칸(결과 창의 글자 칸과 같은 모양). Enter 마침 · Shift+Enter 줄 바꿈 · Esc 버림 · 포커스를 잃으면 마침.
        /// done(칸, 남길지): 한글 입력 중의 Enter는 마지막 글자가 들어간 뒤에 부른다. 같은 칸으로 여러 번 부를 수 있다.
        internal static TextBox TextBoxFor(CapMark m, double k, Action<TextBox, bool> done)
        {
            var tb = new TextBox
            {
                Text = m.Text ?? "",
                AcceptsReturn = true,
                AcceptsTab = false,
                TextWrapping = TextWrapping.NoWrap,
                FontFamily = Theme.Font,
                BorderBrush = H.DeepBrush
            };
            // 다 쓴 글자(FormattedText)와 같은 글자 모양으로 그린다(창은 화면 픽셀 맞춤 글자를 쓴다)
            TextOptions.SetTextFormattingMode(tb, TextFormattingMode.Ideal);
            StyleText(tb, m, k);
            // 창은 입력기를 꺼 두므로(도구 키가 한글 조합으로 새지 않게) 칸에서만 켠다
            InputMethod.SetIsInputMethodEnabled(tb, true);
            tb.PreviewKeyDown += delegate (object s, KeyEventArgs e)
            {
                var key = e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
                if (key == Key.Escape)
                {
                    e.Handled = true;
                    done(tb, false);
                    return;
                }
                if (key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
                {
                    e.Handled = true;
                    tb.Dispatcher.BeginInvoke(new Action(delegate { done(tb, true); }), DispatcherPriority.Background);
                }
            };
            tb.LostKeyboardFocus += delegate { done(tb, true); };
            bool isNew = string.IsNullOrEmpty(m.Text);
            tb.Loaded += delegate
            {
                if (NoFocusForTest) return;
                tb.Focus();
                Keyboard.Focus(tb);
                if (!isNew) tb.SelectAll();
                else tb.CaretIndex = tb.Text.Length;
            };
            return tb;
        }

        // ── 그리기 ──

        static readonly Hue H = Theme.Indigo;

        /// 표시들(+ 그리는 중인 것)과 고른 표시의 테두리·손잡이. px: 화면 한 점이 그림 몇 픽셀인지.
        /// blurred: 흐리게 칠하는 펜이 보여 줄 흐린 그림(blur · blur2). 없으면 그 펜 자국은 회색으로.
        public void Paint(DrawingContext dc, double px, Func<string, ImageSource> blurred)
        {
            // 쓰는 중인 글자는 글자 칸이 대신 보여 준다
            foreach (var m in State.Marks)
            {
                if (m != Writing) PaintMark(dc, m, blurred);
            }
            if (Drawing != null) PaintMark(dc, Drawing, blurred);
            if (Selected == null || Drawing != null || Selected == Writing || !State.Marks.Contains(Selected)) return;
            if (!Selected.TwoPoint)
            {
                Rect r = Selected.Bounds;
                r = new Rect(r.X - 3 * px, r.Y - 3 * px, r.Width + 6 * px, r.Height + 6 * px);
                var under = new Pen(Theme.Frozen(Color.FromArgb(0xCC, 255, 255, 255)), 3 * px);
                under.Freeze();
                var over = new Pen(H.DeepBrush, 1.5 * px);
                over.Freeze();
                dc.DrawRectangle(null, under, r);
                dc.DrawRectangle(null, over, r);
            }
            var knob = new Pen(H.DeepBrush, 1.6 * px);
            knob.Freeze();
            foreach (var h in CaptureEditor.Handles(Selected)) dc.DrawEllipse(Brushes.White, knob, h, 5 * px, 5 * px);
        }

        /// 다 그린 표시의 그림을 기억해 둔다(마우스가 움직일 때마다 판 전체를 다시 그리므로, 특히 흐리게 칠한 자국의 모양을
        /// 다시 셈하지 않게). 표시가 옮겨지거나 바뀌면 열쇠 글이 달라져 새로 만든다.
        sealed class Cached
        {
            public string Key;
            public Drawing Drawing;
        }

        readonly Dictionary<CapMark, Cached> cache = new Dictionary<CapMark, Cached>();
        /// 시험용: 표시 그림을 새로 만든 횟수
        internal int BuildsForTest;

        static string KeyOf(CapMark m)
        {
            int n = m.Points == null ? 0 : m.Points.Count;
            Point a = n > 0 ? m.Points[0] : new Point(), b = n > 0 ? m.Points[n - 1] : new Point();
            return string.Join("|", new object[] { m.Kind, m.X1, m.Y1, m.X2, m.Y2, m.Size, m.Rgb, m.Fill, m.Style, m.Number, m.Text, m.Bold, n, a.X, a.Y, b.X, b.Y });
        }

        void PaintMark(DrawingContext dc, CapMark m, Func<string, ImageSource> blurred)
        {
            if (m == Drawing)
            {
                PaintMarkNow(dc, m, blurred);
                return;
            }
            Cached c;
            string key = KeyOf(m);
            if (!cache.TryGetValue(m, out c) || c.Key != key)
            {
                if (cache.Count > State.Marks.Count * 2 + 16) Prune();
                var g = new DrawingGroup();
                using (var gc = g.Open()) PaintMarkNow(gc, m, blurred);
                g.Freeze();
                c = new Cached { Key = key, Drawing = g };
                cache[m] = c;
                BuildsForTest++;
            }
            dc.DrawDrawing(c.Drawing);
        }

        /// 지금 표시에 없는 것은 기억에서 뺀다(되돌리기로 바뀐 표시들)
        void Prune()
        {
            var keep = new HashSet<CapMark>(State.Marks);
            foreach (var m in new List<CapMark>(cache.Keys))
            {
                if (!keep.Contains(m)) cache.Remove(m);
            }
        }

        void PaintMarkNow(DrawingContext dc, CapMark m, Func<string, ImageSource> blurred)
        {
            if (!IsBlurPen(m))
            {
                CapPaint.DrawMark(dc, m);
                return;
            }
            if (m.Points == null || m.Points.Count == 0) return;
            var pen = new Pen(Brushes.Black, m.Size) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            var area = CapPaint.StrokeGeometry(m.Points).GetWidenedPathGeometry(pen);
            ImageSource src = blurred != null ? blurred(m.Style) : null;
            if (src == null)
            {
                dc.DrawGeometry(Theme.Frozen(Color.FromArgb(0xC0, 0x80, 0x86, 0x94)), null, area);
                return;
            }
            dc.PushClip(area);
            dc.DrawImage(src, new Rect(0, 0, ImgW, ImgH));
            dc.Pop();
        }
    }

    /// CapInk를 그림 위에 얹어 그리는 판(그림 크기에 맞춰 늘고 준다)
    sealed class CapInkLayer : FrameworkElement
    {
        public CapInk Ink;

        protected override void OnRender(DrawingContext dc)
        {
            if (Ink == null || ActualWidth <= 0 || ActualHeight <= 0 || Ink.ImgW <= 0 || Ink.ImgH <= 0) return;
            double kx = ActualWidth / Ink.ImgW, ky = ActualHeight / Ink.ImgH;
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight)));
            dc.PushTransform(new ScaleTransform(kx, ky));
            Ink.Paint(dc, 1 / kx, null);
            dc.Pop();
            dc.Pop();
        }
    }
}
