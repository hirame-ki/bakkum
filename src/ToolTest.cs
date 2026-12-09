// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 도구 시험(인터넷·진짜 문서 안 씀): Bakkum.exe /selftest-tools 시험폴더 [photo|pdf|doc]
// 시험폴더에 사람이 만든 예시 파일을 넣어 두면, 그 폴더 안에 결과를 만들고 하나씩 확인한다.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Bakkum
{
    static partial class ToolTest
    {
        static int passed, failed;
        static string dir;

        public static int Run(string[] args)
        {
            Cli.Active = true;
            if (args.Length < 2 || !Directory.Exists(args[1]))
            {
                Cli.Print("사용: /selftest-tools 시험폴더 [photo|pdf|doc|format]");
                return 2;
            }
            dir = Path.GetFullPath(args[1]);
            string what = args.Length > 2 ? args[2].ToLowerInvariant() : "all";
            // AI 시험은 설정을 임시 폴더에 두어 선생님의 진짜 설정을 건드리지 않는다.
            // 시험 실행기(tools\run_tests.ps1)가 이미 임시 폴더를 정해 두었으면 그것을 쓰고(실행기가 지운다),
            // 여기서 만든 폴더는 시험이 끝나면 지운다(사본·녹화 같은 큰 파일이 임시 폴더에 쌓이지 않게).
            string madeData = null;
            if (AppInfo.DataDirOverride == null && (what == "ai" || what == "aihwp" || what == "update" || what == "record" || what == "camreal" || what == "video" || what == "videomatte" || what == "proxy" || what == "proxyquick" || what == "whisper" || what == "whisperturbo" || what == "phone" || what == "lecturehancom" || what == "voice" || what == "look" || what == "hncfind" || what == "capture" || what == "capturewheel" || what == "captureai" || what == "photocut" || what == "draw" || what == "say" || what == "web" || what == "videoui" || what == "webdoc" || what == "exportspeed" || what == "exportsize"))
            {
                madeData = Path.Combine(Path.GetTempPath(), "bakkum-aitest-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                AppInfo.DataDirOverride = madeData;
            }
            var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Theme.Install(app);
            try
            {
                if (what == "all" || what == "photo") PhotoTests();
                if (what == "all" || what == "pdf") PdfTests();
                if (what == "all" || what == "doc") DocTests();
                if (what == "all" || what == "format") FormatTests();
                if (what == "all" || what == "media") MediaTests();
                if (what == "record") RecordTests();
                // 진짜 웹캠을 켜는 시험은 따로 부를 때만(불이 들어온다)
                if (what == "camreal") CamRealTests();
                if (what == "video") VideoTests();
                if (what == "videoui") VideoUiTests();
                if (what == "videomatte") VideoMatteTests();
                // 움직임 표시(키프레임)·자막 너비만 빨리(파일을 만들지 않는다. video 시험도 맨 앞에서 부른다)
                if (what == "keys") KeyframeTests();
                // 2분짜리 영상을 만들어 넘기기 빠르기를 재는 무거운 시험(따로 부를 때만)
                if (what == "proxyquick") ProxyTests(false);
                // 내보내기 빠르기 재기(무겁다: 따로만 돈다)
                if (what == "exportspeed") ExportSpeedTests();
                // 내보내기 용량: 원본에 맞춘 여유를 재는 시험(무겁다: 따로만 돈다)
                if (what == "exportsize") { ExportSizePlanTests(); ExportSizeTests(); }
                if (what == "proxy")
                {
                    ProxyTests(false);
                    ProxyTests(true);
                }
                // 자동 자막: 시험 폴더의 Whisper 파일을 이 PC 안 작은 서버로 내주어 받기부터 본다(인터넷 안 씀). turbo는 1.1GB라 따로.
                if (what == "whisper") WhisperTests(false);
                if (what == "whisperturbo") WhisperTests(true);
                // 자연스러운 목소리: 시험 폴더의 Supertonic 3 파일(supertonic)로 받기·만들기·놓기, whisper_onnx\base가 있으면 받아쓰기까지(인터넷 안 씀)
                if (what == "voice") VoiceTests();
                if (what == "hancom") HancomTests();
                // 워드·PDF → 한글: 재료 없이 지어낸 문서를 그 자리에서 만들어 한글(한컴오피스)로 바꾼다
                if (what == "tohwp") ToHwpTests();
                // 옛 엑셀·한셀·옛 PPT → 새 형식: 재료 없이, MS 오피스나 한컴오피스로 시험 파일을 그 자리에서 만든다
                if (what == "office") OfficeLegacyTests();
                // 한컴오피스 찾기·켜기: 보통 길을 일부러 막고 새 길(레지스트리·고유 번호·32비트 방식)로만 한글·한셀·한쇼를 켠다(#82)
                if (what == "hncfind") HncFindTests();
                // 화면 스타일·색감(대비·꾸밈 읽기)과 이용자 수 알리기(이 PC 안 가짜 서버로만)
                if (what == "look") LookTests();
                // 화면 캡처: 고르기 계산·가짜 화면·단축키·표시·캡처 목록·결과 창(진짜 화면은 크기만 재고 남기지 않는다). 창 그림을 시험 폴더에 남긴다.
                if (what == "capture") CaptureTests();
                // 화면 배율(모니터별 배율): 배율 셈과 창을 픽셀 자리에 놓는 일(창은 띄우지 않는다). capture 묶음도 같이 돌린다.
                if (what == "dpi") DpiChecks();
                // 스크롤 캡처를 진짜 휠 입력으로 끝까지: 마우스 포인터를 몇 초 시험 창으로 가져가므로 기본 묶음에 넣지 않았다(PC를 쓰지 않을 때 돌린다)
                if (what == "capturewheel") CaptureWheelTests();
                // 스크롤 캡처의 계산만(창·진짜 화면·브라우저 없이 지어낸 쪽으로): 이어 붙인 그림이 쪽과 픽셀까지 같은지
                if (what == "scroll") CapScrollChecks();
                if (what == "scrolllab") ScrollLab();
                // 캡처의 AI 도구(배경 지우기·화질 개선): 계산과 받기는 재료 없이, 진짜 모델은 시험 폴더의 capture_ai\ 파일로(인터넷 안 씀)
                if (what == "captureai") CaptureAiTests();
                // 사진 손질 → 배경 지우기: 메뉴·묻기·여러 장·멈춤·방향·투명·큰 사진을 가짜 엔진으로(진짜 모델은 받지도 쓰지도 않는다)
                if (what == "photocut") PhotoCutTests();
                // 화면에 그리기·표시: 표시 부품 계산, 고정한 그림의 도구 막대(창은 화면 밖, 클립보드·전역 단축키는 쓰지 않는다)
                if (what == "draw") DrawTests();
                // 대신 말하기: 설정·문장 목록·단축키 표·소리 캐시 자리, 화면 밖 창의 번호 키·글 칸·[+]·지우기·Esc(진짜 소리는 내지 않는다)
                if (what == "say") SayTests();
                // HTML을 화면 그대로: 지어낸 HTML 슬라이드를 이 PC의 브라우저(Edge·Chrome)로 찍어 PPT·PDF로(인터넷 안 씀)
                if (what == "web") WebTests();
                if (what == "webdoc") WebDocTests();
                // 휴대폰 영상: 위치 정보가 남는지, 장 간격이 들쭉날쭉하고 돌려 찍은 세로 영상, 진짜 HEVC(시험이 직접 만든 영상만 씀)
                if (what == "phone") PhoneTests();
                // 한컴(한쇼·한글)으로 수업 자료 영상 만들기: 지어낸 발표 자료로 PDF → 쪽 그림 → 노트 읽기 → 내보내기
                if (what == "lecturehancom") LectureHancomTests();
                if (what == "ai") AiTests(false);
                if (what == "aihwp") AiTests(true);
                if (what == "update")
                {
                    UpdateTests();
                    CompareChecks();
                    SlotChecks();
                    GuideChecks();
                }
            }
            catch (Exception ex)
            {
                Check("시험이 끝까지 돈다", false, ex.GetType().Name + ": " + ex.Message + " @ " + ex.TargetSite);
            }
            // 결과 줄(통과·실패)이 맨 끝에 오게 지우기를 먼저 한다(시험 실행기가 마지막 줄을 읽는다).
            if (madeData != null)
            {
                try { Directory.Delete(madeData, true); }
                catch (Exception ex) { Cli.Print("       참고: 시험 자료 폴더를 다 지우지 못함(" + ex.GetType().Name + "): " + madeData); }
            }
            Cli.Print("통과 " + passed + " · 실패 " + failed);
            return failed == 0 ? 0 : 1;
        }

        static void Check(string name, bool ok, string detail)
        {
            if (ok) passed++;
            else failed++;
            Cli.Print((ok ? "  ok   " : "  FAIL ") + name + (string.IsNullOrEmpty(detail) ? "" : "  — " + detail));
        }

        static string P(string name)
        {
            return Path.Combine(dir, name);
        }

        static MenuAction ActionOf(string id)
        {
            return MenuAction.All.First(a => a.Id == id);
        }

        static Job RunJob(string action, string option, IList<string> files, object payload, params string[] prms)
        {
            var job = new Job(ActionOf(action), new ActionOption(option, option, ""), files.ToList()) { Headless = true, AutoYes = true, Payload = payload };
            foreach (var p in prms)
            {
                int eq = p.IndexOf('=');
                job.Params[p.Substring(0, eq)] = p.Substring(eq + 1);
            }
            Jobs.RunNow(job);
            foreach (var x in job.Problems) Cli.Print("       문제: " + x);
            foreach (var x in job.Notes) Cli.Print("       참고: " + x);
            return job;
        }

        // ── 사진 ──

        static byte[] Bgra32(BitmapSource s)
        {
            var b = Bgra.From(s);
            return b.P;
        }

        static void PhotoTests()
        {
            Cli.Print("[사진]");
            // WEBP: 손실 없이 저장되는지(윈도우 코덱이 있으면 읽어서 칸마다 비교, 없으면 파일만 만들고 파이썬에서 비교)
            foreach (var name in new[] { "graphic.png", "clear.png", "scene.jpg" })
            {
                var src = Imaging.Load(P(name));
                var sw = System.Diagnostics.Stopwatch.StartNew();
                byte[] webp = PhotoRender.Encode(src, "webp", 0);
                sw.Stop();
                string outPath = P(Path.GetFileNameWithoutExtension(name) + "_t.webp");
                File.WriteAllBytes(outPath, webp);
                Check("WEBP 쓰기 " + name, webp.Length > 16 && webp[0] == 'R' && webp[8] == 'W', Conversions.Size(webp.Length) + " · " + sw.ElapsedMilliseconds + "ms");
            }
            // ICO
            byte[] ico = PhotoRender.Encode(Imaging.Load(P("clear.png")), "ico", 0);
            File.WriteAllBytes(P("clear_t.ico"), ico);
            var icoDec = BitmapDecoder.Create(new MemoryStream(ico), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            Check("ICO 여러 크기", icoDec.Frames.Count >= 5, icoDec.Frames.Count + "개");

            // 가리기: 고른 곳 바깥은 그대로이고, 안쪽은 알아볼 수 없게 달라져야 한다
            var scene = Imaging.Load(P("scene.jpg"));
            var plain = new PhotoEdit();
            var blur = new PhotoEdit();
            var rect = new Rect(0.11, 0.58, 0.32, 0.22);
            blur.Marks.Add(new PhotoMark { Kind = MarkKind.Redact, Mode = "blur", Strength = 0.8, X = rect.X, Y = rect.Y, W = rect.Width, H = rect.Height });
            var a = Bgra.From(PhotoRender.Render(scene, plain));
            var b = Bgra.From(PhotoRender.Render(scene, blur));
            long outsideDiff = 0, inside = 0, insideDiff = 0;
            int x0 = (int)(rect.X * a.W), x1 = (int)(rect.Right * a.W), y0 = (int)(rect.Y * a.H), y1 = (int)(rect.Bottom * a.H);
            for (int y = 0; y < a.H; y++)
            {
                for (int x = 0; x < a.W; x++)
                {
                    int i = (y * a.W + x) * 4;
                    int d = Math.Abs(a.P[i] - b.P[i]) + Math.Abs(a.P[i + 1] - b.P[i + 1]) + Math.Abs(a.P[i + 2] - b.P[i + 2]);
                    if (x < x0 - 1 || x > x1 + 1 || y < y0 - 1 || y > y1 + 1) outsideDiff += d;
                    else if (x > x0 + 2 && x < x1 - 2 && y > y0 + 2 && y < y1 - 2)
                    {
                        inside++;
                        insideDiff += d;
                    }
                }
            }
            Check("블러: 바깥은 그대로", outsideDiff == 0, "바깥 차이 " + outsideDiff);
            Check("블러: 안쪽은 바뀜", insideDiff / Math.Max(1, inside) >= 3, "칸당 평균 차이 " + (insideDiff / Math.Max(1, inside)));
            var whole = new PhotoEdit();
            whole.Marks.Add(new PhotoMark { Kind = MarkKind.Redact, Mode = "mosaic", Strength = 0.7, Whole = true });
            var m = Bgra.From(PhotoRender.Render(scene, whole));
            Check("모자이크: 전체", m.W == a.W && m.H == a.H, m.W + "×" + m.H);

            // 저장 작업: 원본 크기로 손질해서 새 파일로
            string work = P("job");
            Directory.CreateDirectory(work);
            foreach (var f in Directory.GetFiles(work)) File.Delete(f);
            string c1 = Path.Combine(work, "photo.jpg");
            File.Copy(P("scene.jpg"), c1);
            string c2 = Path.Combine(work, "clear.png");
            File.Copy(P("clear.png"), c2);
            var e1 = new PhotoEdit();
            e1.Marks.Add(new PhotoMark { Kind = MarkKind.Redact, Mode = "fill", Rgb = 0x22252F, X = rect.X, Y = rect.Y, W = rect.Width, H = rect.Height });
            e1.Marks.Add(new PhotoMark { Kind = MarkKind.Text, Text = "글자 시험", Size = 0.08, Rgb = 0xE5483B, Bold = true, X = 0.5, Y = 0.2 });
            e1.Marks.Add(new PhotoMark { Kind = MarkKind.Arrow, Size = 0.012, Rgb = 0x2F7BF0, X = 0.1, Y = 0.1, W = 0.3, H = 0.2 });
            e1.RotateRight();
            e1.CropTo(new Rect(0.1, 0.1, 0.8, 0.8), 1600.0 / 2400.0);
            e1.Brightness = 0.1;
            var e2 = new PhotoEdit { Margin = 0.1, Corner = 0.1, BackTransparent = true };
            var save = new PhotoSave { Format = "same" };
            save.Items.Add(new PhotoSaveItem { Path = c1, Edit = e1 });
            save.Items.Add(new PhotoSaveItem { Path = c2, Edit = e2 });
            var job = RunJob("photo", "save", new[] { c1, c2 }, save);
            Check("저장 작업: 파일 2개", job.Outputs.Count == 2 && job.Problems.Count == 0, string.Join(", ", job.Outputs.Select(Path.GetFileName)));
            Check("원본은 그대로", new FileInfo(c1).Length == new FileInfo(P("scene.jpg")).Length, "");
            if (job.Outputs.Count == 2)
            {
                var r1 = Imaging.Load(job.Outputs[0]);
                Check("돌리고 자른 크기", Math.Abs(r1.PixelWidth - 1600 * 0.8) < 3 && Math.Abs(r1.PixelHeight - 2400 * 0.8) < 3, r1.PixelWidth + "×" + r1.PixelHeight);
                Check("투명 바탕은 PNG로", job.Outputs[1].EndsWith(".png"), "");
            }
            foreach (var fmt in new[] { "png", "jpg", "webp" })
            {
                var s2 = new PhotoSave { Format = fmt };
                s2.Items.Add(new PhotoSaveItem { Path = c1, Edit = e1 });
                var j2 = RunJob("photo", "save", new[] { c1 }, s2);
                Check("저장 형식 " + fmt, j2.Outputs.Count == 1 && j2.Outputs[0].EndsWith("." + fmt), "");
            }

            // 정보 지우기
            var infoBefore = PhotoInfo.Read(c1);
            Check("정보 읽기: 장소가 보인다", infoBefore.Any(r => r.Label == "찍은 장소"), string.Join("; ", infoBefore.Select(r => r.Label)));
            var j3 = RunJob("photo", "strip", new[] { c1 }, null);
            Check("정보 지우기: 파일 생김", j3.Outputs.Count == 1, "");
            if (j3.Outputs.Count == 1)
            {
                var infoAfter = PhotoInfo.Read(j3.Outputs[0]);
                Check("정보 지우기: 민감한 줄 없음", !PhotoInfo.HasSensitive(infoAfter), string.Join("; ", infoAfter.Select(r => r.Label)));
                Check("정보 지우기: 그림은 칸까지 같음", Bgra32(Imaging.Load(c1)).SequenceEqual(Bgra32(Imaging.Load(j3.Outputs[0]))), "");
            }

            // 문서 펴기
            var paper = Imaging.Load(P("paper.jpg"));
            int pw, ph;
            var paperProxy = PhotoRender.Proxy(P("paper.jpg"), out pw, out ph);
            var quad = PaperFinder.Find(paperProxy);
            var want = new[] { new Point(420.0 / 2200, 300.0 / 2600), new Point(1830.0 / 2200, 430.0 / 2600), new Point(1950.0 / 2200, 2300.0 / 2600), new Point(260.0 / 2200, 2240.0 / 2600) };
            bool close = quad != null;
            string q = "";
            if (quad != null)
            {
                for (int i = 0; i < 4; i++)
                {
                    double err = Math.Max(Math.Abs(quad[i].X - want[i].X), Math.Abs(quad[i].Y - want[i].Y));
                    q += err.ToString("0.000") + " ";
                    if (err > 0.015) close = false;
                }
            }
            Check("종이 모서리 찾기", close, q);
            if (quad != null)
            {
                var e3 = new PhotoEdit { Quad = quad, Filter = "clean" };
                var flat = PhotoRender.Render(paper, e3);
                File.WriteAllBytes(P("paper_flat.png"), PhotoRender.Encode(flat, "png", 0));
                Check("펴기 결과 비율(세로가 김)", flat.PixelHeight > flat.PixelWidth, flat.PixelWidth + "×" + flat.PixelHeight);
            }

            // 콜라주
            var names = new[] { "c1.jpg", "c2.jpg", "c3.jpg", "c4.jpg", "c5.jpg" }.Select(n => P(n)).ToList();
            var cs = new CollageSave { Order = names.ToList(), Spec = new CollageSpec { LongSide = 1600 }, Format = "png" };
            var j4 = RunJob("photo", "collage", names, cs);
            Check("콜라주", j4.Outputs.Count == 1, j4.Outputs.Count == 1 ? Path.GetFileName(j4.Outputs[0]) : "");
            if (j4.Outputs.Count == 1)
            {
                File.Copy(j4.Outputs[0], P("collage_result.png"), true);
                File.Delete(j4.Outputs[0]);
            }
        }
    }
}
