// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 캡처 결과 창에서 그림 위에 얹는 표시와 그 그리기. 화면과 저장이 같은 그리기 코드를 쓴다.
// 자리는 모두 찍은 그림의 실제 픽셀(자르기 전 그림 기준)이다. 잘라도 표시는 제자리에 있고, 자르기를 풀면 다시 보인다.
// 가리기는 픽셀을 새로 쓰므로 가린 곳의 원래 그림은 저장 파일·클립보드에 남지 않는다.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Bakkum
{
    /// 네모 · 동그라미 · 화살표 · 선 · 펜 · 형광펜 · 글자 · 번호 · 가리기 · 강조
    public enum CapKind { Rect, Oval, Arrow, Line, Pen, Marker, Text, Step, Blur, Spot }

    /// 그림 위 표시 하나
    public sealed class CapMark
    {
        public CapKind Kind;
        /// 네모·동그라미·가리기·강조: 두 귀퉁이. 화살표·선: 시작 → 끝. 글자: 왼쪽 위. 번호: 가운데.
        public double X1, Y1, X2, Y2;
        /// 펜·형광펜이 지나간 점
        public List<Point> Points;
        public uint Rgb = 0xF03E3E;
        /// 선 굵기 · 글자 크기 · 번호 지름(그림 픽셀)
        public double Size = 4;
        /// 네모·동그라미 속: 0 비움 · 1 옅게 · 2 꽉
        public int Fill;
        public string Text = "";
        public bool Bold = true;
        /// 글자: plain(테두리 글자) · box(색 상자). 가리기: mosaic · blur · fill. 강조: rect · oval.
        public string Style = "";
        /// 번호 표시의 숫자
        public int Number = 1;

        public CapMark Copy()
        {
            var m = (CapMark)MemberwiseClone();
            if (Points != null) m.Points = new List<Point>(Points);
            return m;
        }

        /// 두 끝점으로 정하는 표시(손잡이가 두 끝에 있다)
        public bool TwoPoint
        {
            get { return Kind == CapKind.Arrow || Kind == CapKind.Line; }
        }

        /// 귀퉁이·변 손잡이로 크기를 바꾸는 표시
        public bool Boxed
        {
            get { return Kind == CapKind.Rect || Kind == CapKind.Oval || Kind == CapKind.Blur || Kind == CapKind.Spot; }
        }

        /// 두 귀퉁이로 만든 네모(방향 없이)
        public Rect Area
        {
            get { return new Rect(new Point(X1, Y1), new Point(X2, Y2)); }
        }

        /// 그림에서 차지하는 곳(고른 테두리·눌림 판단)
        public Rect Bounds
        {
            get
            {
                switch (Kind)
                {
                    case CapKind.Text:
                        {
                            var s = CapPaint.TextBox(this);
                            return new Rect(X1, Y1, s.Width, s.Height);
                        }
                    case CapKind.Step:
                        return new Rect(X1 - Size / 2, Y1 - Size / 2, Size, Size);
                    case CapKind.Pen:
                    case CapKind.Marker:
                        {
                            if (Points == null || Points.Count == 0) return Rect.Empty;
                            double x0 = Points[0].X, y0 = Points[0].Y, x1 = x0, y1 = y0;
                            foreach (var p in Points)
                            {
                                if (p.X < x0) x0 = p.X;
                                if (p.Y < y0) y0 = p.Y;
                                if (p.X > x1) x1 = p.X;
                                if (p.Y > y1) y1 = p.Y;
                            }
                            return new Rect(x0 - Size / 2, y0 - Size / 2, x1 - x0 + Size, y1 - y0 + Size);
                        }
                    case CapKind.Arrow:
                    case CapKind.Line:
                        {
                            var r = Area;
                            double grow = Kind == CapKind.Arrow ? CapPaint.ArrowHead(Size, Length) * 0.6 + Size / 2 : Size / 2;
                            return new Rect(r.X - grow, r.Y - grow, r.Width + grow * 2, r.Height + grow * 2);
                        }
                    case CapKind.Rect:
                    case CapKind.Oval:
                        {
                            var r = Area;
                            return new Rect(r.X - Size / 2, r.Y - Size / 2, r.Width + Size, r.Height + Size);
                        }
                    default:
                        return Area;
                }
            }
        }

        /// 화살표·선의 길이
        public double Length
        {
            get { return Math.Sqrt((X2 - X1) * (X2 - X1) + (Y2 - Y1) * (Y2 - Y1)); }
        }

        public void Offset(double dx, double dy)
        {
            X1 += dx;
            Y1 += dy;
            X2 += dx;
            Y2 += dy;
            if (Points != null)
            {
                for (int i = 0; i < Points.Count; i++) Points[i] = new Point(Points[i].X + dx, Points[i].Y + dy);
            }
        }

        /// 두 귀퉁이를 왼쪽 위 → 오른쪽 아래 순서로
        public void Normalize()
        {
            if (!Boxed) return;
            var r = Area;
            X1 = r.Left;
            Y1 = r.Top;
            X2 = r.Right;
            Y2 = r.Bottom;
        }

        /// p를 눌렀을 때 이 표시를 잡는지(tol은 그림 픽셀 단위 허용 거리)
        public bool Hit(Point p, double tol)
        {
            double t = tol + Size / 2;
            switch (Kind)
            {
                case CapKind.Arrow:
                case CapKind.Line:
                    return SegDist(p, new Point(X1, Y1), new Point(X2, Y2)) <= t + (Kind == CapKind.Arrow ? Size * 0.5 : 0);
                case CapKind.Pen:
                case CapKind.Marker:
                    if (Points == null || Points.Count == 0) return false;
                    if (Points.Count == 1) return (p - Points[0]).Length <= t;
                    for (int i = 0; i + 1 < Points.Count; i++)
                    {
                        if (SegDist(p, Points[i], Points[i + 1]) <= t) return true;
                    }
                    return false;
                case CapKind.Rect:
                    {
                        Rect r = Area;
                        var outer = new Rect(r.X - t, r.Y - t, r.Width + t * 2, r.Height + t * 2);
                        if (!outer.Contains(p)) return false;
                        if (Fill > 0 || r.Width <= t * 2 || r.Height <= t * 2) return true;
                        var inner = new Rect(r.X + t, r.Y + t, r.Width - t * 2, r.Height - t * 2);
                        return !inner.Contains(p);
                    }
                case CapKind.Oval:
                    {
                        Rect r = Area;
                        double rx = r.Width / 2, ry = r.Height / 2;
                        if (rx < 1 || ry < 1) return new Rect(r.X - t, r.Y - t, r.Width + t * 2, r.Height + t * 2).Contains(p);
                        double nx = (p.X - (r.X + rx)) / rx, ny = (p.Y - (r.Y + ry)) / ry;
                        double d = Math.Sqrt(nx * nx + ny * ny);
                        if (Fill > 0) return d <= 1 + t / Math.Min(rx, ry);
                        return Math.Abs(d - 1) * Math.Min(rx, ry) <= t;
                    }
                default:
                    {
                        Rect b = Bounds;
                        if (b.IsEmpty) return false;
                        return new Rect(b.X - tol, b.Y - tol, b.Width + tol * 2, b.Height + tol * 2).Contains(p);
                    }
            }
        }

        internal static double SegDist(Point p, Point a, Point b)
        {
            Vector v = b - a, w = p - a;
            double len2 = v.LengthSquared;
            double k = len2 <= 1e-12 ? 0 : Math.Max(0, Math.Min(1, (w.X * v.X + w.Y * v.Y) / len2));
            return (p - (a + v * k)).Length;
        }
    }

    /// 결과 창 한 장의 손질 내용(되돌리기는 이것을 통째로 복사해 둔다)
    public sealed class CapState
    {
        public List<CapMark> Marks = new List<CapMark>();
        /// 자르기(그림 픽셀). 넓이가 0이면 자르지 않는다.
        public Int32Rect Crop;
        /// 테두리: none · line(얇은 선) · shadow(그림자)
        public string Frame = "none";
        /// 저장 크기(%)
        public int Percent = 100;

        public CapState Copy()
        {
            var s = new CapState { Crop = Crop, Frame = Frame, Percent = Percent };
            foreach (var m in Marks) s.Marks.Add(m.Copy());
            return s;
        }

        public bool HasCrop
        {
            get { return Crop.Width > 0 && Crop.Height > 0; }
        }

        /// 손대지 않은 그대로인지
        public bool IsPlain
        {
            get { return Marks.Count == 0 && !HasCrop && (Frame ?? "none") == "none" && Percent == 100; }
        }
    }

    public static class CapPaint
    {
        static readonly CultureInfo Ko = CultureInfo.GetCultureInfo("ko-KR");
        static readonly Brush InkBrush = Theme.Frozen(Theme.Hex(0x22252F));
        static readonly Brush WhiteBrush = Theme.Frozen(Colors.White);
        static readonly Brush DimBrush = Theme.Frozen(Color.FromArgb(0x8C, 0, 0, 0));

        public static Color ColorOf(uint rgb)
        {
            return Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        }

        public static Brush BrushOf(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        static double Lin(double c)
        {
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        /// 색의 밝기(0 검정 ~ 1 흰색, WCAG의 상대 휘도)
        public static double Luma(uint rgb)
        {
            return 0.2126 * Lin(((rgb >> 16) & 255) / 255.0) + 0.7152 * Lin(((rgb >> 8) & 255) / 255.0) + 0.0722 * Lin((rgb & 255) / 255.0);
        }

        /// 이 색 위에는 잉크색 글자가 흰 글자보다 잘 읽히는지(WCAG 대비)
        public static bool IsLight(uint rgb)
        {
            double l = Luma(rgb);
            return (l + 0.05) / (0.0187 + 0.05) >= 1.05 / (l + 0.05);
        }

        /// 테두리 글자의 테두리를 어둡게 할지: 노랑·흰색처럼 아주 밝은 글자만 어두운 테두리, 나머지는 흰 테두리
        /// (빨강·파랑 글자에 어두운 테두리를 두르면 흰 바탕에서 글자가 뭉개져 보인다)
        public static bool DarkHalo(uint rgb)
        {
            return Luma(rgb) >= 0.45;
        }

        /// 다음에 놓을 번호(있는 번호 중 가장 큰 것 + 1)
        public static int NextNumber(IEnumerable<CapMark> marks)
        {
            int n = 0;
            foreach (var m in marks)
            {
                if (m.Kind == CapKind.Step && m.Number > n) n = m.Number;
            }
            return n + 1;
        }

        // ── 글자 ──

        public static FormattedText TextOf(CapMark m, Brush fill)
        {
            var face = new Typeface(Theme.Font, FontStyles.Normal, m.Bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
            string s = string.IsNullOrEmpty(m.Text) ? " " : m.Text;
            return new FormattedText(s, Ko, FlowDirection.LeftToRight, face, Math.Max(4, m.Size), fill, 1.0);
        }

        /// 글자 둘레 여백: 테두리 글자는 테두리 굵기만큼, 색 상자는 상자 안쪽 여백
        public static void Pads(CapMark m, out double x, out double y)
        {
            if (m.Style == "box")
            {
                x = Math.Round(m.Size * 0.45);
                y = Math.Round(m.Size * 0.2);
                return;
            }
            x = y = Halo(m);
        }

        static double Halo(CapMark m)
        {
            return Math.Max(2, Math.Round(m.Size * 0.12));
        }

        /// 글자 표시가 차지하는 크기
        public static Size TextBox(CapMark m)
        {
            var ft = TextOf(m, InkBrush);
            double px, py;
            Pads(m, out px, out py);
            return new Size(Math.Ceiling(ft.WidthIncludingTrailingWhitespace) + px * 2, Math.Ceiling(ft.Height) + py * 2);
        }

        // ── 그리기 ──

        /// 화살표 머리 길이
        public static double ArrowHead(double size, double length)
        {
            return Math.Min(Math.Max(size * 3.4, 12), Math.Max(4, length * 0.6));
        }

        /// 강조로 어둡게 깔 곳 + 표시들(가리기는 픽셀에서 이미 했으므로 빼고). skip은 그리지 않는다(글자를 고치는 중).
        public static void DrawMarks(DrawingContext dc, IList<CapMark> marks, double w, double h, CapMark skip)
        {
            DrawSpots(dc, marks, w, h);
            foreach (var m in marks)
            {
                if (m == skip) continue;
                DrawMark(dc, m);
            }
        }

        static void DrawSpots(DrawingContext dc, IList<CapMark> marks, double w, double h)
        {
            GeometryGroup holes = null;
            foreach (var m in marks)
            {
                if (m.Kind != CapKind.Spot) continue;
                if (holes == null) holes = new GeometryGroup { FillRule = FillRule.Nonzero };
                Rect r = m.Area;
                if (m.Style == "oval") holes.Children.Add(new EllipseGeometry(r));
                else holes.Children.Add(new RectangleGeometry(r));
            }
            if (holes == null) return;
            var dim = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, w, h)), holes);
            dim.Freeze();
            dc.DrawGeometry(DimBrush, null, dim);
        }

        /// 표시 하나(가리기·강조는 여기서 그리지 않는다)
        public static void DrawMark(DrawingContext dc, CapMark m)
        {
            Color c = ColorOf(m.Rgb);
            switch (m.Kind)
            {
                case CapKind.Rect:
                case CapKind.Oval:
                    {
                        Rect r = m.Area;
                        Brush fill = m.Fill == 2 ? BrushOf(c) : m.Fill == 1 ? BrushOf(Color.FromArgb(0x40, c.R, c.G, c.B)) : null;
                        var pen = new Pen(BrushOf(c), m.Size) { LineJoin = PenLineJoin.Round };
                        pen.Freeze();
                        if (m.Kind == CapKind.Oval) dc.DrawEllipse(fill, pen, new Point(r.X + r.Width / 2, r.Y + r.Height / 2), r.Width / 2, r.Height / 2);
                        else
                        {
                            double round = Math.Min(m.Size * 0.9, Math.Min(r.Width, r.Height) / 2);
                            dc.DrawRoundedRectangle(fill, pen, r, round, round);
                        }
                        break;
                    }
                case CapKind.Arrow:
                    DrawArrow(dc, new Point(m.X1, m.Y1), new Point(m.X2, m.Y2), m.Size, BrushOf(c));
                    break;
                case CapKind.Line:
                    {
                        var pen = new Pen(BrushOf(c), m.Size) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                        pen.Freeze();
                        dc.DrawLine(pen, new Point(m.X1, m.Y1), new Point(m.X2, m.Y2));
                        break;
                    }
                case CapKind.Pen:
                case CapKind.Marker:
                    {
                        if (m.Points == null || m.Points.Count == 0) break;
                        Color ink = m.Kind == CapKind.Marker ? Color.FromArgb(0x6E, c.R, c.G, c.B) : c;
                        var pen = new Pen(BrushOf(ink), m.Size) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                        pen.Freeze();
                        dc.DrawGeometry(null, pen, StrokeGeometry(m.Points));
                        break;
                    }
                case CapKind.Text:
                    DrawText(dc, m);
                    break;
                case CapKind.Step:
                    DrawStep(dc, m);
                    break;
            }
        }

        /// 지나간 점을 부드럽게 잇는다(점 사이 가운데를 지나는 2차 곡선)
        public static Geometry StrokeGeometry(IList<Point> pts)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(pts[0], false, false);
                if (pts.Count == 1) c.LineTo(new Point(pts[0].X + 0.01, pts[0].Y), true, true);
                else if (pts.Count == 2) c.LineTo(pts[1], true, true);
                else
                {
                    for (int i = 1; i < pts.Count - 1; i++)
                    {
                        var mid = new Point((pts[i].X + pts[i + 1].X) / 2, (pts[i].Y + pts[i + 1].Y) / 2);
                        c.QuadraticBezierTo(pts[i], mid, true, true);
                    }
                    c.LineTo(pts[pts.Count - 1], true, true);
                }
            }
            g.Freeze();
            return g;
        }

        static void DrawArrow(DrawingContext dc, Point a, Point b, double t, Brush brush)
        {
            Vector v = b - a;
            double len = v.Length;
            if (len < 1) return;
            v /= len;
            var n = new Vector(-v.Y, v.X);
            double head = ArrowHead(t, len);
            Point neck = b - v * head * 0.82;
            var pen = new Pen(brush, t) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Flat };
            pen.Freeze();
            dc.DrawLine(pen, a, neck);
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(b, true, true);
                c.LineTo(b - v * head + n * head * 0.56, true, true);
                c.LineTo(b - v * head * 0.82, true, true);
                c.LineTo(b - v * head - n * head * 0.56, true, true);
            }
            g.Freeze();
            var edge = new Pen(brush, Math.Max(1, t * 0.35)) { LineJoin = PenLineJoin.Round };
            edge.Freeze();
            dc.DrawGeometry(brush, edge, g);
        }

        static void DrawText(DrawingContext dc, CapMark m)
        {
            double px, py;
            Pads(m, out px, out py);
            bool light = IsLight(m.Rgb);
            if (m.Style == "box")
            {
                var size = TextBox(m);
                double round = Math.Round(m.Size * 0.3);
                dc.DrawRoundedRectangle(BrushOf(ColorOf(m.Rgb)), null, new Rect(m.X1, m.Y1, size.Width, size.Height), round, round);
                dc.DrawText(TextOf(m, light ? InkBrush : WhiteBrush), new Point(m.X1 + px, m.Y1 + py));
                return;
            }
            // 테두리 글자: 어떤 바탕 위에서도 읽히게 글자 둘레에 테두리(아주 밝은 글자만 어두운 테두리)
            Brush fill = BrushOf(ColorOf(m.Rgb));
            var geo = TextOf(m, fill).BuildGeometry(new Point(m.X1 + px, m.Y1 + py));
            var halo = new Pen(DarkHalo(m.Rgb) ? BrushOf(Color.FromArgb(0xE6, 0x22, 0x25, 0x2F)) : WhiteBrush, Halo(m) * 2) { LineJoin = PenLineJoin.Round };
            halo.Freeze();
            dc.DrawGeometry(null, halo, geo);
            dc.DrawGeometry(fill, null, geo);
        }

        static void DrawStep(DrawingContext dc, CapMark m)
        {
            double r = m.Size / 2;
            var center = new Point(m.X1, m.Y1);
            var ring = new Pen(WhiteBrush, Math.Max(1.5, m.Size * 0.07));
            ring.Freeze();
            dc.DrawEllipse(BrushOf(ColorOf(m.Rgb)), ring, center, r, r);
            string s = m.Number.ToString(CultureInfo.InvariantCulture);
            var face = new Typeface(Theme.Font, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            var ft = new FormattedText(s, Ko, FlowDirection.LeftToRight, face, Math.Max(4, m.Size * (s.Length > 2 ? 0.38 : s.Length > 1 ? 0.48 : 0.58)), IsLight(m.Rgb) ? InkBrush : WhiteBrush, 1.0);
            var g = ft.BuildGeometry(new Point(0, 0));
            Rect b = g.Bounds;
            if (b.IsEmpty) return;
            g.Transform = new TranslateTransform(center.X - b.X - b.Width / 2, center.Y - b.Y - b.Height / 2);
            dc.DrawGeometry(IsLight(m.Rgb) ? InkBrush : WhiteBrush, null, g);
        }

        /// 아직 픽셀에 적용하지 않은 가리기(끄는 중): 빗금 대신 옅은 회색 + 점선
        public static void DrawPending(DrawingContext dc, CapMark m, double line)
        {
            Rect r = m.Area;
            dc.DrawRectangle(BrushOf(Color.FromArgb(0x99, 0x80, 0x86, 0x94)), null, r);
            var pen = new Pen(WhiteBrush, line) { DashStyle = new DashStyle(new double[] { 3, 2 }, 0) };
            pen.Freeze();
            dc.DrawRectangle(null, pen, r);
        }

        // ── 픽셀 ──

        /// 가리기를 픽셀에 적용한 그림. 가리기가 없으면 그대로 돌려준다. pixels는 원본 픽셀(있으면 다시 읽지 않는다).
        public static BitmapSource Redact(BitmapSource src, IList<CapMark> marks, Bgra pixels, CapMark skip)
        {
            bool any = false;
            foreach (var m in marks)
            {
                if (m.Kind == CapKind.Blur && m != skip)
                {
                    any = true;
                    break;
                }
            }
            if (!any) return src;
            Bgra b;
            if (pixels != null)
            {
                b = new Bgra(pixels.W, pixels.H);
                Buffer.BlockCopy(pixels.P, 0, b.P, 0, pixels.P.Length);
            }
            else b = Bgra.From(src);
            foreach (var m in marks)
            {
                if (m.Kind == CapKind.Blur && m != skip) Apply(b, m);
            }
            return b.ToBitmap();
        }

        /// 가리기 하나: mosaic(모자이크) · blur(흐림) · fill(칠하기)
        public static void Apply(Bgra b, CapMark m)
        {
            Rect r = m.Area;
            int x0 = Clamp((int)Math.Floor(r.Left), 0, b.W), y0 = Clamp((int)Math.Floor(r.Top), 0, b.H);
            int x1 = Clamp((int)Math.Ceiling(r.Right), 0, b.W), y1 = Clamp((int)Math.Ceiling(r.Bottom), 0, b.H);
            int w = x1 - x0, h = y1 - y0;
            if (w <= 0 || h <= 0) return;
            int side = Math.Min(w, h);
            switch (m.Style)
            {
                case "fill":
                    PhotoRender.FillRegion(b, x0, y0, w, h, m.Rgb, false);
                    break;
                case "blur":
                    PhotoRender.BlurRegion(b, x0, y0, w, h, Clamp(side / 4, 6, 40), false);
                    break;
                default:
                    PhotoRender.MosaicRegion(b, x0, y0, w, h, Clamp(side / 6, 8, 32), false);
                    break;
            }
        }

        static int Clamp(int v, int lo, int hi)
        {
            return v < lo ? lo : v > hi ? hi : v;
        }

        // ── 저장할 그림 ──

        /// 저장·복사할 그림: 가리기 → 표시 → 자르기 → 테두리 → 크기
        public static BitmapSource Render(BitmapSource src, CapState s, Bgra pixels)
        {
            BitmapSource img = Redact(src, s.Marks, pixels, null);
            int w = src.PixelWidth, h = src.PixelHeight;
            bool vector = false;
            foreach (var m in s.Marks)
            {
                if (m.Kind != CapKind.Blur)
                {
                    vector = true;
                    break;
                }
            }
            if (vector)
            {
                var dv = new DrawingVisual();
                RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.NearestNeighbor);
                using (var dc = dv.RenderOpen())
                {
                    dc.DrawImage(img, new Rect(0, 0, w, h));
                    DrawMarks(dc, s.Marks, w, h, null);
                }
                img = Rasterize(dv, w, h);
            }
            Int32Rect crop = CropIn(s, w, h);
            if (crop.Width != w || crop.Height != h)
            {
                var c = new CroppedBitmap(img, crop);
                c.Freeze();
                img = c;
            }
            img = Framed(img, s.Frame);
            if (s.Percent > 0 && s.Percent != 100)
            {
                // 화면에 적어 둔 크기(OutputSize)와 한 픽셀도 어긋나지 않게, 그 크기에 맞춘 배율로 줄이고 늘린다
                int tw = Scaled(img.PixelWidth, s.Percent), th = Scaled(img.PixelHeight, s.Percent);
                var t = new TransformedBitmap(img, new ScaleTransform((double)tw / img.PixelWidth, (double)th / img.PixelHeight));
                t.Freeze();
                img = t;
            }
            return img;
        }

        /// v를 percent %로 한 픽셀 수(반은 올린다. 1보다 작아지지 않는다)
        static int Scaled(int v, int percent)
        {
            return Math.Max(1, (int)Math.Round(v * percent / 100.0, MidpointRounding.AwayFromZero));
        }

        /// 그림 안으로 줄인 자르기(없으면 그림 전체)
        public static Int32Rect CropIn(CapState s, int w, int h)
        {
            if (!s.HasCrop) return new Int32Rect(0, 0, w, h);
            int x = Clamp(s.Crop.X, 0, w - 1), y = Clamp(s.Crop.Y, 0, h - 1);
            int cw = Clamp(s.Crop.Width, 1, w - x), ch = Clamp(s.Crop.Height, 1, h - y);
            return new Int32Rect(x, y, cw, ch);
        }

        /// 저장했을 때의 크기
        public static void OutputSize(int w, int h, CapState s, out int ow, out int oh)
        {
            Int32Rect c = CropIn(s, w, h);
            ow = c.Width;
            oh = c.Height;
            if (s.Frame == "line")
            {
                ow += 2;
                oh += 2;
            }
            else if (s.Frame == "shadow")
            {
                int m = ShadowMargin(ow, oh);
                ow += m * 2;
                oh += m * 2;
            }
            if (s.Percent > 0 && s.Percent != 100)
            {
                ow = Scaled(ow, s.Percent);
                oh = Scaled(oh, s.Percent);
            }
        }

        static BitmapSource Rasterize(Visual v, int w, int h)
        {
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(v);
            rtb.Freeze();
            return rtb;
        }

        static int ShadowMargin(int w, int h)
        {
            return Clamp(Math.Min(w, h) / 12, 12, 40);
        }

        /// 테두리: line(옅은 회색 1픽셀 선) · shadow(둘레에 투명 여백 + 아래로 진 부드러운 그림자)
        static BitmapSource Framed(BitmapSource img, string frame)
        {
            if (frame != "line" && frame != "shadow") return img;
            int w = img.PixelWidth, h = img.PixelHeight;
            var dv = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.NearestNeighbor);
            int cw, ch;
            using (var dc = dv.RenderOpen())
            {
                if (frame == "line")
                {
                    cw = w + 2;
                    ch = h + 2;
                    dc.DrawRectangle(BrushOf(Theme.Hex(0xC9CDD4)), null, new Rect(0, 0, cw, ch));
                    dc.DrawImage(img, new Rect(1, 1, w, h));
                }
                else
                {
                    int m = ShadowMargin(w, h);
                    cw = w + m * 2;
                    ch = h + m * 2;
                    const int q = 4;
                    int mw = (cw + q - 1) / q, mh = (ch + q - 1) / q;
                    var mask = new Bgra(mw, mh);
                    int sx0 = m / q, sy0 = (m + m / 4) / q, sx1 = Math.Min(mw, (m + w) / q), sy1 = Math.Min(mh, (m + m / 4 + h) / q);
                    for (int y = sy0; y < sy1; y++)
                    {
                        for (int x = sx0; x < sx1; x++)
                        {
                            int i = (y * mw + x) * 4;
                            mask.P[i] = 255;
                        }
                    }
                    byte[] soft = PhotoRender.BoxBlur(mask.P, mw, mh, Math.Max(1, m / q / 2), 3);
                    var shade = new Bgra(mw, mh);
                    for (int i = 0; i < soft.Length; i += 4) shade.P[i + 3] = (byte)(soft[i] * 0.34);
                    var group = new DrawingGroup();
                    RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.HighQuality);
                    using (var g = group.Open()) g.DrawImage(shade.ToBitmap(), new Rect(0, 0, mw * q, mh * q));
                    dc.DrawDrawing(group);
                    dc.DrawImage(img, new Rect(m, m, w, h));
                }
            }
            return Rasterize(dv, cw, ch);
        }
    }
}
