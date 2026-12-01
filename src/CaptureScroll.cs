// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 스크롤 캡처의 계산: 화면의 같은 자리를 내려 가며 찍은 장들을 이어 붙여 긴 그림 한 장으로 만든다.
// 창(CaptureScrollUi)과 떼어 두어 창 없이·진짜 화면 없이 시험한다.
//  · ScrollFrame  찍은 한 장(픽셀 + 줄마다의 지문)
//  · ScrollMatch  두 장 사이에 내용이 몇 줄 움직였는지 찾는다(제자리에 붙어 있는 머리말·바닥글·옆 칸은 빼고 본다)
//  · ScrollStitch 자리를 안 장들을 긴 판에 옮긴다. 화면에 붙어 있는 것(머리말·바닥글·떠 있는 단추·스크롤 막대)은 한 번만 남긴다
//  · ScrollRun    저절로 내리며 찍기·손으로 내리며 찍기의 차례(언제 휠을 보내고 언제 끝내는지)
using System;
using System.Collections.Generic;
using System.Linq;

namespace Bakkum
{
    /// 찍은 한 장. 픽셀은 0xFFRRGGBB(위쪽 줄부터)이고, 같은 크기의 장끼리만 견준다.
    sealed class ScrollFrame
    {
        public readonly int W, H;
        public readonly int[] Px;
        /// 찍을 때 마우스가 있던 줄 둘레(Hover0 이상 Hover1 미만). 마우스를 올리면 색이 바뀌거나 풍선 도움말이 뜨므로
        /// 이 줄들은 다른 장에서 본 것이 있으면 그것을 쓴다. 마우스가 밖에 있었으면 둘 다 -1.
        public int Hover0 = -1, Hover1 = -1;
        int[] cells;

        public ScrollFrame(int w, int h, int[] px)
        {
            W = w;
            H = h;
            Px = px;
        }

        /// 화면에서 읽은 파랑·초록·빨강·빈칸 바이트에서 만든다(빈칸은 불투명으로 채운다)
        public static ScrollFrame FromBgra(int w, int h, byte[] bgra)
        {
            var px = new int[w * h];
            Buffer.BlockCopy(bgra, 0, px, 0, w * h * 4);
            const int opaque = unchecked((int)0xFF000000);
            for (int i = 0; i < px.Length; i++) px[i] |= opaque;
            return new ScrollFrame(w, h, px);
        }

        /// 한 줄을 가로로 나눈 묶음 수(너비 40픽셀에 하나꼴, 4~48)
        public static int BlocksFor(int w)
        {
            return Math.Max(4, Math.Min(48, w / 40));
        }

        /// 양 끝 묶음의 너비. 스크롤 막대(배율 150%에서 26픽셀쯤)가 내용 묶음에 섞이지 않게 양 끝을 따로 묶는다.
        public static int EdgeFor(int w)
        {
            return Math.Max(1, Math.Min(w / 8, Math.Max(32, w / 40)));
        }

        public int Blocks
        {
            get { return BlocksFor(W); }
        }

        /// 줄 y · 묶음 k의 지문(y * Blocks + k). 픽셀이 하나라도 다르면 지문이 다르다.
        public int[] Cells
        {
            get
            {
                if (cells != null) return cells;
                int n = Blocks;
                var c = new int[H * n];
                // 묶음 0과 n-1은 양 끝의 가는 줄, 그 사이를 n-2개로 똑같이 나눈다
                var edge = new int[n + 1];
                int side = EdgeFor(W);
                edge[n] = W;
                for (int k = 1; k < n; k++) edge[k] = side + (int)((long)(k - 1) * (W - 2 * side) / (n - 2));
                for (int y = 0; y < H; y++)
                {
                    int row = y * W;
                    for (int k = 0; k < n; k++)
                    {
                        int h = 17;
                        for (int x = edge[k], end = edge[k + 1]; x < end; x++) h = unchecked(h * 31 + Px[row + x]);
                        c[y * n + k] = h;
                    }
                }
                cells = c;
                return c;
            }
        }

