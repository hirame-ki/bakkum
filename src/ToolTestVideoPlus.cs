// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 도구 시험 중 영상 편집 창의 '줄 이름 옆 + 로 넣기'와 '아래 빈 곳 단추'(이슈 #69) 부분: /selftest-tools 시험폴더 video
// 실제 창을 화면 밖에 띄워 누른다. 파일 고르기 창·마이크·음성 만들기는 부르지 않고, 효과음 미리 듣기는 소리를 내지 않는다(VWaveOut.Silent).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Bakkum
{
    static partial class ToolTest
    {
        static string Box(Rect r)
        {
            return r.IsEmpty ? "없음" : r.X.ToString("0") + "," + r.Y.ToString("0") + " " + r.Width.ToString("0") + "×" + r.Height.ToString("0");
        }

        /// 편집 창을 화면 밖에 띄우고 시간 막대가 자리를 잡을 때까지 기다린다
        static VideoEditor OpenEditorOffscreen(string video, double width, double height)
        {
            var a = MenuAction.All.First(x => x.Id == "media");
            var w = VideoEditor.ForPreview(a, new List<string> { video }, "edit", false);
            // 작은 화면에서는 가장 작은 크기가 작업 영역에 맞춰 내려간다(VideoEditor 생성자). 그 크기를 흉내 낸다.
            w.MinWidth = Math.Min(w.MinWidth, width);
            w.MinHeight = Math.Min(w.MinHeight, height);
            w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Left = -30000;
            w.Top = -30000;
            w.Width = width;
            w.Height = height;
            w.ShowActivated = false;
            w.ShowInTaskbar = false;
            w.Show();
            var tl = w.TimelineForTest;
            Pump(delegate { return tl.ActualWidth > 0 && !tl.PlusRect("sound").IsEmpty; }, 20000);
            // 처음 자리 잡기(시간 막대 맞추기·재생 위치)를 마저 처리한다
            Pump(delegate { return false; }, 400);
            return w;
        }

        /// 화면 스레드의 할 일을 낮은 차례(ContextIdle: 칸을 다시 그린 뒤 스크롤 등)까지 처리한다.
        /// Pump는 Background 차례에서 멈춰 그보다 낮은 일을 남긴다. 한가해지지 않아도 0.5초면 빠져나온다.
        static void Settle()
        {
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 150)
            {
                var frame = new DispatcherFrame();
                var guard = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(500) };
                guard.Tick += delegate
                {
                    guard.Stop();
                    frame.Continue = false;
                };
                guard.Start();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate { frame.Continue = false; }));
                Dispatcher.PushFrame(frame);
                guard.Stop();
                Thread.Sleep(15);
            }
        }

        /// 빠른 묶음(videoui): 편집 창만 화면 밖에 띄워 + 단추·아래 단추·접는 구역을 본다. 긴 영상 시험(video)을 다 돌리지 않아도 된다.
        static void VideoUiTests()
        {
            Cli.Print("[영상 편집 창(빠른 묶음)]");
            if (string.IsNullOrEmpty(AppInfo.DataDirOverride))
            {
                Check("자료 폴더를 임시로 바꾸고 시험한다", false, "선생님의 진짜 자료 폴더를 건드리지 않으려고 멈췄어요.");
                return;
            }
            Directory.CreateDirectory(P("videojob"));
            VWaveOut.Silent = true;
            string moving = V("ui_움직임.mp4");
            string tone = V("ui_tone.wav");
            WriteWav(tone, 5.0, delegate (double t) { return 0.2 * Math.Sin(2 * Math.PI * 440 * t); });
            var mp = new VProject { Aspect = "16:9", SourceW = 640, SourceH = 360, Fps = 30, Duck = false };
            mp.Clips.Add(new VClip { Kind = "color", Rgb = 0x2F6FED, Dur = 5 });
            mp.Sounds.Add(new VSound { Kind = "file", Path = tone, Start = 0, In = 0, Out = 5 });
            ExportNow(mp, PlanFor(moving, 640, 360, 0, 5), null);
            var pm = Probe(moving);
            Check("시험용 영상을 만든다(5초)", pm != null && pm.HasVideo && Near(pm.Seconds, 5, 0.2), "");
            if (pm == null) return;
            EditorPlus(moving);
        }

        /// 화면 밖에 띄운 창을 그림으로 남긴다(눈으로 확인)
        static void ShotWindow(Window w, string name)
        {
            var root = (FrameworkElement)VisualTreeHelper.GetChild(w, 0);
            root.UpdateLayout();
            Settle();
            const double scale = 1.5;
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * scale), (int)Math.Ceiling(root.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            rtb.Render(root);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
            string dir = P("videojob");
            Directory.CreateDirectory(dir);
            using (var f = File.Create(Path.Combine(dir, name))) enc.Save(f);
        }

        /// 오른쪽 칸: 소제목마다 접는 구역, 맨 위의 바로가기 줄
        static void PanelSections(VideoEditor w, bool big)
        {
            string size = big ? "보통 창" : "작은 창";
            VideoEditor.ResetSectionsForTest();
            try
            {
                w.TabForTest("sound");
                Settle();
                w.TabForTest("edit");
                Settle();
                var names = w.SectionNamesForTest;
                var jump = w.JumpTextsForTest;
                Check("구역(" + size + "): 편집 칸의 소제목이 구역이 되고, 바로가기 줄에 같은 차례로 나온다", names.Count >= 4 && w.JumpShownForTest && jump.Count == names.Count + 1 && jump.Take(names.Count).SequenceEqual(names) && jump[jump.Count - 1] == "모두 접기",
                    string.Join(" · ", jump));
                Check("구역(" + size + "): 바로가기 줄은 두 줄을 넘지 않는다", w.JumpHeightForTest > 20 && w.JumpHeightForTest <= 70, w.JumpHeightForTest.ToString("0") + "px");
                if (big) ShotWindow(w, "panel_sections_open.png");
                double longPanel = w.PanelScrollableForTest;

                // 바로가기: 맨 끝 구역으로
                string lastName = names[names.Count - 1];
                w.ClickJumpForTest(lastName);
                Settle();
                Check("구역(" + size + "): 바로가기를 누르면 그 구역이 보이는 곳으로 내려가고 불이 켜진다", w.PanelOffsetForTest > 0 && w.SectionTopForTest(lastName) >= -1 && w.JumpLitForTest == lastName,
                    "내려간 만큼 " + w.PanelOffsetForTest.ToString("0") + " · 소제목 자리 " + w.SectionTopForTest(lastName).ToString("0") + " · 불 " + w.JumpLitForTest);
                w.ClickJumpForTest(names[0]);
                Settle();
                Check("구역(" + size + "): 첫 구역 바로가기는 소제목을 칸 맨 위에 둔다", Math.Abs(w.SectionTopForTest(names[0]) - 4) <= 3 || w.PanelOffsetForTest == 0, "소제목 자리 " + w.SectionTopForTest(names[0]).ToString("0"));

                // 접기: 소제목을 누르면 접히고, 칸을 다시 그려도·다른 칸에 다녀와도 그대로
                w.ToggleSectionForTest(names[0]);
                Settle();
                bool shut = !w.SectionOpenForTest(names[0]);
                w.RefreshPanelForTest();
                Settle();
                bool still = !w.SectionOpenForTest(names[0]);
                w.TabForTest("look");
                Settle();
                w.TabForTest("edit");
                Settle();
                Check("구역(" + size + "): 소제목을 누르면 접히고, 다시 그려도·다른 칸에 다녀와도 접힌 채다", shut && still && !w.SectionOpenForTest(names[0]) && w.SectionOpenForTest(names[1]), shut + " · " + still);
                // 접어 둔 구역도 바로가기를 누르면 펴진다
                w.ClickJumpForTest(names[0]);
                Settle();
                Check("구역(" + size + "): 접어 둔 구역은 바로가기를 누르면 펴진다", w.SectionOpenForTest(names[0]), "");

                // 모두 접기: 소제목만 남아 한눈에 보인다(보통 창에서는 내릴 것이 없다)
                w.ClickJumpForTest("모두 접기");
                Settle();
                bool allShut = w.SectionNamesForTest.All(n => !w.SectionOpenForTest(n));
                Check("구역(" + size + "): '모두 접기'를 누르면 다 접히고 단추가 '모두 펴기'로 바뀐다", allShut && w.JumpTextsForTest.Last() == "모두 펴기", "");
                if (big)
                {
                    Check("구역(보통 창): 모두 접으면 편집 칸에서 내려야 하는 길이가 3분의 1 아래로 줄어든다", w.PanelScrollableForTest < longPanel / 3 && longPanel > 100, "펴면 " + longPanel.ToString("0") + "px 더 내려야 함 → 접으면 " + w.PanelScrollableForTest.ToString("0") + "px");
                    ShotWindow(w, "panel_sections_shut.png");
                }
                w.ClickJumpForTest("모두 펴기");
                Settle();
                Check("구역(" + size + "): '모두 펴기'로 다시 다 펴진다", w.SectionNamesForTest.All(n => w.SectionOpenForTest(n)) && w.JumpTextsForTest.Last() == "모두 접기", "");

                // 칸마다: 구역이 셋 이상이면 바로가기 줄이 있고, 둘 이하면 없다
                var seen = new List<string>();
                bool rule = true;
                foreach (string id in new[] { "edit", "subtitle", "deco", "ratio", "sound", "look", "redact", "teacher", "export" })
                {
                    w.TabForTest(id);
                    Settle();
                    int n = w.SectionNamesForTest.Count;
                    if (w.JumpShownForTest != (n >= 3)) rule = false;
                    if (w.JumpHeightForTest > 70) rule = false;
                    seen.Add(id + " " + n + (w.JumpShownForTest ? "(줄 " + w.JumpHeightForTest.ToString("0") + ")" : ""));
                }
                Check("구역(" + size + "): 칸마다 구역이 셋 이상일 때만 바로가기 줄이 있고 두 줄을 넘지 않는다", rule, string.Join(" · ", seen));

                // 자막을 골랐을 때가 구역이 가장 많다
                w.SeekForTest(1.0);
                w.TimelineForTest.Plus("sub");
                Settle();
                var newSub = w.ProjectForTest.Items.FirstOrDefault(i => i.Subtitle);
                Check("구역(" + size + "): 자막을 골랐을 때(구역 " + w.SectionNamesForTest.Count + "개)도 바로가기 줄이 두 줄을 넘지 않는다", newSub != null && w.TabId == "subtitle" && w.SectionNamesForTest.Count >= 8 && w.JumpHeightForTest <= 70, string.Join(" · ", w.JumpTextsForTest) + " · 줄 " + w.JumpHeightForTest.ToString("0"));
                if (big) ShotWindow(w, "panel_sections_subtitle.png");

                // + 로 넣은 것: 그 구역을 접어 두었어도 펴서 설정을 보인다
                w.TabForTest("deco");
                Settle();
                w.SeekForTest(1.0);
                w.TimelineForTest.Plus("deco");
                Settle();
                bool picked = w.ClickPicker("제목 글자");
                Settle();
                if (picked && w.SectionNamesForTest.Contains("고른 것"))
                {
                    Check("구역(" + size + "): 글자를 골랐을 때(구역 " + w.SectionNamesForTest.Count + "개)도 바로가기 줄이 두 줄을 넘지 않는다", w.SectionNamesForTest.Count >= 8 && w.JumpHeightForTest <= 70, string.Join(" · ", w.JumpTextsForTest) + " · 줄 " + w.JumpHeightForTest.ToString("0"));
                    w.ToggleSectionForTest("고른 것");
                    Settle();
                    bool wasShut = !w.SectionOpenForTest("고른 것");
                    w.KeyForTest(Key.Escape);
                    w.TimelineForTest.Plus("deco");
                    Settle();
                    w.ClickPicker("제목 글자");
                    Settle();
                    Check("구역(" + size + "): +로 새로 넣으면 접어 둔 '고른 것' 구역을 펴서 설정을 보인다", wasShut && w.SectionOpenForTest("고른 것") && w.SectionTopForTest("고른 것") >= -8, "접었음 " + wasShut + " · 넣은 것 " + w.ProjectForTest.Items.Count + "개 · 고르기 창 " + w.PickerOpen + " · 펴짐 " + w.SectionOpenForTest("고른 것") + " · 소제목 자리 " + w.SectionTopForTest("고른 것").ToString("0"));
                    if (big) ShotWindow(w, "panel_sections_deco.png");
                }
                if (!picked) Check("구역(" + size + "): +로 글자를 넣을 수 있다", false, "고르기 창에서 '제목'을 누르지 못함 · " + string.Join(",", w.SectionNamesForTest));
            }
            finally
            {
                VideoEditor.ResetSectionsForTest();
            }
        }

        static void EditorPlus(string moving)
        {
            Cli.Print("[영상 편집 창: 줄 이름 옆 + ·아래 빈 곳 단추]");
            PipBlendChecks(moving);
            SpeedCurveChecks(moving);
            VideoEditor w = null;
            try
            {
                w = OpenEditorOffscreen(moving, 1280, 760);
                PlusButtons(w);
                PlusInserts(w);
                FootButtonsWork(w);
                w.Close();
                w = null;
                // 오른쪽 칸의 접는 구역·바로가기 줄
                w = OpenEditorOffscreen(moving, 1280, 760);
                PanelSections(w, true);
                w.Close();
                w = null;
                w = OpenEditorOffscreen(moving, 1060, 580);
                PanelSections(w, false);
                w.Close();
                w = null;
                // 작은 화면(1366×768에 125%면 창이 약 1060×580): 고르기 창·아래 줄이 잘리거나 겹치지 않는다
                w = OpenEditorOffscreen(moving, 1060, 580);
                SmallEditor(w);
            }
            catch (Exception ex)
            {
                Check("영상 편집 창 시험이 끝까지 돈다", false, ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                if (w != null) w.Close();
            }
        }

        // ── 작은 화면: 겹치기 방식 · 가장자리 부드럽게 ──

        static int[] PbAt(byte[] px, int w, int x, int y)
        {
            int i = (y * w + x) * 4;
            return new[] { (int)px[i], (int)px[i + 1], (int)px[i + 2] };
        }

        static bool PbNear(int[] a, int[] b, int tol)
        {
            return Math.Abs(a[0] - b[0]) <= tol && Math.Abs(a[1] - b[1]) <= tol && Math.Abs(a[2] - b[2]) <= tol;
        }

        static string PbSay(int[] a)
        {
            return a[2] + "," + a[1] + "," + a[0];
        }

        /// 한 색 바탕에 가운데 칸만 다른 색인 정사각형 그림 파일(지어낸 그림)
        static string PbPicture(string name, byte back, byte block)
        {
            const int n = 64;
            var px = new byte[n * n * 4];
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    byte v = x >= 24 && x < 40 && y >= 24 && y < 40 ? block : back;
                    int i = (y * n + x) * 4;
                    px[i] = v;
                    px[i + 1] = v;
                    px[i + 2] = v;
                    px[i + 3] = 255;
                }
            }
            string path = V(name);
            SavePng(path, n, n, px);
            return path;
        }

        static List<T> PbFind<T>(DependencyObject root) where T : DependencyObject
        {
            var found = new List<T>();
            var todo = new Stack<DependencyObject>();
            todo.Push(root);
            while (todo.Count > 0)
            {
                var d = todo.Pop();
                var t = d as T;
                if (t != null) found.Add(t);
                int n = VisualTreeHelper.GetChildrenCount(d);
                for (int i = 0; i < n; i++) todo.Push(VisualTreeHelper.GetChild(d, i));
            }
            return found;
        }

        /// 다듬은 소리에서 [a, b]초의 크기(RMS)
        static double ScLoud(VProcessed pr, double a, double b)
        {
            int n = Math.Max(1, (int)((b - a) * VDsp.Rate));
            var buf = new float[n * 2];
            pr.Mix((long)(a * VDsp.Rate), n, buf, 0, 1f);
            double sum = 0;
            for (int i = 0; i < buf.Length; i++) sum += buf[i] * buf[i];
            return Math.Sqrt(sum / buf.Length);
        }

        static VProcessed ScWait(VClip c)
        {
            var pr = VAudioProc.Get(c);
            var clock = Stopwatch.StartNew();
            while (!pr.Ready && !pr.Failed && clock.ElapsedMilliseconds < 30000) Thread.Sleep(20);
            return pr;
        }

        /// 속도 곡선: 시간 셈(길이·오가기·거꾸로), 나누기·다듬기에서 빠르기가 그대로인지, 저장, 소리 길이와 자리, 설정 칸
        static void SpeedCurveChecks(string moving)
        {
            Cli.Print("[속도 곡선]");
            VideoEditor w = null;
            try
            {
                // 곡선이 없으면 예전 셈 그대로
                var plain = new VClip { Path = moving, In = 0.5, Out = 4, Speed = 1.5 };
                double pl;
                bool plOk = plain.LocalOf(2.0, out pl);
                Check("곡선이 없으면 예전 셈 그대로다(길이·원본 시각·거꾸로 셈)", !plain.HasCurve && plain.Length == 3.5 / 1.5 && plain.SourceAt(1) == 0.5 + 1 * 1.5 && plOk && pl == (2.0 - 0.5) / 1.5 && plain.TimeBetween(0.5, 4) == 3.5 / 1.5 && plain.SourceFree(-0.2) == 0.5 - 0.2 * 1.5, plain.Length.ToString("0.####"));
                var odd = new VClip { Path = moving, In = 0.5, Out = 4, Speed = 1.5, Curve = "없는곡선", CurveA = 0.5, CurveB = 4 };
                Check("모르는 곡선 이름은 '없음'으로 본다", !odd.HasCurve && odd.Length == plain.Length, "");

                // 모든 곡선 × 빠르기 × 거꾸로: 길이는 빠르기를 따라 적분한 값, 처음·끝은 원본의 처음·끝, 오가기가 맞고, 원본 시각이 한쪽으로만 흐른다
                bool lenOk = true, endsOk = true, backOk = true, flowOk = true;
                string worst = "";
                foreach (string id in VCurve.Ids)
                {
                    foreach (double sp in new[] { 0.5, 1.0, 2.0 })
                    {
                        foreach (bool rev in new[] { false, true })
                        {
                            var c = new VClip { Path = moving, In = 0.4, Out = 4.6, Speed = sp, Reverse = rev };
                            c.SetCurve(id);
                            double want = 0;
                            const int M = 20000;
                            for (int i = 0; i < M; i++) want += (c.Out - c.In) / M / c.RateAt(c.In + (i + 0.5) * (c.Out - c.In) / M);
                            if (Math.Abs(c.Length - want) > want * 0.002)
                            {
                                lenOk = false;
                                worst = id + " " + sp + "배: " + c.Length.ToString("0.####") + " (적분 " + want.ToString("0.####") + ")";
                            }
                            double first = c.SourceAt(0), last = c.SourceAt(c.Length);
                            if (Math.Abs(first - (rev ? c.Out : c.In)) > 1e-6 || Math.Abs(last - (rev ? c.In : c.Out)) > 1e-6) endsOk = false;
                            double prev = first;
                            for (int i = 1; i <= 200; i++)
                            {
                                double t = c.Length * i / 200, src = c.SourceAt(t), loc;
                                if (rev ? src > prev + 1e-9 : src < prev - 1e-9) flowOk = false;
                                prev = src;
                                if (!c.LocalOf(src, out loc) || Math.Abs(loc - t) > 1e-6) backOk = false;
                            }
                        }
                    }
                }
                Check("곡선의 길이는 자리마다의 빠르기로 원본을 훑은 시간과 같다(다섯 곡선 × 0.5·1·2배 × 거꾸로)", lenOk, worst);
                Check("곡선을 걸어도 조각의 처음·끝은 원본의 처음·끝이다", endsOk, "");
                Check("곡선: 지난 시간 → 원본 시각 → 지난 시간이 제자리로 돌아온다", backOk, "");
                Check("곡선: 원본 시각이 뒤로 가지 않는다(거꾸로 재생이면 앞으로 가지 않는다)", flowOk, "");

                // 곡선의 모양
                var up = new VClip { Path = moving, In = 0, Out = 5 };
                up.SetCurve("up");
                var down = new VClip { Path = moving, In = 0, Out = 5 };
                down.SetCurve("down");
                var slow = new VClip { Path = moving, In = 0, Out = 5 };
                slow.SetCurve("slowmid");
                var fast = new VClip { Path = moving, In = 0, Out = 5 };
                fast.SetCurve("fastmid");
                var wave = new VClip { Path = moving, In = 0, Out = 5 };
                wave.SetCurve("wave");
                Check("점점 빠르게·점점 느리게: 처음과 끝의 빠르기가 반대다", up.RateAt(0) < 0.6 && up.RateAt(5) > 2.4 && down.RateAt(0) > 2.4 && down.RateAt(5) < 0.6 && up.RateAt(2.5) > up.RateAt(1) && down.RateAt(2.5) < down.RateAt(1), up.RateAt(0) + " → " + up.RateAt(5));
                Check("가운데 느리게·가운데 빠르게: 가운데만 다르고 앞뒤는 같다", slow.RateAt(2.5) < 0.5 && slow.RateAt(0.5) == 2 && slow.RateAt(4.5) == 2 && fast.RateAt(2.5) > 2.9 && fast.RateAt(0.5) == 0.6 && fast.RateAt(4.5) == 0.6, slow.RateAt(2.5) + " · " + fast.RateAt(2.5));
                Check("빨랐다 느렸다: 빠르게와 느리게가 두 번 되풀이된다", wave.RateAt(0) > 1.9 && wave.RateAt(1.25) < 0.6 && wave.RateAt(2.5) > 1.9 && wave.RateAt(3.75) < 0.6 && wave.RateAt(5) > 1.9, "");
                Check("빠르기를 2배로 하면 곡선 걸린 조각의 길이가 반이 된다", Near(new Func<double>(delegate { var x = slow.Copy(); x.Speed = 2; return x.Length; })(), slow.Length / 2, 1e-9), "");
                bool named = VCurve.Ids.Length == 5 && VCurve.Ids.All(x => VCurve.NameOf(x) != "" && VCurve.Help(x).StartsWith(VCurve.NameOf(x) + ":")) && VCurve.Help("").StartsWith("곡선 없음");
                Check("곡선마다 이름과 한 줄 설명이 있다", named, string.Join(" · ", VCurve.Names));

                // 나누기: 나눈 두 조각을 이어 보면 나누기 전과 같은 순간에 같은 원본이 나온다(곡선은 원본에 붙어 있다)
                foreach (bool rev in new[] { false, true })
                {
                    var sp1 = new VProject();
                    var one = new VClip { Path = moving, In = 0.2, Out = 4.8, Reverse = rev };
                    one.SetCurve("slowmid");
                    sp1.Clips.Add(one);
                    double total = sp1.Duration;
                    var beforeSrc = new List<double>();
                    for (int i = 0; i <= 40; i++) beforeSrc.Add(one.SourceAt(total * i / 40));
                    var second = sp1.Split(total * 0.37);
                    bool same = second != null && sp1.Clips.Count == 2 && Near(sp1.Duration, total, 1e-6);
                    double offBy = 0;
                    if (same)
                    {
                        for (int i = 0; i <= 40; i++)
                        {
                            double t = total * i / 40, local;
                            int k = sp1.ClipAt(Math.Min(t, total - 1e-7), out local);
                            if (k < 0)
                            {
                                same = false;
                                break;
                            }
                            offBy = Math.Max(offBy, Math.Abs(sp1.Clips[k].SourceAt(local) - beforeSrc[i]));
                        }
                    }
                    Check("곡선 걸린 조각을 나눠도 길이와 장면마다의 빠르기가 그대로다" + (rev ? "(거꾸로)" : ""), same && offBy < 1e-5, "가장 큰 차이 " + offBy.ToString("0.#######") + "초");
                }

                // 다듬기: 앞을 0.5초 자르면 길이가 0.5초 줄고, 남은 부분은 같은 빠르기로 나온다. 원본 밖으로 늘려도 셈이 이어진다.
                var trim = new VClip { Path = moving, In = 1, Out = 4 };
                trim.SetCurve("wave");
                double oldLen = trim.Length, keepSrc = trim.SourceAt(1.2);
                trim.In = trim.SourceFree(0.5);
                Check("곡선 걸린 조각의 앞을 0.5초 자르면 길이가 0.5초 줄고 남은 장면은 그대로다", Near(trim.Length, oldLen - 0.5, 1e-6) && Near(trim.SourceAt(0.7), keepSrc, 1e-6), (oldLen - trim.Length).ToString("0.####"));
                double grown = trim.SourceFree(trim.Length + 0.3);
                Check("곡선 걸린 조각의 뒤를 구간 밖으로 늘리면 끝의 빠르기로 이어진다", grown > 4 && Near(trim.TimeBetween(4, grown), 0.3, 1e-6) && Near(trim.RateAt(grown), trim.RateAt(4), 1e-9), grown.ToString("0.###"));

                // 얹은 것이 그 순간을 따라간다(화면의 [속도 곡선] 단추와 같은 길: Follow → 바꾸기 → 따라가기)
                var fp = new VProject();
                var fc = new VClip { Path = moving, In = 0, Out = 5 };
                fp.Clips.Add(fc);
                var note = new VItem { Kind = "text", Text = "여기", Start = 3.0, End = 3.4 };
                fp.Items.Add(note);
                var follow = fp.Follow();
                fc.SetCurve("up");
                follow();
                double wantAt;
                fc.LocalOf(3.0, out wantAt);
                Check("곡선을 걸면 얹은 글자가 붙어 있던 장면을 따라간다", Near(note.Start, wantAt, 0.02) && Math.Abs(wantAt - 3.0) > 0.2, "3.00 → " + note.Start.ToString("0.00") + " (그 장면 " + wantAt.ToString("0.00") + ")");

                // 저장
                var kp = new VProject();
                var kc = new VClip { Path = moving, In = 1, Out = 3 };
                kc.SetCurve("fastmid");
                kp.Clips.Add(kc);
                string json = kp.ToJson();
                var kb = VProject.FromJson(json).Clips[0];
                Check("저장했다 불러와도 속도 곡선과 걸어 둔 구간이 남는다", kb.HasCurve && kb.Curve == "fastmid" && Near(kb.CurveA, 1, 1e-9) && Near(kb.CurveB, 3, 1e-9) && Near(kb.Length, kc.Length, 1e-9), kb.Curve + " " + kb.CurveA + "~" + kb.CurveB);
                string old = json.Replace("\"Curve\":\"fastmid\",", "").Replace("\"CurveA\":1,", "").Replace("\"CurveB\":3,", "");
                var ko = old == json ? null : VProject.FromJson(old).Clips[0];
                Check("예전에 저장한 편집(이 값이 없는 것)은 곡선 없이 열린다", ko != null && !ko.HasCurve && Near(ko.Length, 2, 1e-9), ko == null ? "지어낸 예전 저장본을 만들지 못함" : ko.Length.ToString("0.###"));

                // 소리: 영상과 같은 시간 셈을 따른다. 시험 영상에 조용한 곳이 있으면(video 묶음의 영상: 1.0~2.2초) 그 자리가 맞는지도 본다.
                var srcTrack = AudioCache.Wait(moving, null);
                var srcGaps = srcTrack.Ready ? VSilence.Find(srcTrack, 0, srcTrack.Seconds, 0, 0.7, 0) : new List<VSilence.Gap>();
                if (srcGaps.Count == 0) Cli.Print("       참고: 이 시험 영상에는 조용한 곳이 없어 소리의 자리는 견주지 못한다(길이만 본다). video 묶음에서 본다.");
                foreach (bool rev in new[] { false, true })
                {
                    var ac = new VClip { Path = moving, In = 0, Out = 5, Reverse = rev };
                    ac.SetCurve("slowmid");
                    var pr = ScWait(ac);
                    if (!pr.Ready)
                    {
                        Check("곡선 걸린 조각의 소리를 만든다" + (rev ? "(거꾸로)" : ""), false, pr.Failed ? "실패" : "30초 안에 끝나지 않음");
                        continue;
                    }
                    Check("곡선 걸린 조각의 소리 길이가 영상 길이와 같다" + (rev ? "(거꾸로)" : ""), Math.Abs(pr.Frames / (double)VDsp.Rate - ac.Length) < 0.02, (pr.Frames / (double)VDsp.Rate).ToString("0.000") + "초 (영상 " + ac.Length.ToString("0.000") + "초)");
                    if (srcGaps.Count == 0) continue;
                    double a0, a1;
                    ac.LocalOf(rev ? srcGaps[0].End : srcGaps[0].Start, out a0);
                    ac.LocalOf(rev ? srcGaps[0].Start : srcGaps[0].End, out a1);
                    double quiet = ScLoud(pr, a0 + 0.12, a1 - 0.12), before = ScLoud(pr, a0 - 0.3, a0 - 0.08), after = ScLoud(pr, a1 + 0.08, a1 + 0.3);
                    Check("곡선 걸린 조각의 소리: 조용한 곳이 영상의 그 장면과 같은 때에 온다" + (rev ? "(거꾸로)" : ""), quiet < 0.004 && before > quiet * 8 && after > quiet * 8 && before > 0.01 && after > 0.01, "조용한 곳 " + a0.ToString("0.00") + "~" + a1.ToString("0.00") + "초 · 크기 " + quiet.ToString("0.0000") + " · 앞 " + before.ToString("0.000") + " · 뒤 " + after.ToString("0.000"));
                }
                var pc = new VClip { Path = moving, In = 0.5, Out = 4.5, Pitch = 3, Speed = 1.5 };
                pc.SetCurve("up");
                var pp = ScWait(pc);
                Check("곡선 + 목소리 높낮이 + 빠르기를 함께 걸어도 소리 길이가 영상 길이와 같다", pp.Ready && Math.Abs(pp.Frames / (double)VDsp.Rate - pc.Length) < 0.02, pp.Ready ? (pp.Frames / (double)VDsp.Rate).ToString("0.000") + "초 (영상 " + pc.Length.ToString("0.000") + "초)" : "만들지 못함");

                // 설정 칸
                w = OpenEditorOffscreen(moving, 1280, 760);
                var clip = w.ProjectForTest.Clips[0];
                w.TabForTest("edit");
                w.SelectForTest(clip.Id);
                Settle();
                Check("조각을 고르면 편집 칸에 '속도 곡선' 구역이 있다", w.SectionNamesForTest.Contains("속도 곡선"), string.Join(" · ", w.SectionNamesForTest));
                var chips = PbFind<RadioButton>(w).Where(x => (x.Content as string) != null && Array.IndexOf(VideoEditor.CurveNames, (string)x.Content) >= 0).ToList();
                Check("속도 곡선 다섯 가지와 '없음'을 고를 수 있고 처음에는 '없음'이다", chips.Count == 6 && chips.Any(x => (string)x.Content == "없음" && x.IsChecked == true), string.Join(" · ", chips.Select(x => (string)x.Content)));
                double len0 = clip.Length;
                var pick = chips.FirstOrDefault(x => (string)x.Content == "가운데 느리게");
                if (pick != null) pick.IsChecked = true;
                Settle();
                clip = w.ProjectForTest.Clips[0];
                bool told = PbFind<TextBlock>(w).Any(x => x.Text != null && x.Text.StartsWith("가운데 느리게:"));
                Check("'가운데 느리게'를 고르면 조각에 걸리고 길이가 바뀌며 무엇을 하는지 한 줄로 알려 준다", clip.Curve == "slowmid" && clip.HasCurve && Math.Abs(clip.Length - len0) > 0.05 && Near(w.ProjectForTest.Duration, clip.Length, 1e-6) && told, len0.ToString("0.00") + "초 → " + clip.Length.ToString("0.00") + "초 · 설명 " + told);
                w.ClickJumpForTest("속도 곡선");
                Settle();
                ShotWindow(w, "panel_speed_curve.png");
                w.UndoForTest();
                Settle();
                clip = w.ProjectForTest.Clips[0];
                Check("되돌리기로 속도 곡선이 없어지고 길이가 돌아온다", !clip.HasCurve && Near(clip.Length, len0, 1e-6), clip.Length.ToString("0.00") + "초");
            }
            catch (Exception ex)
            {
                Check("속도 곡선 시험이 끝까지 돈다", false, ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                if (w != null) w.Close();
            }
        }

        /// 작은 화면의 겹치기 방식과 가장자리 부드럽게: 색 셈, 놓기, 한 장면 그림, 저장·불러오기, 설정 칸
        static void PipBlendChecks(string moving)
        {
            Cli.Print("[작은 화면: 겹치기 방식 · 가장자리 부드럽게]");
            VideoEditor w = null;
            try
            {
                // 색 셈
                Check("겹치기 셈: '밝게'는 검정이 바탕을 바꾸지 않고 흰색은 흰색이 된다", VPx.Mix(1, 100, 0) == 100 && VPx.Mix(1, 100, 255) == 255 && VPx.Mix(1, 100, 128) > 100, VPx.Mix(1, 100, 0) + " · " + VPx.Mix(1, 100, 255) + " · " + VPx.Mix(1, 100, 128));
                Check("겹치기 셈: '어둡게'는 흰색이 바탕을 바꾸지 않고 검정은 검정이 된다", VPx.Mix(2, 100, 255) == 100 && VPx.Mix(2, 100, 0) == 0 && VPx.Mix(2, 100, 128) < 100, VPx.Mix(2, 100, 255) + " · " + VPx.Mix(2, 100, 0) + " · " + VPx.Mix(2, 100, 128));
                Check("겹치기 셈: '빛 더하기'는 더하고 255에서 멈춘다", VPx.Mix(3, 100, 100) == 200 && VPx.Mix(3, 200, 100) == 255 && VPx.Mix(3, 100, 0) == 100, VPx.Mix(3, 100, 100) + " · " + VPx.Mix(3, 200, 100));
                Check("겹치기 셈: '대비'는 중간 회색이 바탕을 거의 바꾸지 않고, 어두운 바탕은 더 어둡게 밝은 바탕은 더 밝게 한다", Math.Abs(VPx.Mix(4, 60, 128) - 60) <= 2 && Math.Abs(VPx.Mix(4, 200, 128) - 200) <= 2 && VPx.Mix(4, 60, 30) < 60 && VPx.Mix(4, 200, 230) > 200, VPx.Mix(4, 60, 128) + " · " + VPx.Mix(4, 200, 128) + " · " + VPx.Mix(4, 60, 30) + " · " + VPx.Mix(4, 200, 230));
                bool range = true;
                for (int mode = 0; mode <= 4; mode++)
                {
                    for (int d = 0; d < 256; d += 5)
                    {
                        for (int c = 0; c < 256; c += 5)
                        {
                            int v = VPx.Mix(mode, d, c);
                            if (v < 0 || v > 255) range = false;
                        }
                    }
                }
                Check("겹치기 셈: 어떤 값이든 0~255를 벗어나지 않는다", range, "");
                Check("겹치기 이름: 빈 값·모르는 이름은 '보통'이다", VPx.BlendOf(null) == 0 && VPx.BlendOf("") == 0 && VPx.BlendOf("없는것") == 0 && VPx.BlendOf("screen") == 1 && VPx.BlendOf("multiply") == 2 && VPx.BlendOf("add") == 3 && VPx.BlendOf("overlay") == 4, "");

                // 놓기: 보통 + 부드럽게 0이면 예전 그림과 한 바이트도 다르지 않다(빠른 길을 그대로 쓴다)
                const int SW = 40, SH = 30, DW = 96, DH = 64;
                var src = new byte[SW * SH * 4];
                for (int i = 0; i < src.Length; i++) src[i] = (byte)((i * 37 + (i >> 3) * 11) & 255);
                var m = Matrix.Identity;
                m.Scale(1.5, 1.5);
                m.Translate(10, 8);
                bool sameAll = true;
                foreach (bool oval in new[] { false, true })
                {
                    var d1 = new byte[DW * DH * 4];
                    var d2 = new byte[DW * DH * 4];
                    for (int i = 0; i < d1.Length; i++) d1[i] = d2[i] = 90;
                    VPx.Place(src, SW, SH, new Rect(0, 0, SW, SH), d1, DW, DH, m, 0.8, oval, null);
                    VPx.Place(src, SW, SH, new Rect(0, 0, SW, SH), d2, DW, DH, m, 0.8, oval, null, 0, 0);
                    for (int i = 0; i < d1.Length; i++)
                    {
                        if (d1[i] != d2[i]) sameAll = false;
                    }
                }
                Check("놓기: '보통'이고 부드럽게가 0이면 예전 그림과 한 바이트도 다르지 않다", sameAll, "");

                // 놓기: 가장자리 부드럽게(네모). 흰 그림 40×40을 검은 바탕 (20,20)에 놓고 폭 10으로 흐린다.
                var white = new byte[40 * 40 * 4];
                for (int i = 0; i < white.Length; i++) white[i] = 255;
                var t20 = Matrix.Identity;
                t20.Translate(20, 20);
                var soft = new byte[80 * 80 * 4];
                VPx.Place(white, 40, 40, new Rect(0, 0, 40, 40), soft, 80, 80, t20, 1, false, null, 0, 10);
                bool rising = true;
                for (int x = 21; x <= 40; x++)
                {
                    if (PbAt(soft, 80, x, 40)[0] < PbAt(soft, 80, x - 1, 40)[0]) rising = false;
                }
                int e0 = PbAt(soft, 80, 20, 40)[0], e5 = PbAt(soft, 80, 25, 40)[0], mid = PbAt(soft, 80, 40, 40)[0], outside = PbAt(soft, 80, 19, 40)[0], top = PbAt(soft, 80, 40, 20)[0];
                Check("가장자리 부드럽게(네모): 가장자리는 거의 바탕, 안쪽으로 갈수록 진해져 가운데는 그대로다", e0 < 30 && e5 > 60 && e5 < 220 && mid == 255 && outside == 0 && top < 30 && rising, "가장자리 " + e0 + " · 5칸 안 " + e5 + " · 가운데 " + mid + " · 위쪽 가장자리 " + top);
                var softO = new byte[80 * 80 * 4];
                VPx.Place(white, 40, 40, new Rect(0, 0, 40, 40), softO, 80, 80, t20, 1, true, null, 0, 10);
                int o0 = PbAt(softO, 80, 21, 40)[0], oMid = PbAt(softO, 80, 40, 40)[0], oCorner = PbAt(softO, 80, 22, 22)[0], o5 = PbAt(softO, 80, 26, 40)[0];
                Check("가장자리 부드럽게(동그라미): 둘레는 거의 바탕, 가운데는 그대로, 원 밖은 그리지 않는다", o0 < 40 && o5 > 60 && o5 < 230 && oMid == 255 && oCorner == 0, "둘레 " + o0 + " · 안쪽 " + o5 + " · 가운데 " + oMid + " · 모서리 " + oCorner);

                // 한 장면 그림: 색 바탕 위에 지어낸 그림을 작은 화면으로 얹는다(미리 보기와 내보내기가 함께 쓰는 그리기)
                string blackPic = PbPicture("pb_검정바탕.png", 0, 255), whitePic = PbPicture("pb_흰바탕.png", 255, 0), allWhite = PbPicture("pb_흰색.png", 255, 255);
                var pp = new VProject { Aspect = "16:9", SourceW = 320, SourceH = 180, Fps = 30, Duck = false };
                pp.Clips.Add(new VClip { Kind = "color", Rgb = 0x6496C8, Dur = 2 });
                var pip = new VItem { Kind = "pip", Path = blackPic, Start = 0, End = 2, X = 0.5, Y = 0.5, W = 0.3, Border = false, In = "none", Out = "none" };
                pp.Items.Add(pip);
                var shots = new Dictionary<string, byte[]>();
                string drawErr = null;
                try
                {
                    WinRtCall.Mta(delegate
                    {
                        using (var r = new VRenderer(320, 180, true))
                        {
                            int ver = 1;
                            Action<string> take = delegate (string name)
                            {
                                r.Use(VProject.FromJson(pp.ToJson()), ver++);
                                shots[name] = (byte[])r.Frame(0.5).Clone();
                            };
                            take("보통");
                            pip.Blend = "screen";
                            take("밝게");
                            pip.Blend = "add";
                            take("더하기");
                            pip.Blend = "multiply";
                            pip.Path = whitePic;
                            take("어둡게");
                            pip.Blend = "screen";
                            pip.Path = allWhite;
                            pip.Opacity = 0.5;
                            take("밝게반");
                            pip.Blend = "";
                            pip.Opacity = 1;
                            pip.Feather = 0.25;
                            take("부드럽게");
                            pip.Circle = true;
                            take("동그라미부드럽게");
                        }
                        return 0;
                    });
                }
                catch (Exception ex)
                {
                    drawErr = ex.GetType().Name + ": " + ex.Message;
                }
                Check("한 장면을 그린다(색 바탕 + 작은 화면)", drawErr == null && shots.Count == 7, drawErr ?? "");
                if (drawErr == null && shots.Count == 7)
                {
                    // 작은 화면은 가운데 96×96(가로 112~208, 세로 42~138). 그림의 가운데 칸은 24×24(가로 148~172, 세로 78~102).
                    int[] bg = PbAt(shots["보통"], 320, 8, 8), black = { 0, 0, 0 }, wht = { 255, 255, 255 };
                    int[] nEdge = PbAt(shots["보통"], 320, 122, 52), nMid = PbAt(shots["보통"], 320, 160, 90);
                    Check("보통: 얹은 그림이 그대로 보인다(검은 바탕이 바탕 화면을 가린다)", PbNear(nEdge, black, 3) && PbNear(nMid, wht, 3) && !PbNear(bg, black, 40), "검은 곳 " + PbSay(nEdge) + " · 가운데 " + PbSay(nMid) + " · 바탕 " + PbSay(bg));
                    int[] sEdge = PbAt(shots["밝게"], 320, 122, 52), sMid = PbAt(shots["밝게"], 320, 160, 90);
                    Check("밝게: 그림의 검은 곳이 사라지고(바탕 화면 그대로) 흰 곳은 남는다", PbNear(sEdge, bg, 2) && PbNear(sMid, wht, 3), "검은 곳 " + PbSay(sEdge) + " · 가운데 " + PbSay(sMid));
                    int[] aEdge = PbAt(shots["더하기"], 320, 122, 52), aMid = PbAt(shots["더하기"], 320, 160, 90);
                    Check("빛 더하기: 검은 곳은 바탕 화면 그대로, 흰 곳은 흰색", PbNear(aEdge, bg, 2) && PbNear(aMid, wht, 3), "검은 곳 " + PbSay(aEdge) + " · 가운데 " + PbSay(aMid));
                    int[] mEdge = PbAt(shots["어둡게"], 320, 122, 52), mMid = PbAt(shots["어둡게"], 320, 160, 90);
                    Check("어둡게: 그림의 흰 곳이 사라지고(바탕 화면 그대로) 검은 곳은 남는다", PbNear(mEdge, bg, 2) && PbNear(mMid, black, 3), "흰 곳 " + PbSay(mEdge) + " · 가운데 " + PbSay(mMid));
                    int[] hMid = PbAt(shots["밝게반"], 320, 160, 90), hWant = { (bg[0] + 255) / 2, (bg[1] + 255) / 2, (bg[2] + 255) / 2 };
                    Check("겹치기 방식에도 투명도가 그대로 먹는다(밝게 + 50%)", PbNear(hMid, hWant, 4), PbSay(hMid) + " · 기대 " + PbSay(hWant));
                    int[] fEdge = PbAt(shots["부드럽게"], 320, 113, 90), fIn = PbAt(shots["부드럽게"], 320, 124, 90), fMid = PbAt(shots["부드럽게"], 320, 160, 90), fOut = PbAt(shots["부드럽게"], 320, 108, 90);
                    Check("가장자리 부드럽게: 가장자리는 바탕 화면에 스며들고 가운데는 또렷하다", PbNear(fEdge, bg, 30) && fIn[2] > bg[2] + 20 && fIn[2] < 250 && PbNear(fMid, wht, 3) && PbNear(fOut, bg, 2), "가장자리 " + PbSay(fEdge) + " · 조금 안 " + PbSay(fIn) + " · 가운데 " + PbSay(fMid));
                    int[] cRim = PbAt(shots["동그라미부드럽게"], 320, 114, 90), cMid = PbAt(shots["동그라미부드럽게"], 320, 160, 90), cCorner = PbAt(shots["동그라미부드럽게"], 320, 116, 46);
                    Check("동그랗게 + 가장자리 부드럽게: 둘레가 스며들고 원 밖은 바탕 화면이다", PbNear(cRim, bg, 40) && PbNear(cMid, wht, 3) && PbNear(cCorner, bg, 2), "둘레 " + PbSay(cRim) + " · 가운데 " + PbSay(cMid) + " · 모서리 " + PbSay(cCorner));
                    foreach (var name in new[] { "보통", "밝게", "어둡게", "부드럽게", "동그라미부드럽게" }) SavePng(Path.Combine(P("videojob"), "pip_" + name + ".png"), 320, 180, shots[name]);
                }

                // 테두리: 바탕을 지웠거나 섞어 겹쳤거나 가장자리를 흐린 작은 화면에는 그리지 않는다
                Check("테두리를 그리지 않는 경우: 초록 화면 지우기 · 겹치기 방식 · 가장자리 부드럽게", !new VItem { Kind = "pip" }.PipBare() && new VItem { Kind = "pip", Chroma = true }.PipBare() && new VItem { Kind = "pip", Blend = "screen" }.PipBare() && new VItem { Kind = "pip", Feather = 0.1 }.PipBare() && !new VItem { Kind = "pip", Blend = null }.PipBare(), "");

                // 저장·불러오기
                var keep = new VProject { Aspect = "16:9", SourceW = 320, SourceH = 180 };
                keep.Clips.Add(new VClip { Kind = "color", Rgb = 0x6496C8, Dur = 2 });
                keep.Items.Add(new VItem { Kind = "pip", Path = blackPic, Start = 0, End = 2, Blend = "multiply", Feather = 0.2 });
                string json = keep.ToJson();
                var back = VProject.FromJson(json).Items[0];
                Check("저장했다 불러와도 겹치기 방식·가장자리 부드럽게가 남는다", back.Blend == "multiply" && Near(back.Feather, 0.2, 0.0001), back.Blend + " · " + back.Feather);
                string old = json.Replace("\"Blend\":\"multiply\",", "").Replace("\"Feather\":0.2,", "");
                var olden = old == json ? null : VProject.FromJson(old).Items[0];
                Check("예전에 저장한 편집(이 값이 없는 것)은 '보통'·부드럽게 0으로 열린다", olden != null && VPx.BlendOf(olden.Blend) == 0 && olden.Feather == 0 && !olden.PipBare(), olden == null ? "지어낸 예전 저장글을 만들지 못함" : (olden.Blend ?? "(없음)") + " · " + olden.Feather);

                // 설정 칸
                w = OpenEditorOffscreen(moving, 1280, 760);
                var item = new VItem { Kind = "pip", Path = blackPic, Start = 0, End = 2, X = 0.5, Y = 0.5, W = 0.3 };
                w.ProjectForTest.Items.Add(item);
                w.SelectForTest(item.Id);
                Settle();
                Check("작은 화면을 고르면 설정 칸에 '겹치기' 구역이 있다", w.SectionNamesForTest.Contains("겹치기"), string.Join(" · ", w.SectionNamesForTest));
                Check("작은 화면을 골라도 바로가기 줄은 두 줄을 넘지 않는다", w.JumpHeightForTest < 70, w.JumpHeightForTest.ToString("0"));
                var chips = PbFind<RadioButton>(w).Where(x => (x.Content as string) != null && Array.IndexOf(VideoEditor.BlendNames, (string)x.Content) >= 0).ToList();
                Check("겹치기 방식 다섯 가지를 고를 수 있고 처음에는 '보통'이다", chips.Count == 5 && chips.Any(x => (string)x.Content == "보통" && x.IsChecked == true), string.Join(" · ", chips.Select(x => (string)x.Content + (x.IsChecked == true ? "✓" : ""))));
                var bright = chips.FirstOrDefault(x => (string)x.Content == "밝게");
                if (bright != null) bright.IsChecked = true;
                Settle();
                bool told = PbFind<TextBlock>(w).Any(x => x.Text != null && x.Text.StartsWith("밝게: 검은 곳이 사라져요"));
                Check("'밝게'를 고르면 그 값이 들어가고 무엇을 하는지 한 줄로 알려 준다", item.Blend == "screen" && told, item.Blend + " · 설명 " + told);
                // 글자 칸은 줄이 낱말 가운데서 끊기지 않게 보이지 않는 글자를 끼워 두므로, 글자만 모아 견준다
                bool slider = PbFind<TextBlock>(w).Any(x => x.Text != null && new string(x.Text.Where(char.IsLetter).ToArray()) == "가장자리부드럽게") && PbFind<Slider>(w).Count > 0;
                Check("설정 칸에 '가장자리 부드럽게' 조절이 있다", slider, "");
                w.UndoForTest();
                Settle();
                Check("되돌리기로 겹치기 방식이 돌아온다", VPx.BlendOf(item.Blend) == 0 || VPx.BlendOf(w.ProjectForTest.Items.Where(x => x.Id == item.Id).Select(x => x.Blend).FirstOrDefault()) == 0, "");
                if (bright != null) bright.IsChecked = true;
                Settle();
                w.ClickJumpForTest("겹치기");
                Settle();
                ShotWindow(w, "panel_pip_blend.png");
            }
            catch (Exception ex)
            {
                Check("작은 화면 겹치기 시험이 끝까지 돈다", false, ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                if (w != null) w.Close();
            }
        }

        static void PlusButtons(VideoEditor w)
        {
            var tl = w.TimelineForTest;
            var kinds = new[] { "sub", "deco", "sound" };
            var rects = kinds.Select(k => tl.PlusRect(k)).ToList();
            bool inHead = rects.All(r => !r.IsEmpty && r.Left >= 0 && r.Right <= VTimeline.HeadW && r.Top >= 0 && r.Bottom <= tl.ActualHeight + 0.5);
            bool apart = !rects[0].IntersectsWith(rects[1]) && !rects[1].IntersectsWith(rects[2]) && !rects[0].IntersectsWith(rects[2]);
            Check("+ 단추: 자막·글자·그림·소리 줄 이름 옆에 겹치지 않고(글자·그림이 없어도 그 줄이 있다)", inHead && apart && w.ProjectForTest.Items.Count == 0, string.Join(" / ", rects.Select(r => Box(r))));

            bool hits = true;
            foreach (var k in kinds)
            {
                var r = tl.PlusRect(k);
                if (tl.PlusAt(new Point(r.X + r.Width / 2, r.Y + r.Height / 2)) != k) hits = false;
                // 그린 것보다 사방 3씩 넓게 받는다
                if (tl.PlusAt(new Point(r.Right + 2, r.Y + r.Height / 2)) != k) hits = false;
            }
            var sr = rects[0];
            bool elsewhere = tl.PlusAt(new Point(VTimeline.HeadW + 30, sr.Y + sr.Height / 2)) == null && tl.PlusAt(new Point(8, sr.Y + sr.Height / 2)) == null;
            Check("+ 를 누른 자리는 그 줄의 + 로 알아듣고, 줄 이름·시간 막대는 + 가 아니다", hits && elsewhere && tl.Plus != null, null);

            // + 에 마우스: 넣을 자리를 옅게, 말풍선은 그 자리를 가리지 않는다
            w.SeekForTest(1.0);
            tl.ShowPlusHover("deco");
            var g = tl.PlusGhostRect();
            var pr = tl.PlusRect("deco");
            bool place = !g.IsEmpty && Near(g.Left, tl.X(1.0), 0.6) && Near(g.Right, tl.X(4.0) - 1, 0.6) && g.Top < pr.Top;
            Check("+ 에 마우스: 넣을 자리(재생 위치부터 3초, 첫 칸)를 옅게 보인다", place, Box(g) + " · 1초 자리 " + tl.X(1.0).ToString("0"));
            bool clear = true;
            string where = "";
            foreach (double t in new[] { 0.0, 0.1, 1.0, 4.9 })
            {
                w.SeekForTest(t);
                foreach (var k in kinds)
                {
                    tl.ShowPlusHover(k);
                    var gr = tl.PlusGhostRect();
                    var tip = tl.PlusTipRect();
                    var seen = gr.IsEmpty ? Rect.Empty : new Rect(Math.Max(VTimeline.HeadW, gr.Left), gr.Top, Math.Max(0, gr.Right - Math.Max(VTimeline.HeadW, gr.Left)), gr.Height);
                    bool ok = !tip.IsEmpty && tip.Left >= 0 && tip.Right <= tl.ActualWidth + 0.5 && (seen.IsEmpty || seen.Width <= 0 || !seen.IntersectsWith(tip));
                    if (!ok)
                    {
                        clear = false;
                        where += " " + k + "@" + t + " 자리 " + Box(gr) + " 말풍선 " + Box(tip);
                    }
                }
            }
            tl.ShowPlusHover(null);
            Check("+ 말풍선은 넣을 자리를 가리지 않고 시간 막대 안에", clear, where.Trim());
        }

        static void PlusInserts(VideoEditor w)
        {
            var tl = w.TimelineForTest;
            // ── 자막 + : 바로 넣고 고른다 ──
            w.SeekForTest(1.0);
            tl.Plus("sub");
            Settle();
            var sub = w.ProjectForTest.Items.FirstOrDefault(i => i.Subtitle);
            Check("자막 + : 재생 위치(1초)에 자막을 바로 넣고 고른다", sub != null && Near(sub.Start, 1.0, 0.01) && Near(sub.End, 3.5, 0.01) && w.SelectedId == sub.Id && w.TabId == "subtitle" && !w.PickerOpen,
                sub == null ? "안 들어감" : sub.Start.ToString("0.00") + "~" + sub.End.ToString("0.00") + " · 칸 " + w.TabId);
            var foot = w.FootButtons();
            Check("자막을 고르면 아래 빈 곳에 [여기서 시작][여기서 끝][다음 자막][음성으로]", foot.SequenceEqual(new[] { "여기서 시작", "여기서 끝", "다음 자막", "음성으로" }), string.Join(",", foot));
            w.UndoForTest();
            Settle();
            Check("자막 + 는 되돌리기로 빠지고 아래 단추도 사라진다", !w.ProjectForTest.Items.Any(i => i.Subtitle) && w.FootButtons().Count == 0, w.FootButtons().Count + "개");

            // ── 글자·그림 + : 고르기 창 ──
            w.SeekForTest(2.0);
            tl.Plus("deco");
            Settle();
            var card = w.PickerRectForTest();
            var plus = w.PlusInWindowForTest("deco");
            var shell = w.ShellSizeForTest;
            bool inside = !card.IsEmpty && card.Left >= 7.5 && card.Top >= 7.5 && card.Right <= shell.Width - 7.5 && card.Bottom <= shell.Height - 7.5;
            Check("글자·그림 + : 고르기 창이 창 안에, + 를 가리지 않고 뜬다", w.PickerOpen && w.PickerKind == "deco" && inside && !card.IntersectsWith(plus), "창 " + Box(card) + " · + " + Box(plus) + " · 바탕 " + shell.Width.ToString("0") + "×" + shell.Height.ToString("0"));
            w.KeyForTest(Key.T);
            w.KeyForTest(Key.Delete);
            Settle();
            Check("고르기 창이 떠 있는 동안 단축키(T·Delete)는 듣지 않는다", w.PickerOpen && w.ProjectForTest.Items.Count == 0, null);
            w.KeyForTest(Key.Escape);
            Settle();
            Check("Esc 로 고르기 창이 닫히고 아무것도 넣지 않는다", !w.PickerOpen && w.ProjectForTest.Items.Count == 0, null);
            tl.Plus("deco");
            Settle();
            w.ClickOutsidePickerForTest();
            Settle();
            Check("고르기 창 바깥을 누르면 닫힌다", !w.PickerOpen && w.ProjectForTest.Items.Count == 0, null);

            tl.Plus("deco");
            Settle();
            bool clicked = w.ClickPicker("별");
            Settle();
            Settle();
            var star = w.ProjectForTest.Items.FirstOrDefault(i => i.Kind == "sticker");
            Check("스티커를 고르면 재생 위치(2초)에 넣고 창을 닫고 고른다", clicked && star != null && star.Sticker == "star" && Near(star.Start, 2.0, 0.01) && star.End > star.Start && !w.PickerOpen && w.SelectedId == star.Id && w.TabId == "deco",
                star == null ? "안 들어감" : star.Sticker + " " + star.Start.ToString("0.00") + "~" + star.End.ToString("0.00"));
            Check("+ 로 넣으면 오른쪽 칸을 넣은 것의 설정까지 내려 보인다", w.PanelOffsetForTest > 50, w.PanelOffsetForTest.ToString("0"));
            foot = w.FootButtons();
            Check("글자·그림을 고르면 아래 빈 곳에 [여기서 시작][여기서 끝][맨 앞으로][맨 뒤로]", foot.SequenceEqual(new[] { "여기서 시작", "여기서 끝", "맨 앞으로", "맨 뒤로" }), string.Join(",", foot));

            // 넣을 자리 미리 보기는 실제로 들어갈 칸을 셈한다: 2초에는 첫 칸(별)이 차 있어 새 칸, 0.5초에는 첫 칸
            int lanes;
            w.SeekForTest(2.0);
            int at2 = tl.PlusLaneForTest("deco", out lanes);
            tl.ShowPlusHover("deco");
            var g2 = tl.PlusGhostRect();
            tl.ShowPlusHover(null);
            w.SeekForTest(0.5);
            int at05 = tl.PlusLaneForTest("deco", out lanes);
            var dp = tl.PlusRect("deco");
            var sp = tl.PlusRect("sound");
            Check("넣을 자리 미리 보기: 칸이 차 있으면 새 칸, 비어 있으면 그 칸(넣은 뒤와 같게)", lanes == 1 && at2 == 1 && at05 == 0, "2초 " + at2 + "번 칸 · 0.5초 " + at05 + "번 칸 · 칸 " + lanes);
            Check("새 칸이 생길 때도 넣을 자리는 그 줄 안에(아랫줄을 침범하지 않는다)", !g2.IsEmpty && g2.Top < dp.Top && g2.Bottom < sp.Top, Box(g2) + " · 소리 + " + Box(sp));

            w.SeekForTest(2.0);
            tl.Plus("deco");
            Settle();
            clicked = w.ClickPicker("화살표");
            Settle();
            Check("도형도 고르기 창에서 넣는다", clicked && w.ProjectForTest.Items.Count(i => i.Kind == "shape") == 1 && !w.PickerOpen, null);
            w.UndoForTest();
            Settle();
            Check("고르기 창으로 넣은 것도 되돌리기로 빠진다", w.ProjectForTest.Items.Count(i => i.Kind == "shape") == 0 && w.ProjectForTest.Items.Count(i => i.Kind == "sticker") == 1, null);

            // ── 소리 + : 효과음 ──
            w.SeekForTest(1.0);
            tl.Plus("sound");
            Settle();
            card = w.PickerRectForTest();
            plus = w.PlusInWindowForTest("sound");
            inside = !card.IsEmpty && card.Left >= 7.5 && card.Top >= 7.5 && card.Right <= shell.Width - 7.5 && card.Bottom <= shell.Height - 7.5;
            Check("소리 + : 고르기 창이 창 안에, + 를 가리지 않고 뜬다", w.PickerOpen && w.PickerKind == "sound" && inside && !card.IntersectsWith(plus), "창 " + Box(card) + " · + " + Box(plus));
            int sounds = w.ProjectForTest.Sounds.Count;
            bool heard = w.ClickPicker("'정답' 미리 듣기");
            Settle();
            Check("효과음 ▶ 미리 듣기는 넣지 않고 창도 그대로", heard && w.PickerOpen && w.ProjectForTest.Sounds.Count == sounds, null);
            clicked = w.ClickPicker("딩동");
            Settle();
            var ding = w.ProjectForTest.Sounds.LastOrDefault();
            Check("효과음을 고르면 재생 위치(1초)에 넣고 창을 닫고 고른다", clicked && w.ProjectForTest.Sounds.Count == sounds + 1 && ding != null && ding.Kind == "effect" && Near(ding.Start, 1.0, 0.01) && !w.PickerOpen && w.SelectedId == ding.Id && w.TabId == "sound",
                ding == null ? "안 들어감" : ding.Name + " " + ding.Start.ToString("0.00"));
            foot = w.FootButtons();
            Check("소리를 고르면 아래 빈 곳에 [여기서 시작][여기서 끝]", foot.SequenceEqual(new[] { "여기서 시작", "여기서 끝" }), string.Join(",", foot));
        }

        static void FootButtonsWork(VideoEditor w)
        {
            var tl = w.TimelineForTest;
            // ── 소리: 여기서 끝(재생 위치까지만 들리게) ──
            var ding = w.ProjectForTest.Sounds.Last();
            string id = ding.Id;
            double outBefore = ding.Out;
            w.SelectForTest(id);
            w.SeekForTest(0.5);
            w.ClickFoot("여기서 끝");
            Settle();
            var s = w.ProjectForTest.Sounds.First(x => x.Id == id);
            Check("소리 [여기서 끝]: 재생 위치가 소리 앞이면 바꾸지 않는다", Near(s.Out, outBefore, 1e-6), s.Out.ToString("0.000"));
            double keep = Math.Min(0.3, (s.Out - s.In) / 2);
            w.SeekForTest(1.0 + keep);
            w.ClickFoot("여기서 끝");
            Settle();
            s = w.ProjectForTest.Sounds.First(x => x.Id == id);
            Check("소리 [여기서 끝]: 재생 위치까지만 들리게 뒤를 자른다", Near(s.Out - s.In, keep, 0.01) && !s.Loop, (s.Out - s.In).ToString("0.000") + "초");
            w.UndoForTest();
            Settle();
            s = w.ProjectForTest.Sounds.First(x => x.Id == id);
            Check("소리 [여기서 끝]도 되돌리기로 돌아온다", Near(s.Out, outBefore, 1e-6), s.Out.ToString("0.000"));
            w.SelectForTest(id);
            w.SeekForTest(0.7);
            w.ClickFoot("여기서 시작");
            Settle();
            s = w.ProjectForTest.Sounds.First(x => x.Id == id);
            Check("소리 [여기서 시작]: 재생 위치에서 시작", Near(s.Start, 0.7, 0.01), s.Start.ToString("0.00"));

            // 소리 끝을 정할 수 없는 까닭
            var probe = new VSound { Start = 1, In = 0.5, Out = 2 };
            Check("소리 끝 까닭: 시작 앞·파일보다 길게는 안 되고, 그 사이는 된다",
                VideoEditor.SoundEndProblem(probe, 1.05, 3) != null && VideoEditor.SoundEndProblem(probe, 4, 3) != null && VideoEditor.SoundEndProblem(probe, 2.5, 3) == null, null);
            string loopWhy = VideoEditor.SoundEndProblem(new VSound { Start = 1, In = 0.5, Out = 2, Loop = true }, 4, 3) ?? "";
            Check("소리 끝 까닭: 되풀이하는 음악은 그 까닭을 따로 알린다", loopWhy.Contains("되풀이"), loopWhy);

            // ── 자막: 여기서 시작·끝, 다음 자막 ──
            w.SeekForTest(0.5);
            tl.Plus("sub");
            Settle();
            string a = w.SelectedId;
            w.SeekForTest(3.2);
            tl.Plus("sub");
            Settle();
            string b = w.SelectedId;
            w.SelectForTest(a);
            w.SeekForTest(0.8);
            w.ClickFoot("여기서 시작");
            Settle();
            w.SeekForTest(2.0);
            w.ClickFoot("여기서 끝");
            Settle();
            var sa = w.ProjectForTest.FindItem(a);
            Check("자막 [여기서 시작]·[여기서 끝]: 재생 위치로", sa != null && Near(sa.Start, 0.8, 0.01) && Near(sa.End, 2.0, 0.01), sa == null ? "없음" : sa.Start.ToString("0.00") + "~" + sa.End.ToString("0.00"));
            w.ClickFoot("다음 자막");
            Settle();
            Check("자막 [다음 자막]: 다음 자막을 고르고 그리로 간다", w.SelectedId == b && w.ProjectForTest.Items.Count(i => i.Subtitle) == 2, null);

            // ── 글자·그림: 맨 앞으로·맨 뒤로 ──
            w.SeekForTest(1.0);
            tl.Plus("deco");
            Settle();
            w.ClickPicker("하트");
            Settle();
            var star = w.ProjectForTest.Items.First(i => i.Kind == "sticker" && i.Sticker == "star");
            string starId = star.Id;
            w.SelectForTest(starId);
            w.ClickFoot("맨 앞으로");
            Settle();
            bool front = w.ProjectForTest.Items.Last().Id == starId;
            w.ClickFoot("맨 뒤로");
            Settle();
            bool back = w.ProjectForTest.Items.First().Id == starId;
            Check("글자·그림 [맨 앞으로]·[맨 뒤로]: 그리는 차례가 바뀐다", front && back, front + "/" + back);

            // 고른 것이 없으면 아래 단추도 없다
            w.SelectForTest(null);
            Settle();
            Check("고른 것이 없으면 아래 빈 곳 단추도 없다", w.FootButtons().Count == 0, string.Join(",", w.FootButtons()));

            // 긴 상태 글이 와도 아래 줄이 잘리지 않는다
            w.SelectForTest(a);
            Settle();
            w.StatusForTest(string.Concat(Enumerable.Repeat("상태 글이 아주 길게 이어져도 아래 단추를 밀어내지 않아요. ", 6)));
            Settle();
            string clip = w.FootClippedForTest();
            Check("긴 상태 글이 와도 아래 단추·글이 잘리지 않는다(넘치면 … 으로)", clip == null && w.FootButtons().Count == 4, clip);
        }

        static void SmallEditor(VideoEditor w)
        {
            var tl = w.TimelineForTest;
            var shell = w.ShellSizeForTest;
            var kinds = new[] { "sub", "deco", "sound" };
            var rects = kinds.Select(k => tl.PlusRect(k)).ToList();
            bool inHead = rects.All(r => !r.IsEmpty && r.Right <= VTimeline.HeadW && r.Top >= 0 && r.Bottom <= tl.ActualHeight + 0.5);
            bool apart = !rects[0].IntersectsWith(rects[1]) && !rects[1].IntersectsWith(rects[2]) && !rects[0].IntersectsWith(rects[2]);
            Check("작은 창(" + shell.Width.ToString("0") + "×" + shell.Height.ToString("0") + "): + 단추가 겹치지 않고 시간 막대 안에", inHead && apart, string.Join(" / ", rects.Select(r => Box(r))));
            foreach (var k in new[] { "deco", "sound" })
            {
                w.SeekForTest(1.0);
                tl.Plus(k);
                Settle();
                var card = w.PickerRectForTest();
                var plus = w.PlusInWindowForTest(k);
                bool inside = !card.IsEmpty && card.Left >= 7.5 && card.Top >= 7.5 && card.Right <= shell.Width - 7.5 && card.Bottom <= shell.Height - 7.5;
                Check("작은 창: " + (k == "deco" ? "글자·그림" : "소리") + " 고르기 창이 잘리지 않고 + 를 가리지 않는다", w.PickerOpen && inside && !card.IntersectsWith(plus), "창 " + Box(card) + " · + " + Box(plus));
                w.KeyForTest(Key.Escape);
                Settle();
            }
            w.SeekForTest(1.0);
            tl.Plus("sub");
            Settle();
            w.StatusForTest(string.Concat(Enumerable.Repeat("작은 창에서도 상태 글은 남은 자리까지만 보여요. ", 6)));
            Settle();
            string clip = w.FootClippedForTest();
            Check("작은 창: 아래 빈 곳 단추 넷이 남고(자리가 좁으면 그림만) 잘리지 않는다", clip == null && w.FootButtons().Count == 4, (clip ?? "") + (w.FootIconsOnly ? " 그림만" : " 글과 함께"));
        }
    }
}
