// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 캡처한 그림에서 글자 읽기와 개인정보 찾기. 윈도우에 든 글자 인식(Windows.Media.Ocr)과 얼굴 찾기(Windows.Media.FaceAnalysis)만 쓴다.
// 그림도 읽은 글자도 이 PC 밖으로 나가지 않는다. 새로 받는 것도 없다.
// 개인정보 찾기는 규칙으로 한다: 전화번호·주민등록번호·이메일은 모양으로, 이름은 '이름·성명' 칸과 '○○○ 학생'처럼 알아볼 단서가 있는 곳만.
// 완벽하지 않으니(글자 인식이 틀리거나 단서 없는 이름은 놓친다) 결과 창은 찾은 곳을 보통 가리기 표시로 얹어 사용자가 보고 고치게 한다.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Bakkum
{
    /// 찾은 개인정보 한 곳. Kind: phone · id · mail · name · birth · address · face
    public sealed class PrivateHit
    {
        public Rect Box;
        public string Kind;
        public string Text = "";
    }

    public static class CaptureRead
    {
        /// 이보다 긴 그림(스크롤 캡처)은 띠로 나눠 읽는다. 통째로 넣으면 엔진 최대 크기에 맞춰 줄어들어 글자가 뭉개진다.
        internal const int TallFrom = 4000, BandHeight = 2400, BandExtra = 120;

        // ── 글자 읽기 ──

        /// 그림에서 줄·낱말과 그 자리(그림 픽셀)를 읽는다. 글자 인식이 없는 PC면 UserFacingException.
        public static List<OcrLine> Lines(BitmapSource img)
        {
            using (var ocr = new WinOcr()) return Lines(img, ocr.ReadLines);
        }

        /// read: 인코딩된 그림 → 줄(시험에서는 가짜를 넣는다)
        internal static List<OcrLine> Lines(BitmapSource img, Func<byte[], List<OcrLine>> read)
        {
            int w = img.PixelWidth, h = img.PixelHeight;
            if (h <= TallFrom) return read(Imaging.Encode(img, "bmp", 0)) ?? new List<OcrLine>();
            var all = new List<OcrLine>();
            for (int top = 0; top < h; top += BandHeight)
            {
                // 띠 경계에 걸친 줄이 잘리지 않게 위아래로 조금 더 읽고, 줄 가운데가 이 띠에 든 것만 받는다
                int end = Math.Min(h, top + BandHeight);
                int y0 = Math.Max(0, top - BandExtra), y1 = Math.Min(h, end + BandExtra);
                var part = new CroppedBitmap(img, new Int32Rect(0, y0, w, y1 - y0));
                part.Freeze();
                var lines = read(Imaging.Encode(part, "bmp", 0));
                if (lines == null) continue;
                foreach (var line in lines)
                {
                    foreach (var b in line.Words) b.Y += y0;
                    Rect box = BoxOf(line);
                    double cy = box.Y + box.Height / 2;
                    if (cy < top || cy >= end) continue;
                    all.Add(line);
                }
            }
            return all;
        }

        /// 줄이 차지하는 곳(낱말을 모두 감싼 네모)
        public static Rect BoxOf(OcrLine line)
        {
            Rect r = Rect.Empty;
            foreach (var w in line.Words) r.Union(new Rect(w.X, w.Y, Math.Max(0, w.W), Math.Max(0, w.H)));
            return r;
        }

        /// 줄을 글로 잇는다. 줄 사이가 줄 높이의 0.8배보다 벌어지면 빈 줄을 넣어 문단을 나눈다.
        public static string TextOf(IList<OcrLine> lines)
        {
            var rows = new List<Tuple<Rect, string>>();
            foreach (var l in lines)
            {
                string t = (l.Text ?? "").Trim();
                if (t.Length == 0) continue;
                Rect b = BoxOf(l);
                if (b.IsEmpty) b = new Rect(0, 0, 0, 0);
                rows.Add(Tuple.Create(b, t));
            }
            if (rows.Count == 0) return "";
            double avg = rows.Average(r => Math.Max(1, r.Item1.Height));
            var sb = new StringBuilder();
            for (int i = 0; i < rows.Count; i++)
            {
                if (i > 0)
                {
                    double gap = rows[i].Item1.Top - rows[i - 1].Item1.Bottom;
                    sb.Append(gap > avg * 0.8 ? "\r\n\r\n" : "\r\n");
                }
                sb.Append(rows[i].Item2);
            }
            return sb.ToString();
        }

        /// 문단 안의 줄 바꿈을 띄어쓰기로 바꾼다(빈 줄로 나뉜 문단은 그대로 둔다). 화면 너비 때문에 꺾인 글을 붙여 넣을 때 쓴다.
        public static string JoinLines(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var paras = Regex.Split(text.Replace("\r\n", "\n").Replace('\r', '\n'), "\n[ \t]*\n+");
            var done = new List<string>();
            foreach (var p in paras)
            {
                var parts = p.Split('\n').Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();
                if (parts.Length > 0) done.Add(string.Join(" ", parts));
            }
            return string.Join("\r\n\r\n", done);
        }

        /// 글의 줄 수(빈 줄은 세지 않는다)
        public static int LineCount(string text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            return text.Split('\n').Count(s => s.Trim().Length > 0);
        }

        // ── 개인정보 찾기 ──

        static readonly Regex Mail = new Regex(@"[A-Za-z0-9._%+\-]+\s?@\s?[A-Za-z0-9\-]+(\.[A-Za-z0-9\-]+)+", RegexOptions.Compiled);
        static readonly Regex IdNumber = new Regex(@"(?<!\d)\d{6}\s?[-–—~]\s?[1-8][\d*●•xX]{6}(?!\d)", RegexOptions.Compiled);
        static readonly Regex Phone = new Regex(@"(?<![\d.\-])(01[016789]|02|0[3-6][1-5]|070|050\d?)\s?[-–—.)]\s?\d{3,4}\s?[-–—.]\s?\d{4}(?![\d\-])|(?<!\d)01[016789]\s\d{3,4}\s\d{4}(?!\d)|(?<![\d.\-])01[016789]\d{7,8}(?![\d\-])", RegexOptions.Compiled);
        static readonly Regex DateLike = new Regex(@"^[\d.\-/년월일()]+$", RegexOptions.Compiled);
        static readonly Regex Attached = new Regex(@"^([가-힣]{3})(선생님|학생|쌤|님|씨|군|양|어머니|아버지|어머님|아버님)$", RegexOptions.Compiled);

        /// 뒤에 오는 낱말이 이름인 이름표
        static readonly HashSet<string> NameLabels = new HashSet<string>
        {
            "이름", "성명", "성함", "학생명", "학생이름", "학생성명", "보호자", "보호자명", "보호자성명", "학부모", "학부모명", "담임", "담임교사", "지도교사", "교사명",
            "작성자", "신청자", "신청인", "대상자", "예금주", "수신자", "발신자", "보낸사람", "받는사람", "담당자", "상담자", "내담자", "참석자"
        };

        /// 아래로 이름이 줄지어 있는 표 머리
        static readonly HashSet<string> ColumnHeads = new HashSet<string> { "이름", "성명", "성함", "학생명", "학생이름", "보호자", "보호자명", "학부모", "학부모명" };

        /// 이름 뒤에 오는 말(홍길동 학생). 센 말은 두 글자·네 글자 이름에도 쓴다.
        static readonly HashSet<string> StrongTitles = new HashSet<string> { "학생", "선생님", "교사", "쌤", "어머니", "아버지", "어머님", "아버님", "학부모님", "보호자님" };
        static readonly HashSet<string> WeakTitles = new HashSet<string> { "님", "씨", "군", "양", "학부모", "보호자", "교감", "교장", "부장", "담임" };

        /// 흔한 성(한 글자). 통계청 인구 순으로 넉넉히.
        const string Surnames = "김이박최정강조윤장임한오서신권황안송류유전홍고문양손배백허남심노하곽성차주우구민진지엄채원천방공현함변염여추도소석선설마길연위표명기반왕금옥육인맹제모탁국어은편용예경봉사부가복태목형피두감음빈동온호범좌팽승간상시갈";
        static readonly string[] LongSurnames = { "남궁", "황보", "제갈", "선우", "독고", "사공", "서문", "동방" };

        /// 성으로 시작하지만 이름이 아닌 흔한 말(표 머리·교실에서 쓰는 말)
        static readonly HashSet<string> NotNames = new HashSet<string>
        {
            "이름", "성명", "성함", "번호", "학년", "학번", "성별", "주소", "연락처", "전화", "전화번호", "휴대폰", "핸드폰", "이메일", "비고", "생년월일", "점수", "출석", "결석", "지각", "조퇴",
            "학생", "선생", "선생님", "교사", "담임", "보호자", "학부모", "부모", "고객", "회원", "주인", "여러분", "이용자", "사용자", "관리자", "담당자", "신청자", "참가자", "지원자", "구독자", "작성자", "방문자",
            "모든", "우리", "이번", "지난", "전체", "일부", "해당", "여러", "남자", "여자", "남학생", "여학생", "신입", "신입생", "전입", "전입생", "전학", "전학생", "재학", "재학생", "졸업", "졸업생",
            "고등", "고등학생", "중학", "중학생", "초등", "초등학생", "대학", "대학생", "유학", "유학생", "장학", "장학생", "모범", "문제", "우수", "성인", "어린", "예비", "지도", "교과", "전담", "상담", "보건",
            "영양", "사서", "기간제", "원어민", "방과후", "강사", "수석", "부장", "신규", "초임", "동료", "선배", "후배", "이미지", "도움말", "한글", "정보", "공유", "설정", "이동", "정렬", "도구", "연결",
            "안내", "안내문", "신청서", "공지", "공지사항", "주간", "주말", "오전", "오후", "오늘", "어제", "이상", "이하", "이전", "이후", "전달", "확인", "제출", "기한", "기간", "장소", "시간", "인원", "합계", "소계", "평균"
        };

        static bool IsHangul(char c)
        {
            return c >= '가' && c <= '힣';
        }

        /// 양 끝의 문장 부호를 뗀 낱말
        internal static string Core(string s)
        {
            if (s == null) return "";
            int a = 0, b = s.Length;
            while (a < b && !char.IsLetterOrDigit(s[a])) a++;
            while (b > a && !char.IsLetterOrDigit(s[b - 1])) b--;
            return s.Substring(a, b - a);
        }

        static bool HasSurname(string s)
        {
            if (s.Length >= 3)
            {
                foreach (var l in LongSurnames)
                {
                    if (s.StartsWith(l, StringComparison.Ordinal)) return true;
                }
            }
            return s.Length >= 2 && Surnames.IndexOf(s[0]) >= 0;
        }

        /// 이름처럼 생겼는지: 한글 2~4자, 흔한 말이 아님. surname이면 성으로 시작해야 한다.
        internal static bool NameShape(string s, bool surname)
        {
            if (s == null || s.Length < 2 || s.Length > 4) return false;
            foreach (char c in s)
            {
                if (!IsHangul(c)) return false;
            }
            if (NotNames.Contains(s)) return false;
            return !surname || HasSurname(s);
        }

        /// 낱말의 from번째 글자부터 to번째 글자 앞까지가 차지하는 곳(글자 너비가 같다고 보고 나눈다)
        static Rect Sub(OcrBox w, int from, int to)
        {
            int n = Math.Max(1, (w.Text ?? "").Length);
            from = Math.Max(0, Math.Min(n, from));
            to = Math.Max(from, Math.Min(n, to));
            if (from == 0 && to == n) return new Rect(w.X, w.Y, Math.Max(0, w.W), Math.Max(0, w.H));
            double x0 = w.X + w.W * from / n, x1 = w.X + w.W * to / n;
            return new Rect(x0, w.Y, Math.Max(0, x1 - x0), Math.Max(0, w.H));
        }

        static Rect Whole(OcrBox w)
        {
            return Sub(w, 0, int.MaxValue);
        }

        /// 낱말에서 양 끝 문장 부호를 뺀 곳
        static Rect CoreBox(OcrBox w)
        {
            string s = w.Text ?? "";
            string core = Core(s);
            if (core.Length == 0) return Whole(w);
            int at = s.IndexOf(core, StringComparison.Ordinal);
            return Sub(w, at, at + core.Length);
        }

        static void Add(List<PrivateHit> hits, Rect box, string kind, string text)
        {
            if (box.IsEmpty || box.Width < 1 || box.Height < 1) return;
            hits.Add(new PrivateHit { Box = box, Kind = kind, Text = text ?? "" });
        }

        /// 줄 하나를 한 글로 이어 모양(정규식)으로 찾는다. 낱말이 여럿으로 끊겨 읽혀도(010 - 1234 - 5678) 찾는다.
        static void Scan(OcrLine line, Regex rx, string kind, List<PrivateHit> hits)
        {
            var sb = new StringBuilder();
            var wordAt = new List<int>();
            var charAt = new List<int>();
            for (int i = 0; i < line.Words.Count; i++)
            {
                string t = line.Words[i].Text ?? "";
                if (t.Length == 0) continue;
                if (sb.Length > 0)
                {
                    sb.Append(' ');
                    wordAt.Add(-1);
                    charAt.Add(-1);
                }
                for (int c = 0; c < t.Length; c++)
                {
                    sb.Append(t[c]);
                    wordAt.Add(i);
                    charAt.Add(c);
                }
            }
            string joined = sb.ToString();
            foreach (Match m in rx.Matches(joined))
            {
                Rect box = Rect.Empty;
                int at = m.Index, end = m.Index + m.Length;
                while (at < end)
                {
                    int wi = wordAt[at];
                    if (wi < 0)
                    {
                        at++;
                        continue;
                    }
                    int from = charAt[at], j = at;
                    while (j < end && wordAt[j] == wi) j++;
                    box.Union(Sub(line.Words[wi], from, charAt[j - 1] + 1));
                    at = j;
                }
                Add(hits, box, kind, m.Value);
            }
        }

        /// 읽은 줄에서 개인정보 자리를 찾는다(그림 픽셀). 겹치는 것은 하나로 묶고 둘레를 조금 넓혀 돌려준다.
        public static List<PrivateHit> FindPrivate(IList<OcrLine> lines)
        {
            var hits = new List<PrivateHit>();
            if (lines == null) return hits;
            foreach (var line in lines)
            {
                Scan(line, IdNumber, "id", hits);
                Scan(line, Phone, "phone", hits);
                Scan(line, Mail, "mail", hits);
                Labels(line, hits);
                Titles(line, hits);
            }
            Columns(lines, hits);
            Aligned(lines, hits);
            return Tidy(hits);
        }

        /// '이름: 홍길동', '생년월일 2012.03.04', '주소 ○○시 …'
        static void Labels(OcrLine line, List<PrivateHit> hits)
        {
            var ws = line.Words;
            for (int i = 0; i < ws.Count; i++)
            {
                string raw = ws[i].Text ?? "";
                // 한 낱말로 붙어 읽힌 것: 이름:홍길동
                int colon = raw.IndexOfAny(new[] { ':', '：' });
                if (colon > 0 && colon < raw.Length - 1)
                {
                    string head = Core(raw.Substring(0, colon)), tail = Core(raw.Substring(colon + 1));
                    if (NameLabels.Contains(head) && NameShape(tail, false))
                    {
                        int at = raw.IndexOf(tail, colon + 1, StringComparison.Ordinal);
                        Add(hits, Sub(ws[i], at, at + tail.Length), "name", tail);
                    }
                    continue;
                }
                string label = Core(raw);
                int next = i + 1;
                while (next < ws.Count && Core(ws[next].Text).Length == 0) next++;
                if (next >= ws.Count) continue;
                if (NameLabels.Contains(label))
                {
                    string name = Core(ws[next].Text);
                    if (NameShape(name, false)) Add(hits, CoreBox(ws[next]), "name", name);
                }
                else if (label == "생년월일" || label == "생일")
                {
                    Rect box = Rect.Empty;
                    var text = new StringBuilder();
                    for (int j = next; j < ws.Count && j < next + 4; j++)
                    {
                        string t = ws[j].Text ?? "";
                        if (!DateLike.IsMatch(t) || !t.Any(char.IsDigit)) break;
                        box.Union(Whole(ws[j]));
                        text.Append(t);
                    }
                    Add(hits, box, "birth", text.ToString());
                }
                else if (label == "주소" || label == "집주소" || label == "자택주소")
                {
                    // 주소는 줄 끝까지(다음 이름표가 나오면 그 앞까지)
                    Rect box = Rect.Empty;
                    var text = new StringBuilder();
                    for (int j = next; j < ws.Count; j++)
                    {
                        string c = Core(ws[j].Text);
                        if (j > next && (NameLabels.Contains(c) || NotNames.Contains(c) && (ws[j].Text ?? "").EndsWith(":", StringComparison.Ordinal))) break;
                        box.Union(Whole(ws[j]));
                        text.Append(ws[j].Text).Append(' ');
                    }
                    // 표 머리 '주소' 옆의 다른 머리(연락처 비고)를 주소로 보지 않게: 숫자나 시·도·구·동·로·길이 있어야 한다
                    string all = text.ToString();
                    if (all.Any(char.IsDigit) || Regex.IsMatch(all, "[시도군구읍면동리로길]( |$)")) Add(hits, box, "address", all.Trim());
                }
            }
        }

        /// '홍길동 학생', '홍길동님'
        static void Titles(OcrLine line, List<PrivateHit> hits)
        {
            var ws = line.Words;
            for (int i = 0; i < ws.Count; i++)
            {
                string w = Core(ws[i].Text);
                var m = Attached.Match(w);
                if (m.Success && NameShape(m.Groups[1].Value, true))
                {
                    string raw = ws[i].Text ?? "";
                    int at = Math.Max(0, raw.IndexOf(w, StringComparison.Ordinal));
                    Add(hits, Sub(ws[i], at, at + 3), "name", m.Groups[1].Value);
                    continue;
                }
                if (i + 1 >= ws.Count || !NameShape(w, true)) continue;
                string title = Core(ws[i + 1].Text);
                bool strong = StrongTitles.Contains(title);
                if (strong || (WeakTitles.Contains(title) && w.Length == 3)) Add(hits, CoreBox(ws[i]), "name", w);
            }
        }

        /// 문장 속 낱말이 아니라 칸에 따로 놓인 낱말인지: 양옆이 글자 높이의 0.8배 넘게 비어 있다(줄의 끝이면 그쪽은 비었다고 본다)
        static bool Alone(IList<OcrBox> ws, int i)
        {
            double gap = ws[i].H * 0.8;
            bool left = i == 0 || ws[i].X - (ws[i - 1].X + ws[i - 1].W) >= gap;
            bool right = i == ws.Count - 1 || ws[i + 1].X - (ws[i].X + ws[i].W) >= gap;
            return left && right;
        }

        /// 표 머리(이름·성명) 아래로 줄지어 있는 이름
        static void Columns(IList<OcrLine> lines, List<PrivateHit> hits)
        {
            foreach (var headLine in lines)
            {
                foreach (var head in headLine.Words)
                {
                    if (!ColumnHeads.Contains(Core(head.Text))) continue;
                    double x0 = head.X - head.H * 1.5, x1 = head.X + head.W + head.H * 1.5;
                    foreach (var line in lines)
                    {
                        if (line == headLine) continue;
                        for (int i = 0; i < line.Words.Count; i++)
                        {
                            var w = line.Words[i];
                            if (w.Y < head.Y + head.H * 0.5) continue;
                            double cx = w.X + w.W / 2;
                            if (cx < x0 || cx > x1) continue;
                            // 표의 칸에 따로 놓인 낱말만(머리 아래에 문장이 이어질 때 그 낱말을 이름으로 보지 않게)
                            if (!Alone(line.Words, i)) continue;
                            string name = Core(w.Text);
                            if (NameShape(name, false)) Add(hits, CoreBox(w), "name", name);
                        }
                    }
                }
            }
        }

        /// 표 머리가 없어도, 성으로 시작하는 낱말이 세로로 셋 넘게 줄 맞춰 있으면 이름 목록으로 본다(명렬표·대화 상대 목록)
        static void Aligned(IList<OcrLine> lines, List<PrivateHit> hits)
        {
            var cands = new List<OcrBox>();
            foreach (var line in lines)
            {
                var ws = line.Words;
                for (int i = 0; i < ws.Count; i++)
                {
                    if (!NameShape(Core(ws[i].Text), true)) continue;
                    if (Alone(ws, i)) cands.Add(ws[i]);
                }
            }
            cands.Sort((a, b) => a.X.CompareTo(b.X));
            int at = 0;
            while (at < cands.Count)
            {
                int end = at + 1;
                while (end < cands.Count && cands[end].X - cands[at].X <= Math.Max(4, cands[at].H * 0.6)) end++;
                int n = end - at, three = 0;
                for (int i = at; i < end; i++)
                {
                    if (Core(cands[i].Text).Length == 3) three++;
                }
                if (n >= 3 && three * 10 >= n * 6)
                {
                    for (int i = at; i < end; i++) Add(hits, CoreBox(cands[i]), "name", Core(cands[i].Text));
                }
                at = end;
            }
        }

        /// 같은 종류끼리 겹치는 것을 묶고, 글자가 삐져나오지 않게 둘레를 넓힌다. 위에서 아래, 왼쪽에서 오른쪽 차례.
        internal static List<PrivateHit> Tidy(List<PrivateHit> hits)
        {
            var list = new List<PrivateHit>();
            foreach (var h in hits)
            {
                double pad = Math.Max(2, Math.Round(h.Box.Height * 0.14));
                var grown = new Rect(h.Box.X - pad, h.Box.Y - pad, h.Box.Width + pad * 2, h.Box.Height + pad * 2);
                PrivateHit same = null;
                foreach (var o in list)
                {
                    if (o.Kind != h.Kind) continue;
                    Rect cut = Rect.Intersect(o.Box, grown);
                    if (cut.IsEmpty || cut.Width * cut.Height < Math.Min(grown.Width * grown.Height, o.Box.Width * o.Box.Height) * 0.5) continue;
                    same = o;
                    break;
                }
                if (same != null) same.Box = Rect.Union(same.Box, grown);
                else list.Add(new PrivateHit { Box = grown, Kind = h.Kind, Text = h.Text });
            }
            list.Sort(delegate (PrivateHit a, PrivateHit b)
            {
                int c = a.Box.Y.CompareTo(b.Box.Y);
                return c != 0 ? c : a.Box.X.CompareTo(b.Box.X);
            });
            return list;
        }

        /// 얼굴 자리(그림 픽셀). 얼굴 찾기를 못 쓰는 PC면 UserFacingException.
        public static List<PrivateHit> Faces(BitmapSource img)
        {
            var hits = new List<PrivateHit>();
            int w = img.PixelWidth, h = img.PixelHeight;
            foreach (var r in FaceFinder.Find(img))
            {
                hits.Add(new PrivateHit { Box = new Rect(Math.Round(r.X * w), Math.Round(r.Y * h), Math.Round(r.Width * w), Math.Round(r.Height * h)), Kind = "face" });
            }
            return hits;
        }

        static readonly string[] KindIds = { "phone", "id", "mail", "name", "birth", "address", "face" };
        static readonly string[] KindNames = { "전화번호", "주민등록번호", "이메일", "이름", "생년월일", "주소", "얼굴" };

        /// '전화번호 2 · 이름 3 · 얼굴 1'
        public static string Summary(IList<PrivateHit> hits)
        {
            var parts = new List<string>();
            for (int i = 0; i < KindIds.Length; i++)
            {
                int n = hits.Count(h => h.Kind == KindIds[i]);
                if (n > 0) parts.Add(KindNames[i] + " " + n);
            }
            return string.Join(" · ", parts);
        }
    }
}
