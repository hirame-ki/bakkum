// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 화면 캡처: 마우스 아래의 단추·글 상자·웹 문단처럼 창보다 작은 칸을 윈도우의 UI 자동화로 찾는다.
// 캡처 창이 화면을 덮고 있어 '이 점에 뭐가 있나'를 바로 물을 수 없으므로, 찾아 둔 창에서부터 그 점을 품은 칸을 따라 내려간다.
// 다른 프로그램이 늦게 답해도 고르기가 멈추지 않게 따로 스레드에서 돌고, 늦게 온 답은 버린다.
// 근거: Microsoft Learn의 UI Automation Overview, Caching UI Automation Properties(CacheRequest), Obtaining UI Automation Elements.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using Box = System.Drawing.Rectangle;

namespace Bakkum
{
    sealed class CaptureFinder : IDisposable
    {
        /// 한 번 찾는 데 쓰는 가장 긴 시간과 가장 깊은 단계, 한 단계에서 볼 가장 많은 칸
        const int BudgetMs = 700, MostDepth = 48, MostKids = 3000;

        sealed class Node
        {
            public AutomationElement Element;
            public Box Real;
        }

        readonly Thread thread;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly object gate = new object();
        readonly Action<int, Point, List<Box>> answer;
        volatile bool stop;
        bool asked;
        IntPtr askHwnd;
        Box askRaw;
        Point askPoint;
        int askTicket;

        // 지난번에 내려간 길(같은 창 안에서 마우스를 옮기면 이어서 쓴다)
        IntPtr pathHwnd;
        readonly List<Node> path = new List<Node>();
        double scaleX = 1, scaleY = 1, offX, offY;

        /// answer는 이 찾기 스레드에서 불린다(받는 쪽이 화면 스레드로 넘긴다)
        public CaptureFinder(Action<int, Point, List<Box>> answer)
        {
            this.answer = answer;
            thread = new Thread(Loop) { IsBackground = true, Name = "capture-find" };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        /// 이 창(hwnd, GetWindowRect는 raw) 안에서 p를 품은 칸들을 찾아 달라고 한다. 앞의 부탁은 버린다.
        public void Ask(IntPtr hwnd, Box raw, Point p, int ticket)
        {
            lock (gate)
            {
                asked = true;
                askHwnd = hwnd;
                askRaw = raw;
                askPoint = p;
                askTicket = ticket;
            }
            wake.Set();
        }

        public void Dispose()
        {
            stop = true;
            wake.Set();
        }

        void Loop()
        {
            // 좌표를 실제 픽셀로 받는다(배율이 다른 모니터에서도 맞게)
            ScreenArea.UseRealPixels();
            while (!stop)
            {
                wake.WaitOne();
                if (stop) break;
                IntPtr hwnd;
                Box raw;
                Point p;
                int ticket;
                lock (gate)
                {
                    if (!asked) continue;
                    asked = false;
                    hwnd = askHwnd;
                    raw = askRaw;
                    p = askPoint;
                    ticket = askTicket;
                }
                List<Box> found;
                try
                {
                    found = Find(hwnd, raw, p);
                }
                catch (Exception ex)
                {
                    // 창이 닫혔거나 답하지 않는 프로그램: 창·칸 자리만으로 고른다
                    Log.Write("캡처 칸 찾기 건너뜀: " + ex.GetType().Name);
                    pathHwnd = IntPtr.Zero;
                    path.Clear();
                    found = new List<Box>();
                }
                if (stop) break;
                try { answer(ticket, p, found); }
                catch { }
            }
        }

        static bool Has(Box b, Point p)
        {
            return p.X >= b.Left && p.X < b.Right && p.Y >= b.Top && p.Y < b.Bottom;
        }

        /// 찾은 칸들(바깥쪽부터). 창 자신은 넣지 않는다.
        List<Box> Find(IntPtr hwnd, Box raw, Point p)
        {
            var cr = new CacheRequest();
            cr.Add(AutomationElement.BoundingRectangleProperty);
            cr.Add(AutomationElement.IsOffscreenProperty);
            cr.TreeFilter = Automation.RawViewCondition;
            cr.AutomationElementMode = AutomationElementMode.Full;
            using (cr.Activate())
            {
                if (hwnd != pathHwnd || path.Count == 0)
                {
                    path.Clear();
                    pathHwnd = IntPtr.Zero;
                    var root = AutomationElement.FromHandle(hwnd);
                    Calibrate(BoundsOf(root), raw);
                    path.Add(new Node { Element = root, Real = raw });
                    pathHwnd = hwnd;
                }
                // 지난 길에서 p를 품은 가장 깊은 칸부터 다시 내려간다
                int k = path.Count - 1;
                while (k > 0 && !Has(path[k].Real, p)) k--;
                if (k + 1 < path.Count) path.RemoveRange(k + 1, path.Count - k - 1);
                var clock = Stopwatch.StartNew();
                Node cur = path[k];
                while (!stop && path.Count < MostDepth && clock.ElapsedMilliseconds < BudgetMs)
                {
                    var kids = cur.Element.FindAll(TreeScope.Children, System.Windows.Automation.Condition.TrueCondition);
                    Node best = null;
                    long bestArea = long.MaxValue;
                    int n = Math.Min(kids.Count, MostKids);
                    for (int i = 0; i < n; i++)
                    {
                        var e = kids[i];
                        object off = e.GetCachedPropertyValue(AutomationElement.IsOffscreenProperty, true);
                        if (off is bool && (bool)off) continue;
                        Rect r = BoundsOf(e);
                        if (r.IsEmpty || r.Width < 1 || r.Height < 1) continue;
                        Box b = Map(r);
                        if (!Has(b, p)) continue;
                        long area = (long)b.Width * b.Height;
                        if (area < bestArea)
                        {
                            bestArea = area;
                            best = new Node { Element = e, Real = b };
                        }
                    }
                    if (best == null) break;
                    path.Add(best);
                    cur = best;
                }
            }
            var list = new List<Box>();
            for (int i = 1; i < path.Count; i++) list.Add(path[i].Real);
            return list;
        }

        static Rect BoundsOf(AutomationElement e)
        {
            object v = e.GetCachedPropertyValue(AutomationElement.BoundingRectangleProperty, true);
            return v is Rect ? (Rect)v : System.Windows.Rect.Empty;
        }

        /// UI 자동화가 준 창 범위와 실제 픽셀 창 범위가 배율만큼 다르면(오래된 프로그램) 그만큼 맞춘다.
        /// 몇 픽셀 차이(보이지 않는 테두리)는 배율로 보지 않는다.
        void Calibrate(Rect ui, Box raw)
        {
            scaleX = scaleY = 1;
            offX = offY = 0;
            if (ui.IsEmpty || ui.Width < 8 || ui.Height < 8 || raw.Width < 8 || raw.Height < 8) return;
            double sx = raw.Width / ui.Width, sy = raw.Height / ui.Height;
            if (Math.Abs(sx - 1) < 0.06 && Math.Abs(sy - 1) < 0.06) return;
            scaleX = sx;
            scaleY = sy;
            offX = raw.X - ui.X * sx;
            offY = raw.Y - ui.Y * sy;
        }

        Box Map(Rect r)
        {
            double x = r.X * scaleX + offX, y = r.Y * scaleY + offY;
            double right = r.Right * scaleX + offX, bottom = r.Bottom * scaleY + offY;
            int l = (int)Math.Round(x), t = (int)Math.Round(y);
            return new Box(l, t, Math.Max(1, (int)Math.Round(right) - l), Math.Max(1, (int)Math.Round(bottom) - t));
        }
    }
}
