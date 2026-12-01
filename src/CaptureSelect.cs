// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 화면 캡처: 찍을 곳 고르기의 계산(마우스 아래 자동 인식, 끌어 그리기, 손잡이, 방향키로 옮기기·늘리기·줄이기, 가장자리에 붙기).
// 창(CaptureOverlay)과 떼어 두어 창 없이 시험한다. 좌표는 모니터 여럿을 한 판으로 본 실제 픽셀이다.
// 녹화 영역 고르기의 계산(AreaMath)을 함께 쓰되, 캡처는 짝수 크기·가장 작은 크기 제한이 없다.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using Box = System.Drawing.Rectangle;

namespace Bakkum
{
    enum CapturePhase { Pick, Draw, Adjust, Hold }

    /// 마우스를 뗐을 때 일어난 일: 끌어 그렸다(Drawn) · 인식한 자리를 눌렀다(Clicked) · 아무 일 없다
    enum CaptureRelease { Nothing, Drawn, Clicked }

    sealed class CaptureSelect
    {
        readonly Box bounds;
        string mode;
        CapturePhase phase = CapturePhase.Pick;
        List<CapturePart> parts = new List<CapturePart>();
        int level;
        bool sticky;
        bool fromParts;
        Rect? chosen;
        AreaGrip held = AreaGrip.None;
        Point anchor, grabbed;
        Rect start;
        bool pressed, moved, outside;
        int fixedW = 800, fixedH = 600;

        public CaptureSelect(Box bounds, string mode)
        {
            this.bounds = bounds;
            this.mode = Known(mode);
        }

        public static readonly string[] Modes = { "smart", "area", "window", "unit", "fixed", "scroll" };

        public static string Known(string m)
        {
            return Array.IndexOf(Modes, m) >= 0 ? m : "smart";
        }

        /// smart(자동 인식 + 끌기) · area(끌기만) · window(창) · unit(칸) · fixed(정한 크기) · scroll(창·칸을 누르거나 끌어서, 내려 가며 길게)
        public string Mode
        {
            get { return mode; }
        }

        public CapturePhase Phase
        {
            get { return phase; }
        }

        public Box Bounds
        {
            get { return bounds; }
        }

        /// 정한 곳(실제 픽셀, 정수). 아직 없으면 null.
        public Rect? Chosen
        {
            get { return chosen; }
        }

        /// 정한 곳이 자동 인식한 자리에서 왔는지(휠로 넓히고 좁힐 수 있다)
        public bool FromParts
        {
            get { return fromParts; }
        }

        public bool Pressed
        {
            get { return pressed; }
        }

        public AreaGrip Held
        {
            get { return held; }
        }

        /// 고른 뒤, 고른 곳 밖(손잡이도 아닌 곳)을 누르고 있는지.
        /// 이때 부르는 쪽은 누른 자리의 칸들을 새로 준다(SetParts). 그대로 떼면 그 자리의 것을 새로 고른다.
        public bool PressedOutside
        {
            get { return pressed && outside; }
        }

        /// 지금 자리에서 고를 수 있는 것들(작은 것부터)
        public IList<CapturePart> Parts
        {
            get { return parts; }
        }

        public int Level
        {
            get { return level; }
        }

        /// 마우스 아래 인식한 자리(고르기 전·자동 인식 방식에서만)
        public CapturePart? Hover
        {
            get
            {
                if (phase != CapturePhase.Pick || mode == "area" || mode == "fixed" || parts.Count == 0) return null;
                return parts[Math.Min(level, parts.Count - 1)];
            }
        }

        public int FixedW
        {
            get { return fixedW; }
        }

        public int FixedH
        {
            get { return fixedH; }
        }

        /// 화면에 보일 곳: 정한 곳, 없으면 인식한 자리
        public Rect? Shown
        {
            get
            {
                if (chosen != null) return chosen;
                var h = Hover;
                if (h != null) return ToRect(h.Value.Real);
                return null;
            }
        }

        static Rect ToRect(Box b)
        {
            return new Rect(b.X, b.Y, b.Width, b.Height);
        }

        public static Box ToBox(Rect r)
        {
            return new Box((int)Math.Round(r.X), (int)Math.Round(r.Y), (int)Math.Round(r.Width), (int)Math.Round(r.Height));
        }

        /// 방식을 바꾼다(고른 것은 지운다)
        public void SetMode(string m)
        {
            mode = Known(m);
            chosen = null;
            fromParts = false;
            phase = CapturePhase.Pick;
            held = AreaGrip.None;
            pressed = false;
            outside = false;
            level = 0;
            sticky = false;
        }

