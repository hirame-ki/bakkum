// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// HTML을 화면 그대로: HTML 슬라이드는 장마다 '모션이 다 끝난 화면'을 찍어 PPT·PDF로, 보통 웹 문서는 인쇄하듯 PDF로 만든다.
// 창 없는 브라우저(WebShot)에서 진짜 키(→)를 눌러 넘기므로 슬라이드를 만든 도구가 무엇이든 그 도구의 동작 그대로 따라간다.
// 모션은 기다리지 않고 '시간 빨리 감기'로 끝낸다: 타이머와 모션 시계를 앞으로 돌리고, 끝이 있는 CSS 모션은 끝 장면으로 보낸다.
// 한 장 안에서 클릭마다 하나씩 나오는 것은 다 나온 뒤의 화면만 남긴다(장이 바뀌기 바로 전 화면).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace Bakkum
{
    /// 찍은 화면 한 장
    public sealed class WebSlide
    {
        /// 다시 눌러 담은 그림(png 또는 jpeg)
        public byte[] Image;
        public string ImageType = "png";
        public int W, H;
        /// 발표자 노트(슬라이드에 적혀 있으면)
        public string Notes = "";
        public string Title = "";
        /// 화면에 보이는 글(그림 설명으로 넣는다)
        public string Text = "";
        /// 뒤에서 다시 눌러 담는 일(끝나면 Image가 찬다)
        internal Task Packing;
        /// 브라우저가 빨리 만든 그림(다시 눌러 담기 전)
        internal byte[] Raw;
    }

    public sealed class WebCapture
    {
        public readonly List<WebSlide> Slides = new List<WebSlide>();
        /// slides(키로 넘기는 슬라이드) · sections(화면만 한 덩어리를 스크롤) · page(긴 문서) · single(한 화면)
        public string Mode = "single";
        /// 찍은 화면 크기(화면 점)
        public int ViewW = 1920, ViewH = 1080;
        /// 쪽 바탕색(RRGGBB). 화면보다 짧게 찍힌 장의 빈 곳을 채운다.
        public string Background = "FFFFFF";
        /// 너무 길어서 끝까지 찍지 못했다
        public bool Truncated;
    }

    /// 인터넷에서 가져오는 꾸밈 파일(스타일·스크립트)을 하나도 받지 못했다. 그대로 찍으면 글자만 늘어선 화면이 된다.
    public sealed class WebLooksException : UserFacingException
    {
        public WebLooksException(string message) : base(message) { }
    }

    public static class HtmlPage
    {
        /// 한 파일에서 찍는 장 수·키 누름 수·시간의 한도(끝나지 않는 슬라이드에 붙잡히지 않게)
        const int MaxSlides = 400, MaxPresses = 3000, MaxMinutes = 15;
        /// 화면 한 점을 그림 몇 점으로 찍을지(2면 1920×1080 화면이 3840×2160 그림이 된다. 4K 전자칠판에서도 또렷하다)
        const double Scale = 2;

        public static bool IsHtml(string f)
        {
            string e = Formats.Ext(f);
            return e == ".html" || e == ".htm";
        }

        // HTML 슬라이드를 'AI로 → PPT 만들기'에 놓았을 때 먼저 묻는 창의 글(App.RunAction)
        internal const string ChoiceTitle = "이미 슬라이드로 만든 파일이에요";
        internal const string ChoiceBody = "AI로 만들면 글만 읽어 새 PPT를 써서 모양이 달라져요. 지금 화면 모양 그대로 옮기려면 '화면 그대로 PPT로'를 고르세요. 장마다 모션이 끝난 모습을 그림으로 넣어요.";
        internal static readonly string[] ChoiceButtons = { "취소", "AI로 새로 만들기", "화면 그대로 PPT로" };

        /// 모두 HTML 슬라이드인지(하나도 없으면 false)
        public static bool AllSlides(IList<string> files)
        {
            return files != null && files.Count > 0 && files.All(f => IsHtml(f) && LooksLikeSlides(f));
        }

        static int Count(string text, string word, int from)
        {
            int n = 0;
            for (int i = text.IndexOf(word, StringComparison.Ordinal); i >= 0; i = text.IndexOf(word, i + word.Length, StringComparison.Ordinal))
                if (i + word.Length > from) n++;
            return n;
        }

        static readonly System.Text.RegularExpressions.Regex SlideClass = new System.Text.RegularExpressions.Regex("class\\s*=\\s*[\"'][^\"']*\\b(slides?|page|step)\\b", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        /// 파일 글에서 읽어 낸 것(스크립트를 돌리지 않고 안다)
        sealed class Hints
        {
            public bool Slides, FourThree, PrintCss;
            public long Length;
            public DateTime Written;
        }

        static readonly Dictionary<string, Hints> hintCache = new Dictionary<string, Hints>(StringComparer.OrdinalIgnoreCase);

        /// 파일을 끝까지 조금씩 읽으며 표시를 찾는다. 그림·글꼴을 파일 안에 넣은 HTML은 몇 MB가 넘고 넘기는 스크립트가 맨 끝에 있어서
        /// 앞부분만 보면 슬라이드를 놓친다(2026-12-07 제보: 2.15MB 슬라이드가 글자 문서로 나왔다. 그때는 앞 2MB만 봤다).
        static Hints Scan(string file)
        {
            var h = new Hints();
            try
            {
                var fi = new FileInfo(file);
                h.Length = fi.Length;
                h.Written = fi.LastWriteTimeUtc;
                lock (hintCache)
                {
                    Hints got;
                    if (hintCache.TryGetValue(file, out got) && got.Length == h.Length && got.Written == h.Written) return got;
                }
                const int Chunk = 1 << 20, Keep = 512;
                // 한도는 256MB(그보다 큰 HTML은 앞쪽만 본다)
                long left = 256L << 20;
                bool tool = false, reveal1 = false, reveal2 = false, script = false, keys = false, screens = false, ratio = false, print = false;
                int marked = 0, sections = 0;
                string tail = "";
                var dec = Encoding.UTF8.GetDecoder();
                using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan))
                {
                    var buf = new byte[Chunk];
                    var chars = new char[Chunk + 8];
                    while (left > 0)
                    {
                        int n = fs.Read(buf, 0, (int)Math.Min(buf.Length, left));
                        if (n <= 0) break;
                        left -= n;
                        int got = dec.GetChars(buf, 0, n, chars, 0);
                        // 작은따옴표로 쓴 것도 같게 본다. 앞 덩어리의 끝을 조금 이어 붙여 덩어리 사이에 걸친 낱말도 찾는다.
                        string t = tail + new string(chars, 0, got).ToLowerInvariant().Replace('\'', '"');
                        int from = tail.Length;
                        // 널리 쓰는 슬라이드 도구의 표시
                        if (!tool) tool = t.Contains("slide-engine") || t.Contains("id=\"impress\"") || t.Contains("marpit") || t.Contains("bespoke") || t.Contains("remark.create(") || t.Contains("remark-slide");
                        if (!reveal1) reveal1 = t.Contains("class=\"reveal\"");
                        if (!reveal2) reveal2 = t.Contains("class=\"slides\"");
                        if (!script) script = t.Contains("<script");
                        if (!keys) keys = t.Contains("arrowright") || t.Contains("arrowleft") || t.Contains("keycode") || t.Contains("pagedown");
                        if (!screens) screens = t.Contains("scroll-snap") || t.Contains("100vh") || t.Contains("100dvh") || t.Contains("100svh");
                        if (!ratio) ratio = t.Contains("data-ratio=\"4:3\"");
                        if (!print) print = t.Contains("@media print") || t.Contains("@page");
                        if (marked < 1000)
                            foreach (System.Text.RegularExpressions.Match m in SlideClass.Matches(t))
                                if (m.Index + m.Length > from) marked++;
                        if (sections < 1000) sections += Count(t, "<section", from);
                        tail = t.Length > Keep ? t.Substring(t.Length - Keep) : t;
                    }
                }
                h.FourThree = ratio;
                h.PrintCss = print;
                // 장 표시가 여럿이고 키로 넘기거나, 화면만 한 덩어리가 여럿이면 슬라이드로 본다
                h.Slides = tool || (reveal1 && reveal2) || (script && keys && (marked >= 2 || sections >= 2)) || (screens && (marked >= 2 || sections >= 3));
                lock (hintCache)
                {
                    if (hintCache.Count > 64) hintCache.Clear();
                    hintCache[file] = h;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return h;
        }

        /// 슬라이드로 만든 HTML인지 파일 글만 보고 가린다(스크립트를 돌리지 않는다).
        /// 'AI로 → PPT 만들기'에 놓았을 때 먼저 물을지, 'PDF로'에서 넘기는 키를 눌러 볼지 정할 때 쓴다.
        /// 여기서 놓친 슬라이드는 브라우저로 연 뒤 화면 모양을 보고 다시 가린다(ToPdf).
        public static bool LooksLikeSlides(string file)
        {
            return Scan(file).Slides;
        }

        // 쪽에 먼저 심는 도우미. 문서의 스크립트보다 먼저 돈다.
        // 1) 화면 그리기 박자(requestAnimationFrame)를 타이머로 바꾼다. 그래야 '시간 빨리 감기'에 숫자 올라가기 같은 모션이 같이 따라온다.
        // 2) 지금 보이는 장이 어느 것인지, 화면이 바뀌었는지 알아내는 함수들(__bk).
        const string Helper = @"(function () {
  if (window.__bk) return;
  var st = window.setTimeout, ct = window.clearTimeout;
  window.requestAnimationFrame = function (cb) { return st(function () { cb(performance.now()); }, 16); };
  window.cancelAnimationFrame = function (id) { ct(id); };
  if (window.top !== window) { window.__bk = 1; return; }
  var B = window.__bk = {}, W = 0, H = 0;
  function dims() { W = window.innerWidth; H = window.innerHeight; }
  function addStyle() { try { var s = document.createElement('style'); s.textContent = '*,*::before,*::after{scroll-behavior:auto!important}'; (document.head || document.documentElement).appendChild(s); } catch (e) {} }
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', addStyle); else addStyle();
  function fnv(h, s) { for (var i = 0; i < s.length; i++) { h ^= s.charCodeAt(i); h = Math.imul(h, 16777619) >>> 0; } return h; }
  var STATE = /^(is-|has-)?(active|current|present|past|future|on|off|show|shown|visible|hidden|hide|in|out|enter|entering|entered|leave|leaving|selected|open|prev|next|before|after|now|seen|done|animate|animated|play|playing)(-.*)?$/i;
  function sig(el) { var c = el.getAttribute('class') || ''; return c.split(/\s+/).filter(function (t) { return t && !STATE.test(t); }); }
  function alike(a, b) {
    if (a.tagName !== b.tagName) return false;
    var x = sig(a), y = sig(b);
    if (!x.length && !y.length) return true;
    for (var i = 0; i < x.length; i++) if (y.indexOf(x[i]) >= 0) return true;
    return false;
  }
  function sized(el) { var r = el.getBoundingClientRect(); return r.width >= W * 0.6 && r.height >= H * 0.6; }
  function peersOf(n) {
    var p = n.parentElement, out = [];
    if (!p) return out;
    for (var c = p.firstElementChild; c; c = c.nextElementSibling) {
      if (c === n) { out.push(c); continue; }
      if (!alike(c, n)) continue;
      if (getComputedStyle(c).display === 'none' || sized(c)) out.push(c);
    }
    return out;
  }
  function shown(el) { try { return el.checkVisibility({ checkOpacity: true, checkVisibilityCSS: true, opacityProperty: true, visibilityProperty: true }); } catch (e) { return true; } }
  function current() {
    var pts = [[0.5, 0.5], [0.5, 0.3], [0.5, 0.7], [0.3, 0.5], [0.7, 0.5]];
    for (var k = 0; k < pts.length; k++) {
      var els = document.elementsFromPoint(W * pts[k][0], H * pts[k][1]);
      for (var i = 0; i < els.length; i++) {
        var el = els[i];
        if (el === document.documentElement || el === document.body || !shown(el)) continue;
        for (var n = el; n && n !== document.body && n !== document.documentElement; n = n.parentElement) {
          var r = n.getBoundingClientRect();
          if (r.width < W * 0.6 || r.height < H * 0.6) continue;
          if (r.right <= W * 0.25 || r.left >= W * 0.75 || r.bottom <= H * 0.25 || r.top >= H * 0.75) continue;
          if (peersOf(n).length >= 2) return n;
        }
      }
    }
    return null;
  }
  function pathOf(el) {
    var parts = [];
    for (var n = el; n && n !== document.documentElement; n = n.parentElement) { var i = 0, s = n; while ((s = s.previousElementSibling)) i++; parts.push(n.tagName + i); }
    return parts.reverse().join('/');
  }
  function clean(t) { return (t || '').replace(/[ \t\r\f ]+/g, ' ').replace(/ ?\n ?/g, '\n').replace(/\n{2,}/g, '\n').trim(); }
  B.ready = function () {
    var jobs = [];
    try { if (document.fonts && document.fonts.ready) jobs.push(document.fonts.ready); } catch (e) {}
    try { [].forEach.call(document.images, function (im) { if (im.decode && im.currentSrc) jobs.push(im.decode().catch(function () {})); }); } catch (e) {}
    return Promise.all(jobs).then(function () { return '1'; }, function () { return '0'; });
  };
  B.tune = function () {
    var key = 0;
    try { if (window.Reveal && window.Reveal.configure) { window.Reveal.configure({ controls: false, autoSlide: 0, autoPlayMedia: false }); key = 1; } } catch (e) {}
    var unloaded = 0;
    try { [].forEach.call(document.querySelectorAll('link[rel~=stylesheet][href^=http]'), function (l) { if (!l.sheet) unloaded++; }); } catch (e) {}
    return JSON.stringify({ looks: document.querySelectorAll('link[rel~=stylesheet][href^=http], script[src^=http]').length, unloaded: unloaded, key: key, title: document.title || '' });
  };
  B.finish = function () {
    var n = 0;
    try {
      document.getAnimations().forEach(function (a) {
        try {
          var t = a.effect && a.effect.getComputedTiming ? a.effect.getComputedTiming() : null;
          if (!t || !isFinite(t.endTime)) return;
          if (a.playState === 'finished' || a.playState === 'idle') return;
          a.finish(); n++;
        } catch (e) {}
      });
    } catch (e) {}
    try {
      [].forEach.call(document.querySelectorAll('svg'), function (s) {
        if (s.ownerSVGElement || !s.setCurrentTime || !s.querySelector('animate, animateTransform, animateMotion, set')) return;
        if (!s.__bkJumped) { s.__bkJumped = 1; s.setCurrentTime(s.getCurrentTime() + 60); }
      });
    } catch (e) {}
    return String(n);
  };
  B.blur = function () { try { var a = document.activeElement; if (a && a !== document.body && a.blur) a.blur(); } catch (e) {} return ''; };
  B.probe = function () {
    dims();
    var el = current();
    var skip = new Set();
    try {
      document.getAnimations().forEach(function (a) {
        var t = a.effect && a.effect.getComputedTiming ? a.effect.getComputedTiming() : null;
        if (t && !isFinite(t.endTime) && a.effect.target) skip.add(a.effect.target);
      });
    } catch (e) {}
    var hs = 2166136261, hg = 2166136261, n = 0;
    (function walk(p) {
      for (var c = p.firstElementChild; c && n < 8000; c = c.nextElementSibling) {
        var tag = c.tagName;
        if (tag === 'SCRIPT' || tag === 'STYLE' || tag === 'LINK' || tag === 'META' || tag === 'TEMPLATE' || tag === 'NOSCRIPT' || skip.has(c)) continue;
        n++;
        var cs = getComputedStyle(c);
        if (cs.display === 'none') { hs = fnv(hs, tag + '#'); continue; }
        var a = '', at = c.attributes;
        for (var i = 0; i < at.length; i++) { var v = at[i].value; a += at[i].name + '=' + (v.length > 160 ? v.length : v) + ';'; }
        var own = '';
        for (var t = c.firstChild; t; t = t.nextSibling) if (t.nodeType === 3) own += t.nodeValue;
        hs = fnv(hs, tag + '|' + a + '|' + cs.visibility + '|' + Math.round(parseFloat(cs.opacity) * 10) + '|' + own.replace(/\s+/g, ' '));
        var r = c.getBoundingClientRect();
        hg = fnv(hg, (r.left >> 1) + ',' + (r.top >> 1) + ',' + (r.width >> 1) + ',' + (r.height >> 1));
        walk(c);
      }
    })(document.body);
    var ps = el ? peersOf(el) : [];
    return JSON.stringify({ id: el ? pathOf(el) : '', total: ps.length, index: ps.indexOf(el), s: String(hs), g: String(hg), hash: location.hash || '', sx: Math.round(window.scrollX), sy: Math.round(window.scrollY) });
  };
  // 지금 장의 내용이 든 요소. 장을 가리는 요소(current)가 내용을 담고 있으면 그것,
  // 배경 층처럼 내용이 없는 것이면 화면 맨 위에 보이는 것에서 가장 가까운 장 모양 요소(section·article·slide·page·step).
  function content() {
    dims();
    var el = current(), tops = [];
    var pts = [[0.5, 0.5], [0.5, 0.3], [0.5, 0.7], [0.3, 0.5], [0.7, 0.5], [0.3, 0.3], [0.7, 0.7]];
    for (var k = 0; k < pts.length; k++) {
      var els = document.elementsFromPoint(W * pts[k][0], H * pts[k][1]);
      for (var i = 0; i < els.length; i++) {
        if (els[i] === document.documentElement || els[i] === document.body || !shown(els[i])) continue;
        if (tops.indexOf(els[i]) < 0) tops.push(els[i]);
        break;
      }
    }
    // 글이 든 것이어야 내용이다(배경 층도 제 속의 빈 요소가 맨 위에 보일 수 있다)
    function worded(x) { return clean(x.innerText).length > 0; }
    if (el && worded(el)) for (var a = 0; a < tops.length; a++) if (el.contains(tops[a])) return el;
    for (var b = 0; b < tops.length; b++) {
      var n = tops[b].closest('section, article, .slide, .page, .step');
      if (n && n !== document.body && worded(n)) return n;
    }
    return el;
  }
  B.info = function () {
    var el = content(), notes = [];
    var bg = '';
    try {
      var c = getComputedStyle(document.body).backgroundColor, m = /rgba?\((\d+),\s*(\d+),\s*(\d+)(?:,\s*([\d.]+))?/.exec(c);
      if (!m || m[4] === '0') { c = getComputedStyle(document.documentElement).backgroundColor; m = /rgba?\((\d+),\s*(\d+),\s*(\d+)(?:,\s*([\d.]+))?/.exec(c); }
      if (m && m[4] !== '0') bg = [m[1], m[2], m[3]].map(function (v) { return ('0' + (+v).toString(16)).slice(-2); }).join('').toUpperCase();
    } catch (e) {}
    if (el) {
      [].forEach.call(el.querySelectorAll('aside.notes, .notes, .speaker-notes, .presenter-notes, .speakernotes'), function (n) {
        if (n.tagName !== 'ASIDE' && n.getClientRects().length) return;
        // 위아래로 이어진 장 묶음에서는 안쪽 다른 장의 노트를 빼고 이 장의 것만
        var owner = n.parentElement && n.parentElement.closest('section, article, .slide, .page, .step');
        if (owner && owner !== el && el.contains(owner)) return;
        var t = clean(n.textContent);
        if (t) notes.push(t);
      });
      if (!notes.length && el.getAttribute('data-notes')) notes.push(clean(el.getAttribute('data-notes')));
    }
    var root = el || document.body;
    var h = root.querySelector('h1, h2, h3');
    return JSON.stringify({ notes: notes.join('\n').slice(0, 6000), title: clean(h ? h.innerText || h.textContent : '').replace(/\n/g, ' ').slice(0, 200), text: clean(root.innerText).slice(0, 3000), bg: bg });
  };
  B.clickable = function () {
    dims();
    var el = document.elementFromPoint(W / 2, H / 2);
    return el && !el.closest('a, button, input, textarea, select, video, audio, summary, label, [contenteditable]') ? '1' : '0';
  };
  // ── 스크롤로 넘기는 쪽 ──
  // min: 안쪽 칸이 화면의 이만큼은 차지해야 '쪽을 스크롤하는 칸'으로 본다(찍을 때는 0.8, 인쇄하듯 PDF로 만들 때는 좁은 너비에서도 찾도록 낮춘다)
  B.scroll = function (min) {
    dims();
    min = min || 0.8;
    var se = document.scrollingElement || document.documentElement;
    function no(v) { return v === 'hidden' || v === 'clip'; }
    function axisOf(el, doc) {
      var vh = doc ? H : el.clientHeight, vw = doc ? W : el.clientWidth;
      var y = el.scrollHeight > vh * 1.25 + 40, x = el.scrollWidth > vw * 1.25 + 40;
      if (!y && !x) return '';
      var cs = getComputedStyle(el);
      if (doc) {
        var cb = document.body ? getComputedStyle(document.body) : cs;
        if (no(cs.overflowY) || no(cb.overflowY)) y = false;
        if (no(cs.overflowX) || no(cb.overflowX)) x = false;
      } else {
        if (cs.overflowY !== 'auto' && cs.overflowY !== 'scroll') y = false;
        if (cs.overflowX !== 'auto' && cs.overflowX !== 'scroll') x = false;
        var r = el.getBoundingClientRect();
        if (r.width < W * min || r.height < H * min) return '';
      }
      return y ? 'y' : x ? 'x' : '';
    }
    var target = se, ax = axisOf(se, true);
    if (!ax && document.body) {
      var all = document.body.getElementsByTagName('*');
      for (var i = 0; i < all.length && i < 4000; i++) {
        var e = all[i];
        if (e.scrollHeight <= e.clientHeight * 1.25 + 40 && e.scrollWidth <= e.clientWidth * 1.25 + 40) continue;
        var a2 = axisOf(e, false);
        if (a2) { target = e; ax = a2; break; }
      }
    }
    B._sc = ax ? target : null; B._ax = ax; B._boxes = null;
    if (!ax) return JSON.stringify({ axis: '' });
    var doc = target === se;
    var view = ax === 'y' ? (doc ? H : target.clientHeight) : (doc ? W : target.clientWidth);
    var cross = ax === 'y' ? (doc ? W : target.clientWidth) : (doc ? H : target.clientHeight);
    var total = ax === 'y' ? target.scrollHeight : target.scrollWidth;
    var tr = doc ? { left: 0, top: 0 } : target.getBoundingClientRect();
    var pos0 = ax === 'y' ? (doc ? window.scrollY : target.scrollTop) : (doc ? window.scrollX : target.scrollLeft);
    var frame = doc ? { x: 0, y: 0, w: W, h: H } : { x: tr.left + target.clientLeft, y: tr.top + target.clientTop, w: target.clientWidth, h: target.clientHeight };
    var groups = [], seen = 0;
    (function find(p, depth) {
      if (depth > 5 || seen > 3000) return;
      var list = [];
      for (var c = p.firstElementChild; c; c = c.nextElementSibling) {
        seen++;
        var cs = getComputedStyle(c);
        if (cs.display === 'none' || cs.position === 'fixed') continue;
        var r = c.getBoundingClientRect();
        var main = ax === 'y' ? r.height : r.width, other = ax === 'y' ? r.width : r.height;
        if (main >= view * 0.6 && other >= cross * 0.6) list.push({ a: (ax === 'y' ? r.top - tr.top : r.left - tr.left) + pos0, len: main });
      }
      if (list.length >= 2) groups.push(list);
      else for (var c2 = p.firstElementChild; c2; c2 = c2.nextElementSibling) find(c2, depth + 1);
    })(doc ? document.body : target, 0);
    var secs = null, cover = 0;
    groups.forEach(function (g) { var s = 0; g.forEach(function (x) { s += x.len; }); if (s > cover) { cover = s; secs = g; } });
    var stops = [], maxPos = Math.max(0, total - view), one = 0, many = 0, fit = 0;
    if (secs && cover >= total * 0.6) {
      secs.forEach(function (x) {
        var parts = x.len > view * 1.3 ? Math.ceil(x.len / view - 0.15) : 1;
        if (parts === 1) one++; else many++;
        if (Math.abs(x.len - view) <= view * 0.08) fit++;
        for (var k = 0; k < parts; k++) {
          var p = x.a + k * view;
          if (k > 0 && k === parts - 1) p = x.a + x.len - view;
          var at = Math.max(0, Math.min(maxPos, Math.round(p)));
          stops.push({ pos: at, off: Math.max(0, Math.round(p) - at), len: Math.round(Math.min(view, x.len)) });
        }
      });
    }
    return JSON.stringify({ axis: ax, view: view, total: total, frame: frame, sections: stops, one: one, many: many, fit: fit });
  };
  function boxes() {
    var out = [], sc = B._sc, se = document.scrollingElement || document.documentElement, doc = sc === se;
    var off = doc ? window.scrollY : sc.scrollTop - sc.getBoundingClientRect().top - sc.clientTop;
    var root = doc ? document.body : sc;
    var tw = document.createTreeWalker(root, NodeFilter.SHOW_TEXT), n, range = document.createRange(), count = 0;
    while ((n = tw.nextNode()) && count < 20000) {
      if (!n.nodeValue.trim()) continue;
      range.selectNodeContents(n);
      var rs = range.getClientRects();
      for (var i = 0; i < rs.length; i++) { if (rs[i].height > 0 && rs[i].width > 0) { out.push([rs[i].top + off, rs[i].bottom + off]); count++; } }
    }
    // 그림·표의 줄, 그리고 속에 다른 요소가 없는 덩어리(문단·색 칸·구분선)도 가로지르지 않는다
    var all = root.querySelectorAll('*');
    for (var k = 0; k < all.length && k < 20000; k++) {
      var e = all[k];
      if (e.firstElementChild && !/^(IMG|SVG|CANVAS|VIDEO|IFRAME|TR|PRE|FIGURE|BUTTON|INPUT|SELECT|TEXTAREA)$/i.test(e.tagName)) continue;
      var r = e.getBoundingClientRect();
      if (r.height > 0 && r.width > 0) out.push([r.top + off, r.bottom + off]);
    }
    return out;
  }
  // from에서 시작한 화면을 want 근처에서 끊되, 글줄·그림을 가로지르지 않는 자리를 찾는다
  B.cut = function (from, want) {
    var bx = B._boxes || (B._boxes = boxes()), cut = want, span = want - from;
    for (var guard = 0; guard < 40; guard++) {
      var moved = false;
      for (var i = 0; i < bx.length; i++) {
        var b = bx[i];
        if (b[0] < cut - 0.5 && b[1] > cut + 0.5 && b[1] - b[0] < span * 0.8) { cut = b[0]; moved = true; }
      }
      if (!moved) break;
    }
    return String(cut - from >= span * 0.5 ? Math.floor(cut) : want);
  };
  // ── 보통 문서(인쇄하듯 PDF로) ──
  // 내용이 놓인 가로 범위, 가로 넘침, 화면 너비에 따라 모양을 바꾸는 규칙(@media … width)과 인쇄용 규칙(@media print · @page)이 있는지.
  B.doc = function () {
    dims();
    var L = W, R = 0, n = 0, all = document.body ? document.body.getElementsByTagName('*') : [];
    for (var i = 0; i < all.length && i < 20000; i++) {
      var e = all[i], tag = e.tagName;
      if (tag === 'SCRIPT' || tag === 'STYLE' || tag === 'LINK' || tag === 'META' || tag === 'BR' || tag === 'HR') continue;
      var leaf = !e.firstElementChild || /^(IMG|svg|SVG|CANVAS|VIDEO|TABLE|PRE|INPUT|BUTTON|SELECT|TEXTAREA)$/.test(tag);
      if (!leaf) {
        var own = false;
        for (var t = e.firstChild; t; t = t.nextSibling) if (t.nodeType === 3 && t.nodeValue.trim()) { own = true; break; }
        if (!own) continue;
      }
      var r = e.getBoundingClientRect();
      if (r.width <= 0 || r.height <= 0 || !shown(e)) continue;
      if (getComputedStyle(e).position === 'fixed') continue;
      n++;
      if (r.left < L) L = Math.max(0, r.left);
      if (r.right > R) R = r.right;
    }
    var se = document.scrollingElement || document.documentElement, media = 0, print = 0;
    try {
      [].forEach.call(document.styleSheets, function (s) {
        try { if (s.media && /print/i.test(s.media.mediaText || '')) print++; } catch (e) {}
        var rules;
        try { rules = s.cssRules; } catch (e) { media++; return; }
        (function scan(rs, depth) {
          for (var i = 0; rs && i < rs.length && i < 5000; i++) {
            var r = rs[i];
            if (r.type === 4) {
              var m = (r.conditionText || (r.media && r.media.mediaText) || '').toLowerCase();
              if (m.indexOf('print') >= 0) print++;
              if (m.indexOf('width') >= 0) media++;
            } else if (r.type === 6) print++;
            if (r.type !== 1 && r.cssRules && depth < 3) scan(r.cssRules, depth + 1);
          }
        })(rules, 0);
      });
    } catch (e) {}
    if (n === 0) { L = 0; R = W; }
    return JSON.stringify({ left: Math.round(L), right: Math.round(R), n: n, sw: se.scrollWidth, sh: se.scrollHeight, w: W, h: H, media: media, print: print });
  };
  // 인쇄하기 전에: 화면에 붙어 다니는 것(머리띠·떠 있는 단추)이 쪽마다 되풀이되지 않게 제자리에 한 번만 두고,
  // 문서가 아니라 안쪽 칸이 스크롤되는 쪽은 그 칸을 펼쳐 내용이 한 쪽에서 잘리지 않게 한다.
  // 화면을 다 덮는 것(바탕 그림)은 그대로 둔다(쪽마다 깔려야 한다).
  B.flat = function () {
    dims();
    var n = 0, all = document.body ? document.body.getElementsByTagName('*') : [];
    for (var i = 0; i < all.length && i < 30000; i++) {
      var e = all[i], p = getComputedStyle(e).position;
      if (p === 'sticky') { e.style.setProperty('position', 'static', 'important'); n++; }
      else if (p === 'fixed') {
        var r = e.getBoundingClientRect();
        if (r.width >= W * 0.8 && r.height >= H * 0.8) continue;
        e.style.setProperty('position', 'absolute', 'important'); n++;
      }
    }
    // 카드·그림·표의 줄·제목이 쪽 사이에서 둘로 갈리지 않게 한다(반 쪽보다 큰 것은 어쩔 수 없이 나뉜다).
    for (var k = 0; k < all.length && k < 30000; k++) {
      var b = all[k], tag = b.tagName;
      if (/^(IMG|svg|CANVAS|VIDEO|FIGURE|TR|PRE|BLOCKQUOTE|LI|H1|H2|H3|H4|H5|H6)$/.test(tag)) {
        b.style.setProperty('break-inside', 'avoid', 'important');
        if (tag.charAt(0) === 'H' && tag.length === 2) b.style.setProperty('break-after', 'avoid', 'important');
        continue;
      }
      var cs = getComputedStyle(b);
      if (cs.display === 'inline' || cs.display === 'contents' || cs.display === 'none') continue;
      var boxed = parseFloat(cs.borderTopWidth) > 0 || cs.boxShadow !== 'none' || !/rgba?\(0, 0, 0, 0\)|transparent/.test(cs.backgroundColor);
      if (!boxed) continue;
      var hh = b.getBoundingClientRect().height;
      if (hh >= 24 && hh <= 520) b.style.setProperty('break-inside', 'avoid', 'important');
    }
    var se = document.scrollingElement || document.documentElement, sc = B._sc, body = document.body;
    // 문서 대신 body가 스크롤되는 쪽(html·body 높이를 화면에 묶고 body에 overflow:auto)
    if ((!sc || sc === se) && body && body.scrollHeight > body.clientHeight + 40 && /auto|scroll/.test(getComputedStyle(body).overflowY)) sc = body;
    if (sc && sc !== se && (B._ax === 'y' || sc === body)) {
      for (var x = sc; x && x.style; x = x.parentElement) {
        x.style.setProperty('height', 'auto', 'important');
        x.style.setProperty('max-height', 'none', 'important');
        x.style.setProperty('overflow', 'visible', 'important');
        n++;
      }
    }
    return String(n);
  };
  // 문서 바탕색이 종이 여백까지 깔리게 한다(어두운 문서 둘레에 흰 테가 생기지 않게). 넣은 색을 돌려준다(흰 바탕·바탕 그림이면 빈 글).
  B.paper = function () {
    function col(el) {
      var m = /rgba?\((\d+),\s*(\d+),\s*(\d+)(?:,\s*([\d.]+))?/.exec(getComputedStyle(el).backgroundColor);
      return m && m[4] !== '0' ? 'rgb(' + m[1] + ',' + m[2] + ',' + m[3] + ')' : '';
    }
    var c = col(document.documentElement) || (document.body ? col(document.body) : '');
    if (!c || c === 'rgb(255,255,255)') return '';
    var css = '@page{background-color:' + c + '}';
    try {
      var sh = new CSSStyleSheet();
      sh.replaceSync(css);
      document.adoptedStyleSheets = [].concat([].slice.call(document.adoptedStyleSheets || []), [sh]);
    } catch (e) {
      var st = document.createElement('style');
      st.textContent = css;
      (document.head || document.documentElement).appendChild(st);
    }
    return c;
  };
  B.to = function (pos) {
    var sc = B._sc, se = document.scrollingElement || document.documentElement;
    if (!sc) return '0';
    if (sc === se) { if (B._ax === 'y') window.scrollTo(0, pos); else window.scrollTo(pos, 0); }
    else if (B._ax === 'y') sc.scrollTop = pos; else sc.scrollLeft = pos;
    return String(Math.round(B._ax === 'y' ? (sc === se ? window.scrollY : sc.scrollTop) : (sc === se ? window.scrollX : sc.scrollLeft)));
  };
})();";

        /// 마지막으로 찍은 파일에서 한 일의 수와 걸린 시간(시험에서 본다)
        internal static int StatAdvances, StatProbes, StatShots, StatPresses;
        /// 마지막 HTML → PDF에서 단계마다 걸린 시간(시험에서 본다)
        internal static string StatPdf = "";
        internal static long StatAdvanceMs, StatProbeMs, StatShotMs;

        internal static string Stats
        {
            get { return "누름 " + StatPresses + " · 빨리 감기 " + StatAdvances + "번 " + StatAdvanceMs + "ms · 살피기 " + StatProbes + "번 " + StatProbeMs + "ms · 찍기 " + StatShots + "번 " + StatShotMs + "ms"; }
        }

        static void ResetStats()
        {
            StatAdvances = StatProbes = StatShots = StatPresses = 0;
            StatAdvanceMs = StatProbeMs = StatShotMs = 0;
        }

        sealed class Probe
        {
            public string Id = "", Hash = "", S = "", G = "";
            public int Total, Index = -1, Sx, Sy;

            /// 어느 장인지 가리는 이름. 장 자리를 알 수 있으면 그것, 아니면 주소의 # 뒤, 둘 다 없으면 빈 글.
            public string Ident
            {
                get { return Id.Length > 0 ? Id : Hash.Length > 0 ? "#" + Hash : ""; }
            }
        }

        sealed class Stable
        {
            public Probe At;
            /// 가만히 두어도 바뀌는 것(스스로 움직이는 장식·시계). 이런 것은 '눌러서 바뀌었는지'를 가릴 때 믿지 않는다.
            public bool NoisyS, NoisyG;
        }

        static bool Advance(WebShot web, int virtualMs, int realMs)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            bool ok = web.Advance(virtualMs, realMs);
            StatAdvances++;
            StatAdvanceMs += clock.ElapsedMilliseconds;
            return ok;
        }

        static byte[] Snap(WebShot web, bool fast)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            byte[] png = web.Screenshot(fast);
            StatShots++;
            StatShotMs += clock.ElapsedMilliseconds;
            return png;
        }

        static byte[] Snap(WebShot web, double x, double y, double w, double h, bool fast)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            byte[] png = web.Screenshot(x, y, w, h, fast);
            StatShots++;
            StatShotMs += clock.ElapsedMilliseconds;
            return png;
        }

        static Probe ReadProbe(WebShot web)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var d = Json.Parse(web.Eval("__bk.probe()", 20000) ?? "{}") ?? new Dictionary<string, object>();
            StatProbes++;
            StatProbeMs += clock.ElapsedMilliseconds;
            return new Probe
            {
                Id = Json.S(d, "id") ?? "",
                Hash = Json.S(d, "hash") ?? "",
                S = Json.S(d, "s") ?? "",
                G = Json.S(d, "g") ?? "",
                Total = Json.I(d, "total"),
                Index = Json.I(d, "index"),
                Sx = Json.I(d, "sx"),
                Sy = Json.I(d, "sy")
            };
        }

        static void Finish(WebShot web)
        {
            // 끝이 있는 모션을 끝 장면으로 보내고, 그 끝에 이어 시작하는 것(차례로 등장)이 있으면 몇 번 더 한다.
            for (int i = 0; i < 4; i++)
            {
                string n = web.Eval("__bk.finish()", 8000);
                Advance(web, 120, 4000);
                if (n == "0" || n == null) break;
            }
        }

        /// 시간을 빨리 감아 화면이 더 바뀌지 않을 때까지 간다. first는 처음 감을 양(ms).
        static Stable Settle(WebShot web, int first)
        {
            Advance(web, first, 8000);
            Finish(web);
            var p = ReadProbe(web);
            bool lastS = false, lastG = false;
            // 한 글자씩 찍히는 글처럼 오래 걸리는 모션도 끝까지 가게 넉넉히(모두 18초쯤) 감는다. 진짜 시간으로는 한 번에 몇 ms다.
            // 그래도 계속 바뀌면 스스로 움직이는 화면(시계·떠다니는 장식)으로 본다.
            for (int i = 0; i < 24; i++)
            {
                Advance(web, 700, 5000);
                web.Eval("__bk.finish()", 8000);
                var q = ReadProbe(web);
                lastS = q.S != p.S;
                lastG = q.G != p.G;
                p = q;
                if (!lastS && !lastG) break;
            }
            return new Stable { At = p, NoisyS = lastS, NoisyG = lastG };
        }

        /// 누른 뒤에 화면이 바뀌었는지. 스스로 바뀌는 것(noisy)은 빼고 본다. 둘 다 못 믿으면 null(모름).
        static bool? Changed(Probe a, Stable before, Stable after)
        {
            var b = after.At;
            if (a.Ident != b.Ident || a.Hash != b.Hash || a.Sx != b.Sx || a.Sy != b.Sy) return true;
            bool noisyS = before.NoisyS || after.NoisyS, noisyG = before.NoisyG || after.NoisyG;
            if (!noisyS && a.S != b.S) return true;
            if (!noisyG && a.G != b.G) return true;
            if (noisyS && noisyG) return null;
            return false;
        }

        static readonly string[][] NextKeys =
        {
            new[] { "ArrowRight", "ArrowRight", "39", null },
            new[] { " ", "Space", "32", " " },
            new[] { "PageDown", "PageDown", "34", null },
            new[] { "ArrowDown", "ArrowDown", "40", null },
            new[] { "Enter", "Enter", "13", "\r" }
        };

        static void Press(WebShot web, int key)
        {
            web.Eval("__bk.blur()", 5000);
            if (key < 0)
            {
                var size = Json.Parse(web.Eval("JSON.stringify({w: innerWidth, h: innerHeight})", 5000));
                web.Click(Json.I(size, "w") / 2.0, Json.I(size, "h") / 2.0);
                return;
            }
            StatPresses++;
            var k = NextKeys[key];
            web.Key(k[0], k[1], int.Parse(k[2], CultureInfo.InvariantCulture), k[3]);
        }

        // ── 그림 담기 ──

        /// 브라우저가 빨리 만든 PNG를 다시 눌러 담는다. 사진처럼 PNG로는 너무 큰 장은 JPEG으로 담는다.
        static void Encode(WebSlide s, byte[] fastPng)
        {
            var frame = Imaging.Decoder(fastPng).Frames[0];
            s.W = frame.PixelWidth;
            s.H = frame.PixelHeight;
            byte[] png = Imaging.Encode(frame, "png", 0);
            if (png.Length > 1500 * 1024)
            {
                byte[] jpg = Imaging.Jpeg(frame, 90);
                if (jpg.Length < png.Length * 0.6)
                {
                    s.Image = jpg;
                    s.ImageType = "jpeg";
                    return;
                }
            }
            s.Image = png;
            s.ImageType = "png";
        }

        /// 쪽에서 읽은 글을 문서에 넣기 좋게: 길이를 맞춰 자르다 반만 남은 글자(짝 잃은 대리 문자)를 뺀다. 그런 글자가 든 PPT는 '복구'를 묻는다.
        internal static string Tidy(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsHighSurrogate(c))
                {
                    if (i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) sb.Append(c).Append(s[++i]);
                    continue;
                }
                if (char.IsLowSurrogate(c)) continue;
                sb.Append(c);
            }
            return sb.ToString();
        }

        static readonly SemaphoreSlim PackGate = new SemaphoreSlim(2);
        static int packing;

        /// 이 장을 결과에 넣고, 그림을 뒤에서 다시 눌러 담는다(그동안 다음 장으로 넘어간다).
        /// 한꺼번에 둘까지만 눌러 메모리를 아낀다(4K 그림 한 장을 펼치면 33MB쯤). 밀린 것이 여섯 장을 넘으면 따라올 때까지 기다린다.
        static void Keep(WebCapture cap, WebSlide s)
        {
            cap.Slides.Add(s);
            byte[] raw = s.Raw;
            s.Raw = null;
            while (Volatile.Read(ref packing) >= 6) Thread.Sleep(20);
            Interlocked.Increment(ref packing);
            s.Packing = Task.Factory.StartNew(delegate
            {
                PackGate.Wait();
                try { Encode(s, raw); }
                finally
                {
                    PackGate.Release();
                    Interlocked.Decrement(ref packing);
                }
            });
        }

        static WebSlide Shoot(WebShot web, byte[] fastPng, bool withInfo)
        {
            var s = new WebSlide();
            if (withInfo)
            {
                var d = Json.Parse(web.Eval("__bk.info()", 15000) ?? "{}");
                s.Notes = Tidy(Json.S(d, "notes"));
                s.Title = Tidy(Json.S(d, "title"));
                s.Text = Tidy(Json.S(d, "text"));
            }
            // 다시 눌러 담기는 이 장을 남기기로 했을 때 한다(Keep). 한 장 안에서 다시 찍으면 앞의 것은 버린다.
            s.Raw = fastPng;
            return s;
        }

        static void WaitEncoded(Job job, WebCapture cap)
        {
            foreach (var s in cap.Slides)
            {
                job.Check();
                if (s.Packing == null) continue;
                try { s.Packing.Wait(); }
                catch (AggregateException ex)
                {
                    Log.Write("찍은 화면 담기 실패: " + ex.InnerException.GetType().Name);
                    throw new UserFacingException("찍은 화면을 그림으로 담지 못했어요. 메모리가 모자랄 수 있어요.");
                }
                s.Packing = null;
            }
        }

        // ── 쪽 열기 ──

        sealed class Opened
        {
            public string Axis = "";
            public Dictionary<string, object> Scroll;
            public int ViewW, ViewH;
            public string Background = "FFFFFF";
            /// 먼저 눌러 볼 키(NextKeys의 번호). 도구에 따라 →가 일부 장을 건너뛴다.
            public int FirstKey;
        }

        /// 4:3으로 만든 슬라이드인지 파일 글에서 본다(그러면 화면도 4:3으로 찍는다).
        static bool FourThree(string file)
        {
            return Scan(file).FourThree;
        }

        static WebShot Browser(Job job)
        {
            return job.Use(() => WebShot.Open(job));
        }

        static Opened Open(Job job, WebShot web, string file)
        {
            Util.EnsureReadable(file);
            ResetStats();
            var o = new Opened { ViewW = FourThree(file) ? 1440 : 1920, ViewH = 1080 };
            if (!web.Prepared)
            {
                web.AddStartScript(Helper);
                web.Prepared = true;
            }
            web.SetViewport(o.ViewW, o.ViewH, Scale);
            job.Report(Util.ShortName(file) + " 여는 중", -1);
            web.Navigate(new Uri(Path.GetFullPath(file)).AbsoluteUri, 1500, 45000);
            job.Check();
            try { web.Eval("__bk.ready()", 12000); }
            catch (TimeoutException) { Log.Write("글꼴·그림 기다리기 시간 초과"); }
            var tune = Json.Parse(web.Eval("__bk.tune()", 8000) ?? "{}");
            // 인터넷에서 가져오는 꾸밈(스타일·스크립트) 가운데 못 받은 것: 실패했다고 알려 온 것 + 기다리다 그만둔 스타일
            o.FirstKey = Math.Max(0, Math.Min(NextKeys.Length - 1, Json.I(tune, "key")));
            int looks = Json.I(tune, "looks"), missing = web.FailedLooks + (web.Stuck ? Json.I(tune, "unloaded") : 0);
            if (missing > 0)
            {
                // 하나도 못 받았으면 글자만 늘어선 화면이 된다. 그대로 바꾸지 않고 알린다.
                if (looks > 0 && missing >= looks)
                    throw new WebLooksException("이 HTML은 인터넷에서 꾸밈 파일을 가져오는데, 가져오지 못했어요. 인터넷 연결을 확인하고 다시 해 주세요.");
                job.Note(Util.ShortName(file) + ": 인터넷에서 가져오는 꾸밈 파일 " + missing + "개를 받지 못했어요. 모양이 원래와 다를 수 있어요.");
            }
            Settle(web, 2500);
            var info = Json.Parse(web.Eval("__bk.info()", 15000) ?? "{}");
            string bg = Json.S(info, "bg");
            if (!string.IsNullOrEmpty(bg) && bg.Length == 6) o.Background = bg;
            o.Scroll = Json.Parse(web.Eval("__bk.scroll()", 20000) ?? "{}") ?? new Dictionary<string, object>();
            o.Axis = Json.S(o.Scroll, "axis") ?? "";
            return o;
        }

        // ── 찍기 ──

        /// HTML 한 파일을 화면 그대로 찍는다. 슬라이드면 장마다, 스크롤하는 쪽이면 화면만큼씩.
        public static WebCapture Capture(Job job, string file)
        {
            var web = Browser(job);
            try
            {
                var o = Open(job, web, file);
                var cap = new WebCapture { ViewW = o.ViewW, ViewH = o.ViewH, Background = o.Background };
                var sections = Json.A(o.Scroll, "sections");
                if (o.Axis.Length > 0 && sections != null && sections.Length >= 2) Sections(job, web, file, o, cap, sections);
                else if (o.Axis == "y") Pages(job, web, file, o, cap);
                else Walk(job, web, file, cap, o.FirstKey);
                WaitEncoded(job, cap);
                if (cap.Slides.Count == 0) throw new UserFacingException("찍을 화면이 없는 HTML이에요.");
                if (cap.Truncated) job.Note(Util.ShortName(file) + ": 너무 길어서 " + cap.Slides.Count + "장까지만 담았어요.");
                return cap;
            }
            catch (WebShotException ex)
            {
                Log.Write("HTML 찍기 실패: " + ex.Message);
                job.ReleaseResources();
                throw new UserFacingException("브라우저가 이 HTML을 그리다가 멈췄어요. 다시 해 보세요.");
            }
            catch (TimeoutException ex)
            {
                Log.Write("HTML 찍기 시간 초과: " + ex.Message);
                job.ReleaseResources();
                throw new UserFacingException("이 HTML은 화면을 그리는 데 너무 오래 걸려 바꾸지 못했어요.");
            }
        }

        /// 키로 넘기는 슬라이드: →(안 되면 스페이스·PageDown·↓·Enter, 그래도 안 되면 클릭)로 한 걸음씩 가며 찍는다.
        static void Walk(Job job, WebShot web, string file, WebCapture cap, int firstKey)
        {
            var started = DateTime.UtcNow;
            var seen = new HashSet<string>();
            var now = Settle(web, 300);
            var cur = Shoot(web, Snap(web, true), true);
            string ident = now.At.Ident;
            if (ident.Length > 0) seen.Add(ident);
            else if (!now.NoisyS && !now.NoisyG) seen.Add(StateOf(now.At));
            int key = int.MinValue, presses = 0, idle = 0, blind = 0;
            Action<Probe> report = delegate (Probe p)
            {
                int n = cap.Slides.Count + 1;
                if (p.Total > 1 && p.Index >= 0) job.Report(Util.ShortName(file) + " · " + (p.Index + 1) + "/" + p.Total + "장 찍는 중", (double)p.Index / p.Total);
                else job.Report(Util.ShortName(file) + " · " + n + "장째 찍는 중", -1);
            };
            report(now.At);
            while (true)
            {
                job.Check();
                if (presses >= MaxPresses || cap.Slides.Count + 1 >= MaxSlides || (DateTime.UtcNow - started).TotalMinutes > MaxMinutes)
                {
                    cap.Truncated = true;
                    break;
                }
                Stable next = null;
                bool? changed = false;
                if (key == int.MinValue)
                {
                    // 넘기는 키를 찾는다. 하나씩 눌러 보고 화면이 바뀌는 첫 키를 쓴다.
                    bool unsure = false;
                    for (int t = 0; t < NextKeys.Length && changed != true; t++)
                    {
                        // 귀띔받은 키부터, 그다음은 차례대로
                        int k = t == 0 ? firstKey : t <= firstKey ? t - 1 : t;
                        Press(web, k);
                        presses++;
                        next = Settle(web, 1500);
                        changed = Changed(now.At, now, next);
                        if (changed == true) key = k;
                        else if (changed == null) unsure = true;
                    }
                    if (changed != true && !unsure && web.Eval("__bk.clickable()", 5000) == "1")
                    {
                        Press(web, -1);
                        presses++;
                        next = Settle(web, 1500);
                        changed = Changed(now.At, now, next);
                        if (changed == true) key = -1;
                    }
                    if (changed != true)
                    {
                        // 어느 것으로도 안 바뀌면 넘길 것이 없는 한 화면짜리다.
                        if (!unsure) break;
                        // 스스로 움직이는 화면이라 바뀌었는지 알 수 없었다. →로 정하고, 장이 바뀌는지만 보며 간다.
                        key = 0;
                        changed = null;
                    }
                }
                else
                {
                    Press(web, key);
                    presses++;
                    next = Settle(web, 1500);
                    changed = Changed(now.At, now, next);
                }
                string to = next.At.Ident;
                if (to != ident)
                {
                    // 다른 장으로 넘어갔다. 앞 장은 마지막에 찍어 둔 화면(다 나온 모습)으로 남긴다.
                    if (to.Length > 0 && seen.Contains(to)) break;
                    Keep(cap, cur);
                    if (to.Length > 0) seen.Add(to);
                    ident = to;
                    cur = Shoot(web, Snap(web, true), true);
                    idle = blind = 0;
                    report(next.At);
                }
                else if (changed == true)
                {
                    if (ident.Length == 0)
                    {
                        // 장을 가릴 수 없는 슬라이드: 바뀐 화면마다 한 장으로 둔다(빠뜨리는 것보다 낫다).
                        // 앞에서 본 화면으로 돌아왔으면 한 바퀴 돈 것이다.
                        if (!next.NoisyS && !next.NoisyG && !seen.Add(StateOf(next.At))) break;
                        Keep(cap, cur);
                        report(next.At);
                    }
                    cur = Shoot(web, Snap(web, true), true);
                    idle = blind = 0;
                }
                else if (changed == null)
                {
                    // 스스로 계속 움직이는 화면이라 눌러서 바뀌었는지 알 수 없다. 다시 찍어 두고, 한참 눌러도 장이 안 바뀌면 끝으로 본다.
                    cur = Shoot(web, Snap(web, true), true);
                    if (++blind >= 15) break;
                }
                else if (++idle >= 2) break;
                now = next;
            }
            Keep(cap, cur);
            cap.Mode = cap.Slides.Count > 1 ? "slides" : "single";
        }

        static string StateOf(Probe p)
        {
            return "state|" + p.S + "|" + p.G + "|" + p.Hash + "|" + p.Sx + "," + p.Sy;
        }

        static double Num(Dictionary<string, object> d, string k)
        {
            object v = Json.Get(d, k);
            return v == null ? 0 : Convert.ToDouble(v, CultureInfo.InvariantCulture);
        }

        /// 그 자리로 스크롤하고 모션을 끝낸다. 문서 자체가 스크롤된 만큼(가로·세로)을 돌려준다.
        /// 화면의 한 곳을 찍을 때 자리는 문서 기준이라, 문서가 스크롤됐으면 그만큼 더해야 보이는 곳이 찍힌다.
        static double[] ScrollTo(WebShot web, int pos)
        {
            web.Eval("__bk.to(" + pos + ")", 8000);
            // 보이면 나타나는 것(화면에 들어올 때 시작하는 모션)이 눈치채도록 진짜 시간을 조금 준 뒤 빨리 감는다.
            Thread.Sleep(70);
            Advance(web, 1200, 6000);
            Finish(web);
            var at = (web.Eval("window.scrollX + ',' + window.scrollY", 8000) ?? "0,0").Split(',');
            double dx, dy;
            double.TryParse(at[0], NumberStyles.Float, CultureInfo.InvariantCulture, out dx);
            double.TryParse(at.Length > 1 ? at[1] : "0", NumberStyles.Float, CultureInfo.InvariantCulture, out dy);
            return new[] { dx, dy };
        }

        /// 화면만 한 덩어리가 이어진 쪽(스크롤로 넘기는 슬라이드): 덩어리마다 한 장.
        static void Sections(Job job, WebShot web, string file, Opened o, WebCapture cap, object[] stops)
        {
            var frame = Json.D(o.Scroll, "frame");
            double fx = Num(frame, "x"), fy = Num(frame, "y"), fw = Num(frame, "w"), fh = Num(frame, "h");
            bool vertical = o.Axis == "y";
            for (int i = 0; i < stops.Length; i++)
            {
                job.Check();
                if (cap.Slides.Count >= MaxSlides)
                {
                    cap.Truncated = true;
                    break;
                }
                job.Report(Util.ShortName(file) + " · " + (i + 1) + "/" + stops.Length + "장 찍는 중", (double)i / stops.Length);
                var s = Json.Obj(stops[i]);
                int pos = (int)Num(s, "pos"), off = (int)Num(s, "off"), len = (int)Num(s, "len");
                var d = ScrollTo(web, pos);
                byte[] png = vertical ? Snap(web, fx + d[0], fy + d[1] + off, fw, Math.Min(len, fh - off), true) : Snap(web, fx + d[0] + off, fy + d[1], Math.Min(len, fw - off), fh, true);
                Keep(cap, Shoot(web, png, true));
            }
            cap.Mode = "sections";
        }

        /// 길게 이어지는 문서: 화면만큼씩 끊어 찍되, 글줄·그림을 가로지르지 않게 끊는다.
        static void Pages(Job job, WebShot web, string file, Opened o, WebCapture cap)
        {
            var frame = Json.D(o.Scroll, "frame");
            double fx = Num(frame, "x"), fy = Num(frame, "y"), fw = Num(frame, "w"), fh = Num(frame, "h");
            int view = (int)Num(o.Scroll, "view"), total = (int)Num(o.Scroll, "total");
            if (view <= 0 || total <= 0) throw new UserFacingException("이 HTML의 길이를 재지 못했어요.");
            int maxPos = Math.Max(0, total - view), y = 0;
            while (y < total - 1)
            {
                job.Check();
                if (cap.Slides.Count >= MaxSlides)
                {
                    cap.Truncated = true;
                    break;
                }
                job.Report(Util.ShortName(file) + " · " + (cap.Slides.Count + 1) + "장째 찍는 중", Math.Min(0.99, (double)y / total));
                int want = Math.Min(total, y + view);
                int pos = Math.Min(maxPos, y);
                var d = ScrollTo(web, pos);
                int cut = want;
                if (want < total)
                {
                    int found;
                    if (int.TryParse(web.Eval("__bk.cut(" + y + "," + want + ")", 20000), NumberStyles.Integer, CultureInfo.InvariantCulture, out found) && found > y && found <= want) cut = found;
                }
                Keep(cap, Shoot(web, Snap(web, fx + d[0], fy + d[1] + (y - pos), fw, cut - y, true), false));
                y = cut;
            }
            cap.Mode = cap.Slides.Count > 1 ? "page" : "single";
        }

        // ── PPT ──

        /// HTML을 화면 그대로 PPT로. 장마다 그림 한 장, 발표자 노트는 노트 칸에 옮긴다.
        public static void ToPptx(Job job, string file)
        {
            var cap = Capture(job, file);
            long cx, cy;
            PptxWriter.SizeFor(cap.ViewW, cap.ViewH, out cx, out cy);
            var deck = new Deck { Cx = cx, Cy = cy, Title = Path.GetFileNameWithoutExtension(file) };
            int n = 0;
            foreach (var s in cap.Slides)
            {
                n++;
                var page = new DeckPage { Background = cap.Background, Notes = s.Notes };
                // 화면보다 짧게 찍힌 장(문서의 끝, 낮은 덩어리)은 위에 붙이고 나머지는 쪽 바탕색으로 둔다.
                double k = Math.Min((double)cx / s.W, (double)cy / s.H);
                long w = (long)Math.Round(s.W * k), h = (long)Math.Round(s.H * k);
                bool full = Math.Abs(w - cx) <= 12700 && Math.Abs(h - cy) <= 12700;
                page.Items.Add(new DeckPicture
                {
                    Data = s.Image,
                    Type = s.ImageType,
                    X = full ? 0 : (cx - w) / 2,
                    Y = 0,
                    W = full ? cx : w,
                    H = full ? cy : h,
                    Name = "화면 " + n,
                    Alt = s.Text
                });
                deck.Pages.Add(page);
            }
            Conversions.Produce(job, Util.OutputFile(file, ".pptx"), delegate (string d) { DeckWriter.Write(d, deck); });
            string name = Util.ShortName(file) + ": ";
            if (cap.Mode == "slides" || cap.Mode == "sections") job.Note(name + cap.Slides.Count + "장을 화면 그대로 그림으로 넣었어요. 모션은 다 끝난 모습이고, 글자는 고칠 수 없어요.");
            else if (cap.Mode == "page") job.Note(name + "긴 문서라 화면만큼씩 " + cap.Slides.Count + "장으로 나눠 그림으로 넣었어요. 글자는 고칠 수 없어요.");
            else job.Note(name + "넘길 장을 찾지 못해 보이는 화면 한 장만 넣었어요. 글자는 고칠 수 없어요.");
            if (cap.Slides.Any(s => s.Notes.Length > 0)) job.Note(name + "발표자 노트는 슬라이드 노트 칸에 옮겼어요.");
        }

        // ── PDF ──

        /// A4 한 쪽의 가로를 화면 점으로(96점 = 1인치)
        const int A4Px = 794;
        const double A4WIn = 8.2677, A4HIn = 11.6929;
        /// 보통 문서를 볼 때의 화면 너비(노트북 화면쯤)와, 가로로 넘치는 문서를 한 쪽에 담을 때의 한도
        const int DocWide = 1200, DocWidest = 1600;

        /// HTML을 브라우저가 그린 모습 그대로 PDF로.
        /// 슬라이드는 장마다 한 쪽(화면 크기, 모션이 다 끝난 모습), 보통 웹 문서는 인쇄하듯 A4 쪽으로 나눈다(글자는 글자로 남는다).
        /// 됐으면 null. 브라우저로 만들지 못했으면 그 까닭(부르는 쪽이 글자·표만 옮기고 이 말을 알린다).
        public static string ToPdf(Job job, string file, string dst)
        {
            const string noBrowser = "브라우저(Edge·Chrome)를 켜지 못해 화면 모양 대신 글자·표만 옮겼어요. 다시 해 보면 될 수도 있어요.";
            if (!WebShot.Available) return "이 PC에서 Edge·Chrome 같은 브라우저를 찾지 못해 화면 모양 대신 글자·표만 옮겼어요.";
            WebShot web;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try { web = Browser(job); }
            catch (UserFacingException) { return noBrowser; }
            string name = Util.ShortName(file) + ": ";
            try
            {
                long tBrowser = clock.ElapsedMilliseconds;
                var o = Open(job, web, file);
                StatPdf = "브라우저 " + tBrowser + "ms · 열기 " + (clock.ElapsedMilliseconds - tBrowser) + "ms";
                var cap = new WebCapture { ViewW = o.ViewW, ViewH = o.ViewH, Background = o.Background };
                var sections = Json.A(o.Scroll, "sections");
                bool deck = LooksLikeSlides(file);
                // 화면만 한 덩어리가 이어진 쪽: 덩어리가 거의 다 화면 높이에 맞춰져 있으면 스크롤 슬라이드, 길이가 제각각이면 구획을 나눈 보통 문서다.
                int fit = Json.I(o.Scroll, "fit"), parts = Json.I(o.Scroll, "one") + Json.I(o.Scroll, "many");
                bool screens = o.Axis.Length > 0 && sections != null && sections.Length >= 2 && (deck || (fit >= 2 && fit * 5 >= parts * 4));
                if (screens) Sections(job, web, file, o, cap, sections);
                else if (o.Axis == "y") return PrintDoc(job, web, file, dst);
                else
                {
                    // 파일 글로는 몰라도, 열어 보니 화면만 한 덩어리가 여럿 겹쳐 있으면(한 장씩 보이는 슬라이드) 넘겨 본다.
                    if (!deck && ReadProbe(web).Total < 2) return PrintDoc(job, web, file, dst);
                    Walk(job, web, file, cap, o.FirstKey);
                }
                WaitEncoded(job, cap);
                if (cap.Slides.Count == 0) return "찍을 화면이 없는 HTML이라 글자·표만 옮겼어요.";
                if (cap.Truncated) job.Note(name + "너무 길어서 " + cap.Slides.Count + "장까지만 담았어요.");
                WriteScreens(job, cap, dst);
                if (cap.Slides.Count > 1) job.Note(name + "슬라이드 " + cap.Slides.Count + "장을 화면 그대로 한 쪽씩 넣었어요. 모션은 다 끝난 모습이에요.");
                else job.Note(name + "넘길 장을 찾지 못해 보이는 화면 한 장만 넣었어요.");
                return null;
            }
            catch (WebLooksException ex)
            {
                Conversions.TryDelete(dst);
                return ex.Message + " 지금은 글자·표만 옮겼어요.";
            }
            catch (WebShotException ex)
            {
                Log.Write("HTML → PDF 실패: " + ex.Message);
                job.ReleaseResources();
                Conversions.TryDelete(dst);
                return "브라우저가 이 HTML을 그리지 못해 글자·표만 옮겼어요.";
            }
            catch (TimeoutException ex)
            {
                Log.Write("HTML → PDF 시간 초과: " + ex.Message);
                job.ReleaseResources();
                Conversions.TryDelete(dst);
                return "브라우저가 이 HTML을 그리는 데 너무 오래 걸려 글자·표만 옮겼어요.";
            }
        }

        sealed class DocShape
        {
            public int Left, Right, ScrollW, Media, Print, Count;
        }

        static DocShape Measure(WebShot web, int width)
        {
            web.SetViewport(width, 1080, 1);
            Advance(web, 400, 5000);
            var d = Json.Parse(web.Eval("__bk.doc()", 20000) ?? "{}") ?? new Dictionary<string, object>();
            return new DocShape { Left = Json.I(d, "left"), Right = Json.I(d, "right"), ScrollW = Json.I(d, "sw"), Media = Json.I(d, "media"), Print = Json.I(d, "print"), Count = Json.I(d, "n") };
        }

        /// 보통 웹 문서를 인쇄하듯 PDF로. 브라우저의 '인쇄 → PDF로 저장'과 같은 길이라 글자를 고르고 찾을 수 있다.
        /// 화면에서 보던 모양을 지키려고: 화면용 모양으로 그리고(인쇄용 모양을 따로 만든 문서는 그것을 따른다),
        /// 바탕색·바탕 그림을 넣고, 화면 너비는 문서가 놓인 너비에 맞춘다(넓은 문서는 줄여서 한 쪽 너비에 담는다).
        static string PrintDoc(Job job, WebShot web, string file, string dst)
        {
            string name = Util.ShortName(file) + ": ";
            var clock = System.Diagnostics.Stopwatch.StartNew();
            job.Report(Util.ShortName(file) + " · 쪽 나누는 중", -1);
            // 1) 볼 너비 정하기. 너비에 따라 모양을 바꾸는 문서(@media … width)는 노트북 화면 너비에서 보고,
            //    그렇지 않은 문서는 A4 너비에 그대로 들어가면 줄이지 않는다(글자가 작아지지 않게).
            var wide = Measure(web, DocWide);
            int layout;
            DocShape at;
            if (wide.Media == 0)
            {
                var narrow = Measure(web, A4Px);
                if (narrow.ScrollW <= A4Px + 2)
                {
                    layout = A4Px;
                    at = narrow;
                }
                else
                {
                    layout = Math.Max(A4Px, Math.Min(DocWidest, narrow.ScrollW));
                    at = Measure(web, layout);
                }
            }
            else if (wide.ScrollW > DocWide + 2)
            {
                layout = Math.Min(DocWidest, wide.ScrollW);
                at = Measure(web, layout);
            }
            else
            {
                // 가운데에 모아 둔 문서는 양옆 빈 곳을 덜어 내 글자를 크게 한다
                int gap = Math.Min(Math.Max(0, wide.Left), 48);
                layout = Math.Max(A4Px, Math.Min(DocWide, Math.Max(wide.Right, 1) - Math.Max(0, wide.Left) + gap * 2));
                at = layout == DocWide ? wide : Measure(web, layout);
            }
            long tWidth = clock.ElapsedMilliseconds;
            // 2) 끝까지 한 번 내려갔다 온다: 화면에 들어와야 나타나는 것·늦게 받는 그림이 다 나오게.
            var sc = Json.Parse(web.Eval("__bk.scroll(0.4)", 20000) ?? "{}") ?? new Dictionary<string, object>();
            if ((Json.S(sc, "axis") ?? "") == "y")
            {
                int view = Math.Max(200, Json.I(sc, "view")), total = Json.I(sc, "total");
                int step = Math.Max(view, (int)Math.Ceiling(total / 80.0));
                for (int y = 0, n = 0; y < total && n < 90; y += step, n++)
                {
                    job.Check();
                    ScrollTo(web, y);
                }
                ScrollTo(web, 0);
            }
            else
            {
                Advance(web, 1200, 6000);
                Finish(web);
            }
            try { web.Eval("__bk.ready()", 12000); }
            catch (TimeoutException) { Log.Write("글꼴·그림 기다리기 시간 초과(인쇄)"); }
            long tWalk = clock.ElapsedMilliseconds;
            // 3) 인쇄용 모양을 따로 만든 문서가 아니면 화면용 모양 그대로 그린다
            bool ownPrint = Scan(file).PrintCss || at.Print > 0;
            if (!ownPrint) web.SetMedia("screen");
            try
            {
                web.Eval("__bk.flat()", 20000);
                if (!ownPrint) web.Eval("__bk.paper()", 8000);
                // 글이 종이 끝에 붙는 문서(양옆 여백이 없는 문서)는 양옆에 12mm를 둔다. 위아래는 늘 10mm.
                double side = at.Left < 24 ? 0.47 : 0, edge = 0.39;
                double scale = (A4WIn - side * 2) * 96 / layout;
                job.Check();
                byte[] pdf = web.PrintPdf(A4WIn, A4HIn, edge, edge, side, side, scale, ownPrint);
                if (pdf == null || pdf.Length < 200) throw new WebShotException("empty pdf");
                File.WriteAllBytes(dst, pdf);
            }
            finally
            {
                try { if (!ownPrint && web.Alive) web.SetMedia(""); }
                catch (Exception ex) { Log.Write("화면용 모양 되돌리기 실패: " + ex.GetType().Name); }
            }
            StatPdf += " · 너비 " + layout + "(" + tWidth + "ms) · 내려가기 " + (tWalk - tWidth) + "ms · 인쇄 " + (clock.ElapsedMilliseconds - tWalk) + "ms";
            int pages = 0;
            try
            {
                using (var d = new WinPdfDoc(dst, null)) pages = d.PageCount;
            }
            catch (Exception ex) { Log.Write("인쇄한 PDF 쪽 수 읽기 실패: " + ex.GetType().Name); }
            job.Note(name + "브라우저가 그린 모양 그대로 " + (pages > 0 ? pages + "쪽으로 " : "") + "나눠 넣었어요. 글자를 고르고 찾을 수 있어요.");
            return null;
        }

        static void WriteScreens(Job job, WebCapture cap, string dst)
        {
            long cx, cy;
            PptxWriter.SizeFor(cap.ViewW, cap.ViewH, out cx, out cy);
            ImagePdf.WriteScreens(cap.Slides, cx / 12700.0, cy / 12700.0, cap.Background, dst, job);
        }
    }
}
