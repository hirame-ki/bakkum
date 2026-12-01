// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 글자 뽑기·개인정보 찾기 시험(capture 묶음의 한 부분). 규칙은 지어낸 줄(가짜 글자 인식 결과)로 보고,
// 진짜 윈도우 글자 인식은 이 자리에서 그린 그림(지어낸 이름·번호)으로 한 번 돌려 본다. 사용자의 클립보드는 건드리지 않는다.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Box = System.Drawing.Rectangle;

namespace Bakkum
{
    static partial class ToolTest
    {
        /// 낱말을 왼쪽부터 늘어놓은 줄(글자 하나의 너비 = 높이의 0.9배, 낱말 사이 = 높이의 0.4배)
        static OcrLine ReadLine(double x, double y, double h, params string[] words)
        {
            var l = new OcrLine { Text = string.Join(" ", words) };
            foreach (string w in words)
            {
                double width = w.Length * h * 0.9;
                l.Words.Add(new OcrBox { X = x, Y = y, W = width, H = h, Text = w });
                x += width + h * 0.4;
            }
            return l;
        }

        /// 낱말마다 자리를 정한 줄(표의 칸): x, 글, x, 글 …
        static OcrLine ReadRow(double y, double h, params object[] cells)
        {
            var l = new OcrLine();
            var texts = new List<string>();
            for (int i = 0; i + 1 < cells.Length; i += 2)
            {
                string t = (string)cells[i + 1];
                l.Words.Add(new OcrBox { X = Convert.ToDouble(cells[i], CultureInfo.InvariantCulture), Y = y, W = t.Length * h * 0.9, H = h, Text = t });
                texts.Add(t);
            }
            l.Text = string.Join(" ", texts);
            return l;
        }

        /// 화면 글에 넣는 보이지 않는 붙임 글자(U+2060)를 뗀 글
        static string ReadPlain(string s)
        {
            return (s ?? "").Replace("⁠", "").Replace(' ', ' ');
        }

        static string ReadKinds(IList<PrivateHit> hits)
        {
            return string.Join(",", hits.Select(h => h.Kind + ":" + h.Text));
        }

        static List<PrivateHit> ReadFind(params OcrLine[] lines)
        {
            return CaptureRead.FindPrivate(lines);
        }