        /// 정한 크기 방식의 크기
        public void SetFixed(int w, int h)
        {
            fixedW = Math.Max(1, Math.Min(bounds.Width, w));
            fixedH = Math.Max(1, Math.Min(bounds.Height, h));
            if (mode == "fixed" && chosen != null)
            {
                Rect c = chosen.Value;
                Place(new Point(c.X + c.Width / 2, c.Y + c.Height / 2));
            }
        }

        /// 마우스 아래 자리들을 새로 받는다. 휠로 넓혀 둔 단계는 같은 자리(없으면 같은 종류)가 있으면 지킨다.
        public void SetParts(List<CapturePart> list)
        {
            CapturePart? before = Hover;
            parts = list ?? new List<CapturePart>();
            // 고른 곳 밖을 눌러 새 자리를 받았다: 고른 곳은 이제 이 자리들에서 온 것이 아니다(휠이 엉뚱한 칸으로 바꾸지 않게)
            if (outside) fromParts = false;
            if (!sticky || before == null)
            {
                level = 0;
                return;
            }
            int same = parts.FindIndex(x => x.Real == before.Value.Real);
            if (same < 0) same = parts.FindIndex(x => x.Kind == before.Value.Kind);
            if (same < 0)
            {
                level = 0;
                sticky = false;
                return;
            }
            level = same;
        }

        /// 휠·PageUp/PageDown: steps가 +면 더 넓게, -면 더 좁게. 바뀌었으면 true.
        public bool Wheel(int steps)
        {
            if (parts.Count == 0) return false;
            if (phase == CapturePhase.Pick && (mode == "area" || mode == "fixed")) return false;
            if (phase != CapturePhase.Pick && !(phase == CapturePhase.Adjust && fromParts)) return false;
            int next = Math.Max(0, Math.Min(parts.Count - 1, level + steps));
            if (next == level) return false;
            level = next;
            sticky = level > 0;
            if (phase == CapturePhase.Adjust) chosen = ToRect(parts[level].Real);
            return true;
        }

        /// 정한 크기 방식: 마우스를 가운데로 한 정한 크기의 자리
        public void Place(Point p)
        {
            double w = fixedW, h = fixedH;
            double x = Math.Round(p.X - w / 2), y = Math.Round(p.Y - h / 2);
            x = Math.Max(bounds.Left, Math.Min(bounds.Right - w, x));
            y = Math.Max(bounds.Top, Math.Min(bounds.Bottom - h, y));
            chosen = new Rect(x, y, w, h);
            fromParts = false;
        }

        public AreaGrip Hit(Point p, double grip)
        {
            if (chosen == null || phase == CapturePhase.Pick) return AreaGrip.None;
            return AreaMath.Hit(chosen.Value, p, grip, true);
        }

        public void Press(Point p, double grip)
        {
            pressed = true;
            moved = false;
            outside = false;
            anchor = p;
            grabbed = p;
            held = AreaGrip.None;
            if (phase == CapturePhase.Adjust && chosen != null && mode != "fixed")
            {
                held = AreaMath.Hit(chosen.Value, p, grip, true);
                if (held != AreaGrip.None)
                {
                    start = chosen.Value;
                    phase = CapturePhase.Hold;
                }
                else outside = true;
            }
        }

        /// 누른 채 움직였다. 화면을 다시 그려야 하면 true. snap: 끄는 끝을 가까운 가장자리에 붙인다(null이면 안 붙임).
        public bool Move(Point p, double slop, Func<Point, Point> snap)
        {
            if (!pressed) return false;
            if (!moved)
            {
                if (Math.Abs(p.X - grabbed.X) < slop && Math.Abs(p.Y - grabbed.Y) < slop) return false;
                moved = true;
                if (phase == CapturePhase.Pick || (phase == CapturePhase.Adjust && held == AreaGrip.None))
                {
                    if (mode == "fixed") return false;
                    if (mode == "window" || mode == "unit") return false;
                    // 새로 그린다(끌기 시작점도 가장자리에 붙인다)
                    if (snap != null) anchor = snap(anchor);
                    phase = CapturePhase.Draw;
                    fromParts = false;
                }
            }
            double ox = bounds.X, oy = bounds.Y, w = bounds.Width, h = bounds.Height;
            Point q = snap != null && phase != CapturePhase.Hold ? snap(p) : p;
            if (phase == CapturePhase.Hold && held != AreaGrip.Inside && snap != null) q = snap(p);
            switch (phase)
            {
                case CapturePhase.Draw:
                    chosen = Shift(AreaMath.Drag(Local(anchor), Local(q), 0, w, h, 1), ox, oy);
                    return true;
                case CapturePhase.Hold:
                    Rect s = Local(start);
                    if (held == AreaGrip.Inside) chosen = Shift(AreaMath.Move(s, p.X - grabbed.X, p.Y - grabbed.Y, w, h), ox, oy);
                    else if (AreaMath.IsCorner(held)) chosen = Shift(AreaMath.Drag(AreaMath.Fixed(s, held), Local(q), 0, w, h, 1), ox, oy);
                    else chosen = Shift(AreaMath.Edge(s, held, Local(q), w, h, 1), ox, oy);
                    fromParts = false;
                    return true;
            }
            return false;
        }