        public bool SameAs(ScrollFrame o)
        {
            if (o == null || o.W != W || o.H != H) return false;
            if (o == this) return true;
            int[] a = Px, b = o.Px;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i]) return false;
            }
            return true;
        }
    }

    /// 두 장을 견준 결과
    sealed class ScrollMove
    {
        /// same(그대로) · moved(움직였다) · lost(어디로 갔는지 모른다)
        public string Kind = "same";
        /// 내용이 위로 올라간 줄 수(아래로 내렸으면 +, 위로 올렸으면 -)
        public int Dy;
        public double Score;
        /// 제자리에 그대로인 위·아래 줄 수와 그 사이(바뀐 곳)의 높이
        public int Top, Bottom, Band;
        /// 내용이 밋밋해서(빈 곳) 지난번 걸음만큼 내려갔다고 짐작했다
        public bool Guessed;
        /// 내용은 그대로인데 화면 한쪽이 움직이고 있다(움직이는 그림·영상)
        public bool Animated;
        /// 가장자리의 가는 줄(스크롤 막대)만 바뀌었다
        public bool EdgeOnly;
        /// 같은 자리에서 화면만 다시 그려졌다(흐릿하게 먼저 그리고 또렷하게 고치는 프로그램). 기준 장을 새로 그려진 것으로 바꿨다.
        public bool Redrawn;
        /// 어느 길로 찾았는지(시험이 본다): f 예상 걸음이 꼭 맞음 · r 줄 지문 · c 묶음 지문 · g 빈 곳 짐작 · w 화면 전체
        public string Path = "";
    }

    static class ScrollMatch
    {
        /// 바뀐 곳이 이보다 낮으면 스크롤이 아니라 깜박이는 커서 같은 작은 변화로 본다
        public const int MinBand = 16;
        /// 겹쳐 볼 줄이 적어도 이만큼은 있어야 하고, 그 가운데 증거가 되는 줄도 이만큼은 있어야 한다
        const int MinOverlap = 8;
        const double CellPass = 0.6, WholePass = 0.95, Tie = 0.015;

        /// a 다음에 찍은 b에서 내용이 몇 줄 움직였는지.
        /// predict: 예상 걸음(모르면 0). 0이 아니면 그 쪽(+면 아래)으로 간 것만 찾고, 같은 점수일 때 가까운 걸음을 고른다.
        public static ScrollMove Analyze(ScrollFrame a, ScrollFrame b, int predict)
        {
            return Analyze(a, b, predict, 0);
        }

        /// lean: 같은 점수인 걸음이 여럿일 때(같은 줄이 되풀이되는 표) 가까운 쪽을 고를 걸음. 방향을 묶지 않고 짐작에도 쓰지 않는다(손으로 내릴 때의 지난 걸음).
        public static ScrollMove Analyze(ScrollFrame a, ScrollFrame b, int predict, int lean)
        {
            var r = new ScrollMove();
            int H = a.H, n = a.Blocks;
            int[] ca = a.Cells, cb = b.Cells;
            var changed = new int[n];
            var rowSame = new bool[H];
            for (int y = 0; y < H; y++)
            {
                bool same = true;
                int at = y * n;
                for (int k = 0; k < n; k++)
                {
                    if (ca[at + k] == cb[at + k]) continue;
                    changed[k]++;
                    same = false;
                }
                rowSame[y] = same;
            }
            int top = 0;
            while (top < H && rowSame[top]) top++;
            if (top == H) return r;
            int bottom = 0;
            while (rowSame[H - 1 - bottom]) bottom++;
            int y0 = top, y1 = H - bottom;
            r.Top = top;
            r.Bottom = bottom;
            r.Band = y1 - y0;
            if (r.Band < MinBand) return r;

            // 내용이 흐르는 묶음: 화면 높이의 12% 넘는 줄에서 제자리 픽셀이 달라진 묶음.
            // 그런 묶음이 없으면(빈 곳을 지나는 중이거나 글이 아주 적으면) 조금이라도 바뀐 묶음으로 본다.
            int strong = Math.Max(1, H * 12 / 100);
            // 양 끝 묶음(스크롤 막대가 있는 곳)은 걸음을 찾는 데 쓰지 않는다: 손잡이는 내용과 다르게 움직여서,
            // 같은 줄이 되풀이되는 내용에서는 손잡이를 피해 가는 엉뚱한 걸음이 더 잘 맞아 보인다.
            var live = new List<int>();
            for (int k = 1; k < n - 1; k++)
            {
                if (changed[k] >= strong) live.Add(k);
            }
            bool weak = live.Count == 0;
            if (weak)
            {
                for (int k = 1; k < n - 1; k++)
                {
                    if (changed[k] > 0) live.Add(k);
                }
                if (live.Count == 0)
                {
                    if (changed[0] > 0) live.Add(0);
                    if (changed[n - 1] > 0) live.Add(n - 1);
                }
            }
            bool hinted = predict != 0 && Math.Abs(predict) < H;
            int dir = predict > 0 ? 1 : predict < 0 ? -1 : 0;
            int near = predict != 0 ? predict : lean;
            // 마우스가 있던 줄 둘레(올리면 색이 바뀌는 줄)는 견주지 않는다
            var skipA = new bool[H];
            var skipB = new bool[H];
            for (int y = 0; y < H; y++)
            {
                skipA[y] = y >= a.Hover0 && y < a.Hover1;
                skipB[y] = y >= b.Hover0 && y < b.Hover1;
            }

            if (weak)
            {
                // 글이 아주 적거나 빈 곳이다. 지난번 걸음만큼 내려갔다고 보아도 화면과 어긋나지 않으면 그렇게 본다
                // (양 끝 묶음은 스크롤 막대일 수 있어서 빼고 본다. 막대의 손잡이는 내용과 반대로 움직이므로 그것으로 걸음을 재면 안 된다).
                var inner = new List<int>();
                for (int k = 1; k < n - 1; k++) inner.Add(k);
                if (hinted && Consistent(ca, cb, n, H, inner, predict, skipA, skipB)) return Moved(r, predict, 1, "g");
                if (NarrowEdge(a, b, rowSame, y0, y1))
                {
                    r.EdgeOnly = true;
                    return r;
                }
            }
            // 예상 걸음만큼 밀면 내용이 흐르는 묶음이 모두 꼭 맞는다(내용이 화면 밖으로 다 나가 빈 화면이 될 때도 여기서 맞는다)
            if (!weak && hinted && Consistent(ca, cb, n, H, live, predict, skipA, skipB)) return Moved(r, predict, 1, "f");

            var ra = new int[H];
            var rb = new int[H];
            for (int y = 0; y < H; y++)
            {
                int ha = 17, hb = 17, at = y * n;
                for (int i = 0; i < live.Count; i++)
                {
                    int k = live[i];
                    ha = unchecked(ha * 31 + ca[at + k]);
                    hb = unchecked(hb * 31 + cb[at + k]);
                }
                ra[y] = ha;
                rb[y] = hb;
            }
            // 윗줄과 다른 줄만 증거로 센다(빈 곳·세로줄만 있는 곳은 어디에 대도 맞아서 증거가 못 된다)
            var ia = new bool[H];
            var ib = new bool[H];
            for (int y = 0; y < H; y++)
            {
                ia[y] = y == 0 || ra[y] != ra[y - 1];
                ib[y] = y == 0 || rb[y] != rb[y - 1];
            }
            // ① 줄 지문으로 그럴듯한 걸음들을 고르고 ② 걸음마다 묶음 지문으로 다시 잰다.
            // 다시 잴 때는 제자리에 그대로인 묶음(화면에 붙어 있는 단추 등)을 빼므로, 그런 것에 가려 덜 맞아 보이던 진짜 걸음이 제 점수를 받는다.
            int dy;
            double score;
            var cands = RowCandidates(ra, rb, ia, ib, skipA, skipB, y0, y1, near, dir);
            if (Refine(ca, cb, n, live, skipA, skipB, y0, y1, cands, near, out dy, out score) && score >= CellPass) return Moved(r, dy, score, "r");
            // 줄 전체로는 걸음이 안 나올 때(움직이는 그림이 넓게 있을 때): 모든 걸음을 묶음 지문으로 본다
            if (SearchCells(ca, cb, n, live, skipA, skipB, y0, y1, near, dir, out dy, out score) && score >= CellPass) return Moved(r, dy, score, "c");
            // 제자리에서 같아 보인 줄도 사실은 흐른 내용일 수 있다(같은 줄이 되풀이되는 표): 화면 전체로 다시 찾되 거의 다 맞아야 한다
            if (y0 > 0 || y1 < H)
            {
                var whole = PickCandidate(RowCandidates(ra, rb, ia, ib, skipA, skipB, 0, H, near, dir), near);
                if (whole != null && whole.Score >= WholePass) return Moved(r, whole.Dy, whole.Score, "w");
            }
            if (StandsStill(cb, n, top, bottom, r.Band, H))
            {
                r.Animated = true;
                return r;
            }
            r.Kind = "lost";
            return r;
        }

        static ScrollMove Moved(ScrollMove r, int dy, double score, string path)
        {
            r.Kind = "moved";
            r.Dy = dy;
            r.Score = score;
            r.Guessed = path == "g";
            r.Path = path;
            return r;
        }

        /// 걸음 하나의 점수
        sealed class Cand
        {
            public int Dy;
            /// 맞은 증거 / 모든 증거
            public double Score;
            /// 점수에 증거의 양을 곱한 것(증거가 너무 적으면 깎는다)
            public double Quality;
        }

        /// 줄 y0~y1 안에서 b의 줄 y와 a의 줄 y+dy를 줄 지문으로 견주어, 그럴듯한 걸음들을 고른다(가장 좋은 것에서 0.4 안쪽, 많아야 24개와 near)
        static List<Cand> RowCandidates(int[] ra, int[] rb, bool[] ia, bool[] ib, bool[] skipA, bool[] skipB, int y0, int y1, int near, int dir)
        {
            var list = new List<Cand>();
            int band = y1 - y0, maxShift = band - MinOverlap;
            if (maxShift < 1) return list;
            double full = Math.Max(MinOverlap, band / 16.0), best = -1;
            Cand nearOne = null;
            for (int dy = -maxShift; dy <= maxShift; dy++)
            {
                if (dy == 0 || (dir > 0 && dy < 0) || (dir < 0 && dy > 0)) continue;
                int from = dy > 0 ? y0 : y0 - dy, to = dy > 0 ? y1 - dy : y1;
                int eq = 0, info = 0;
                for (int y = from; y < to; y++)
                {
                    if (skipB[y] || skipA[y + dy]) continue;
                    if (rb[y] == ra[y + dy])
                    {
                        if (!ib[y] && !ia[y + dy]) continue;
                        eq++;
                    }
                    info++;
                }
                if (info < Math.Max(MinOverlap, (to - from) / 40)) continue;
                var c = new Cand { Dy = dy, Score = (double)eq / info };
                c.Quality = c.Score * Math.Min(1.0, info / full);
                if (c.Quality > best) best = c.Quality;
                if (dy == near) nearOne = c;
                if (c.Quality >= 0.3) list.Add(c);
            }
            if (best < 0) return new List<Cand>();
            double floor = Math.Max(0.3, best - 0.4);
            list.RemoveAll(c => c.Quality < floor);
            list.Sort((p, q) => q.Quality.CompareTo(p.Quality));
            if (list.Count > 24) list.RemoveRange(24, list.Count - 24);
            if (nearOne != null && !list.Contains(nearOne) && nearOne.Quality > 0) list.Add(nearOne);
            return list;
        }

        /// 고른 걸음들 가운데 가장 좋은 것. 비슷하게 좋은 것이 여럿이면 near에 가까운 것, near가 없으면 아래로 가장 짧은 것.
        static Cand PickCandidate(List<Cand> list, int near)
        {
            double best = -1;
            foreach (var c in list)
            {
                if (c.Quality > best) best = c.Quality;
            }
            if (best <= 0) return null;
            Cand pick = null;
            foreach (var c in list)
            {
                if (c.Quality < best - Tie) continue;
                if (pick == null || Closer(c.Dy, pick.Dy, near)) pick = c;
            }
            return pick;
        }

        /// 걸음 dy를 묶음 지문으로 잰다. 제자리에 그대로인 묶음(화면에 붙어 있는 것이거나 빈 곳)과 윗줄과 같은 묶음은 증거로 쓰지 않는다.
        static Cand CellScore(int[] ca, int[] cb, int n, List<int> live, bool[] skipA, bool[] skipB, int y0, int y1, int dy, int stride)
        {
            int from = dy > 0 ? y0 : y0 - dy, to = dy > 0 ? y1 - dy : y1;
            int eq = 0, info = 0;
            for (int y = Math.Max(1, from); y < to; y += stride)
            {
                if (y + dy < 1 || skipB[y] || skipA[y + dy]) continue;
                int atB = y * n, atA = (y + dy) * n;
                for (int j = 0; j < live.Count; j++)
                {
                    int k = live[j];
                    int vb = cb[atB + k], va = ca[atA + k];
                    if (vb == ca[atB + k] || va == cb[atA + k]) continue;
                    if (vb == va)
                    {
                        if (vb == cb[atB - n + k] && va == ca[atA - n + k]) continue;
                        eq++;
                    }
                    info++;
                }
            }
            if (info < Math.Max(MinOverlap, (to - from) / stride * live.Count / 80)) return null;
            var c = new Cand { Dy = dy, Score = (double)eq / info };
            double full = Math.Max(MinOverlap, (y1 - y0) / 16.0) * Math.Max(1.0, live.Count / 2.0) / stride;
            c.Quality = c.Score * Math.Min(1.0, info / full);
            return c;
        }

        /// 줄 지문으로 고른 걸음들을 묶음 지문으로 다시 재어 가장 좋은 것을 고른다
        static bool Refine(int[] ca, int[] cb, int n, List<int> live, bool[] skipA, bool[] skipB, int y0, int y1, List<Cand> rows, int near, out int pick, out double pickScore)
        {
            pick = 0;
            pickScore = 0;
            var cells = new List<Cand>();
            foreach (var c in rows)
            {
                var d = CellScore(ca, cb, n, live, skipA, skipB, y0, y1, c.Dy, 1);
                if (d != null) cells.Add(d);
            }
            var best = PickCandidate(cells, near);
            if (best == null) return false;
            pick = best.Dy;
            pickScore = best.Score;
            return true;
        }

        /// 모든 걸음을 묶음 지문으로 본다(줄은 하나 걸러, 화면이 아주 높으면 더 듬성듬성)
        static bool SearchCells(int[] ca, int[] cb, int n, List<int> live, bool[] skipA, bool[] skipB, int y0, int y1, int near, int dir, out int pick, out double pickScore)
        {
            pick = 0;
            pickScore = 0;
            int band = y1 - y0, maxShift = band - MinOverlap;
            if (maxShift < 1) return false;
            int stride = Math.Max(2, band / 300);
            var cells = new List<Cand>();
            for (int dy = -maxShift; dy <= maxShift; dy++)
            {
                if (dy == 0 || (dir > 0 && dy < 0) || (dir < 0 && dy > 0)) continue;
                var d = CellScore(ca, cb, n, live, skipA, skipB, y0, y1, dy, stride);
                if (d != null && d.Quality >= 0.3) cells.Add(d);
            }
            var best = PickCandidate(cells, near);
            if (best == null) return false;
            pick = best.Dy;
            pickScore = best.Score;
            return true;
        }

        static bool Closer(int dy, int cur, int predict)
        {
            if (predict != 0)
            {
                int a = Math.Abs(dy - predict), b = Math.Abs(cur - predict);
                if (a != b) return a < b;
            }
            if ((dy > 0) != (cur > 0)) return dy > 0;
            return Math.Abs(dy) < Math.Abs(cur);
        }

        /// 내용이 dy만큼 움직였다고 볼 때, 그 묶음들이 화면과 하나도 어긋나지 않는지(마우스가 있던 줄 둘레는 빼고)
        static bool Consistent(int[] ca, int[] cb, int n, int H, List<int> blocks, int dy, bool[] skipA, bool[] skipB)
        {
            int from = dy > 0 ? 0 : -dy, to = dy > 0 ? H - dy : H;
            if (blocks.Count == 0 || to - from < MinOverlap) return false;
            for (int y = from; y < to; y++)
            {
                if (skipB[y] || skipA[y + dy]) continue;
                int atB = y * n, atA = (y + dy) * n;
                for (int i = 0; i < blocks.Count; i++)
                {
                    int k = blocks[i];
                    if (cb[atB + k] != ca[atA + k]) return false;
                }
            }
            return true;
        }

        /// 두 장이 같은 자리를 보고 있는지(픽셀은 조금 달라도): 8×8 픽셀 덩어리의 평균 밝기가 거의 같은 덩어리가 95% 넘으면 같은 자리다.
        /// 내용이 움직였으면 글이 있던 덩어리의 밝기가 달라진다.
        public static bool SamePlace(ScrollFrame a, ScrollFrame b)
        {
            const int side = 8, tol = 10 * 3 * side * side;
            int W = a.W, H = a.H, alike = 0, all = 0;
            int[] pa = a.Px, pb = b.Px;
            for (int y0 = 0; y0 + side <= H; y0 += side)
            {
                for (int x0 = 0; x0 + side <= W; x0 += side)
                {
                    int ra = 0, ga = 0, ba = 0, rb = 0, gb = 0, bb = 0;
                    for (int y = y0; y < y0 + side; y++)
                    {
                        int at = y * W + x0;
                        for (int x = 0; x < side; x++)
                        {
                            int va = pa[at + x], vb = pb[at + x];
                            ra += (va >> 16) & 255;
                            ga += (va >> 8) & 255;
                            ba += va & 255;
                            rb += (vb >> 16) & 255;
                            gb += (vb >> 8) & 255;
                            bb += vb & 255;
                        }
                    }
                    all++;
                    if (Math.Abs(ra - rb) + Math.Abs(ga - gb) + Math.Abs(ba - bb) <= tol) alike++;
                }
            }
            return all > 0 && alike * 100 >= all * 95;
        }

        /// 제자리에서 달라진 픽셀이 모두 왼쪽이나 오른쪽 끝의 가는 세로 줄 안에 있는지(스크롤 막대의 손잡이)
        static bool NarrowEdge(ScrollFrame a, ScrollFrame b, bool[] rowSame, int y0, int y1)
        {
            int W = a.W, minX = W, maxX = -1;
            int[] pa = a.Px, pb = b.Px;
            for (int y = y0; y < y1; y++)
            {
                if (rowSame[y]) continue;
                int at = y * W;
                for (int x = 0; x < minX; x++)
                {
                    if (pa[at + x] == pb[at + x]) continue;
                    minX = x;
                    break;
                }
                for (int x = W - 1; x > maxX; x--)
                {
                    if (pa[at + x] == pb[at + x]) continue;
                    maxX = x;
                    break;
                }
            }
            if (maxX < minX) return false;
            int strip = ScrollFrame.EdgeFor(W);
            return maxX - minX + 1 <= strip && (minX >= W - strip || maxX < strip);
        }

        /// 어느 걸음으로도 안 맞을 때: 바뀐 곳이 화면의 절반 아래이고 그 밖에 글(윗줄과 다른 줄)이 제자리에 그대로 있으면
        /// 내용은 움직이지 않았고 그림만 움직인 것으로 본다(스크롤했다면 그 글도 자리를 옮겼을 것이다).
        static bool StandsStill(int[] c, int n, int top, int bottom, int band, int H)
        {
            if (band * 2 > H) return false;
            int info = 0;
            for (int y = 1; y < H; y++)
            {
                if (y >= top && y <= H - bottom) continue;
                int at = y * n;
                for (int k = 0; k < n; k++)
                {
                    if (c[at + k] == c[at - n + k]) continue;
                    info++;
                    break;
                }
            }
            return info >= 20;
        }
    }

    /// 자리를 안 장들을 긴 판에 옮겨 그림 한 장으로 만든다.
    /// 내용 줄 번호: 처음 찍은 장의 맨 윗줄이 0이고, 아래로 내려갈수록 커진다(위로 올리면 음수도 된다).
    sealed class ScrollStitch
    {
        /// 이어 붙일 장 하나
        sealed class Key
        {
            public ScrollFrame F;
            /// 이 장의 맨 윗줄이 놓일 내용 줄
            public int Pos;
            /// 앞뒤 장의 같은 자리와 견주어 달라진 픽셀(내용이 흐르는 곳). 화면에 붙어 있는 것은 앞뒤 장과 같다.
            public bool[] Moving;
            /// 판에 옮길 때 건너뛴 픽셀: 0 = 내용, 1 = 화면에 붙어 있는 것, 2 = 마우스가 있던 줄 둘레
            public byte[] Mask;
        }

        /// 판의 픽셀: 0 = 아직 없음, 위 바이트가 0xFE = 화면에 붙어 있던 것을 임시로 둔 것, 0xFF = 내용
        const int Provisional = unchecked((int)0xFE000000), ColorBits = 0x00FFFFFF, Opaque = unchecked((int)0xFF000000);

        public readonly int W, H;
        ScrollFrame refFrame;
        int refPos;
        /// 아직 판에 옮기지 않은 장들(앞에서부터)과, 마지막으로 옮긴 장
        readonly List<Key> queue = new List<Key>();
        Key done, topKey, bottomKey;
        readonly List<int[]> rows = new List<int[]>();
        /// 판의 줄마다: 그 줄을 마지막으로 내용으로 옮긴 장에서 그 줄이 화면 맨 위에서 떨어진 거리(-1 = 아직 없음)
        readonly List<int> rowEdge = new List<int>();
        int rowsTop, minPos, maxPos, keyCount, lastKeyPos;
        readonly long[] colChanged, colBad;
        bool finished;

        public ScrollStitch(ScrollFrame first)
        {
            W = first.W;
            H = first.H;
            colChanged = new long[W];
            colBad = new long[W];
            refFrame = first;
            AddKey(first, 0);
        }

        /// 지금 보이는 장의 맨 윗줄이 있는 내용 줄
        public int Position
        {
            get { return refPos; }
        }

        /// 지금까지 이어 붙인 높이
        public int Height
        {
            get { return maxPos + H - minPos; }
        }

        public int Keys
        {
            get { return keyCount; }
        }

        /// 마지막으로 이어 붙인 장에서 얼마나 움직였는지
        public int SinceKey
        {
            get { return Math.Abs(refPos - lastKeyPos); }
        }

        /// 새로 읽은 장의 자리를 찾는다. key면 그 장을 이어 붙일 장으로 삼는다(아니면 자리만 따라간다).
        public ScrollMove Track(ScrollFrame f, int predict, bool key)
        {
            return Track(f, predict, 0, key);
        }

        /// lean: 같은 점수일 때 가까운 쪽을 고를 걸음(손으로 내릴 때의 지난 걸음)
        public ScrollMove Track(ScrollFrame f, int predict, int lean, bool key)
        {
            var m = ScrollMatch.Analyze(refFrame, f, predict, lean);
            if (m.Kind == "lost" && ScrollMatch.SamePlace(refFrame, f))
            {
                // 내용은 그 자리인데 픽셀이 조금 달라졌다: 새로 그려진 것을 기준으로 삼는다(이 자리의 장을 아직 판에 옮기지 않았으면 그것도 바꾼다)
                refFrame = f;
                if (queue.Count > 0 && queue[queue.Count - 1].Pos == refPos) queue[queue.Count - 1].F = f;
                m.Kind = "same";
                m.Redrawn = true;
                return m;
            }
            if (m.Kind != "moved") return m;
            refPos += m.Dy;
            refFrame = f;
            if (key) AddKey(f, refPos);
            return m;
        }

        /// 화면은 그대로인데 d줄 내려갔다고 본다(빈 곳을 지날 때). 지금 장이 d만큼 밀어도 자기와 같을 때만 된다.
        public bool Jump(int d)
        {
            if (d == 0 || Math.Abs(d) >= H) return false;
            int[] px = refFrame.Px;
            int from = d > 0 ? 0 : -d, to = d > 0 ? H - d : H;
            for (int y = from; y < to; y++)
            {
                int at = y * W, shifted = (y + d) * W;
                for (int x = 0; x < W; x++)
                {
                    if (px[at + x] != px[shifted + x]) return false;
                }
            }
            refPos += d;
            refFrame = new ScrollFrame(W, H, px) { Hover0 = refFrame.Hover0, Hover1 = refFrame.Hover1 };
            AddKey(refFrame, refPos);
            return true;
        }

        /// 지금 자리의 장을 이어 붙일 장으로 삼는다(이미 삼았으면 그대로)
        public void KeyHere()
        {
            if (refPos != lastKeyPos) AddKey(refFrame, refPos);
        }

        void AddKey(ScrollFrame f, int pos)
        {
            var k = new Key { F = f, Pos = pos };
            keyCount++;
            lastKeyPos = pos;
            if (keyCount == 1)
            {
                minPos = maxPos = pos;
                topKey = bottomKey = k;
            }
            if (pos < minPos)
            {
                minPos = pos;
                topKey = k;
            }
            if (pos > maxPos)
            {
                maxPos = pos;
                bottomKey = k;
            }
            if (queue.Count > 0) Columns(queue[queue.Count - 1], k);
            queue.Add(k);
            // 새 장이 오면 바로 앞 장의 '흐르는 픽셀'을 알 수 있고(그 앞 장·새 장과 견준다), 두 장 앞의 장을 판에 옮길 수 있다
            int c = queue.Count;
            if (c >= 2) SetMoving(queue[c - 2], c >= 3 ? queue[c - 3] : done, k);
            while (queue.Count >= 3)
            {
                Blit(queue[0], done, queue[1]);
                done = queue[0];
                queue.RemoveAt(0);
            }
        }

        void SetMoving(Key k, Key prev, Key next)
        {
            int[] px = k.F.Px;
            int[] pp = prev == null ? null : prev.F.Px, np = next == null ? null : next.F.Px;
            var moving = new bool[px.Length];
            for (int i = 0; i < px.Length; i++)
            {
                int v = px[i];
                moving[i] = (pp == null || pp[i] != v) && (np == null || np[i] != v);
            }
            k.Moving = moving;
        }

        int[] RowAt(int content)
        {
            if (rows.Count == 0) rowsTop = content;
            int i = content - rowsTop;
            if (i < 0)
            {
                rows.InsertRange(0, new int[-i][]);
                rowEdge.InsertRange(0, Enumerable.Repeat(-1, -i));
                rowsTop = content;
                i = 0;
            }
            while (i >= rows.Count)
            {
                rows.Add(null);
                rowEdge.Add(-1);
            }
            var row = rows[i];
            if (row == null)
            {
                row = new int[W];
                rows[i] = row;
            }
            return row;
        }

        /// 세로 줄마다: 제자리에서 바뀐 픽셀 수와, 그 가운데 '내용이 움직였다'로는 설명되지 않는 수.
        /// 스크롤 막대의 손잡이는 바뀌어도 내용처럼 움직이지 않으므로 뒤의 수가 많다.
        void Columns(Key a, Key b)
        {
            int dy = b.Pos - a.Pos;
            if (dy == 0 || Math.Abs(dy) >= H) return;
            int from = dy > 0 ? 0 : -dy, to = dy > 0 ? H - dy : H;
            int[] pa = a.F.Px, pb = b.F.Px;
            for (int y = from; y < to; y++)
            {
                int at = y * W, shifted = (y + dy) * W;
                for (int x = 0; x < W; x++)
                {
                    int v = pb[at + x];
                    if (v == pa[at + x]) continue;
                    colChanged[x]++;
                    if (v != pa[shifted + x]) colBad[x]++;
                }
            }
        }

        /// 장 k를 판에 옮긴다. 화면에 붙어 있는 픽셀은 건너뛴다. 붙어 있다고 보는 것:
        ///  ① 앞뒤 장의 같은 자리와 같고(제자리), 같은 내용 줄을 앞 장이나 뒤 장은 다르게 보았으며 그쪽은 흐르는 내용이었다
        ///  ② 앞 장에서 붙어 있던 것이 그 자리에 같은 색으로 그대로 있다
        ///  ③ 제자리이고 다르게 본 장이 있는데 그쪽도 제자리라 가릴 수 없을 때: 같은 줄에서 ①②와 이어져 있으면 붙어 있는 것
        void Blit(Key k, Key prev, Key next)
        {
            int[] px = k.F.Px;
            int[] pp = prev == null ? null : prev.F.Px, np = next == null ? null : next.F.Px;
            byte[] pm = prev == null ? null : prev.Mask;
            bool[] pMoving = prev == null ? null : prev.Moving, nMoving = next == null ? null : next.Moving;
            int dp = prev == null ? 0 : k.Pos - prev.Pos, dn = next == null ? 0 : next.Pos - k.Pos;
            // 픽셀마다: 0 = 내용, 1 = 붙어 있는 것, 2 = 마우스가 있던 줄 둘레, 3 = 가릴 수 없는 것
            var mask = new byte[W * H];
            var seeds = new Stack<int>();
            for (int y = 0; y < H; y++)
            {
                int at = y * W, yp = y + dp, yn = y - dn;
                if (y >= k.F.Hover0 && y < k.F.Hover1)
                {
                    for (int x = 0; x < W; x++) mask[at + x] = 2;
                    continue;
                }
                // 같은 내용 줄을 앞 장·뒤 장이 본 자리(마우스가 있던 줄 둘레에서 본 것은 증거로 쓰지 않는다)
                bool hasP = pp != null && dp != 0 && yp >= 0 && yp < H && !(yp >= prev.F.Hover0 && yp < prev.F.Hover1);
                bool hasN = np != null && dn != 0 && yn >= 0 && yn < H && !(yn >= next.F.Hover0 && yn < next.F.Hover1);
                int atP = yp * W, atN = yn * W;
                for (int x = 0; x < W; x++)
                {
                    if (k.Moving[at + x]) continue;
                    int v = px[at + x];
                    byte lab;
                    if (pp != null && pm != null && pm[at + x] == 1 && pp[at + x] == v) lab = 1;
                    else
                    {
                        bool conflict = false, sure = false;
                        if (hasP && pp[atP + x] != v)
                        {
                            conflict = true;
                            sure = pMoving[atP + x];
                        }
                        if (!sure && hasN && np[atN + x] != v)
                        {
                            conflict = true;
                            sure = nMoving != null && nMoving[atN + x];
                        }
                        lab = sure ? (byte)1 : conflict ? (byte)3 : (byte)0;
                    }
                    mask[at + x] = lab;
                    if (lab == 1) seeds.Push(at + x);
                }
            }
            // 붙어 있는 것(1)과 위·아래·옆으로 이어진 '가릴 수 없는 것'(3)은 붙어 있는 것으로, 나머지 3은 내용으로
            while (seeds.Count > 0)
            {
                int i = seeds.Pop(), x = i % W;
                if (x > 0 && mask[i - 1] == 3)
                {
                    mask[i - 1] = 1;
                    seeds.Push(i - 1);
                }
                if (x < W - 1 && mask[i + 1] == 3)
                {
                    mask[i + 1] = 1;
                    seeds.Push(i + 1);
                }
                if (i >= W && mask[i - W] == 3)
                {
                    mask[i - W] = 1;
                    seeds.Push(i - W);
                }
                if (i + W < mask.Length && mask[i + W] == 3)
                {
                    mask[i + W] = 1;
                    seeds.Push(i + W);
                }
            }
            // 내용 줄 하나를 여러 장이 보았으면 뒤 장의 것을 쓰되, 뒤 장에서 그 줄이 화면 맨 위 5분의 1 안에 있었으면
            // 앞 장이 더 아래에서 본 것을 남긴다. 맨 위에는 붙어 있는 머리말·그 그림자·반투명 막대가 겹쳐 있을 수 있다:
            // 머리말 바탕이 쪽 바탕과 같은 색이면 머리말 글자가 '붙어 있는 것'으로 가려지지 않아, 늘 뒤 장이 덮어쓰던 때에는
            // 이음매마다 머리말 조각·그림자 띠가 끼었다(브라우저 쪽, 배율 100%에서도).
            // 한계: 머리말이 찍는 곳 높이의 5분의 1보다 높으면 그 아래쪽은 여전히 낄 수 있다. 그러면 붙어 있는 줄 높이를 재어 쓴다.
            int zone = H / 5;
            for (int y = 0; y < H; y++)
            {
                int[] row = RowAt(k.Pos + y);
                int ri = k.Pos + y - rowsTop;
                bool nearer = y >= zone || y >= rowEdge[ri];
                if (nearer) rowEdge[ri] = y;
                int at = y * W;
                for (int x = 0; x < W; x++)
                {
                    byte lab = mask[at + x];
                    if (lab == 3)
                    {
                        lab = 0;
                        mask[at + x] = 0;
                    }
                    if (lab == 0)
                    {
                        if (nearer || (row[x] & Opaque) != Opaque) row[x] = px[at + x];
                    }
                    else if (row[x] == 0) row[x] = (px[at + x] & ColorBits) | Provisional;
                }
            }
            k.Mask = mask;
        }

        /// 화면에 붙어 있던 것을 그 장의 줄 y0~y1에서 판에 되살린다
        void Paint(Key k, int y0, int y1)
        {
            if (k == null || k.Mask == null) return;
            for (int y = y0; y < y1; y++)
            {
                int[] row = RowAt(k.Pos + y);
                int at = y * W;
                for (int x = 0; x < W; x++)
                {
                    if (k.Mask[at + x] == 1) row[x] = k.F.Px[at + x];
                }
            }
        }

        /// 내용처럼 움직이지 않는 세로 줄(스크롤 막대의 손잡이가 지나는 줄). 좁은 틈은 메우고 너무 가는 것은 뺀다.
        bool[] StuckColumns()
        {
            var stuck = new bool[W];
            for (int x = 0; x < W; x++) stuck[x] = colChanged[x] >= 12 && colBad[x] * 10 >= colChanged[x] * 4;
            int last = -10;
            for (int x = 0; x < W; x++)
            {
                if (!stuck[x]) continue;
                if (x - last > 1 && x - last <= 3)
                {
                    for (int i = last + 1; i < x; i++) stuck[i] = true;
                }
                last = x;
            }
            for (int x = 0; x < W;)
            {
                if (!stuck[x])
                {
                    x++;
                    continue;
                }
                int end = x;
                while (end < W && stuck[end]) end++;
                if (end - x < 3)
                {
                    for (int i = x; i < end; i++) stuck[i] = false;
                }
                x = end;
            }
            return stuck;
        }

        /// 그 장의 세로 줄 x에서 가장 많은 색
        static int Dominant(ScrollFrame f, int x)
        {
            var count = new Dictionary<int, int>();
            int best = f.Px[x], bestN = 0;
            for (int y = 0; y < f.H; y++)
            {
                int v = f.Px[y * f.W + x], c;
                count.TryGetValue(v, out c);
                c++;
                count[v] = c;
                if (c > bestN)
                {
                    bestN = c;
                    best = v;
                }
            }
            return best;
        }

        /// 긴 그림을 만든다(한 번만 부른다). 높이는 Height.
        public Bgra Finish()
        {
            if (finished) throw new InvalidOperationException("Finish는 한 번만");
            finished = true;
            // 남은 장들: 마지막 장은 뒤 장이 없으니 앞 장하고만 견준다
            if (queue.Count > 0)
            {
                var lastKey = queue[queue.Count - 1];
                SetMoving(lastKey, queue.Count >= 2 ? queue[queue.Count - 2] : done, null);
            }
            while (queue.Count > 0)
            {
                Blit(queue[0], done, queue.Count >= 2 ? queue[1] : null);
                done = queue[0];
                queue.RemoveAt(0);
            }
            int total = Height;
            bool scrolled = total > H;
            if (scrolled)
            {
                // 화면에 붙어 있던 것은 한 번만: 맨 위 장의 위쪽 절반에 있던 것은 맨 위에, 맨 아래 장의 아래쪽 절반에 있던 것은 맨 아래에
                Paint(topKey, 0, H / 2);
                Paint(bottomKey, H / 2, H);
            }
            for (int c = minPos; c < minPos + total; c++) RowAt(c);
            if (scrolled)
            {
                bool[] stuck = StuckColumns();
                for (int x = 0; x < W; x++)
                {
                    if (!stuck[x]) continue;
                    // 스크롤 막대가 지나는 줄: 위쪽 절반은 맨 위 장, 아래쪽 절반은 맨 아래 장 그대로, 그 사이는 그 줄의 바탕색
                    int fill = Dominant(topKey.F, x);
                    for (int i = 0; i < total; i++) rows[i][x] = fill;
                    for (int y = 0; y < H / 2; y++) rows[y][x] = topKey.F.Px[y * W + x];
                    for (int y = H / 2; y < H; y++) rows[maxPos - minPos + y][x] = bottomKey.F.Px[y * W + x];
                }
            }
            // 한 번도 내용으로 본 적이 없는 픽셀: 그런 것이 많은 세로 줄(움직이지 않는 옆 칸)은 그 줄의 바탕색으로,
            // 드문 줄은 임시로 둔 것을 그대로 쓴다
            for (int x = 0; x < W; x++)
            {
                int loose = 0;
                for (int i = 0; i < total; i++)
                {
                    if ((rows[i][x] & Opaque) != Opaque) loose++;
                }
                if (loose == 0) continue;
                bool many = loose * 4 >= total;
                int fill = Dominant(topKey.F, x);
                for (int i = 0; i < total; i++)
                {
                    int v = rows[i][x];
                    if ((v & Opaque) == Opaque) continue;
                    rows[i][x] = v == 0 || many ? fill : v | Opaque;
                }
            }
            var img = new Bgra(W, total);
            for (int i = 0; i < total; i++) Buffer.BlockCopy(rows[i], 0, img.P, i * W * 4, W * 4);
            rows.Clear();
            rowEdge.Clear();
            return img;
        }
    }

    /// 스크롤 캡처 한 번의 차례. 시간은 부르는 쪽이 준다(ms). 화면 읽기와 휠 보내기도 부르는 쪽 것을 쓴다(시험은 지어낸 것을 준다).
    sealed class ScrollRun
    {
        /// 화면이 이만큼 그대로면 멈춘 것으로 본다 · 휠을 보내고 이만큼 안 움직이면 못 움직인 것으로 본다 ·
        /// 계속 바뀌는 화면(움직이는 그림)은 이만큼 기다리다 그냥 본다 · 길을 잃고 이만큼 지나면 끝낸다
        public const int SettleMs = 90, NoMoveMs = 550, ForceMs = 1600, LostMs = 1600;
        /// 놓친 뒤 이만큼 기다렸다가 되올린다(내리자마자 흐릿하게 그렸다가 또렷하게 고치는 프로그램은 곧 맞는다)
        public const int RecoverMs = 350;
        /// 한 번에 보내는 휠 칸 수의 끝
        public const int MaxNotch = 6;
        /// 빈 곳을 짐작으로 잇달아 지나가는 걸음 수의 끝(끝에 닿았는데 창의 다른 곳이 움직일 때 끝없이 가지 않게)
        public const int MaxBlankSteps = 10;

        readonly Func<ScrollFrame> grab;
        readonly Action<int> wheel;
        /// 지금 휠을 보내도 되는지(마우스가 찍는 곳 안에 있는지). 없으면 늘 된다.
        public Func<bool> CanWheel;
        /// 찍는 곳을 둘러싼 창 전체(스크롤 막대가 든 곳). 찍는 곳은 그대로인데 여기가 바뀌었으면 빈 곳을 지나간 것으로 본다. 없어도 된다.
        public Func<ScrollFrame> Around;
        /// 이 높이·이 픽셀 수에 닿으면 멈춘다
        public int MaxRows = 20000;
        public long MaxPixels = 30L * 1000 * 1000;

        public ScrollStitch Stitch;
        /// 저절로 내리는 중인지(안 내려가는 창이면 꺼진다)
        public bool Auto;
        public bool Done;
        /// 끝난 까닭: end(끝에 닿음) · stop(사용자가 멈춤) · long(너무 김) · lost(이어 붙일 수 없음)
        public string Why = "";
        /// 사용자에게 보일 안내(없으면 "")
        public string Note = "";
        public bool MovedEver;
        /// 마우스가 찍는 곳 밖에 있어서 내리기를 쉬는 중
        public bool Paused;
        /// 한 일의 기록(시험이 본다): m200(200줄 내려감) · g200(짐작) · b200(빈 곳) · lost · back(되올림)
        internal readonly List<string> LogForTest = new List<string>();

        ScrollFrame last, tracked, aroundBefore;
        long lastChange, lastSettled, wheelAt, lostSince = -1;
        bool pending, movedSinceWheel, recovering;
        int notches = 1, sent, maxSent, noMove, stepPerNotch, movedDy, band, blankSteps, cap = MaxNotch;
        /// 손으로 내릴 때의 지난 걸음
        int handDy;
        /// 휠을 보냈는데 화면이 그대로였던 걸음들이 내렸을지 모르는 줄 수. 한 가지 색으로 된 곳(빈 곳·색 상자)이 찍는 곳보다 높으면
        /// 내려가도 화면이 같아 보인다. 이것을 잊으면 다음 장이 한 걸음만 내려간 것으로 맞아 보여(겹치는 곳이 다 같은 색이라) 그만큼 줄이 빠졌다.
        int carry;
        /// 휠을 n칸 보냈을 때 내려간 줄 수(본 적이 없으면 0). 칸 수에 꼭 비례하지 않는 프로그램이 있어서 따로 기억한다.
        readonly int[] stepFor = new int[MaxNotch + 1];

        public ScrollRun(Func<ScrollFrame> grab, Action<int> wheel, bool auto)
        {
            this.grab = grab;
            this.wheel = wheel;
            Auto = auto;
        }

        /// 지금 길을 잃은 상태인지(찍은 것과 화면이 이어지지 않음)
        public bool Lost
        {
            get { return lostSince >= 0; }
        }

        /// 한 번에 보낸 휠 칸 수 가운데 가장 큰 것
        internal int MaxSentForTest
        {
            get { return maxSent; }
        }

        /// 첫 장을 찍고 시작한다
        public void Start(long now)
        {
            var f = grab();
            if (f == null)
            {
                Finish("lost");
                return;
            }
            Stitch = new ScrollStitch(f);
            last = tracked = f;
            lastChange = lastSettled = now;
            band = f.H;
        }

        public void Tick(long now)
        {
            if (Done || Stitch == null) return;
            var f = grab();
            if (f == null)
            {
                Finish("lost");
                return;
            }
            if (!f.SameAs(last))
            {
                last = f;
                lastChange = now;
            }
            bool settled = now - lastChange >= SettleMs;
            if (Auto) TickAuto(now, settled);
            else TickManual(now, settled);
            if (!Done && (Stitch.Height >= MaxRows || (long)Stitch.Height * Stitch.W >= MaxPixels)) Finish("long");
        }

        void TickAuto(long now, bool settled)
        {
            if (lostSince >= 0 && now - lostSince >= LostMs)
            {
                Finish("lost");
                return;
            }
            if (lostSince >= 0 && !recovering && pending && sent > 1 && now - lostSince >= RecoverMs)
            {
                // 한 번에 너무 많이 내려가서 놓쳤다: 그만큼 되올리고 칸 수를 줄여 다시 간다
                LogForTest.Add("back");
                recovering = true;
                wheel(-sent);
                cap = Math.Max(1, sent - 1);
                notches = 1;
                wheelAt = now;
                movedSinceWheel = false;
                movedDy = 0;
                carry = 0;
                return;
            }
            if (settled) lastSettled = now;
            else if (now - lastSettled < ForceMs) return;
            if (last != tracked)
            {
                tracked = last;
                // 빈 곳을 짐작으로 지나는 걸음이 너무 이어지면 더는 짐작하지 않는다
                var m = Stitch.Track(last, blankSteps >= MaxBlankSteps ? 0 : Predict(), true);
                if (m.Kind == "moved")
                {
                    LogForTest.Add("m" + m.Dy + m.Path);
                    MovedEver = true;
                    lostSince = -1;
                    movedSinceWheel = true;
                    movedDy += m.Dy;
                    if (m.Band > 0) band = m.Band;
                    if (m.Guessed) blankSteps++;
                    else blankSteps = 0;
                }
                else if (m.Kind == "lost")
                {
                    LogForTest.Add("lost");
                    if (lostSince < 0) lostSince = now;
                    return;
                }
                else lostSince = -1;
            }
            if (lostSince >= 0) return;
            if (pending)
            {
                if (movedSinceWheel && !recovering)
                {
                    pending = false;
                    noMove = 0;
                }
                else if (now - wheelAt >= NoMoveMs)
                {
                    pending = false;
                    if (recovering)
                    {
                        recovering = false;
                        noMove = 0;
                    }
                    else if (BlankStep())
                    {
                        noMove = 0;
                    }
                    else
                    {
                        noMove++;
                        carry += StepOf(sent);
                        if (noMove >= 2)
                        {
                            if (MovedEver) Finish("end");
                            else
                            {
                                Auto = false;
                                Note = "저절로 내려가지 않는 창이에요. 직접 내려 주세요.";
                            }
                            return;
                        }
                    }
                }
                else return;
            }
            if (CanWheel != null && !CanWheel())
            {
                Paused = true;
                return;
            }
            Paused = false;
            Send(now);
        }

        /// 휠을 보냈는데 찍는 곳이 그대로일 때: 둘레(스크롤 막대)가 바뀌었고 화면이 밀어도 같은 빈 곳이면 한 걸음 내려간 것으로 친다
        bool BlankStep()
        {
            if (Around == null || aroundBefore == null || stepPerNotch <= 0 || blankSteps >= MaxBlankSteps) return false;
            var after = Around();
            if (after == null || after.SameAs(aroundBefore)) return false;
            int d = StepOf(sent);
            if (!Stitch.Jump(d)) return false;
            LogForTest.Add("b" + d);
            blankSteps++;
            return true;
        }

        /// 휠을 n칸 보내면 내려갈 줄 수(본 적이 있으면 그 값, 없으면 한 칸 값의 n배)
        int StepOf(int n)
        {
            if (n >= 1 && n <= MaxNotch && stepFor[n] > 0) return stepFor[n];
            return stepPerNotch * n;
        }

        int Predict()
        {
            if (!pending || recovering || stepPerNotch <= 0) return 0;
            int left = StepOf(sent) + carry - movedDy;
            return left > 0 ? left : 0;
        }

        void Send(long now)
        {
            // 앞서 화면이 그대로였던 걸음만큼은 이번 휠이 내린 것이 아니다
            int own = movedDy - carry;
            if (movedDy > 0) carry = 0;
            if (sent > 0 && own > 0)
            {
                // 한 칸에 내려가는 줄 수는 지금까지 본 것 가운데 큰 쪽을 믿는다(끝에 닿아 덜 내려간 걸음에 속지 않게).
                // 한 걸음이 바뀌는 곳 높이의 45%쯤 되게 칸 수를 고른다(겹치는 곳이 넉넉해야 이어 붙는다).
                stepPerNotch = Math.Max(stepPerNotch, Math.Max(1, own / sent));
                if (sent <= MaxNotch) stepFor[sent] = Math.Max(stepFor[sent], own);
                int target = Math.Max(ScrollMatch.MinBand, band) * 45 / 100;
                notches = 1;
                for (int i = 2; i <= cap; i++)
                {
                    if (StepOf(i) <= target) notches = i;
                }
            }
            aroundBefore = Around == null ? null : Around();
            wheel(notches);
            sent = notches;
            if (sent > maxSent) maxSent = sent;
            wheelAt = now;
            pending = true;
            movedSinceWheel = false;
            movedDy = 0;
        }

        void TickManual(long now, bool settled)
        {
            if (last != tracked)
            {
                tracked = last;
                var m = Stitch.Track(last, 0, handDy, false);
                if (m.Kind == "moved")
                {
                    LogForTest.Add("m" + m.Dy + m.Path);
                    handDy = m.Dy;
                    MovedEver = true;
                    lostSince = -1;
                    if (Note.StartsWith("너무", StringComparison.Ordinal)) Note = "";
                    if (Stitch.SinceKey >= Stitch.H * 3 / 10) Stitch.KeyHere();
                }
                else if (m.Kind == "lost")
                {
                    LogForTest.Add("lost");
                    if (lostSince < 0) lostSince = now;
                    Note = "너무 빨리 내렸어요. 조금 올렸다가 천천히 내려 주세요.";
                }
                else if (lostSince >= 0 && m.Band < ScrollMatch.MinBand)
                {
                    // 길을 잃었다가 마지막으로 이어 붙인 자리로 돌아왔다
                    lostSince = -1;
                    if (Note.StartsWith("너무", StringComparison.Ordinal)) Note = "";
                }
            }
            if (settled && lostSince < 0) Stitch.KeyHere();
        }

        /// 사용자가 멈췄다: 지금까지 찍은 것으로 끝낸다
        public void Stop()
        {
            if (Done) return;
            if (Stitch != null && !Auto && lostSince < 0) Stitch.KeyHere();
            Finish("stop");
        }

        void Finish(string why)
        {
            Done = true;
            Why = why;
        }
    }
}
