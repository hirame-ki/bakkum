// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// HTML → PDF(보통 웹 문서를 인쇄하듯) 시험: Bakkum.exe /selftest-tools 시험폴더 webdoc
// 재료 없이, 지어낸 HTML 문서를 그 자리에서 만들어 이 PC의 브라우저(Edge·Chrome)로 PDF를 만든다. 인터넷은 쓰지 않는다.
// 쪽 수, 글자가 글자로 남는지, 안쪽 칸·붙어 다니는 머리띠·넓은 표·어두운 바탕·인쇄용 모양·큰 슬라이드 파일을 확인한다.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Bakkum
{
    static partial class ToolTest
    {
        const string DocPara = "학급 운영 계획을 세울 때는 학생의 생활 흐름을 먼저 살피고, 한 주 단위로 할 일을 나누어 적어 두면 좋습니다. ";

        static string DocPut(string name, string html)
        {
            string p = Path.Combine(P("webdoc"), name);
            File.WriteAllText(p, html, new UTF8Encoding(false));
            return p;
        }

        static string DocItems(int count, string word)
        {
            var sb = new StringBuilder();
            for (int i = 1; i <= count; i++) sb.Append("<div class='box'><b>").Append(word).Append(' ').Append(i).Append("번</b><p>").Append(DocPara).Append(DocPara).Append("</p></div>");
            return sb.ToString();
        }

        /// PDF 한 쪽을 그림으로(72dpi). 눈으로 볼 수 있게 webdoc\pages에도 남긴다.
        static Bgra DocPage(string pdf, int page)
        {
            using (var d = new WinPdfDoc(pdf))
            {
                if (page >= d.PageCount) return null;
                byte[] png = d.RenderPngExact(page, 72, 4000);
                string dir = Path.Combine(P("webdoc"), "pages");
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, Path.GetFileNameWithoutExtension(pdf) + "_" + (page + 1).ToString("00") + ".png"), png);
                return Bgra.From(Imaging.Decoder(png).Frames[0]);
            }
        }

        static bool DocNear(Bgra b, int x, int y, int rgb, int tol)
        {
            int i = (Math.Max(0, Math.Min(b.H - 1, y)) * b.W + Math.Max(0, Math.Min(b.W - 1, x))) * 4;
            return Math.Abs(b.P[i + 2] - ((rgb >> 16) & 255)) <= tol && Math.Abs(b.P[i + 1] - ((rgb >> 8) & 255)) <= tol && Math.Abs(b.P[i] - (rgb & 255)) <= tol;
        }

        /// 그 색이 쪽 어딘가에 있는지(네 점마다 한 점씩 본다)
        static bool DocHas(Bgra b, int rgb)
        {
            if (b == null) return false;
            for (int y = 0; y < b.H; y += 4)
                for (int x = 0; x < b.W; x += 4)
                    if (DocNear(b, x, y, rgb, 10)) return true;
            return false;
        }

        static string DocSize(Bgra b)
        {
            return b == null ? "쪽 없음" : b.W + "×" + b.H;
        }

        static Job DocRun(string file, out string pdf, out double seconds)
        {
            var clock = Stopwatch.StartNew();
            HtmlPage.StatPdf = "";
            var job = RunJob("pdf", "go", new[] { file }, null);
            seconds = clock.Elapsed.TotalSeconds;
            if (HtmlPage.StatPdf.Length > 0) Cli.Print("       잰 것: " + HtmlPage.StatPdf + " · " + WebShot.StatClose);
            pdf = Out1(job);
            Cli.Print("       " + Path.GetFileName(file) + ": " + (pdf == "" ? "못 만듦 · " + string.Join(" / ", job.Problems) : PageCount(pdf) + "쪽 · " + Conversions.Size(new FileInfo(pdf).Length)) + " · " + seconds.ToString("0.0") + "초 · " + string.Join(" / ", job.Notes));
            return job;
        }

        static void WebDocTests()
        {
            Cli.Print("[HTML → PDF: 보통 웹 문서]");
            string w = P("webdoc");
            if (Directory.Exists(w)) Directory.Delete(w, true);
            Directory.CreateDirectory(w);
            string pdf;
            double sec;

            // ── 큰 슬라이드 파일: 넘기는 스크립트가 2MB 뒤에 있어도 슬라이드로 알아본다 ──
            // (그림을 파일 안에 넣은 슬라이드는 앞쪽이 그림 글자로 가득 차서, 앞 2MB만 보면 보통 문서로 잘못 안다)
            var big = new StringBuilder("<!doctype html><html lang='ko'><head><meta charset='utf-8'><title>큰 슬라이드</title><style>html,body{margin:0;height:100%;overflow:hidden;background:#111}.slide{position:absolute;inset:0;display:none}.slide.on{display:block}</style></head><body><div class='slide on' style='background:#c92a2a'></div><div class='slide' style='background:#2b8a3e'></div><div class='slide' style='background:#1864ab'></div><!--");
            var fill = new string('A', 1024);
            for (int i = 0; i < 2300; i++) big.Append(fill).Append('\n');
            big.Append("--><script>var s=document.querySelectorAll('.slide'),c=0;document.addEventListener('keydown',function(e){if(e.key==='ArrowRight'&&c<s.length-1){s[c].classList.remove('on');s[++c].classList.add('on');}});</script></body></html>");
            string bigDeck = DocPut("big_deck.html", big.ToString());
            Check("큰 파일(2MB 넘음): 넘기는 스크립트가 맨 뒤에 있어도 슬라이드로 알아본다", new FileInfo(bigDeck).Length > 2200000 && HtmlPage.LooksLikeSlides(bigDeck), Conversions.Size(new FileInfo(bigDeck).Length));

            string plain = DocPut("plain.html", "<!doctype html><html><head><meta charset='utf-8'><title>t</title><style>p{color:#c00}</style><script>document.write('<p>스크립트가 쓴 글</p>')</script></head><body><h1>보통 문서</h1><p>문단입니다.</p></body></html>");
            Check("보통 문서는 글만 봐서는 슬라이드가 아니다", !HtmlPage.LooksLikeSlides(plain), "");

            if (!WebShot.Available)
            {
                Check("이 PC에 브라우저(Edge·Chrome)가 있다", false, "브라우저가 없어 PDF 시험을 하지 못함");
                return;
            }

            var bj = DocRun(bigDeck, out pdf, out sec);
            Check("큰 슬라이드 파일 → PDF: 장마다 한 쪽(3쪽)이고 그렇게 알린다", pdf != "" && PageCount(pdf) == 3 && bj.Notes.Any(n => n.Contains("슬라이드 3장")), string.Join(" / ", bj.Notes));

            // ── 보통 문서: 브라우저가 그린 모양으로, 글자는 글자로 ──
            var pj = DocRun(plain, out pdf, out sec);
            string words = PdfWords(pdf);
            Check("보통 문서 → PDF: 브라우저가 그린 그대로(스크립트가 쓴 글도 보인다), 글자를 고를 수 있다", words.Contains("문단입니다") && words.Contains("스크립트가 쓴 글") && PageCount(pdf) == 1, words.Replace("\n", " / "));
            Check("보통 문서 → PDF: 어떻게 넣었는지 알린다", pj.Notes.Count == 1 && pj.Notes[0].Contains("브라우저가 그린 모양") && pj.Notes[0].Contains("1쪽"), string.Join(" / ", pj.Notes));
            var page = pdf == "" ? null : DocPage(pdf, 0);
            Check("보통 문서 → PDF: A4 세로", page != null && Math.Abs((double)page.H / page.W - 297.0 / 210) < 0.01, DocSize(page));

            // ── 긴 문서: 여러 쪽, 끝까지 ──
            var longJob = DocRun(DocPut("long.html", WebLongDoc()), out pdf, out sec);
            words = PdfWords(pdf);
            Check("긴 문서 → PDF: 여러 쪽으로 나뉘고 끝까지 들어간다", pdf != "" && PageCount(pdf) >= 3 && words.Contains("안내 문단 1번") && words.Contains("마지막 문단입니다") && longJob.Problems.Count == 0, pdf == "" ? "" : PageCount(pdf) + "쪽");
            page = pdf == "" ? null : DocPage(pdf, 1);
            Check("긴 문서 → PDF: 바탕색이 종이 끝까지 깔린다(둘째 쪽 모서리)", page != null && DocNear(page, 2, 2, 0xFFFDF5, 3) && DocNear(page, page.W - 3, page.H - 3, 0xFFFDF5, 3) && !DocNear(page, 2, 2, 0xFFFFFF, 0), DocSize(page));

            // ── 어두운 문서 + 안쪽 칸이 스크롤되는 쪽: 칸을 펼쳐 끝까지, 바탕은 종이 끝까지 ──
            string inner = DocPut("inner.html", "<!doctype html><html><head><meta charset='utf-8'><title>안쪽 스크롤</title><style>html,body{height:100%;margin:0;overflow:hidden;background:#0f172a;color:#e2e8f0;font-family:'Malgun Gothic'}.app{display:flex;height:100vh}.side{width:220px;background:#1e293b;padding:20px}.main{flex:1;overflow-y:auto;padding:32px}.box{background:#1e293b;border-radius:12px;padding:18px;margin-bottom:16px}</style></head><body><div class='app'><div class='side'>메뉴</div><div class='main'><h1>안쪽 칸이 스크롤되는 쪽</h1>" + DocItems(20, "항목") + "<p>안쪽 칸의 끝입니다.</p></div></div></body></html>");
            DocRun(inner, out pdf, out sec);
            words = PdfWords(pdf);
            Check("안쪽 칸이 스크롤되는 쪽 → PDF: 칸을 펼쳐 끝까지 들어간다", pdf != "" && PageCount(pdf) >= 3 && words.Contains("항목 20번") && words.Contains("안쪽 칸의 끝입니다"), pdf == "" ? "" : PageCount(pdf) + "쪽");
            page = pdf == "" ? null : DocPage(pdf, 1);
            Check("어두운 문서 → PDF: 둘레에 흰 테가 없다(바탕색이 종이 끝까지)", page != null && DocNear(page, 2, 2, 0x0F172A, 6) && DocNear(page, page.W - 3, page.H - 3, 0x0F172A, 6) && DocNear(page, page.W / 2, 2, 0x0F172A, 6), DocSize(page));

            // 쪽 끝(아래 여백 바로 위)에 카드가 걸쳐 있지 않다: 카드는 통째로 다음 쪽으로 넘어간다
            Check("카드가 쪽 사이에서 둘로 갈리지 않는다", page != null && DocNear(page, (int)(page.W * 0.6), page.H - 32, 0x0F172A, 6) && DocNear(page, (int)(page.W * 0.6), page.H - 40, 0x0F172A, 6), DocSize(page));

            // ── 짧은 어두운 문서(body가 화면 높이를 채운다): 빈 쪽이 붙지 않는다 ──
            DocRun(DocPut("short_dark.html", "<!doctype html><html><head><meta charset='utf-8'><style>html{background:#1b1f3b}body{margin:0;min-height:100vh;padding:40px;box-sizing:border-box;color:#fff;font-family:'Malgun Gothic'}</style></head><body><h1>짧은 안내</h1><p>한 쪽이면 충분합니다.</p></body></html>"), out pdf, out sec);
            Check("짧은 문서 → PDF: 한 쪽(빈 쪽이 붙지 않는다)", pdf != "" && PageCount(pdf) == 1, pdf == "" ? "" : PageCount(pdf) + "쪽");

            // ── 붙어 다니는 머리띠·떠 있는 단추: 쪽마다 되풀이되지 않는다 ──
            string sticky = DocPut("sticky.html", "<!doctype html><html><head><meta charset='utf-8'><style>body{margin:0;font-family:'Malgun Gothic'}header{position:sticky;top:0;background:#fff3bf;padding:14px 24px}.fab{position:fixed;right:24px;bottom:24px;background:#e03131;color:#fff;padding:12px 18px;border-radius:24px}main{padding:24px}.box{margin-bottom:18px}</style></head><body><header>붙어다니는머리띠</header><main>" + DocItems(24, "꼭지") + "</main><div class='fab'>떠있는단추</div></body></html>");
            DocRun(sticky, out pdf, out sec);
            words = PdfWords(pdf);
            Check("붙어 다니는 머리띠·떠 있는 단추 → PDF: 한 번씩만 나온다", pdf != "" && PageCount(pdf) >= 3 && Regex.Matches(words, "붙어다니는머리띠").Count == 1 && Regex.Matches(words, "떠있는단추").Count == 1 && words.Contains("꼭지 24번"),
                "머리띠 " + Regex.Matches(words, "붙어다니는머리띠").Count + "번 · 단추 " + Regex.Matches(words, "떠있는단추").Count + "번 · " + (pdf == "" ? 0 : PageCount(pdf)) + "쪽");

            // ── 종이보다 넓은 표: 줄여서 한 쪽 너비에 담는다(오른쪽이 잘리지 않는다) ──
            var table = new StringBuilder("<!doctype html><html><head><meta charset='utf-8'><style>body{margin:16px;font-family:'Malgun Gothic'}table{border-collapse:collapse;width:1500px}td,th{border:1px solid #888;padding:6px 10px}th.last{background:#7048e8;color:#fff}</style></head><body><h1>넓은 표</h1><table><tr>");
            for (int c = 1; c <= 11; c++) table.Append("<th>").Append(c).Append("열</th>");
            table.Append("<th class='last'>맨끝열</th></tr>");
            for (int r = 1; r <= 12; r++)
            {
                table.Append("<tr>");
                for (int c = 1; c <= 12; c++) table.Append("<td>").Append(r).Append('-').Append(c).Append("</td>");
                table.Append("</tr>");
            }
            table.Append("</table></body></html>");
            DocRun(DocPut("wide.html", table.ToString()), out pdf, out sec);
            words = PdfWords(pdf);
            page = pdf == "" ? null : DocPage(pdf, 0);
            Check("넓은 표 → PDF: 맨 끝 열까지 한 쪽 너비에 들어간다", pdf != "" && PageCount(pdf) == 1 && words.Contains("맨끝열") && words.Contains("12-12") && DocHas(page, 0x7048E8), DocSize(page));

            // ── 화면에 들어와야 나타나는 것: 끝까지 내려갔다 와서 다 나타난 모습 ──
            string reveal = DocPut("reveal.html", "<!doctype html><html><head><meta charset='utf-8'><style>body{margin:0;padding:30px;font-family:'Malgun Gothic'}.box{margin-bottom:18px}.rv{opacity:0;transform:translateY(40px);transition:all .6s}.rv.in{opacity:1;transform:none}.mark{height:80px;background:#e8590c}</style></head><body><h1>내려가면 나타나는 문서</h1>" + DocItems(18, "단락") + "<div class='rv mark'></div><p class='rv'>맨 아래 나타나는 글</p><script>var io=new IntersectionObserver(function(es){es.forEach(function(e){if(e.isIntersecting)e.target.classList.add('in');});});[].forEach.call(document.querySelectorAll('.rv'),function(e){io.observe(e);});</script></body></html>");
            DocRun(reveal, out pdf, out sec);
            int last = pdf == "" ? 0 : PageCount(pdf) - 1;
            bool seen = false;
            for (int i = Math.Max(0, last - 1); pdf != "" && i <= last; i++) seen |= DocHas(DocPage(pdf, i), 0xE8590C);
            Check("화면에 들어와야 나타나는 것 → PDF: 다 나타난 모습으로 들어간다", seen && PdfWords(pdf).Contains("맨 아래 나타나는 글"), (last + 1) + "쪽");

            // ── 인쇄용 모양을 따로 만든 문서: 그 모양을 따른다(가로 종이, 화면에서만 보이는 것 숨김) ──
            string own = DocPut("printcss.html", "<!doctype html><html><head><meta charset='utf-8'><style>body{font-family:'Malgun Gothic';background:#222;color:#eee}@page{size:A4 landscape;margin:15mm}@media print{body{background:#fff;color:#000}.screen{display:none}}</style></head><body><h1>인쇄용 모양이 있는 문서</h1><p class='screen'>화면에서만보이는글</p><p>인쇄해도 보이는 글</p></body></html>");
            DocRun(own, out pdf, out sec);
            words = PdfWords(pdf);
            page = pdf == "" ? null : DocPage(pdf, 0);
            Check("인쇄용 모양이 있는 문서 → PDF: 그 모양을 따른다(가로 종이 · 화면용 글 숨김 · 흰 바탕)", page != null && page.W > page.H && words.Contains("인쇄해도 보이는 글") && !words.Contains("화면에서만보이는글") && DocNear(page, page.W / 2, page.H / 2, 0xFFFFFF, 2), DocSize(page));

            // ── 구획으로 나뉜 문서(구획이 화면 하나쯤이지만 화면 높이에 맞춘 것은 아니다): 슬라이드처럼 찍지 않고 문서로 ──
            string parts = DocPut("parts.html", "<!doctype html><html><head><meta charset='utf-8'><style>body{margin:0;font-family:'Malgun Gothic'}section{padding:40px 60px;min-height:70vh}section:nth-child(odd){background:#f1f3f5}</style></head><body><section><h2>첫 구획</h2>" + DocItems(3, "가") + "</section><section><h2>둘째 구획</h2>" + DocItems(3, "나") + "</section><section><h2>셋째 구획</h2>" + DocItems(3, "다") + "</section></body></html>");
            var partsJob = DocRun(parts, out pdf, out sec);
            Check("구획으로 나뉜 문서 → PDF: 문서로 인쇄한다(글자를 고를 수 있다)", PdfWords(pdf).Contains("다 3번") && partsJob.Notes.Any(n => n.Contains("브라우저가 그린 모양")), string.Join(" / ", partsJob.Notes));

            // ── 화면만 한 덩어리가 이어진 쪽은 장마다 한 쪽 ──
            var snapJob = DocRun(DocPut("snap.html", WebSnapDeck), out pdf, out sec);
            Check("스크롤 슬라이드 → PDF: 덩어리마다 한 쪽(4쪽)", pdf != "" && PageCount(pdf) == 4 && snapJob.Notes.Any(n => n.Contains("슬라이드 4장")), pdf == "" ? "" : PageCount(pdf) + "쪽 · " + string.Join(" / ", snapJob.Notes));

            // ── 쓰고 난 빈 프로필은 남기지 않는다 ──
            string root = Path.Combine(AppInfo.CacheDir, "web");
            int left = Directory.Exists(root) ? Directory.GetDirectories(root, "p-*").Length : 0;
            Check("브라우저의 빈 프로필 폴더를 남기지 않는다", left == 0, left + "개 남음");

            // ── 따로 넣어 둔 HTML(시험폴더\web_extra): 눈으로 확인할 때. 쪽 그림은 webdoc\pages에 남는다 ──
            string extra = P("web_extra");
            if (Directory.Exists(extra))
            {
                foreach (string f in Directory.GetFiles(extra, "*.htm*").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                {
                    DocRun(DocPut(Path.GetFileName(f), File.ReadAllText(f, Encoding.UTF8)), out pdf, out sec);
                    Check("넣어 둔 HTML " + Path.GetFileName(f) + ": PDF로", pdf != "", pdf == "" ? "" : PageCount(pdf) + "쪽 · " + sec.ToString("0.0") + "초");
                    for (int i = 0; pdf != "" && i < Math.Min(4, PageCount(pdf)); i++) DocPage(pdf, i);
                }
            }

            // ── 브라우저가 없는 PC: 글자·표만 옮기고 그렇게 알린다 ──
            WebShot.BrowserOverride = new List<string>();
            try
            {
                var nb = RunJob("pdf", "go", new[] { plain }, null);
                words = PdfWords(Out1(nb));
                Check("브라우저가 없으면 글자 문서로 만들고 까닭을 알린다", words.Contains("문단입니다") && !words.Contains("스크립트가 쓴 글") && nb.Notes.Any(n => n.Contains("브라우저")), string.Join(" / ", nb.Notes));
            }
            finally
            {
                WebShot.BrowserOverride = null;
            }
        }
    }
}