        static void CapReadChecks()
        {
            // ── 모양으로 찾는 것 ──
            var hits = ReadFind(ReadLine(40, 100, 20, "연락처", "010-1234-5678"));
            var word = new Rect(40 + 3 * 18 + 8, 100, 13 * 18, 20);
            Check("개인정보: 전화번호를 찾고, 번호 낱말만 조금 넓혀 가린다(앞의 '연락처'는 그대로)", hits.Count == 1 && hits[0].Kind == "phone" && hits[0].Box.Contains(word) && hits[0].Box.Left > 40 + 3 * 18 && hits[0].Box.Width < word.Width + 12,
                ReadKinds(hits) + (hits.Count > 0 ? " " + hits[0].Box : ""));
            hits = ReadFind(ReadLine(40, 100, 20, "010", "-", "1234", "-", "5678"), ReadLine(40, 140, 20, "02)", "123-4567"), ReadLine(40, 180, 20, "01012345678"), ReadLine(40, 220, 20, "010", "1234", "5678"));
            Check("개인정보: 끊겨 읽힌 번호(010 - 1234 - 5678), 지역 번호, 줄표 없는 번호도 찾는다", hits.Count == 4 && hits.All(h => h.Kind == "phone") && hits[0].Box.Width > 13 * 18, ReadKinds(hits));
            hits = ReadFind(ReadLine(40, 100, 20, "전화:010-1234-5678"));
            Check("개인정보: 이름표와 붙어 읽힌 번호는 번호 쪽만 가린다", hits.Count == 1 && hits[0].Box.Left > 40 + 2 * 18 && hits[0].Box.Right >= 40 + 16 * 18, hits.Count > 0 ? hits[0].Box.ToString() : "없음");
            hits = ReadFind(ReadLine(40, 100, 20, "2026-11-30", "14:05"), ReadLine(40, 140, 20, "1234-5678-9012"), ReadLine(40, 180, 20, "10.0.26200"), ReadLine(40, 220, 20, "3학년", "2반", "25명"), ReadLine(40, 260, 20, "0.010-1234-5678"));
            Check("개인정보: 날짜·판 번호·긴 숫자 줄은 전화번호로 보지 않는다", hits.Count == 0, ReadKinds(hits));
            hits = ReadFind(ReadLine(40, 100, 20, "주민등록번호", "120304-3123456"), ReadLine(40, 140, 20, "120304", "-", "4******"), ReadLine(40, 180, 20, "메일", "haneul.kim@example.com", "으로"));
            Check("개인정보: 주민등록번호(뒤가 별표여도)와 이메일을 찾는다", hits.Count == 3 && hits[0].Kind == "id" && hits[1].Kind == "id" && hits[2].Kind == "mail" && hits[2].Text == "haneul.kim@example.com", ReadKinds(hits));

            // ── 이름 ──
            hits = ReadFind(ReadLine(40, 100, 20, "이름:", "홍길동"), ReadLine(40, 140, 20, "성명:홍길순"), ReadLine(40, 180, 20, "담임", "김하늘"), ReadLine(40, 220, 20, "보호자", ":", "박바다"));
            Check("개인정보: '이름: ○○○'처럼 이름표 뒤의 이름을 찾는다(붙어 읽혀도, 쌍점이 떨어져도)", hits.Count == 4 && hits.All(h => h.Kind == "name") && hits[1].Box.Left > 40 + 2 * 18 && string.Join(",", hits.Select(h => h.Text)) == "홍길동,홍길순,김하늘,박바다", ReadKinds(hits));
            hits = ReadFind(ReadLine(40, 100, 20, "번호", "이름", "연락처", "주소", "비고"), ReadLine(40, 140, 20, "이름", "전화번호"), ReadLine(40, 180, 20, "이름을", "적어", "주세요"));
            Check("개인정보: 표 머리(번호 이름 연락처 주소 비고)는 이름·주소로 보지 않는다", hits.Count == 0, ReadKinds(hits));
            hits = ReadFind(ReadLine(40, 100, 20, "홍길동", "학생이", "왔어요"), ReadLine(40, 140, 20, "김하늘", "선생님"), ReadLine(40, 180, 20, "박바다님께"), ReadLine(40, 220, 20, "최가을님"), ReadLine(40, 260, 20, "남궁산", "어머니"), ReadLine(40, 300, 20, "정솔", "학생"));
            Check("개인정보: '○○○ 학생·선생님·어머니', '○○○님'의 이름을 찾는다", string.Join(",", hits.Select(h => h.Text)) == "김하늘,최가을,남궁산,정솔", ReadKinds(hits));
            hits = ReadFind(ReadLine(40, 100, 20, "우리", "학생"), ReadLine(40, 140, 20, "모든", "선생님"), ReadLine(40, 180, 20, "고객님"), ReadLine(40, 220, 20, "이용자님"), ReadLine(40, 260, 20, "전학생", "학생"), ReadLine(40, 300, 20, "이번에", "한국을", "방문한", "정말", "좋은"), ReadLine(40, 340, 20, "이번", "양"));
            Check("개인정보: 성으로 시작해도 흔한 말(우리 학생·고객님·이번에)은 이름으로 보지 않는다", hits.Count == 0, ReadKinds(hits));
            // 표: 머리 아래로 줄지은 이름(성이 드문 이름·두 글자 이름도)
            hits = ReadFind(ReadRow(100, 20, 40, "번호", 140, "이름", 300, "연락처"), ReadRow(140, 20, 40, "1", 130, "홍길동", 300, "010-1111-2222"), ReadRow(180, 20, 40, "2", 130, "탁솔", 300, "010-3333-4444"),
                ReadRow(220, 20, 40, "3", 130, "빛나라", 300, "없음"), ReadRow(260, 20, 40, "4", 130, "제갈하늘", 300, "010-5555-6666"));
            Check("개인정보: '이름' 칸 아래로 줄지은 이름과 그 옆 전화번호를 찾는다", hits.Count(h => h.Kind == "name") == 4 && hits.Count(h => h.Kind == "phone") == 3 && hits.Count == 7 && !hits.Any(h => h.Text == "없음" || h.Text == "연락처"), ReadKinds(hits));
            // 머리가 없는 목록: 성으로 시작하는 낱말이 세로로 셋 넘게 줄 맞춰 있을 때만
            hits = ReadFind(ReadRow(100, 20, 40, "김하늘", 300, "안녕하세요"), ReadRow(160, 20, 40, "박바다", 300, "내일", 360, "봬요"), ReadRow(220, 20, 41, "최가을", 300, "네"), ReadRow(280, 20, 40, "정솔", 300, "ㅎㅎ"));
            var two = ReadFind(ReadRow(100, 20, 40, "김하늘", 300, "안녕하세요"), ReadRow(160, 20, 40, "박바다", 300, "네"));
            var menu = ReadFind(ReadRow(100, 20, 40, "정보"), ReadRow(160, 20, 40, "공유"), ReadRow(220, 20, 40, "이동"), ReadRow(280, 20, 40, "인쇄"));
            Check("개인정보: 머리 없는 이름 목록은 셋 넘게 줄 맞춰 있을 때만 찾는다(둘뿐이거나 차림표면 찾지 않는다)", hits.Count == 4 && hits.All(h => h.Kind == "name") && two.Count == 0 && menu.Count == 0, ReadKinds(hits) + " / " + ReadKinds(two) + " / " + ReadKinds(menu));
            hits = ReadFind(ReadLine(40, 100, 20, "생년월일", "2012.", "3.", "4."), ReadLine(40, 140, 20, "주소:", "한빛시", "새싹로", "12", "101동"), ReadLine(40, 180, 20, "생일", "축하해요"));
            Check("개인정보: 이름표가 있는 생년월일과 주소(줄 끝까지)를 찾는다", hits.Count == 2 && hits[0].Kind == "birth" && hits[1].Kind == "address" && hits[1].Box.Right >= 40 + 3 * 18 + 8 + 3 * 18 && hits[1].Box.Left > 40 + 3 * 18, ReadKinds(hits));
            // 같은 낱말을 두 규칙이 찾아도 하나로
            hits = ReadFind(ReadRow(100, 20, 40, "이름", 140, "연락처"), ReadRow(140, 20, 40, "이름:", 140, "홍길동"));
            var messy = CaptureRead.Tidy(new List<PrivateHit>
            {
                new PrivateHit { Box = new Rect(100, 300, 60, 20), Kind = "name" }, new PrivateHit { Box = new Rect(100, 100, 60, 20), Kind = "name" },
                new PrivateHit { Box = new Rect(102, 101, 60, 20), Kind = "name" }, new PrivateHit { Box = new Rect(100, 100, 60, 20), Kind = "phone" }
            });
            Check("개인정보: 겹치는 같은 종류는 하나로 묶고 위에서 아래 차례로 준다", messy.Count == 3 && messy[0].Box.Y < 100 && messy[2].Box.Y > 290 && messy.Count(h => h.Kind == "name") == 2, messy.Count + "곳");
            Check("개인정보: 요약 글(전화번호 2 · 이름 1 · 얼굴 1)", CaptureRead.Summary(new List<PrivateHit>
            {
                new PrivateHit { Kind = "face" }, new PrivateHit { Kind = "phone" }, new PrivateHit { Kind = "name" }, new PrivateHit { Kind = "phone" }
            }) == "전화번호 2 · 이름 1 · 얼굴 1" && CaptureRead.Summary(new List<PrivateHit>()) == "", null);

            // ── 글자 잇기 ──
            var para = new[] { ReadLine(40, 100, 20, "가정통신문"), ReadLine(40, 160, 20, "내일은", "현장", "체험"), ReadLine(40, 184, 20, "학습이", "있어요."), new OcrLine { Text = "   " } };
            string text = CaptureRead.TextOf(para);
            Check("글자 뽑기: 줄 사이가 넓으면 문단을 나누고 붙은 줄은 줄만 바꾼다", text == "가정통신문\r\n\r\n내일은 현장 체험\r\n학습이 있어요." && CaptureRead.LineCount(text) == 3 && CaptureRead.TextOf(new OcrLine[0]) == "", text.Replace("\r\n", "⏎"));
            Check("글자 뽑기: [줄 잇기]는 문단 안의 줄만 잇는다", CaptureRead.JoinLines(text) == "가정통신문\r\n\r\n내일은 현장 체험 학습이 있어요." && CaptureRead.JoinLines("한 줄") == "한 줄" && CaptureRead.JoinLines("") == "" && CaptureRead.JoinLines("가\n나\n\n\n다") == "가 나\r\n\r\n다", CaptureRead.JoinLines(text).Replace("\r\n", "⏎"));

            // ── 긴 그림(스크롤 캡처)은 띠로 나눠 읽는다 ──
            int calls = 0;
            var heights = new List<int>();
            var tall = CaptureRead.Lines(CapGradient(300, 6000), delegate (byte[] bmp)
            {
                calls++;
                using (var ms = new System.IO.MemoryStream(bmp)) heights.Add(BitmapDecoder.Create(ms, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0].PixelHeight);
                // 띠 맨 위(다른 띠와 겹쳐 읽는 곳)의 줄과 띠 안의 줄
                return new List<OcrLine> { ReadLine(10, 20, 20, "위"), ReadLine(10, 200, 20, "안") };
            });
            string ys = string.Join(",", tall.Select(l => l.Text + l.Words[0].Y));
            Check("글자 뽑기: 4000픽셀보다 긴 그림은 띠로 나눠 읽고, 겹쳐 읽은 줄은 한 번만 받는다", calls == 3 && ys == "위20,안200,안2480,안4880" && heights.SequenceEqual(new[] { 2520, 2640, 1320 }), calls + "번 " + ys + " " + string.Join("/", heights));
            calls = 0;
            CaptureRead.Lines(CapGradient(300, 4000), delegate (byte[] bmp)
            {
                calls++;
                return null;
            });
            Check("글자 뽑기: 보통 그림은 한 번에 읽는다(읽은 것이 없어도 빈 목록)", calls == 1, calls + "번");

            ReadEditorChecks();
            ReadRealChecks();
        }

