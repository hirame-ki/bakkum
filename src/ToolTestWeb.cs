// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// HTML을 화면 그대로(HtmlPage · WebShot) 시험: Bakkum.exe /selftest-tools 시험폴더 web
// 재료 없이, 지어낸 HTML 슬라이드를 그 자리에서 만들어 이 PC의 브라우저(Edge·Chrome)로 찍는다. 인터넷은 쓰지 않는다.
// 장 수, 모션이 다 끝난 모습(색 칸의 자리), 발표자 노트, PPT·PDF 파일의 속을 확인한다.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;

namespace Bakkum
{
    static partial class ToolTest
    {
        // 키(→·스페이스)로 넘기는 슬라이드. 장마다 다른 방식의 모션이 있다.
        // 1장: CSS 모션(늦게 나타나는 초록 칸)과 타이머 뒤에 2초 동안 자라는 주황 막대, 끝없이 도는 파란 칸
        // 2장: 타이머로 0.5초마다 하나씩 나타나는 노란 칸 넷
        // 3장: 화면 그리기 박자(requestAnimationFrame)로 2초 동안 자라는 보라 막대와 올라가는 숫자
        // 4장: 누를 때마다 하나씩 나타나는 분홍 칸 셋(한 장으로 찍혀야 한다)
        const string WebKeyDeck = @"<!doctype html><html lang='ko'><head><meta charset='utf-8'><title>모션 시험</title>
<style>
html,body{margin:0;height:100%;overflow:hidden;background:#101418;font-family:'Malgun Gothic',sans-serif}
.page{position:absolute;inset:0;display:none;color:#fff}
.page.on{display:block}
h1{position:absolute;left:5vw;top:4vh;margin:0;font-size:7vh}
.box{position:absolute;width:10vw;height:20vh;top:40vh}
.rise{opacity:0;animation:rise 1.6s ease-out .4s forwards}
.page:not(.on) .rise{animation:none}
@keyframes rise{to{opacity:1}}
.bar{position:absolute;left:0;top:80vh;height:10vh;width:0;background:#ff7a45;transition:width 2s linear}
.bar.go{width:100vw}
.spin{position:absolute;right:5vw;top:5vh;width:10vh;height:10vh;background:#2f6fed;animation:spin 3s linear infinite}
@keyframes spin{to{transform:rotate(360deg)}}
.chain .box{opacity:0;transition:opacity .5s}
.chain .box.in{opacity:1}
.item{visibility:hidden}
.item.shown{visibility:visible}
aside.notes{display:none}
</style></head><body>
<div class='page on'><h1>첫 장</h1><div class='box rise' style='left:10vw;background:#40c057'></div><div class='bar'></div><div class='spin'></div><aside class='notes'>첫 장 노트: 막대가 끝까지 자란 모습</aside></div>
<div class='page chain'><h1>둘째 장</h1><div class='box' style='left:10vw;background:#fab005'></div><div class='box' style='left:30vw;background:#fab005'></div><div class='box' style='left:50vw;background:#fab005'></div><div class='box' style='left:70vw;background:#fab005'></div><aside class='notes'>둘째 장 노트</aside></div>
<div class='page'><h1>셋째 장</h1><div id='meter' class='box' style='left:0;width:0;background:#7950f2'></div><p id='num' style='position:absolute;left:5vw;top:70vh;font-size:8vh;margin:0'>0</p></div>
<div class='page'><h1>넷째 장</h1><div class='box item' style='left:10vw;background:#e64980'></div><div class='box item' style='left:40vw;background:#e64980'></div><div class='box item' style='left:70vw;background:#e64980'></div><aside class='notes'>넷째 장 노트
둘째 줄</aside></div>
<div class='page'><h1>끝</h1><div class='box' style='left:45vw;background:#15aabf'></div></div>
<script>
(function(){
 var pages=[].slice.call(document.querySelectorAll('.page')),cur=0;
 function enter(p){
  var bar=p.querySelector('.bar'); if(bar) setTimeout(function(){bar.classList.add('go');},300);
  if(p.classList.contains('chain')) [].forEach.call(p.querySelectorAll('.box'),function(b,i){b.classList.remove('in');setTimeout(function(){b.classList.add('in');},500*(i+1));});
  var m=p.querySelector('#meter');
  if(m){var t0=null;requestAnimationFrame(function tick(ts){if(t0===null)t0=ts;var k=Math.min(1,(ts-t0)/2000);m.style.width=(k*100)+'vw';document.getElementById('num').textContent=Math.round(k*1234);if(k<1)requestAnimationFrame(tick);});}
 }
 function show(i){pages[cur].classList.remove('on');cur=i;pages[cur].classList.add('on');enter(pages[cur]);}
 function next(){var h=pages[cur].querySelector('.item:not(.shown)');if(h){h.classList.add('shown');return;}if(cur<pages.length-1)show(cur+1);}
 function prev(){if(cur>0)show(cur-1);}
 document.addEventListener('keydown',function(e){if(e.key==='ArrowRight'||e.key===' ')next();else if(e.key==='ArrowLeft')prev();});
 enter(pages[0]);
})();
</script></body></html>";

        // 널리 쓰는 슬라이드 도구와 닮은 꼴: 이름 없는 section, 지금 장에 present, 주소 끝의 #/장/조각,
        // →는 듣지 않고 스페이스·PageDown만 듣는다. 마지막 장에서 누르면 첫 장으로 돌아간다(한 바퀴).
        const string WebHashDeck = @"<!doctype html><html lang='ko'><head><meta charset='utf-8'><title>주소로 넘기는 슬라이드</title>
<style>
html,body{margin:0;height:100%;overflow:hidden;background:#fff;font-family:'Malgun Gothic',sans-serif}
.slides>section{position:absolute;inset:0;opacity:0;transition:opacity .4s;pointer-events:none}
.slides>section.present{opacity:1;pointer-events:auto}
.fragment{opacity:0;transition:opacity .3s}
.fragment.visible{opacity:1}
.tile{position:absolute;top:30vh;width:20vw;height:30vh}
h2{position:absolute;left:5vw;top:5vh;margin:0;font-size:8vh}
</style></head><body><div class='reveal'><div class='slides'>
<section><h2>하나</h2><div class='tile' style='left:10vw;background:#e03131'></div><aside class='notes'>하나의 노트</aside></section>
<section><h2>둘</h2><div class='tile fragment' style='left:10vw;background:#2f9e44'></div><div class='tile fragment' style='left:60vw;background:#2f9e44'></div></section>
<section><h2>셋</h2><div class='tile' style='left:40vw;background:#1971c2'></div></section>
<section><h2>넷</h2><div class='tile' style='left:70vw;background:#f08c00'></div></section>
</div></div>
<script>
(function(){
 var s=[].slice.call(document.querySelectorAll('.slides>section')),cur=0;
 function mark(){s.forEach(function(x,i){x.classList.toggle('present',i===cur);});var f=s[cur].querySelectorAll('.fragment.visible').length;history.replaceState(null,'','#/'+cur+(f?'/'+f:''));}
 function next(){var f=s[cur].querySelector('.fragment:not(.visible)');if(f){f.classList.add('visible');mark();return;}s[cur].querySelectorAll('.fragment').forEach(function(x){x.classList.remove('visible');});cur=(cur+1)%s.length;mark();}
 document.addEventListener('keydown',function(e){if(e.key===' '||e.key==='PageDown'){e.preventDefault();next();}});
 mark();
})();
</script></body></html>";

        // 스크롤로 넘기는 슬라이드: 화면만 한 덩어리 넷. 덩어리가 화면에 들어오면(IntersectionObserver) 검은 칸이 나타난다.
        const string WebSnapDeck = @"<!doctype html><html lang='ko'><head><meta charset='utf-8'><title>스크롤 슬라이드</title>
<style>
html,body{margin:0;height:100%;font-family:'Malgun Gothic',sans-serif}
main{height:100vh;overflow-y:scroll;scroll-snap-type:y mandatory;scroll-behavior:smooth}
section{height:100vh;scroll-snap-align:start;position:relative}
.mark{position:absolute;left:40vw;top:40vh;width:20vw;height:20vh;background:#111;opacity:0;transition:opacity .6s}
.seen .mark{opacity:1}
h2{margin:0;padding:5vh 5vw;font-size:8vh;color:#fff}
</style></head><body><main>
<section style='background:#c2255c'><h2>가</h2><div class='mark'></div></section>
<section style='background:#6741d9'><h2>나</h2><div class='mark'></div></section>
<section style='background:#0c8599'><h2>다</h2><div class='mark'></div></section>
<section style='background:#5c940d'><h2>라</h2><div class='mark'></div></section>
</main>
<script>
var io=new IntersectionObserver(function(es){es.forEach(function(e){if(e.isIntersecting)e.target.classList.add('seen');});},{threshold:0.6});
[].forEach.call(document.querySelectorAll('section'),function(s){io.observe(s);});
</script></body></html>";

        // 문서 자체가 스크롤되는 쪽에 화면만 한 덩어리 셋(스크립트 없음). 찍는 자리가 스크롤만큼 밀리지 않아야 한다.
        const string WebFlowSections = @"<!doctype html><html lang='ko'><head><meta charset='utf-8'><title>이어진 화면</title>
<style>html,body{margin:0}section{height:100vh;position:relative}.dot{position:absolute;left:45vw;top:45vh;width:10vw;height:10vh;background:#fff}</style></head><body>
<section style='background:#a61e4d'><div class='dot'></div></section><section style='background:#1864ab'><div class='dot'></div></section><section style='background:#2b8a3e'><div class='dot'></div></section>
</body></html>";

        static string WebLongDoc()
        {
            // 길게 이어지는 보통 문서. 첫 화면의 끝(1080)에 걸치는 자리에 초록 그림이 있다(그림을 자르지 않고 끊어야 한다).
            var sb = new StringBuilder("<!doctype html><html lang='ko'><head><meta charset='utf-8'><title>긴 안내문</title><style>body{margin:0;padding:40px 120px;font:28px/1.6 'Malgun Gothic',sans-serif;background:#fffdf5;color:#222}p{margin:0 0 24px}.pic{display:block;width:600px;height:400px;background:#2b8a3e}</style></head><body><h1 style='margin:0 0 24px;font-size:56px'>현장 체험 학습 안내</h1>");
            for (int i = 1; i <= 9; i++) sb.Append("<p>안내 문단 ").Append(i).Append("번입니다. 준비물과 모이는 시간을 다시 확인해 주세요.</p>");
            sb.Append("<div class='pic'></div>");
            for (int i = 10; i <= 60; i++) sb.Append("<p>안내 문단 ").Append(i).Append("번입니다. 준비물과 모이는 시간을 다시 확인해 주세요.</p>");
            sb.Append("<p>마지막 문단입니다.</p></body></html>");
            return sb.ToString();
        }

        // 4:3으로 만든 슬라이드(엔진이 data-ratio로 알린다)
        const string WebFourThree = @"<!doctype html><html lang='ko'><head><meta charset='utf-8'><title>4:3</title>
<style>html,body{margin:0;height:100%;overflow:hidden}.slide{position:absolute;inset:0;display:none}.slide.on{display:block}</style></head><body>
<main class='deck' data-ratio='4:3'><section class='slide on' style='background:#364fc7'></section><section class='slide' style='background:#d9480f'></section></main>
<script>var s=document.querySelectorAll('.slide'),c=0;document.addEventListener('keydown',function(e){if(e.key==='ArrowRight'&&c<s.length-1){s[c].classList.remove('on');s[++c].classList.add('on');}});</script></body></html>";

        // 인터넷에서 꾸밈을 가져오는 슬라이드인데 가져올 수 없는 때(이 PC 안의 닫힌 포트를 가리킨다. 인터넷으로 나가지 않는다)
        const string WebNoNet = @"<!doctype html><html lang='ko'><head><meta charset='utf-8'><title>꾸밈 없음</title>
<link rel='stylesheet' href='http://127.0.0.1:9/none.css'></head><body>
<main class='deck'><section class='slide'><h1>인터넷 꾸밈 첫 장</h1></section><section class='slide'><h1>인터넷 꾸밈 둘째 장</h1></section></main>
<script src='http://127.0.0.1:9/none.js'></script><script>document.addEventListener('keydown',function(e){if(e.key==='ArrowRight'){}});</script></body></html>";

        // 열자마자, 그리고 누를 때마다 알림 창을 띄우는 슬라이드(알림 창에서 멈추면 안 된다)
        const string WebAlert = @"<!doctype html><html lang='ko'><head><meta charset='utf-8'><title>알림</title>
<style>html,body{margin:0;height:100%;overflow:hidden}.slide{position:absolute;inset:0;display:none}.slide.on{display:block}</style></head><body>
<div class='slide on' style='background:#087f5b'></div><div class='slide' style='background:#862e9c'></div>
<script>alert('안녕하세요');var s=document.querySelectorAll('.slide'),c=0;document.addEventListener('keydown',function(e){if(e.key==='ArrowRight'){alert('넘겨요');if(c<s.length-1){s[c].classList.remove('on');s[++c].classList.add('on');}}});</script></body></html>";

        static string WebPut(string name, string html)
        {
            string p = Path.Combine(P("webjob"), name);
            File.WriteAllText(p, html, new UTF8Encoding(false));
            return p;
        }

        static Job WebJob(string file)
        {
            return new Job(ActionOf("format"), new ActionOption("pptx", "pptx", ""), new List<string> { file }) { Headless = true, AutoYes = true };
        }

        /// 그림의 한 자리(가로·세로 0~1)가 그 색(RRGGBB)에 가까운지
        static bool WebColor(WebSlide s, double fx, double fy, int rgb, out string seen)
        {
            var b = Bgra.From(Imaging.Decoder(s.Image).Frames[0]);
            int x = Math.Min(b.W - 1, (int)(fx * b.W)), y = Math.Min(b.H - 1, (int)(fy * b.H));
            int i = (y * b.W + x) * 4;
            seen = b.P[i + 2].ToString("X2") + b.P[i + 1].ToString("X2") + b.P[i].ToString("X2");
            return Math.Abs(b.P[i + 2] - ((rgb >> 16) & 255)) <= 12 && Math.Abs(b.P[i + 1] - ((rgb >> 8) & 255)) <= 12 && Math.Abs(b.P[i] - (rgb & 255)) <= 12;
        }

        static void WebSpot(string name, WebCapture cap, int slide, double fx, double fy, int rgb)
        {
            if (cap == null || slide >= cap.Slides.Count)
            {
                Check(name, false, "그 장이 없음");
                return;
            }
            string seen;
            bool ok = WebColor(cap.Slides[slide], fx, fy, rgb, out seen);
            Check(name, ok, ok ? "" : "본 색 " + seen + " · 바란 색 " + rgb.ToString("X6"));
        }

        static WebCapture WebShoot(string label, string file, out double seconds)
        {
            var job = WebJob(file);
            var clock = Stopwatch.StartNew();
            WebCapture cap = null;
            try
            {
                cap = HtmlPage.Capture(job, file);
            }
            catch (UserFacingException ex)
            {
                Cli.Print("       문제: " + ex.Message);
            }
            finally
            {
                job.ReleaseResources();
            }
            seconds = clock.Elapsed.TotalSeconds;
            foreach (var x in job.Notes) Cli.Print("       참고: " + x);
            Cli.Print("       잰 것: " + seconds.ToString("0.0") + "초 · " + HtmlPage.Stats);
            if (cap != null)
            {
                // 눈으로 볼 수 있게 찍은 화면을 남긴다
                string dirShots = Path.Combine(P("webjob"), "shots");
                Directory.CreateDirectory(dirShots);
                for (int i = 0; i < cap.Slides.Count; i++) File.WriteAllBytes(Path.Combine(dirShots, label + "_" + (i + 1).ToString("00") + "." + (cap.Slides[i].ImageType == "png" ? "png" : "jpg")), cap.Slides[i].Image);
            }
            return cap;
        }

        static string ZipText(ZipArchive z, string name)
        {
            var e = z.GetEntry(name);
            if (e == null) return null;
            using (var r = new StreamReader(e.Open(), Encoding.UTF8)) return r.ReadToEnd();
        }

        static bool WellFormed(string xml)
        {
            try
            {
                using (var r = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                {
                    while (r.Read()) { }
                }
                return true;
            }
            catch (XmlException) { return false; }
        }

        static void WebTests()
        {
            Cli.Print("[HTML 화면 그대로]");
            string w = P("webjob");
            if (Directory.Exists(w)) Directory.Delete(w, true);
            Directory.CreateDirectory(w);

            // ── 메뉴 ──
            Func<string, string> opts = f => string.Join(",", ActionOf("format").OptionsFor(new[] { Path.Combine(w, f) }).Select(o => o.Id));
            var html = ActionOf("format").OptionsFor(new[] { Path.Combine(w, "a.html") });
            Check("형식 칸: HTML에 'PPT로'가 맨 뒤에 있다(앞 칸 번호는 그대로)", opts("a.html") == "docx,md,epub,txt,pptx" && opts("a.htm") == "docx,md,epub,txt,pptx", opts("a.html"));
            var ppt = html.FirstOrDefault(o => o.Id == "pptx");
            Check("형식 칸: 'PPT로 · 화면 그대로'라고 알린다", ppt != null && ppt.Label == "PPT로" && ppt.Sub == "화면 그대로", ppt == null ? "" : ppt.Label + " / " + ppt.Sub);
            Check("형식 칸: 마크다운·글자 파일에는 'PPT로'가 없다", !opts("a.md").Contains("pptx") && !opts("a.txt").Contains("pptx"), opts("a.md") + " / " + opts("a.txt"));

            // ── 슬라이드인지 글만 보고 가리기 ──
            string keyDeck = WebPut("모션 슬라이드.html", WebKeyDeck), hashDeck = WebPut("hash_deck.html", WebHashDeck), snapDeck = WebPut("snap_deck.html", WebSnapDeck);
            string longDoc = WebPut("long_doc.html", WebLongDoc()), fourThree = WebPut("ratio43.html", WebFourThree), noNet = WebPut("nonet.html", WebNoNet), alert = WebPut("alert.html", WebAlert);
            string plain = WebPut("plain.html", "<!doctype html><html><head><title>t</title><style>p{color:red}</style><script>document.write('<p>스크립트가 쓴 글</p>')</script></head><body><h1>보통 문서</h1><p>문단입니다.</p></body></html>");
            Check("슬라이드 가리기: 키로 넘기는 것·주소로 넘기는 것·스크롤 슬라이드·4:3", HtmlPage.LooksLikeSlides(keyDeck) && HtmlPage.LooksLikeSlides(hashDeck) && HtmlPage.LooksLikeSlides(snapDeck) && HtmlPage.LooksLikeSlides(fourThree), "");
            Check("슬라이드 가리기: 보통 문서는 슬라이드가 아니다", !HtmlPage.LooksLikeSlides(longDoc) && !HtmlPage.LooksLikeSlides(plain), "");

            Check("AI의 'PPT 만들기'에 놓은 것이 모두 HTML 슬라이드면 화면 그대로 바꿀지 먼저 묻는다", HtmlPage.AllSlides(new[] { keyDeck, hashDeck }) && !HtmlPage.AllSlides(new[] { keyDeck, longDoc }) && !HtmlPage.AllSlides(new string[0]) && !HtmlPage.AllSlides(new[] { Path.Combine(w, "a.pdf") }), "");
            // 묻는 창의 모습(눈으로 확인)
            Cli.Snap(Dialog.Build(null, Theme.HueOf("ai"), "ai", HtmlPage.ChoiceTitle, HtmlPage.ChoiceBody, null, HtmlPage.ChoiceButtons), Path.Combine(w, "choice_dialog.png"), 0);
            Check("묻는 창을 그림으로 남긴다", File.Exists(Path.Combine(w, "choice_dialog.png")), "");

            if (!WebShot.Available)
            {
                Check("이 PC에 브라우저(Edge·Chrome)가 있다", false, "브라우저가 없어 화면 찍기 시험을 하지 못함");
                return;
            }

            // ── 키로 넘기는 슬라이드: 장 수와 모션이 끝난 모습 ──
            double sec;
            var cap = WebShoot("keys", keyDeck, out sec);
            Check("키 슬라이드: 다섯 장(누를 때마다 나오는 것은 한 장으로)", cap != null && cap.Slides.Count == 5 && cap.Mode == "slides", cap == null ? "못 찍음" : cap.Slides.Count + "장 · " + cap.Mode + " · " + sec.ToString("0.0") + "초");
            Check("키 슬라이드: 화면 두 배 크기로 찍는다(3840×2160)", cap != null && cap.Slides.All(s => s.W == 3840 && s.H == 2160), cap == null || cap.Slides.Count == 0 ? "" : cap.Slides[0].W + "×" + cap.Slides[0].H);
            WebSpot("1장: 늦게 나타나는 칸이 다 나타났다(CSS 모션)", cap, 0, 0.15, 0.5, 0x40C057);
            WebSpot("1장: 2초 동안 자라는 막대가 끝까지 자랐다(타이머 + CSS)", cap, 0, 0.97, 0.85, 0xFF7A45);
            WebSpot("2장: 타이머로 차례로 나오는 칸 넷이 다 나왔다", cap, 1, 0.75, 0.5, 0xFAB005);
            WebSpot("3장: 화면 그리기 박자로 자라는 막대가 끝까지 자랐다", cap, 2, 0.97, 0.5, 0x7950F2);
            WebSpot("4장: 누를 때마다 나오는 칸 — 첫째", cap, 3, 0.15, 0.5, 0xE64980);
            WebSpot("4장: 누를 때마다 나오는 칸 — 둘째", cap, 3, 0.45, 0.5, 0xE64980);
            WebSpot("4장: 누를 때마다 나오는 칸 — 셋째", cap, 3, 0.75, 0.5, 0xE64980);
            WebSpot("5장: 마지막 장", cap, 4, 0.5, 0.5, 0x15AABF);
            Check("발표자 노트를 장마다 읽는다", cap != null && cap.Slides.Count == 5 && cap.Slides[0].Notes == "첫 장 노트: 막대가 끝까지 자란 모습" && cap.Slides[1].Notes == "둘째 장 노트" && cap.Slides[2].Notes == "" && cap.Slides[3].Notes == "넷째 장 노트\n둘째 줄",
                cap == null ? "" : string.Join(" | ", cap.Slides.Select(s => s.Notes.Replace("\n", "⏎"))));
            Check("장의 글을 읽는다(그림 설명에 넣는다)", cap != null && cap.Slides.Count == 5 && cap.Slides[0].Title == "첫 장" && cap.Slides[2].Text.Contains("1234"), cap == null ? "" : cap.Slides[0].Title + " / " + (cap.Slides.Count > 2 ? cap.Slides[2].Text.Replace("\n", " ") : ""));

            // ── PPT 파일 ──
            var pj = RunJob("format", "pptx", new[] { keyDeck }, null);
            string pptx = Out1(pj);
            Check("PPT로: 원본 옆에 같은 이름의 .pptx", pptx != "" && Path.GetFileName(pptx) == "모션 슬라이드.pptx" && pj.Problems.Count == 0, pptx == "" ? string.Join(" / ", pj.Problems) : Path.GetFileName(pptx) + " · " + Conversions.Size(new FileInfo(pptx).Length));
            Check("PPT로: 무엇을 했는지 알린다(그림으로 넣음·노트 옮김)", pj.Notes.Any(n => n.Contains("5장") && n.Contains("화면 그대로")) && pj.Notes.Any(n => n.Contains("노트")), string.Join(" / ", pj.Notes));
            if (pptx != "")
            {
                using (var z = ZipFile2(pptx))
                {
                    int slides = z.Entries.Count(e => e.FullName.StartsWith("ppt/slides/slide") && e.FullName.EndsWith(".xml"));
                    int media = z.Entries.Count(e => e.FullName.StartsWith("ppt/media/"));
                    int notes = z.Entries.Count(e => e.FullName.StartsWith("ppt/notesSlides/notesSlide") && e.FullName.EndsWith(".xml"));
                    Check("PPT 속: 슬라이드 5 · 그림 5 · 노트 3", slides == 5 && media == 5 && notes == 3, slides + " · " + media + " · " + notes);
                    string pres = ZipText(z, "ppt/presentation.xml") ?? "";
                    Check("PPT 속: 16:9 크기", pres.Contains("<p:sldSz cx=\"12192000\" cy=\"6858000\"/>"), "");
                    string s1 = ZipText(z, "ppt/slides/slide1.xml") ?? "", s4 = ZipText(z, "ppt/slides/slide4.xml") ?? "";
                    Check("PPT 속: 그림이 슬라이드를 꽉 채운다", s1.Contains("<a:off x=\"0\" y=\"0\"/><a:ext cx=\"12192000\" cy=\"6858000\"/>"), "");
                    Check("PPT 속: 그림 설명에 화면의 글이 있다", s1.Contains("descr=\"첫 장"), "");
                    string n4 = ZipText(z, "ppt/notesSlides/notesSlide4.xml") ?? "";
                    Check("PPT 속: 노트의 줄이 나뉘어 들어간다", n4.Contains("<a:t>넷째 장 노트</a:t>") && n4.Contains("<a:t>둘째 줄</a:t>"), "");
                    bool wellFormed = z.Entries.Where(e => e.FullName.EndsWith(".xml") || e.FullName.EndsWith(".rels")).All(e => WellFormed(ZipText(z, e.FullName)));
                    Check("PPT 속: 모든 XML이 온전하다", wellFormed && s4.Length > 0, "");
                }
            }

            // ── PDF로: 슬라이드는 화면 그대로 장마다 한 쪽 ──
            var dj = RunJob("pdf", "go", new[] { keyDeck }, null);
            string pdf = Out1(dj);
            Check("PDF로: 슬라이드는 장마다 한 쪽(5쪽)", pdf != "" && PageCount(pdf) == 5 && dj.Problems.Count == 0, pdf == "" ? string.Join(" / ", dj.Problems) : PageCount(pdf) + "쪽 · " + Conversions.Size(new FileInfo(pdf).Length));
            if (pdf != "")
            {
                using (var d = new WinPdfDoc(pdf))
                {
                    var page = Bgra.From(Imaging.Decoder(d.RenderPngExact(3, 72, 4000)).Frames[0]);
                    int i = ((int)(page.H * 0.5) * page.W + (int)(page.W * 0.75)) * 4;
                    Check("PDF로: 쪽 크기가 화면 비율(16:9)이고 4쪽에 셋째 칸이 보인다", Math.Abs((double)page.W / page.H - 16.0 / 9) < 0.01 && Math.Abs(page.P[i + 2] - 0xE6) < 14 && Math.Abs(page.P[i + 1] - 0x49) < 14 && Math.Abs(page.P[i] - 0x80) < 14, page.W + "×" + page.H);
                }
            }
            var plainJob = RunJob("pdf", "go", new[] { plain }, null);
            string plainWords = PdfWords(Out1(plainJob));
            Check("PDF로: 보통 HTML 문서도 브라우저가 그린 모양으로(글자는 글자로 남는다). 자세한 시험은 webdoc 묶음", plainWords.Contains("문단입니다") && plainWords.Contains("스크립트가 쓴 글") && plainJob.Notes.Any(n => n.Contains("브라우저가 그린 모양")),plainWords.Replace("\n", " / "));

            // ── 주소로 넘기는 슬라이드: 다른 키 찾기, 조각, 한 바퀴 ──
            cap = WebShoot("hash", hashDeck, out sec);
            Check("주소 슬라이드: →가 안 들으면 다른 키를 찾고, 한 바퀴 돌면 멈춘다(4장)", cap != null && cap.Slides.Count == 4, cap == null ? "못 찍음" : cap.Slides.Count + "장 · " + sec.ToString("0.0") + "초");
            WebSpot("주소 슬라이드 1장", cap, 0, 0.2, 0.45, 0xE03131);
            WebSpot("주소 슬라이드 2장: 조각 둘이 다 나온 모습 — 왼쪽", cap, 1, 0.2, 0.45, 0x2F9E44);
            WebSpot("주소 슬라이드 2장: 조각 둘이 다 나온 모습 — 오른쪽", cap, 1, 0.7, 0.45, 0x2F9E44);
            WebSpot("주소 슬라이드 4장", cap, 3, 0.8, 0.45, 0xF08C00);
            Check("주소 슬라이드: 노트", cap != null && cap.Slides.Count > 0 && cap.Slides[0].Notes == "하나의 노트", cap == null || cap.Slides.Count == 0 ? "" : cap.Slides[0].Notes);

            // ── 스크롤 슬라이드 ──
            cap = WebShoot("snap", snapDeck, out sec);
            Check("스크롤 슬라이드: 덩어리마다 한 장(4장)", cap != null && cap.Slides.Count == 4 && cap.Mode == "sections", cap == null ? "못 찍음" : cap.Slides.Count + "장 · " + cap.Mode + " · " + sec.ToString("0.0") + "초");
            WebSpot("스크롤 슬라이드 1장 바탕", cap, 0, 0.1, 0.9, 0xC2255C);
            WebSpot("스크롤 슬라이드 3장 바탕", cap, 2, 0.1, 0.9, 0x0C8599);
            WebSpot("스크롤 슬라이드 3장: 화면에 들어오면 나타나는 칸이 다 나타났다", cap, 2, 0.5, 0.5, 0x111111);
            WebSpot("스크롤 슬라이드 4장 바탕", cap, 3, 0.1, 0.9, 0x5C940D);

            // ── 문서가 스크롤되는 쪽의 화면만 한 덩어리 ──
            string flow = WebPut("flow_sections.html", WebFlowSections);
            cap = WebShoot("flow", flow, out sec);
            Check("이어진 화면: 덩어리마다 한 장(3장)", cap != null && cap.Slides.Count == 3 && cap.Mode == "sections" && cap.Slides.All(s => s.W == 3840 && s.H == 2160), cap == null ? "못 찍음" : cap.Slides.Count + "장 · " + cap.Mode);
            WebSpot("이어진 화면 2장: 바탕", cap, 1, 0.1, 0.1, 0x1864AB);
            WebSpot("이어진 화면 2장: 가운데 칸(스크롤만큼 밀리지 않는다)", cap, 1, 0.5, 0.5, 0xFFFFFF);
            WebSpot("이어진 화면 3장: 바탕", cap, 2, 0.1, 0.9, 0x2B8A3E);

            // ── 긴 문서를 PPT로: 화면만큼씩, 그림은 자르지 않고 ──
            cap = WebShoot("doc", longDoc, out sec);
            Check("긴 문서: 여러 장으로 나뉜다", cap != null && cap.Mode == "page" && cap.Slides.Count >= 3, cap == null ? "못 찍음" : cap.Slides.Count + "장 · " + cap.Mode + " · " + sec.ToString("0.0") + "초");
            Check("긴 문서: 첫 화면 끝에 걸친 그림 앞에서 끊는다", cap != null && cap.Slides.Count >= 2 && cap.Slides[0].H < 2160 && cap.Slides[0].H > 1080, cap == null || cap.Slides.Count == 0 ? "" : "첫 장 높이 " + cap.Slides[0].H);
            WebSpot("긴 문서: 둘째 장은 그 그림부터 시작한다", cap, 1, 0.2, 0.02, 0x2B8A3E);
            Check("긴 문서: 쪽 바탕색을 읽는다", cap != null && cap.Background == "FFFDF5", cap == null ? "" : cap.Background);
            var docJob = RunJob("format", "pptx", new[] { longDoc }, null);
            Check("긴 문서 PPT로: 화면만큼씩 나눴다고 알린다", Out1(docJob) != "" && docJob.Notes.Any(n => n.Contains("긴 문서")), string.Join(" / ", docJob.Notes));

            // ── 4:3 ──
            var fj = RunJob("format", "pptx", new[] { fourThree }, null);
            string four = Out1(fj);
            bool ratio = false;
            if (four != "") using (var z = ZipFile2(four)) ratio = (ZipText(z, "ppt/presentation.xml") ?? "").Contains("<p:sldSz cx=\"12192000\" cy=\"9144000\"/>") && z.Entries.Count(e => e.FullName.StartsWith("ppt/slides/slide") && e.FullName.EndsWith(".xml")) == 2;
            Check("4:3 슬라이드: PPT도 4:3, 2장", ratio, four == "" ? string.Join(" / ", fj.Problems) : "");

            // ── 알림 창 ──
            cap = WebShoot("alert", alert, out sec);
            Check("알림 창을 띄우는 슬라이드: 멈추지 않고 2장", cap != null && cap.Slides.Count == 2, cap == null ? "못 찍음" : cap.Slides.Count + "장 · " + sec.ToString("0.0") + "초");
            WebSpot("알림 슬라이드 2장", cap, 1, 0.5, 0.5, 0x862E9C);

            // ── 인터넷 꾸밈을 못 가져올 때 ──
            var nj = RunJob("format", "pptx", new[] { noNet }, null);
            Check("꾸밈을 못 가져오면 PPT를 만들지 않고 까닭을 알린다", nj.Outputs.Count == 0 && nj.Problems.Any(x => x.Contains("인터넷")), string.Join(" / ", nj.Problems));
            var np = RunJob("pdf", "go", new[] { noNet }, null);
            Check("꾸밈을 못 가져오면 PDF는 글자 문서로 만들고 알린다", PdfWords(Out1(np)).Contains("인터넷 꾸밈 둘째 장") && np.Notes.Any(n => n.Contains("인터넷")), string.Join(" / ", np.Notes));

            // ── 하다가 취소 ──
            var stopJob = WebJob(keyDeck);
            var stopClock = Stopwatch.StartNew();
            bool stopped = false;
            using (new System.Threading.Timer(delegate { stopJob.Cancelled = true; }, null, 1200, System.Threading.Timeout.Infinite))
            {
                try { HtmlPage.Capture(stopJob, keyDeck); }
                catch (OperationCanceledException) { stopped = true; }
                finally { stopJob.ReleaseResources(); }
            }
            Check("찍는 중에 취소하면 바로 그만둔다", stopped && stopClock.Elapsed.TotalSeconds < 6, (stopped ? "그만둠" : "끝까지 감") + " · " + stopClock.Elapsed.TotalSeconds.ToString("0.0") + "초");

            // ── 쓰고 난 빈 프로필은 남기지 않는다 ──
            string root = Path.Combine(AppInfo.CacheDir, "web");
            int left = Directory.Exists(root) ? Directory.GetDirectories(root, "p-*").Length : 0;
            Check("브라우저의 빈 프로필 폴더를 남기지 않는다", left == 0, left + "개 남음");

            // ── 따로 넣어 둔 HTML(시험폴더\web_extra): 진짜 슬라이드 도구로 만든 파일을 눈으로 확인할 때 쓴다 ──
            // 인터넷에서 꾸밈을 가져오는 파일도 있으니 넣어 두었을 때만 돈다. 찍은 화면은 webjob\shots에 남는다.
            string extra = P("web_extra");
            if (Directory.Exists(extra))
            {
                foreach (string f in Directory.GetFiles(extra, "*.htm*").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                {
                    string copy = WebPut(Path.GetFileName(f), File.ReadAllText(f, Encoding.UTF8));
                    var extraCap = WebShoot("extra_" + Path.GetFileNameWithoutExtension(f), copy, out sec);
                    if (extraCap != null)
                    {
                        for (int i = 0; i < extraCap.Slides.Count; i++) Cli.Print("       " + (i + 1) + "장: " + extraCap.Slides[i].Title + (extraCap.Slides[i].Notes.Length > 0 ? "  〔노트〕 " + extraCap.Slides[i].Notes.Replace("\n", " ⏎ ") : ""));
                    }
                    Check("넣어 둔 HTML " + Path.GetFileName(f) + ": 찍힌다", extraCap != null && extraCap.Slides.Count > 0, extraCap == null ? "못 찍음" : extraCap.Slides.Count + "장 · " + extraCap.Mode + " · " + sec.ToString("0.0") + "초 · 노트 " + extraCap.Slides.Count(s => s.Notes.Length > 0) + "장");
                    var extraJob = RunJob("format", "pptx", new[] { copy }, null);
                    Check("넣어 둔 HTML " + Path.GetFileName(f) + ": PPT로", Out1(extraJob) != "", Out1(extraJob) == "" ? string.Join(" / ", extraJob.Problems) : Conversions.Size(new FileInfo(Out1(extraJob)).Length));
                }
            }

            // ── 브라우저가 없는 PC ──
            WebShot.BrowserOverride = new List<string>();
            try
            {
                var bj = RunJob("format", "pptx", new[] { keyDeck }, null);
                Check("브라우저가 없으면 PPT로는 까닭을 알리고 그만둔다", bj.Outputs.Count == 0 && bj.Problems.Any(x => x.Contains("브라우저")), string.Join(" / ", bj.Problems));
                var bp = RunJob("pdf", "go", new[] { keyDeck }, null);
                Check("브라우저가 없으면 PDF로는 글자 문서로 만들고 알린다", PdfWords(Out1(bp)).Contains("둘째 장") && bp.Notes.Any(n => n.Contains("브라우저")), string.Join(" / ", bp.Notes));
            }
            finally
            {
                WebShot.BrowserOverride = null;
            }
        }
    }
}
