// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 스크롤 캡처 실험실(scrolllab, 기본 묶음에 없다): 이음매가 어긋나는 조건을 찾을 때 쓴다. 진짜 화면·마우스·창은 쓰지 않는다.
//  · 가짜 창으로 보는 조건들(줄 단위 걸음·낮은 곳·움직이는 그림·붙어 있는 머리말)을 이어 붙여 쪽과 견준 결과를 찍는다
//  · 시험 폴더에 lab.txt가 있으면 그 줄마다 쪽을 창 없는 브라우저(Edge·Chrome)로 열어 내리며 찍어 이어 붙이고,
//    lab_<이름>_out.png(이어 붙인 것)와 lab_<이름>_truth.png(쪽 높이만큼 긴 창으로 한 번에 찍은 것)를 남긴다.
//    창 없는 브라우저의 그림은 진짜 화면 찍기와 조금 다를 수 있다(글자 다듬기·소수 배율에서 그리는 자리).
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Bakkum
{
    static partial class ToolTest
    {
        /// 창·브라우저 없이 가짜 창으로 보는 조건들
        static void ScrollLabFake()
        {
            var list = new System.Collections.Generic.List<Tuple<string, FakeScroll>>();
            list.Add(Tuple.Create("줄 단위 걸음 51(엑셀·한글 3줄)+고정 머리줄", new FakeScroll(900, 600, 6000, 31, 0, 0) { Step = 51, Header = 20 }));
            list.Add(Tuple.Create("줄 단위 걸음 19", new FakeScroll(900, 600, 6000, 32, 0, 0) { Step = 19 }));
            list.Add(Tuple.Create("좁은 곳 160x120", new FakeScroll(160, 120, 3000, 33, 0, 0) { Step = 40 }));
            list.Add(Tuple.Create("낮은 곳 400x130", new FakeScroll(400, 130, 3000, 34, 0, 0) { Step = 40 }));
            list.Add(Tuple.Create("움직이는 그림", new FakeScroll(480, 600, 5000, 35, 0, 0) { Gif = true }));
            list.Add(Tuple.Create("흰 머리말+그림자+스크롤 막대+단추", new FakeScroll(480, 600, 5000, 36, 0, 0) { Header = 48, WhiteHeader = true, Shadow = 8, Bar = true, Button = true }));
            list.Add(Tuple.Create("부드러운 스크롤+흰 머리말", new FakeScroll(480, 600, 5000, 37, 0, 0) { Header = 48, WhiteHeader = true, Smooth = true }));
            foreach (var t in list)
            {
                var f = t.Item2;
                var run = ScrollAuto(f);
                ScrollDrive(run, null, 300000);
                var img = run.Done ? run.Stitch.Finish() : null;
                string diff = img == null ? "안 끝남" : ScrollDiff(img, f.Expected(0, f.MaxScroll), f.W);
                Cli.Print("FAKE " + t.Item1 + " · 끝난 까닭 " + run.Why + " · 높이 " + (img == null ? 0 : img.H) + "/" + f.PageH + " · " + (diff ?? "같음") + " · 휠 " + f.Wheels + "번, 자리 " + f.Scroll + "/" + f.MaxScroll + ScrollLog(run));
            }
        }

        /// lab.txt 한 줄: 이름 쪽.html 윈도우배율 쪽확대 너비 높이(실제 픽셀) 내리는 방식(by 한 번에 · wheel 휠 이벤트 · smooth 부드럽게) [1 = 진짜 시간으로]
        static void ScrollLab()
        {
            ScrollLabFake();
            if (!File.Exists(P("lab.txt"))) return;
            WebShot web = null;
            try
            {
                foreach (string line0 in File.ReadAllLines(P("lab.txt")))
                {
                    string line = line0.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    var a = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    string name = a[0], html = P(a[1]), mode = a[6];
                    double os = double.Parse(a[2], CultureInfo.InvariantCulture), zoom = double.Parse(a[3], CultureInfo.InvariantCulture);
                    int pw = int.Parse(a[4]), ph = int.Parse(a[5]);
                    bool live = a.Length > 7 && a[7] == "1";
                    double dsf = os * zoom;
                    int cw = (int)Math.Round(pw / dsf), ch = (int)Math.Round(ph / dsf);
                    double notch = 100.0 / zoom;
                    // 시간을 흘려 보내는 쪽(live)은 가상 시간을 한 번도 건드리지 않은 새 브라우저로
                    if (web == null || live)
                    {
                        if (web != null) web.Dispose();
                        web = WebShot.Open(null);
                    }
                    web.SetViewport(cw, ch, dsf);
                    if (live)
                    {
                        web.Call("Page.navigate", "{\"url\":" + Json.Str(new Uri(html).AbsoluteUri) + "}", 30000);
                        System.Threading.Thread.Sleep(1500);
                    }
                    else
                    {
                        web.Navigate(new Uri(html).AbsoluteUri, 300, 20000);
                        web.Call("Emulation.setVirtualTimePolicy", "{\"policy\":\"advance\",\"budget\":3600000}");
                    }
                    web.Eval("window.scrollTo(0,0); String(window.scrollY)", 8000);
                    int docH = int.Parse(web.Eval("String(document.documentElement.scrollHeight)", 8000));
                    ScrollFrame cached = null;
                    string at = null;
                    int shots = 0;
                    var ys = new StringBuilder();
                    double target = 0, cur = 0;
                    Func<ScrollFrame> grab = delegate
                    {
                        if (mode == "smooth" && cur != target)
                        {
                            // 부드러운 스크롤 흉내: 찍을 때마다 남은 거리의 1/3씩(CSS 픽셀, 소수 그대로)
                            double left = target - cur, go = left / 3;
                            if (Math.Abs(left) < 0.5) go = left;
                            cur += go;
                            web.Eval("window.scrollTo(0," + cur.ToString("0.###", CultureInfo.InvariantCulture) + "); ''", 8000);
                        }
                        string y = web.Eval("String(window.scrollY)", 8000);
                        if (live || cached == null || y != at)
                        {
                            cached = ScrollFrameOfPng(web.Screenshot(true));
                            at = y;
                            shots++;
                            ys.Append(y).Append(' ');
                        }
                        return cached;
                    };
                    Action<int> wheel = delegate (int n)
                    {
                        if (mode == "by") web.Eval("window.scrollBy(0," + (notch * n).ToString("0.####", CultureInfo.InvariantCulture) + "); ''", 8000);
                        else if (mode == "smooth")
                        {
                            double max = double.Parse(web.Eval("String(document.documentElement.scrollHeight - window.innerHeight)", 8000), CultureInfo.InvariantCulture);
                            target = Math.Max(0, Math.Min(max, target + notch * n));
                        }
                        else web.Call("Input.dispatchMouseEvent", "{\"type\":\"mouseWheel\",\"x\":" + (cw / 2) + ",\"y\":" + (ch * 2 / 5) + ",\"deltaX\":0,\"deltaY\":" + (notch * n).ToString("0.####", CultureInfo.InvariantCulture) + "}");
                    };
                    var run = new ScrollRun(grab, wheel, true);
                    var clock = Stopwatch.StartNew();
                    run.Start(0);
                    while (!run.Done && clock.ElapsedMilliseconds < 600000) run.Tick(clock.ElapsedMilliseconds);
                    var img = run.Stitch.Finish();
                    SavePng(P("lab_" + name + "_out.png"), img.W, img.H, img.P);
                    // 정답: 쪽 높이만큼 긴 창으로 한 번에 찍은 것
                    web.SetViewport(cw, docH, dsf);
                    web.Eval("window.scrollTo(0,0); ''", 8000);
                    if (live) System.Threading.Thread.Sleep(1500);
                    var whole = ScrollFrameOfPng(web.Screenshot(false));
                    var wb = new byte[whole.Px.Length * 4];
                    Buffer.BlockCopy(whole.Px, 0, wb, 0, wb.Length);
                    SavePng(P("lab_" + name + "_truth.png"), whole.W, whole.H, wb);
                    long bad = -1;
                    if (whole.W == img.W && whole.H == img.H)
                    {
                        var px = new int[whole.Px.Length];
                        Buffer.BlockCopy(img.P, 0, px, 0, wb.Length);
                        bad = 0;
                        for (int i = 0; i < px.Length; i++)
                        {
                            if ((px[i] & 0xFFFFFF) != (whole.Px[i] & 0xFFFFFF)) bad++;
                        }
                    }
                    Cli.Print("LAB " + name + " why=" + run.Why + " out=" + img.W + "x" + img.H + " truth=" + whole.W + "x" + whole.H + " keys=" + run.Stitch.Keys + " shots=" + shots + " badpx=" + bad);
                    Cli.Print("    log " + string.Join(" ", run.LogForTest));
                    Cli.Print("    ys " + ys);
                }
            }
            finally
            {
                if (web != null) web.Dispose();
            }
        }
    }
}