        Point Local(Point p)
        {
            return new Point(p.X - bounds.X, p.Y - bounds.Y);
        }

        Rect Local(Rect r)
        {
            return new Rect(r.X - bounds.X, r.Y - bounds.Y, r.Width, r.Height);
        }

        static Rect Shift(Rect r, double ox, double oy)
        {
            return new Rect(r.X + ox, r.Y + oy, r.Width, r.Height);
        }

        public CaptureRelease Release(Point p)
        {
            if (!pressed) return CaptureRelease.Nothing;
            pressed = false;
            outside = false;
            bool wasMoved = moved;
            moved = false;
            var was = phase;
            held = AreaGrip.None;
            if (was == CapturePhase.Draw || was == CapturePhase.Hold)
            {
                Settle();
                // 거의 점만큼 그렸으면 누르기로 본다
                if (was == CapturePhase.Draw && chosen != null && (chosen.Value.Width < 3 || chosen.Value.Height < 3))
                {
                    chosen = null;
                    phase = CapturePhase.Pick;
                    return Click(p);
                }
                phase = CapturePhase.Adjust;
                return was == CapturePhase.Draw ? CaptureRelease.Drawn : CaptureRelease.Nothing;
            }
            if (wasMoved && was == CapturePhase.Adjust) return CaptureRelease.Nothing;
            return Click(p);
        }

        CaptureRelease Click(Point p)
        {
            if (mode == "fixed")
            {
                // 방향키로 다듬어 둔 틀 안을 누르면 그 자리 그대로, 아니면 누른 곳으로 옮겨 놓는다
                if (!(phase == CapturePhase.Adjust && chosen != null && chosen.Value.Contains(p))) Place(p);
                phase = CapturePhase.Adjust;
                return CaptureRelease.Clicked;
            }
            if (phase == CapturePhase.Adjust)
            {
                // 고른 곳 안을 누르면 그대로, 밖을 누르면 다시 고르기로
                if (chosen != null && chosen.Value.Contains(p)) return CaptureRelease.Nothing;
                chosen = null;
                fromParts = false;
                phase = CapturePhase.Pick;
            }
            var h = Hover;
            if (h == null) return CaptureRelease.Nothing;
            chosen = ToRect(h.Value.Real);
            fromParts = true;
            phase = CapturePhase.Adjust;
            return CaptureRelease.Clicked;
        }

        /// 끄는 것을 그만둔다(다른 창이 마우스를 가져갔을 때). 고른 곳은 끌기 전으로.
        public void Abort()
        {
            if (!pressed) return;
            pressed = false;
            moved = false;
            outside = false;
            if (phase == CapturePhase.Hold)
            {
                chosen = start;
                phase = CapturePhase.Adjust;
            }
            else if (phase == CapturePhase.Draw)
            {
                chosen = null;
                phase = CapturePhase.Pick;
            }
            held = AreaGrip.None;
        }

        /// 고른 곳을 버리고 다시 고르기로
        public void Reset()
        {
            chosen = null;
            fromParts = false;
            pressed = false;
            outside = false;
            held = AreaGrip.None;
            phase = CapturePhase.Pick;
        }

        /// 정해 둔다(지난 영역·모니터 전체·내용에 맞추기)
        public void Choose(Rect r, bool parts)
        {
            chosen = Clamp(r);
            Settle();
            fromParts = parts;
            phase = CapturePhase.Adjust;
        }