        static void ReadEditorChecks()
        {
            var src = CapGradient(400, 300);
            var w = CaptureEditor.ForTest(new CaptureResult { Image = src, Region = new Box(0, 0, 400, 300), Title = "시험 화면", Time = new DateTime(2026, 12, 1, 9, 0, 0), Mode = "smart", Scale = 1 });
            string sunk = null;
            CaptureUi.TextSink = delegate (string t) { sunk = t; };
            try
            {
                var hits = new List<PrivateHit>
                {
                    new PrivateHit { Box = new Rect(40.4, 50.2, 120, 24), Kind = "phone" }, new PrivateHit { Box = new Rect(200, 100, 60, 24), Kind = "name" },
                    new PrivateHit { Box = new Rect(380, 280, 100, 100), Kind = "face" }, new PrivateHit { Box = new Rect(500, 500, 40, 40), Kind = "name" }, new PrivateHit { Box = new Rect(10, 10, 1, 1), Kind = "name" }
                };
                int n = w.ApplyPrivate(hits, 0, 0, null);
                var marks = w.StateForTest.Marks;
                Check("개인정보 찾기: 찾은 곳을 가리기 표시로 얹는다(그림 밖은 잘라 내고, 너무 작은 것은 버린다)", n == 3 && marks.Count == 3 && marks.All(m => m.Kind == CapKind.Blur) && marks[0].X1 == 40 && marks[0].Y1 == 50 && marks[0].X2 == 160 && marks[0].Y2 == 74
                    && marks[2].X2 == 400 && marks[2].Y2 == 300 && w.ToolForTest == "blur" && w.Dirty, n + "곳 " + marks.Count + "개");
                Check("개인정보 찾기: 무엇을 몇 곳 가렸는지 알리고 확인하라고 한다", ReadPlain(w.StatusForTest).StartsWith("전화번호 1 · 이름 1 · 얼굴 1곳을 가렸어요") && ReadPlain(w.StatusForTest).Contains("빠진 곳"), ReadPlain(w.StatusForTest));
                var outPx = Bgra.From(w.OutputForTest());
                var srcPx = Bgra.From(src);
                bool hidden = false, kept = true;
                for (int x = 44; x < 156; x += 7)
                {
                    long i = (60L * 400 + x) * 4;
                    if (outPx.P[i] != srcPx.P[i]) hidden = true;
                }
                for (int x = 300; x < 360; x += 7)
                {
                    long i = (200L * 400 + x) * 4;
                    if (outPx.P[i] != srcPx.P[i]) kept = false;
                }
                Check("개인정보 찾기: 가린 곳은 저장할 그림에서 픽셀이 바뀌고 다른 곳은 그대로다", hidden && kept, hidden + " " + kept);
                // 찾은 곳은 보통 가리기 표시: 눌러서 고르고 Delete로 지운다
                w.PressAt(new Point(230, 112), false);
                w.ReleaseAt(new Point(230, 112));
                bool picked = w.SelectedForTest == marks[1];
                w.HandleKey(Key.Delete, NoMods);
                Check("개인정보 찾기: 잘못 가린 곳은 눌러서 고르고 Delete로 지운다", picked && w.StateForTest.Marks.Count == 2, picked + " " + w.StateForTest.Marks.Count + "개");
                w.HandleKey(Key.Z, Ctrl);
                w.HandleKey(Key.Z, Ctrl);
                Check("개인정보 찾기: Ctrl+Z 한 번에 찾은 곳이 모두 되돌려진다", w.StateForTest.Marks.Count == 0 && w.UndoCountForTest == 0, w.StateForTest.Marks.Count + "개 · 되돌리기 " + w.UndoCountForTest);
                int none = w.ApplyPrivate(new List<PrivateHit>(), 0, 0, "얼굴은 이 PC에서 찾을 수 없어요.");
                Check("개인정보 찾기: 찾은 것이 없으면 그대로 두고 직접 가리라고 알린다", none == 0 && w.UndoCountForTest == 0 && !w.Dirty && ReadPlain(w.StatusForTest).Contains("찾지 못했어요") && ReadPlain(w.StatusForTest).EndsWith("얼굴은 이 PC에서 찾을 수 없어요."), ReadPlain(w.StatusForTest));
                // 자른 그림에서 찾은 자리는 자른 만큼 옮겨서 얹는다
                w.ApplyPrivate(new List<PrivateHit> { new PrivateHit { Box = new Rect(10, 20, 50, 20), Kind = "mail" } }, 100, 60, null);
                var moved = w.StateForTest.Marks.Count == 1 ? w.StateForTest.Marks[0] : null;
                Check("개인정보 찾기: 자른 그림에서 찾은 자리는 원래 그림 자리로 옮겨 얹는다", moved != null && moved.X1 == 110 && moved.Y1 == 80 && moved.X2 == 160 && moved.Y2 == 100, moved == null ? "없음" : moved.X1 + "," + moved.Y1);

                // 글자 뽑기: 복사하고 창에 보여 준다
                var tw = w.ShowText("가정통신문\r\n내일은 현장 체험\r\n학습이 있어요.");
                Check("글자 뽑기: 읽은 글자를 바로 복사하고 '뽑은 글자' 창에 보여 준다", tw != null && sunk == "가정통신문\r\n내일은 현장 체험\r\n학습이 있어요." && tw.TextForTest == sunk && ReadPlain(tw.NoteForTest).StartsWith("3줄 · 22자를 복사했어요") && ReadPlain(w.StatusForTest).StartsWith("글자 3줄을 복사했어요"),
                    (tw == null ? "창 없음" : ReadPlain(tw.NoteForTest)) + " / " + ReadPlain(w.StatusForTest));
                if (tw != null)
                {
                    tw.JoinForTest();
                    bool joined = tw.TextForTest == "가정통신문 내일은 현장 체험 학습이 있어요.";
                    tw.JoinForTest();
                    Check("뽑은 글자 창: [줄 잇기]로 꺾인 줄을 잇고, 이을 줄이 없으면 그렇다고 말한다", joined && ReadPlain(tw.NoteForTest) == "이을 줄이 없어요.", tw.TextForTest + " / " + ReadPlain(tw.NoteForTest));
                }
                sunk = null;
                var no = w.ShowText("  \r\n ");
                Check("글자 뽑기: 글자가 없으면 창을 열지 않고 알린다(복사도 하지 않는다)", no == null && sunk == null && ReadPlain(w.StatusForTest).StartsWith("글자를 찾지 못했어요"), ReadPlain(w.StatusForTest));

                // 고르기 화면: 고른 뒤 T
                var desk = CaptureUi.DemoDesk();
                CaptureResult got = null;
                var ses = new CaptureSession(desk, "smart", true);
                ses.Done = delegate (CaptureResult r) { got = r; };
                ses.MoveTo(new Point(700, 300));
                ses.PressAt(new Point(700, 300), 1);
                ses.ReleaseAt(new Point(700, 300), null);
                bool took = ses.HandleKey(Key.T, NoMods);
                bool copy, edit, save, pin;
                CaptureUi.Plan("text", "both", true, out copy, out edit, out save, out pin);
                Check("고르기 화면: 고른 뒤 T를 누르면 '글자 뽑기'로 찍는다(그림은 복사·저장하지 않고 결과 창도 열지 않는다)", took && got != null && got.How == "text" && got.Region == new Box(174, 204, 952, 300) && !copy && !edit && !save && !pin,
                    got == null ? "없음" : got.How + " " + got.Region);
            }
            finally
            {
                CaptureUi.TextSink = null;
                w.Close();
            }
            CapPicture("capture_text.png", delegate { return CaptureTextWindow.Build("가정통신문\r\n\r\n내일은 현장 체험 학습이 있어요.\r\n도시락과 물을 챙겨 주세요.\r\n\r\n문의: 교무실 02-123-4567", true); });
        }

