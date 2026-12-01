// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 캡처를 바꿈 메뉴로 보내기와 고른 곳 녹화 시험(capture 묶음의 한 부분).
// 메뉴는 열지 않고 받는 쪽(MenuSink)으로 파일 목록만 보고, 녹화는 시작하지 않고 넘겨받는 자리까지만 본다(진짜 녹화는 record 묶음).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Box = System.Drawing.Rectangle;

namespace Bakkum
{
    static partial class ToolTest
    {
        static void CapBundleChecks()
        {
            var st = AppSettings.Current;
            string dir = P("capture_sent");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            st.CaptureFolder = dir;
            st.CaptureFormat = "png";
            CaptureStore.WaitIdle(15000);
            CaptureStore.Clear();
            CaptureStore.WaitIdle(15000);
            List<string> sent = null;
            int opened = 0;
            CaptureUi.MenuSink = delegate (List<string> files)
            {
                sent = files;
                opened++;
            };
            try
            {
                // ── 캡처 목록: 고른 장들을 찍은 차례대로 저장하고 메뉴로 ──
                var t0 = new DateTime(2026, 12, 1, 10, 0, 0);
                CaptureStore.Add(CapShot(200, 120, t0, "첫째"));
                CaptureStore.Add(CapShot(220, 130, t0.AddMinutes(1), "둘째"));
                CaptureStore.Add(CapShot(240, 140, t0.AddMinutes(2), "셋째"));
                CaptureStore.WaitIdle(15000);
                var w = CaptureHistoryWindow.LiveForTest();
                try
                {
                    var list = CaptureStore.List();
                    // 목록은 새것부터 보인다: 셋째(가장 새것)와 첫째를 고른다
                    string newest = list.First(x => x.Title == "셋째").Id, oldest = list.First(x => x.Title == "첫째").Id;
                    w.CtrlClickForTest(newest);
                    w.CtrlClickForTest(oldest);
                    string names = string.Join(",", w.HeadButtonsForTest().Select(CapButtonText));
                    var send = w.HeadButtonsForTest().FirstOrDefault(b => CapButtonText(b) == "바꿈 메뉴로");
                    Check("캡처 목록: 고르는 중에는 [바꿈 메뉴로] 단추가 있고, 고른 것이 있으면 눌린다", names == "모두 고르기,지우기,끝내기,바꿈 메뉴로,저장" && send != null && send.IsEnabled, names);
                    if (send != null) send.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, send));
                    bool two = opened == 1 && sent != null && sent.Count == 2 && sent.All(File.Exists) && sent.All(f => Path.GetDirectoryName(f) == dir);
                    string sizes = sent == null ? "" : string.Join(",", sent.Select(f => CapSizeOf(f)));
                    Check("캡처 목록: 고른 장을 캡처 폴더에 PNG로 저장하고 그 파일들로 메뉴를 연다(찍은 차례대로: 한 파일로 묶을 때의 쪽 순서)", two && sizes == "200×120,240×140"
                        && Path.GetFileName(sent[0]) == "캡처 2026-12-01 10.00.00.png" && Path.GetFileName(sent[1]) == "캡처 2026-12-01 10.02.00.png", opened + "번 · " + sizes + " · " + (sent == null ? "없음" : string.Join(" | ", sent.Select(Path.GetFileName))));
                    Check("캡처 목록: 보낸 뒤에는 고르기를 끝내고, 목록의 캡처는 그대로 남는다", !w.SelectingForTest && CaptureStore.Count == 3, w.SelectingForTest + " " + CaptureStore.Count + "장");
                    // 받은 파일은 메뉴에서 그림으로 알아보고, 여러 장이면 한 파일로 묶는 길이 나온다
                    var pdf = ActionOf("pdf").OptionsFor(sent ?? new List<string>()).Select(o => o.Id).ToList();
                    var format = ActionOf("format").OptionsFor(sent ?? new List<string>()).Select(o => o.Id).ToList();
                    Check("보낸 캡처 두 장: 메뉴의 [PDF로]에 '하나로', [형식 바꾸기]에 워드·PPT가 나온다", pdf.Contains("merge") && format.Contains("docx") && format.Contains("pptx"), string.Join(",", pdf) + " / " + string.Join(",", format));
                    // 같은 장을 한 번 더 보내도 앞서 저장한 파일을 덮어쓰지 않는다
                    opened = 0;
                    w.SendMany(new List<CaptureItem> { CaptureStore.List().First(x => x.Title == "첫째") });
                    Check("캡처 목록: 한 번 더 보내면 번호를 붙여 새 파일로 저장한다(덮어쓰지 않는다)", opened == 1 && sent != null && sent.Count == 1 && File.Exists(sent[0]) && Path.GetFileName(sent[0]) != "캡처 2026-12-01 10.00.00.png" && Directory.GetFiles(dir).Length == 3,
                        sent == null ? "없음" : Path.GetFileName(sent[0]) + " · 파일 " + Directory.GetFiles(dir).Length + "개");
                    opened = 0;
                    w.SendMany(new List<CaptureItem>());
                    Check("캡처 목록: 고른 것이 없으면 메뉴를 열지 않는다", opened == 0, opened + "번");
                }
                finally
                {
                    w.Close();
                }

