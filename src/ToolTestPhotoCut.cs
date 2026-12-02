// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 사진 손질 → 배경 지우기 시험: photocut 묶음. 진짜 모델 없이(받지도 않는다) 돈다.
// 모델 자리에는 지어낸 마스크(가운데 네모만 남김)를 끼우고, 앞뒤 처리(InputFor·MaskFor·Apply)는 진짜를 쓴다. 그림은 이 자리에서 그린 것만 쓴다.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Bakkum
{
    static partial class ToolTest
    {
        static void PhotoCutTests()
        {
            Cli.Print("[사진 손질 · 배경 지우기]");
            var photo = ActionOf("photo");
            Func<string[], bool> shows = names => photo.OptionsFor(names.ToList()).Any(o => o.Id == "cut");
            var opt = photo.OptionsFor(new List<string> { "가.jpg" }).FirstOrDefault(o => o.Id == "cut");
            Check("메뉴: 사진을 놓으면 '배경 지우기 · 주인공만 남기기'가 있고, SVG만 놓으면 없다",
                opt != null && opt.Label == "배경 지우기" && opt.Sub == "주인공만 남기기" && shows(new[] { "가.png", "나.webp" }) && shows(new[] { "가.svg", "나.heic" }) && !shows(new[] { "가.svg" }) && !shows(new[] { "가.pdf" }),
                string.Join(",", photo.OptionsFor(new List<string> { "가.jpg", "나.jpg" }).Select(o => o.Label)));
            Check("받기 전에 묻는 글: 결과 창은 그대로(Esc), 사진 손질은 알림을 닫으면 멈춘다고 쓴다",
                CaptureModels.AskBody(CaptureModels.Cut).Contains("받다가 Esc를 누르면 멈추고") && CaptureModels.AskBody(CaptureModels.Cut, "알림의 닫기(×)를 누르면").Contains("받다가 알림의 닫기(×)를 누르면 멈추고"), null);
            string inCapture = CaptureModels.AskBody(CaptureModels.Cut), inPhoto = CaptureModels.AskBody(CaptureModels.Cut, "알림의 닫기(×)를 누르면", CaptureModels.MoreInCapture);
            string openCapture = CaptureModels.OpenFailed(CaptureModels.Cut, new InvalidOperationException()).Message, openPhoto = CaptureModels.OpenFailed(CaptureModels.Cut, new InvalidOperationException(), CaptureModels.MoreInCapture).Message;
            Check("모델을 지우는 곳: 결과 창 글은 그대로, 사진 손질 글은 '화면 캡처 결과 창의 [더 보기]'라고 분명히 쓴다",
                inCapture.Contains("받은 모델은 결과 창의 [더 보기]에서 지울 수 있어요") && inPhoto.Contains("받은 모델은 화면 캡처 결과 창의 [더 보기]에서 지울 수 있어요")
                && openCapture.Contains("안 되면 [더 보기]의 [받은 AI 모델 지우기]") && openPhoto.Contains("안 되면 화면 캡처 결과 창의 [더 보기]의 [받은 AI 모델 지우기]"), openPhoto);

            string work = P("photocut");
            if (Directory.Exists(work)) Directory.Delete(work, true);
            Directory.CreateDirectory(work);
            string a = Path.Combine(work, "공.jpg");
            File.WriteAllBytes(a, CutJpeg(CutPicture(400, 300, false), 0));

            // 모델이 없을 때: 묻고, '그만두기'면 아무 일도 하지 않는다(App의 흐름: Prompts.Ask가 false면 일을 시작하지 않는다)
            int asked = 0;
            CaptureModels.AnswerForTest = delegate { asked++; return false; };
            try
            {
                var job = new Job(photo, new ActionOption("cut", "배경 지우기", ""), new List<string> { a }) { Headless = true };
                bool go = Prompts.Ask(job);
                if (go) Jobs.RunNow(job);
                Check("모델이 없으면 시작 전에 묻고, '그만두기'를 고르면 파일도 모델도 생기지 않는다",
                    !CaptureModels.Ready(CaptureModels.Cut) && asked == 1 && !go && Directory.GetFiles(work).Length == 1 && CaptureModels.UsedBytes() == 0, "물음 " + asked + "번 · 폴더 파일 " + Directory.GetFiles(work).Length + "개");
                CaptureModels.AnswerForTest = delegate { asked++; return true; };
                Check("'받고 배경 지우기'를 고르면 일을 시작한다(받기는 일 안에서)", Prompts.Ask(job) && asked == 2, null);
            }
            finally
            {
                CaptureModels.AnswerForTest = null;
            }

            // 가짜 엔진: 가운데 네모(가로·세로 10~90%)만 남기는 마스크. 받은 그림 크기를 적어 둔다.
            var seen = new List<string>();
            int opens = 0;
            Func<BitmapSource, Func<bool>, BitmapSource> fake = delegate (BitmapSource img, Func<bool> stop)
            {
                var b = Bgra.From(img);
                CaptureCut.InputFor(b);
                seen.Add(b.W + "×" + b.H);
                var raw = new float[1024 * 1024];
                for (int y = 102; y < 922; y++)
                {
                    for (int x = 102; x < 922; x++) raw[y * 1024 + x] = 1;
                }
                if (stop()) throw new OperationCanceledException();
                var r = CaptureCut.Apply(b, CaptureCut.MaskFor(raw, b.W, b.H));
                if (r == null) throw new UserFacingException("남길 것을 찾지 못했어요.");
                return r;
            };
            Conversions.CutForTest = delegate { opens++; return fake; };
            try
            {
                // 여러 장: 보통 사진 · 망가진 파일 · 투명한 PNG · 방향이 든 사진 · SVG
                string broken = Path.Combine(work, "망가진.jpg");
                File.WriteAllBytes(broken, new byte[] { 0xFF, 0xD8, 1, 2, 3, 4, 5 });
                string clear = Path.Combine(work, "투명.png");
                File.WriteAllBytes(clear, PhotoRender.Encode(CutPicture(300, 300, true), "png", 0));
                string turned = Path.Combine(work, "세로.jpg");
                File.WriteAllBytes(turned, CutJpeg(CutPicture(400, 300, false), 6));
                string svg = Path.Combine(work, "그림.svg");
                File.WriteAllText(svg, "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"10\" height=\"10\"><rect width=\"10\" height=\"10\" fill=\"red\"/></svg>");
                var before = new[] { a, broken, clear, turned, svg }.ToDictionary(f => f, f => File.ReadAllBytes(f));
                var j = RunJob("photo", "cut", new[] { a, broken, clear, turned, svg }, null);
                var names = j.Outputs.Select(Path.GetFileName).ToList();
                Check("여러 장: 한 장이 망가져도 나머지는 만들고, 끝에 못 한 것을 알린다(SVG는 건너뛴다고 알린다)",
                    j.Outputs.Count == 3 && j.Problems.Count == 1 && j.Problems[0].StartsWith("망가진.jpg") && j.Notes.Any(n => n.Contains("SVG")) && !j.Cancelled && opens == 1,
                    string.Join(", ", names) + " / 문제 " + j.Problems.Count + " / 모델 연 횟수 " + opens);
                Check("파일 이름: 원본 옆에 '이름_배경지움.png', 원본은 그대로", names.SequenceEqual(new[] { "공_배경지움.png", "투명_배경지움.png", "세로_배경지움.png" })
                    && j.Outputs.All(o => Path.GetDirectoryName(o) == work) && before.All(kv => File.ReadAllBytes(kv.Key).SequenceEqual(kv.Value)), string.Join(", ", names));
                var again = RunJob("photo", "cut", new[] { a }, null);
                Check("파일 이름: 이미 있으면 번호를 붙이고 덮어쓰지 않는다", again.Outputs.Count == 1 && Path.GetFileName(again.Outputs[0]) == "공_배경지움 (2).png" && File.Exists(Path.Combine(work, "공_배경지움.png")),
                    again.Outputs.Count == 1 ? Path.GetFileName(again.Outputs[0]) : "없음");
                if (j.Outputs.Count == 3)
                {
                    var o1 = Bgra.From(Imaging.Load(j.Outputs[0]));
                    int mid = (150 * o1.W + 200) * 4;
                    Check("결과는 투명 PNG: 바탕(귀퉁이)은 알파 0, 가운데는 원래 색 그대로",
                        o1.W == 400 && o1.H == 300 && o1.P[3] == 0 && o1.P[(o1.P.Length - 4) + 3] == 0 && o1.P[mid + 3] == 255 && o1.P[mid + 2] > 200 && o1.P[mid] < 60,
                        o1.W + "×" + o1.H + " 귀퉁이 알파 " + o1.P[3] + " · 가운데 알파 " + o1.P[mid + 3]);
                    var o2 = Bgra.From(Imaging.Load(j.Outputs[1]));
                    int hole = (150 * o2.W + 150) * 4, solid = (150 * o2.W + 100) * 4;
                    Check("투명한 PNG를 넣으면: 원래 투명하던 곳(가운데 구멍)은 그대로 투명하고, 남긴 곳만 보인다",
                        o2.P[hole + 3] == 0 && o2.P[solid + 3] == 255 && o2.P[3] == 0, "구멍 " + o2.P[hole + 3] + " · 몸통 " + o2.P[solid + 3]);
                    var o3 = Bgra.From(Imaging.Load(j.Outputs[2]));
                    // 저장된 그림의 왼쪽 위 파란 표시(60~120, 50~110)는 오른쪽으로 90° 돌리면 (190~250, 60~120)에 온다
                    int mark = (90 * o3.W + 220) * 4;
                    Check("방향(EXIF 6)이 든 사진은 보이는 방향 그대로: 세로 300×400, 표시가 돌아간 자리에 있다",
                        o3.W == 300 && o3.H == 400 && seen.Contains("300×400") && o3.P[mark] > 200 && o3.P[mark + 2] < 60 && o3.P[mark + 3] == 255,
                        o3.W + "×" + o3.H + " · 표시 자리 파랑 " + o3.P[mark] + " 빨강 " + o3.P[mark + 2]);
                }

                // 멈춤: 첫 장을 하는 동안 알림의 닫기를 누른 것처럼
                Job stopJob = null;
                int calls = 0;
                bool stopSeen = false;
                var inner = Conversions.CutForTest;
                Conversions.CutForTest = delegate
                {
                    return delegate (BitmapSource img, Func<bool> stop)
                    {
                        calls++;
                        stopJob.Cancelled = true;
                        stopSeen = stop();
                        return Bgra.From(img).ToBitmap();
                    };
                };
                string b1 = Path.Combine(work, "멈춤1.jpg"), b2 = Path.Combine(work, "멈춤2.jpg");
                File.Copy(a, b1);
                File.Copy(a, b2);
                stopJob = new Job(photo, new ActionOption("cut", "배경 지우기", ""), new List<string> { b1, b2 }) { Headless = true };
                Jobs.RunNow(stopJob);
                Conversions.CutForTest = inner;

                // 모델이 안 열리면: 장마다가 아니라 일 전체를 한 번 멈추고 한 번만 알린다
                Conversions.CutForTest = delegate { throw CaptureModels.OpenFailed(CaptureModels.Cut, new InvalidOperationException("지어낸 실패"), CaptureModels.MoreInCapture); };
                var oj = RunJob("photo", "cut", new[] { b1, b2 }, null);
                Conversions.CutForTest = inner;
                Check("모델 열기 실패는 일 전체의 오류 한 번(장마다 쌓이지 않고 파일도 없다)", oj.Problems.Count == 1 && oj.Outputs.Count == 0 && oj.Problems[0].Contains("열지 못했어요") && oj.Problems[0].Contains("화면 캡처 결과 창"),
                    string.Join(" / ", oj.Problems));

                // 움직이는 GIF: 첫 장면만 한다고 알린다
                string gif = Path.Combine(work, "움직임.gif");
                var genc = new GifBitmapEncoder();
                genc.Frames.Add(BitmapFrame.Create(CutPicture(200, 150, false)));
                genc.Frames.Add(BitmapFrame.Create(CutPicture(200, 150, true)));
                using (var fs = File.Create(gif)) genc.Save(fs);
                var gj = RunJob("photo", "cut", new[] { gif }, null);
                Check("움직이는 GIF는 첫 장면만 배경을 지우고 그렇다고 알린다", gj.Outputs.Count == 1 && gj.Notes.Any(n => n.Contains("움직이는 GIF는 첫 장면만")), string.Join(" / ", gj.Notes));
                Check("멈춤: 알림을 닫으면 엔진도 알아채고(stop), 하던 장까지만 하고 다음 장은 하지 않는다", stopJob.Cancelled && stopSeen && calls == 1 && stopJob.Outputs.Count == 1 && !File.Exists(Path.Combine(work, "멈춤2_배경지움.png")),
                    "엔진 " + calls + "번 · 만든 것 " + stopJob.Outputs.Count);

                // 큰 사진: 8000×6000(48MP)은 긴 변 6000으로 줄여서. 메모리가 얼마나 느는지 잰다(모델 몫 약 1.2GB는 빼고)
                string big = Path.Combine(work, "큰사진.jpg");
                File.WriteAllBytes(big, CutJpeg(CutPicture(8000, 6000, false), 0));
                GC.Collect();
                GC.WaitForPendingFinalizers();
                long start = Process.GetCurrentProcess().PrivateMemorySize64;
                long peak = start;
                var watch = new System.Threading.Timer(delegate
                {
                    try
                    {
                        var p = Process.GetCurrentProcess();
                        long now = p.PrivateMemorySize64;
                        if (now > peak) peak = now;
                    }
                    catch { }
                }, null, 0, 50);
                var clock = Stopwatch.StartNew();
                var bj = RunJob("photo", "cut", new[] { big }, null);
                clock.Stop();
                watch.Dispose();
                var bo = bj.Outputs.Count == 1 ? Imaging.Load(bj.Outputs[0]) : null;
                long grew = (peak - start) / 1024 / 1024;
                Check("큰 사진(8000×6000): 긴 변 6000으로 줄여 처리하고 알리며, 메모리는 1.5GB 안쪽으로만 는다",
                    bo != null && bo.PixelWidth == 6000 && bo.PixelHeight == 4500 && bj.Notes.Any(n => n.Contains("6000")) && grew < 1536,
                    (bo == null ? "결과 없음" : bo.PixelWidth + "×" + bo.PixelHeight) + " · 늘어난 메모리 최고 " + grew + "MB · " + clock.ElapsedMilliseconds + "ms · 결과 " + (bj.Outputs.Count == 1 ? Conversions.Size(new FileInfo(bj.Outputs[0]).Length) : "-"));
            }
            finally
            {
                Conversions.CutForTest = null;
            }
            PhotoCutFetchChecks(a);
        }

        /// 가짜 엔진 없이(진짜 받기 길): 인터넷 대신 이 PC의 지어낸 작은 파일을 '받은 것'으로 넘긴다
        static void PhotoCutFetchChecks(string a)
        {
            var photo = ActionOf("photo");
            string b = Path.Combine(Path.GetDirectoryName(a), "받기2.jpg");
            File.Copy(a, b, true);
            string wrong = P("photocut_wrong.bin");
            File.WriteAllBytes(wrong, System.Text.Encoding.UTF8.GetBytes("지어낸 모델이 아닌 파일"));
            try { CaptureModels.DeleteAll(); } catch { }
            int copied = 0;
            CaptureModels.LocalSource = delegate { copied++; return wrong; };
            try
            {
                var j = RunJob("photo", "cut", new[] { a, b }, null);
                Check("받기: 받은 파일이 정해 둔 것과 다르면(SHA-256) 일 전체 오류로 한 번만 알리고 아무것도 만들지 않는다",
                    j.Problems.Count == 1 && j.Problems[0].Contains("원래 파일과 달라요") && j.Outputs.Count == 0 && copied == 1 && !CaptureModels.Ready(CaptureModels.Cut) && !File.Exists(CaptureModels.PathOf(CaptureModels.Cut) + ".받는중"),
                    string.Join(" / ", j.Problems) + " · 복사 " + copied + "번");

                // 다른 곳(결과 창)이 받는 중이면 기다리고, 기다리다 알림을 닫으면 멈춤으로 끝난다
                string from = P("photocut_other.bin");
                var bytes = System.Text.Encoding.UTF8.GetBytes("지어낸 다른 모델 " + new string('y', 3000));
                File.WriteAllBytes(from, bytes);
                var other = new CaptureModel
                {
                    Id = "other",
                    File = "other.bin",
                    Url = "http://127.0.0.1:9/none",
                    Size = bytes.Length,
                    Sha256 = WhisperModels.Sha256Of(from),
                    Source = "시험",
                    Origin = "시험",
                    License = "없음",
                    Words = new ModelWords { Name = "시험 모델", Object = "시험 모델을", Again = "[시험]을", Hosts = "github.com과 githubusercontent.com", Host = "github.com" }
                };
                var inside = new System.Threading.ManualResetEventSlim(false);
                var release = new System.Threading.ManualResetEventSlim(false);
                copied = 0;
                CaptureModels.LocalSource = delegate (CaptureModel m)
                {
                    if (m == other)
                    {
                        inside.Set();
                        release.Wait(30000);
                        return from;
                    }
                    copied++;
                    return wrong;
                };
                var t = new System.Threading.Thread(delegate () { CaptureModels.Prepare(other, delegate { }, delegate { return false; }); }) { IsBackground = true };
                t.Start();
                inside.Wait(10000);
                var job = new Job(photo, new ActionOption("cut", "배경 지우기", ""), new List<string> { a }) { Headless = true };
                var timer = new System.Threading.Timer(delegate { job.Cancelled = true; }, null, 600, System.Threading.Timeout.Infinite);
                var clock = Stopwatch.StartNew();
                Jobs.RunNow(job);
                clock.Stop();
                timer.Dispose();
                release.Set();
                t.Join(10000);
                Check("같이 받기: 받기는 한 번에 하나만 돌고, 기다리는 쪽도 알림을 닫으면 멈춘다(앞의 받기는 그대로 끝난다)",
                    job.Cancelled && job.Problems.Count == 0 && job.Outputs.Count == 0 && copied == 0 && clock.ElapsedMilliseconds < 5000 && CaptureModels.Ready(other),
                    clock.ElapsedMilliseconds + "ms · 문제 " + job.Problems.Count + " · 복사 " + copied + "번");
            }
            finally
            {
                CaptureModels.LocalSource = null;
                try { CaptureModels.DeleteAll(); } catch { }
            }
        }

        /// 시험 사진: 회색 바탕 가운데 빨간 공, 왼쪽 위(60~120, 50~110)에 파란 표시. hole이면 바탕은 투명하고 가운데에 투명한 구멍.
        static BitmapSource CutPicture(int w, int h, bool hole)
        {
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                if (!hole) dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(200, 205, 210)), null, new Rect(0, 0, w, h));
                var ball = new SolidColorBrush(Color.FromRgb(220, 40, 30));
                if (hole)
                {
                    var ring = new GeometryGroup { FillRule = FillRule.EvenOdd };
                    ring.Children.Add(new EllipseGeometry(new Point(w / 2.0, h / 2.0), w * 0.35, h * 0.35));
                    ring.Children.Add(new RectangleGeometry(new Rect(w / 2.0 - 15, h / 2.0 - 15, 30, 30)));
                    dc.DrawGeometry(ball, null, ring);
                }
                else
                {
                    dc.DrawEllipse(ball, null, new Point(w / 2.0, h / 2.0), w * 0.3, h * 0.3);
                    double k = w / 400.0;
                    dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(20, 40, 230)), null, new Rect(60 * k, 50 * k, 60 * k, 60 * k));
                }
            }
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }

        /// JPEG로(orientation이 1보다 크면 EXIF 방향을 적는다. 픽셀은 돌리지 않는다)
        static byte[] CutJpeg(BitmapSource s, int orientation)
        {
            var enc = new JpegBitmapEncoder { QualityLevel = 92 };
            BitmapMetadata meta = null;
            if (orientation > 1)
            {
                meta = new BitmapMetadata("jpg");
                meta.SetQuery("/app1/ifd/{ushort=274}", (ushort)orientation);
            }
            enc.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(s, PixelFormats.Bgr24, null, 0), null, meta, null));
            using (var ms = new MemoryStream())
            {
                enc.Save(ms);
                return ms.ToArray();
            }
        }
    }
}