        /// 진짜 윈도우 글자 인식으로 한 번: 이 자리에서 그린 그림(지어낸 이름·번호)을 읽는다. 글자 인식이 없는 PC에서는 건너뛴다.
        static void ReadRealChecks()
        {
            int w = 900, h = 420;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h));
                var face = new Typeface(Theme.Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
                string[] rows = { "가정통신문", "이름: 홍길동", "연락처 010-1234-5678", "메일 haneul@example.com", "내일은 현장 체험 학습이 있어요." };
                for (int i = 0; i < rows.Length; i++)
                {
                    dc.DrawText(new FormattedText(rows[i], CultureInfo.GetCultureInfo("ko-KR"), FlowDirection.LeftToRight, face, 30, Brushes.Black, 1.0), new Point(50, 40 + i * 70));
                }
            }
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            List<OcrLine> lines;
            try
            {
                lines = CaptureRead.Lines(rtb);
            }
            catch (UserFacingException ex)
            {
                Cli.Print("       참고: 이 PC에 글자 인식이 없어 진짜 글자 인식 시험은 건너뜀 (" + ex.Message + ")");
                return;
            }
            string text = CaptureRead.TextOf(lines);
            string flat = text.Replace(" ", "");
            Check("진짜 글자 인식: 그린 그림에서 글자를 읽는다", flat.Contains("가정통신문") && flat.Contains("010-1234-5678") && flat.Contains("현장체험"), text.Replace("\r\n", "⏎"));
            var hits = CaptureRead.FindPrivate(lines);
            var phone = hits.FirstOrDefault(x => x.Kind == "phone");
            // 번호가 그려진 곳: 둘째 줄 아래(y 180 근처), '연락처' 오른쪽
            Check("진짜 글자 인식: 읽은 줄에서 전화번호 자리를 찾는다(그린 자리와 맞는다)", phone != null && phone.Box.Top > 160 && phone.Box.Bottom < 240 && phone.Box.Left > 120 && phone.Box.Width > 150, ReadKinds(hits) + (phone != null ? " " + phone.Box : ""));
            Cli.Print("       참고: 찾은 것 — " + CaptureRead.Summary(hits) + " (" + ReadKinds(hits) + ")");
            List<PrivateHit> faces = null;
            try
            {
                faces = CaptureRead.Faces(rtb);
            }
            catch (UserFacingException ex)
            {
                Cli.Print("       참고: 이 PC에서는 얼굴 찾기를 못 써서 건너뜀 (" + ex.Message + ")");
            }
            if (faces != null) Check("진짜 얼굴 찾기: 글자만 있는 그림에서는 얼굴을 찾지 않는다", faces.Count == 0, faces.Count + "곳");
        }
    }
}