                // ── 결과 창: 손질한 그림을 저장하고 메뉴로 ──
                var src = CapGradient(400, 300);
                var ed = CaptureEditor.ForTest(new CaptureResult { Image = src, Region = new Box(0, 0, 400, 300), Title = "시험 화면", Time = new DateTime(2026, 12, 1, 11, 0, 0), Mode = "smart", Scale = 1 });
                try
                {
                    ed.HandleKey(Key.R, NoMods);
                    ed.PressAt(new Point(40, 40), false);
                    ed.DragTo(new Point(240, 160), false);
                    ed.ReleaseAt(new Point(240, 160));
                    opened = 0;
                    sent = null;
                    bool took = ed.HandleKey(Key.M, Ctrl);
                    bool one = took && opened == 1 && sent != null && sent.Count == 1 && File.Exists(sent[0]) && sent[0] == ed.LastSavedForTest;
                    bool marked = false;
                    if (one)
                    {
                        // 네모 테두리가 저장한 파일에 들어 있다(왼쪽 변 x=40, 가운데 높이)
                        var px = Bgra.From(Imaging.Load(sent[0]));
                        marked = !CapPixel(px, 40, 100, 40, 100, 60, 8);
                    }
                    Check("결과 창: Ctrl+M은 손질한 그림을 캡처 폴더에 저장하고 그 파일로 메뉴를 연다(저장했으니 닫을 때 묻지 않는다)", one && marked && !ed.Dirty && ReadPlain(ed.StatusForTest).StartsWith("저장하고 바꿈 메뉴를 열었어요"),
                        opened + "번 · " + marked + " · " + ReadPlain(ed.StatusForTest));
                }
                finally
                {
                    ed.Close();
                }