        /// 방향키: 크기는 그대로 옮긴다
        public bool Nudge(int dx, int dy)
        {
            if (chosen == null) return false;
            Rect c = chosen.Value;
            double x = Math.Max(bounds.Left, Math.Min(bounds.Right - c.Width, c.X + dx));
            double y = Math.Max(bounds.Top, Math.Min(bounds.Bottom - c.Height, c.Y + dy));
            chosen = new Rect(x, y, c.Width, c.Height);
            fromParts = false;
            if (phase == CapturePhase.Pick) phase = CapturePhase.Adjust;
            return true;
        }

        /// 네 변을 밖으로(+) 늘리거나 안으로(-) 줄인다. 화면 밖으로는 나가지 않고 1픽셀보다 작아지지 않는다.
        public bool Grow(int left, int top, int right, int bottom)
        {
            if (chosen == null) return false;
            Rect c = chosen.Value;
            double l = c.Left - left, t = c.Top - top, r = c.Right + right, b = c.Bottom + bottom;
            // 줄이다가 두 변이 맞닿으면 1픽셀을 남긴다: 두 변을 함께 줄였으면 가운데에서, 한 변만 줄였으면 그 변만 멈춘다
            // (어느 쪽이든 줄이기 전의 영역 안에 남는다)
            if (r - l < 1)
            {
                if (left < 0 && right < 0) l = Math.Floor((c.Left + c.Right - 1) / 2);
                else if (left < 0) l = r - 1;
                r = l + 1;
            }
            if (b - t < 1)
            {
                if (top < 0 && bottom < 0) t = Math.Floor((c.Top + c.Bottom - 1) / 2);
                else if (top < 0) t = b - 1;
                b = t + 1;
            }
            l = Math.Max(bounds.Left, Math.Min(bounds.Right - 1, l));
            t = Math.Max(bounds.Top, Math.Min(bounds.Bottom - 1, t));
            r = Math.Max(l + 1, Math.Min(bounds.Right, r));
            b = Math.Max(t + 1, Math.Min(bounds.Bottom, b));
            chosen = new Rect(l, t, r - l, b - t);
            fromParts = false;
            if (phase == CapturePhase.Pick) phase = CapturePhase.Adjust;
            return true;
        }

        /// 크기를 바로 적는다(왼쪽 위는 그대로, 화면 밖이면 안으로 민다)
        public bool Resize(int w, int h)
        {
            if (chosen == null) return false;
            Rect c = chosen.Value;
            double nw = Math.Max(1, Math.Min(bounds.Width, w)), nh = Math.Max(1, Math.Min(bounds.Height, h));
            double x = Math.Max(bounds.Left, Math.Min(bounds.Right - nw, c.X));
            double y = Math.Max(bounds.Top, Math.Min(bounds.Bottom - nh, c.Y));
            chosen = new Rect(x, y, nw, nh);
            fromParts = false;
            return true;
        }

        Rect Clamp(Rect r)
        {
            double l = Math.Max(bounds.Left, r.Left), t = Math.Max(bounds.Top, r.Top);
            double rr = Math.Min(bounds.Right, r.Right), b = Math.Min(bounds.Bottom, r.Bottom);
            return new Rect(l, t, Math.Max(1, rr - l), Math.Max(1, b - t));
        }

        /// 정수 픽셀로 맞춘다
        void Settle()
        {
            if (chosen == null) return;
            Rect c = chosen.Value;
            double l = Math.Round(c.Left), t = Math.Round(c.Top), r = Math.Round(c.Right), b = Math.Round(c.Bottom);
            chosen = Clamp(new Rect(l, t, Math.Max(1, r - l), Math.Max(1, b - t)));
        }
    }

    /// 끄는 끝을 가까운 창·칸의 가장자리에 붙인다
    static class CaptureSnap
    {
        public static Point Apply(Point p, IEnumerable<Box> boxes, double tol)
        {
            double bx = p.X, by = p.Y, dx = tol + 0.001, dy = tol + 0.001;
            foreach (var b in boxes)
            {
                if (p.Y >= b.Top - tol && p.Y <= b.Bottom + tol)
                {
                    Try(p.X, b.Left, ref bx, ref dx);
                    Try(p.X, b.Right, ref bx, ref dx);
                }
                if (p.X >= b.Left - tol && p.X <= b.Right + tol)
                {
                    Try(p.Y, b.Top, ref by, ref dy);
                    Try(p.Y, b.Bottom, ref by, ref dy);
                }
            }
            return new Point(bx, by);
        }

        static void Try(double v, double edge, ref double best, ref double dist)
        {
            double d = Math.Abs(v - edge);
            if (d < dist)
            {
                dist = d;
                best = edge;
            }
        }
    }
}