                // ── 결과 창: AI 도구의 자리와 결과 창 ──
                var aiSrc = CapGradient(300, 200);
                var aiEd = CaptureEditor.ForTest(new CaptureResult { Image = aiSrc, Region = new Box(50, 60, 300, 200), Title = "시험 화면", Time = new DateTime(2026, 12, 1, 12, 0, 0), Mode = "smart", Scale = 1.5 });
                try
                {
                    var more = aiEd.MoreItems();
                    string top = string.Join(",", more.TakeWhile(x => x != null).Select(x => x.Text));
                    Check("결과 창 더 보기: 맨 위 묶음에 글자 뽑기·개인정보 찾기·배경 지우기·화질 개선이 있다(받은 모델이 없으면 지우기 줄은 없다)", top == "글자 뽑기,개인정보 찾아 가리기,배경 지우기,화질 개선"
                        && more.Any(x => x != null && x.Text == "바꿈 메뉴로 보내기") && !more.Any(x => x != null && x.Text.StartsWith("받은 AI 모델 지우기")), top);
                    int before = CaptureStore.Count;
                    var made = CapGradient(600, 400);
                    var opened2 = aiEd.ShowAiResult(made, "화질 개선 2배", "2배로 키웠어요");
                    CaptureStore.WaitIdle(15000);
                    Check("AI 도구의 결과: 새 결과 창에 열고(원래 창은 그대로) 캡처 목록에도 남긴다", opened2 != null && opened2 != aiEd && opened2.PictureSizeForTest.Width == 600 && opened2.TitleForTest == "시험 화면 · 화질 개선 2배"
                        && ReadPlain(opened2.StatusForTest) == "2배로 키웠어요" && aiEd.PictureSizeForTest.Width == 300 && !opened2.Dirty && CaptureStore.Count == before + 1 && ReadPlain(aiEd.StatusForTest).StartsWith("화질 개선 2배 그림을 새 창에"),
                        opened2 == null ? "없음" : opened2.TitleForTest + " · " + opened2.PictureSizeForTest.Width + " · 목록 " + CaptureStore.Count);
                    if (opened2 != null) opened2.Close();
                    Check("AI 도구: 걸리는 시간 어림과 조사", CaptureEditor.SecondsText(2) == "몇 초" && CaptureEditor.SecondsText(35) == "30초" && CaptureEditor.SecondsText(84) == "1분" && CaptureEditor.SecondsText(150) == "1분 넘게"
                        && CaptureEditor.Object("화질 개선") == "화질 개선을" && CaptureEditor.Object("배경 지우기") == "배경 지우기를", CaptureEditor.SecondsText(35) + " " + CaptureEditor.SecondsText(84));
                }
                finally
                {
                    aiEd.Close();
                }

                // ── 고르기 화면: 고른 곳을 그대로 녹화로 ──
                var desk = CaptureUi.DemoDesk();
                Box? where = null, screen = null;
                int ended = 0;
                var ses = new CaptureSession(desk, "smart", true);
                ses.Done = delegate { ended++; };
                ses.Record = delegate (Box r, Box m)
                {
                    where = r;
                    screen = m;
                };
                ses.MoveTo(new Point(700, 300));
                ses.PressAt(new Point(700, 300), 1);
                ses.ReleaseAt(new Point(700, 300), null);
                bool rec = ses.HandleKey(Key.R, NoMods);
                Check("고르기 화면: 고른 뒤 R을 누르면 그 곳을 그대로 녹화로 넘긴다(캡처는 하지 않는다)", rec && where == new Box(174, 204, 952, 300) && screen == new Box(0, 0, 1920, 1080) && ended == 0,
                    (where == null ? "없음" : where.ToString()) + " · 캡처 " + ended + "번");
                where = null;
                ses = new CaptureSession(desk, "area", true);
                ses.Record = delegate (Box r, Box m) { where = r; };
                ses.MoveTo(new Point(300, 300));
                ses.PressAt(new Point(300, 300), 1);
                ses.MoveTo(new Point(340, 500));
                ses.ReleaseAt(new Point(340, 500), null);
                ses.HandleKey(Key.R, NoMods);
                Check("고르기 화면: 한 변이 64픽셀보다 작은 곳은 녹화로 넘기지 않는다", where == null, where == null ? null : where.ToString());
                ses.Cancel();

                // 녹화 테두리·막대를 놓을 자리(창 좌표): 150% 모니터, 그리고 왼쪽에 놓인 둘째 모니터
                Rect part = RecordUi.PartFor(new Box(0, 0, 1920, 1080), new Rect(0, 0, 1280, 720), new Box(300, 150, 600, 300));
                Rect left = RecordUi.PartFor(new Box(-1920, 0, 1920, 1080), new Rect(-1920, 0, 1920, 1080), new Box(-1000, 200, 800, 400));
                Check("고른 곳 녹화: 실제 픽셀 영역을 그 모니터의 창 좌표로 바꾼다(배율 150%, 왼쪽 모니터)", part == new Rect(200, 100, 400, 200) && left == new Rect(-1000, 200, 800, 400), part + " / " + left);
            }
            finally
            {
                CaptureUi.MenuSink = null;
                CaptureStore.Clear();
                CaptureStore.WaitIdle(15000);
            }
        }

        static string CapSizeOf(string path)
        {
            using (var fs = File.OpenRead(path))
            {
                var f = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
                return f.PixelWidth + "×" + f.PixelHeight;
            }
        }
    }
}
