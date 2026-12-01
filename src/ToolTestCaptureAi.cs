// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 캡처의 AI 도구(배경 지우기·화질 개선) 시험: captureai 묶음. 인터넷을 쓰지 않는다.
// 계산(크기 바꾸기·조각 나누기·받기와 확인)은 재료 없이 보고, 진짜 모델은 시험 폴더의 capture_ai\ 에
// isnet-general-use.onnx와 realesr-general-x4v3.pth가 있을 때만 돌린다(없으면 그 부분만 건너뛴다). 그림은 이 자리에서 그린 것만 쓴다.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Bakkum
{
    static partial class ToolTest
    {
        static void CaptureAiTests()
        {
            Cli.Print("[캡처 AI 도구]");
            AiMathChecks();
            AiFetchChecks();
            string dirAi = P("capture_ai");
            string cut = Path.Combine(dirAi, CaptureModels.Cut.File), sharp = Path.Combine(dirAi, CaptureModels.Sharp.File);
            if (!File.Exists(cut) || !File.Exists(sharp))
            {
                Cli.Print("       참고: " + dirAi + " 에 모델 파일(" + CaptureModels.Cut.File + ", " + CaptureModels.Sharp.File + ")이 없어 진짜 모델 시험은 건너뜀");
                return;
            }
            CaptureModels.LocalSource = delegate (CaptureModel m) { return Path.Combine(dirAi, m.File); };
            try
            {
                AiSharpChecks();
                AiCutChecks();
            }
            finally
            {
                CaptureModels.LocalSource = null;
                try { CaptureModels.DeleteAll(); } catch { }
            }
        }

        static string AiF(float[] a)
        {
            return string.Join(" ", a.Select(v => v.ToString("0.##", CultureInfo.InvariantCulture)));
        }

        static void AiMathChecks()
        {
            // 줄이기: 넓이 평균
            var four = new float[] { 0, 2, 4, 6, 8, 10, 12, 14, 16, 18, 20, 22, 24, 26, 28, 30 };
            var half = AiPixels.Resize(four, 4, 4, 2, 2);
            var third = AiPixels.Resize(new float[] { 3, 6, 9 }, 3, 1, 2, 1);
            Check("크기 바꾸기: 줄일 때는 덮는 넓이만큼 고루 섞는다(4×4 → 2×2, 3 → 2)", AiF(half) == "5 9 21 25" && AiF(third) == "4 8", AiF(half) + " / " + AiF(third));
            var up = AiPixels.Resize(new float[] { 0, 10 }, 2, 1, 4, 1);
            var flat = AiPixels.Resize(new float[] { 7, 7, 7, 7 }, 2, 2, 5, 3);
            Check("크기 바꾸기: 늘릴 때는 두 점 사이를 잇고, 같은 색은 그대로다", AiF(up) == "0 2.5 7.5 10" && flat.Length == 15 && flat.All(v => Math.Abs(v - 7) < 0.001), AiF(up));

            // 배경 지우기의 앞뒤 처리
            var b = new Bgra(2, 1);
            b.P[0] = 10; b.P[1] = 20; b.P[2] = 200; b.P[3] = 255;
            b.P[4] = 0; b.P[5] = 0; b.P[6] = 0; b.P[7] = 0;
            var planes = AiPixels.Planes(b);
            Check("그림 → 색 판: 빨강·초록·파랑 차례, 투명한 곳은 흰 바탕으로", planes[0][0] == 200 && planes[1][0] == 20 && planes[2][0] == 10 && planes[0][1] == 255 && planes[2][1] == 255, AiF(planes[0]) + " / " + AiF(planes[2]));
            var raw = new float[1024 * 1024];
            for (int y = 0; y < 1024; y++)
            {
                for (int x = 0; x < 1024; x++) raw[y * 1024 + x] = x < 512 ? 0.2f : 0.7f;
            }
            var mask = CaptureCut.MaskFor(raw, 8, 4);
            var none = CaptureCut.MaskFor(new float[1024 * 1024], 4, 4);
            Check("배경 지우기: 모델이 낸 값을 0~1로 펴서 그림 크기로 맞춘다(온통 같은 값이면 펴지 않는다)", mask.Length == 32 && mask[0] == 0 && mask[3] == 0 && mask[4] == 1 && mask[7] == 1 && none.All(v => v == 0), AiF(mask.Take(8).ToArray()));
            var pic = new Bgra(4, 1);
            for (int i = 0; i < 4; i++)
            {
                pic.P[i * 4] = 50;
                pic.P[i * 4 + 3] = (byte)(i == 3 ? 100 : 255);
            }
            var cutOut = CaptureCut.Apply(pic, new float[] { 1, 0.5f, 0.02f, 1 });
            var px = cutOut == null ? null : Bgra.From(cutOut);
            Check("배경 지우기: 남길 정도를 투명도로 얹고(아주 옅은 것은 0으로), 이미 투명하던 곳은 더 진해지지 않는다", px != null && px.P[3] == 255 && px.P[7] == 128 && px.P[11] == 0 && px.P[15] == 100 && px.P[0] == 50,
                px == null ? "없음" : px.P[3] + " " + px.P[7] + " " + px.P[11] + " " + px.P[15]);
            Check("배경 지우기: 남은 것이 거의 없으면 결과를 내지 않는다", CaptureCut.Apply(pic, new float[] { 0, 0, 0, 0 }) == null, null);

            // 화질 개선의 조각
            var starts = CaptureSharp.Starts(400);
            Check("화질 개선: 그림을 160픽셀 조각으로 빈틈없이 덮는다(둘레 16픽셀은 이웃을 보기만 한다)", string.Join(",", starts) == "0,160,320" && CaptureSharp.Starts(160).Count == 1 && CaptureSharp.Starts(161).Count == 2 && CaptureSharp.TileCount(400, 170) == 6
                && CaptureSharp.Tile == 192, string.Join(",", starts));
            // 조각 채우기: 그림 밖은 가장자리 색
            var tiny = new[] { new float[] { 0, 51, 102, 153 }, new float[] { 255, 255, 255, 255 }, new float[] { 0, 0, 0, 0 } };
            var input = new float[3 * CaptureSharp.Tile * CaptureSharp.Tile];
            CaptureSharp.FillTile(tiny, 2, 2, 0, 0, input);
            int T = CaptureSharp.Tile, pad = CaptureSharp.Pad;
            Check("화질 개선: 조각의 그림 밖은 가장자리 색을 늘여 채우고 0~1로 넣는다", input[0] == 0 && Math.Abs(input[pad * T + pad + 1] - 0.2f) < 0.001 && Math.Abs(input[(T - 1) * T + T - 1] - 0.6f) < 0.001 && input[T * T] == 1 && input[2 * T * T + 5] == 0,
                input[pad * T + pad + 1] + " " + input[(T - 1) * T + T - 1]);
            // 조각 놓기: 출력이 0이면 가까운 점으로 4배 한 원본과 같다
            var dst = new byte[8 * 8 * 4];
            CaptureSharp.PlaceTile(new float[48 * T * T], input, 2, 2, 0, 0, dst);
            Check("화질 개선: 모델이 더한 것이 없으면 가까운 점으로 4배 한 그림과 같다(빨강 판이 그림의 빨강 자리로)", dst[2] == 0 && dst[(0 * 8 + 4) * 4 + 2] == 51 && dst[(4 * 8 + 0) * 4 + 2] == 102 && dst[(7 * 8 + 7) * 4 + 2] == 153 && dst[1] == 255 && dst[0] == 0,
                dst[2] + " " + dst[(0 * 8 + 4) * 4 + 2] + " " + dst[(4 * 8 + 0) * 4 + 2] + " " + dst[(7 * 8 + 7) * 4 + 2]);
            // 픽셀 펴기: 16장이 4×4 자리로
            var outp = new float[48 * T * T];
            for (int k = 0; k < 16; k++) outp[k * T * T + pad * T + pad] = k / 255f;
            var zero = new float[3 * T * T];
            Array.Clear(dst, 0, dst.Length);
            CaptureSharp.PlaceTile(outp, zero, 2, 2, 0, 0, dst);
            Check("화질 개선: 16장씩 4×4로 편다(줄 먼저)", dst[2] == 0 && dst[(0 * 8 + 3) * 4 + 2] == 3 && dst[(1 * 8 + 0) * 4 + 2] == 4 && dst[(3 * 8 + 3) * 4 + 2] == 15 && dst[(0 * 8 + 4) * 4 + 2] == 0,
                dst[(0 * 8 + 3) * 4 + 2] + " " + dst[(1 * 8 + 0) * 4 + 2] + " " + dst[(3 * 8 + 3) * 4 + 2]);
            var quad = new Bgra(4, 2);
            for (int i = 0; i < 8; i++)
            {
                quad.P[i * 4] = (byte)(i * 10);
                quad.P[i * 4 + 3] = 255;
            }
            var halved = CaptureSharp.Halve(quad);
            Check("화질 개선: 2배는 4배 그림의 네 점 평균", halved.W == 2 && halved.H == 1 && halved.P[0] == 25 && halved.P[4] == 45 && halved.P[3] == 255, halved.P[0] + " " + halved.P[4]);
            Check("화질 개선: 너무 작거나 풀 HD보다 넓은 그림은 까닭을 알리고 하지 않는다", CaptureSharp.WhyNot(1920, 1080) == null && CaptureSharp.WhyNot(300, 200) == null && CaptureSharp.WhyNot(1921, 1080) != null && CaptureSharp.WhyNot(1921, 1080).Contains("자르거나")
                && CaptureSharp.WhyNot(4, 100) != null, CaptureSharp.WhyNot(1921, 1080));
            string ask = CaptureModels.AskBody(CaptureModels.Cut), ask2 = CaptureModels.AskBody(CaptureModels.Sharp);
            Check("받기 전에 묻는 글에 받는 곳·원래 모델·라이선스·크기가 있다", ask.Contains("danielgatis/rembg") && ask.Contains("IS-Net") && ask.Contains("Apache-2.0") && ask.Contains("170MB") && ask.Contains("PC 밖으로 나가지 않아요")
                && ask2.Contains("xinntao/Real-ESRGAN") && ask2.Contains("BSD-3-Clause") && ask2.Contains("5MB"), ask.Replace("\n", " / "));
            Check("받은 모델은 바꿈 자료 폴더 아래에 둔다(프로그램을 지울 때 같이 지워진다)", CaptureModels.Folder.StartsWith(AppInfo.CacheDir, StringComparison.OrdinalIgnoreCase) && CaptureModels.All.All(m => m.Url.StartsWith("https://github.com/") && m.Sha256.Length == 64), CaptureModels.Folder);
        }

        /// 받기와 확인: 지어낸 작은 '모델'로(이 PC의 파일을 복사하는 길). 틀린 파일은 버리고, 맞으면 확인 표시를 남긴다.
        static void AiFetchChecks()
        {
            try { CaptureModels.DeleteAll(); } catch { }
            string from = P("capture_ai_fake.bin");
            var bytes = Encoding.UTF8.GetBytes("지어낸 모델 파일입니다. " + new string('x', 5000));
            File.WriteAllBytes(from, bytes);
            var fake = new CaptureModel
            {
                Id = "fake",
                File = "fake.bin",
                Url = "http://127.0.0.1:9/none",
                Size = bytes.Length,
                Sha256 = WhisperModels.Sha256Of(from),
                Source = "시험",
                Origin = "시험",
                License = "없음",
                Words = new ModelWords { Name = "시험 모델", Object = "시험 모델을", Again = "[시험]을", Hosts = "github.com과 githubusercontent.com", Host = "github.com" }
            };
            var said = new List<string>();
            Action<string, double> report = delegate (string what, double p) { said.Add(what); };
            try
            {
                // 내용이 다른 파일
                string wrong = P("capture_ai_wrong.bin");
                var bad = (byte[])bytes.Clone();
                bad[100] ^= 1;
                File.WriteAllBytes(wrong, bad);
                CaptureModels.LocalSource = delegate { return wrong; };
                string error = null;
                try { CaptureModels.Prepare(fake, report, delegate { return false; }); }
                catch (UserFacingException ex) { error = ex.Message; }
                Check("모델 받기: 받은 파일이 정해 둔 것과 다르면(SHA-256) 버리고 알린다", error != null && error.Contains("원래 파일과 달라요") && !CaptureModels.Ready(fake) && Directory.GetFiles(CaptureModels.Folder).Length == 0, error ?? "오류 없음");
                // 멈추기
                bool stopped = false;
                try { CaptureModels.Prepare(fake, report, delegate { return true; }); }
                catch (OperationCanceledException) { stopped = true; }
                Check("모델 받기: 멈추면 그만두고 준비됐다고 하지 않는다", stopped && !CaptureModels.Ready(fake), null);
                // 맞는 파일
                CaptureModels.LocalSource = delegate { return from; };
                CaptureModels.Prepare(fake, report, delegate { return false; });
                Check("모델 받기: 맞는 파일이면 제자리에 두고 확인 표시를 남긴다", CaptureModels.Ready(fake) && File.Exists(CaptureModels.PathOf(fake)) && CaptureModels.UsedBytes() >= bytes.Length && said.Contains("받은 파일을 확인하는 중") && said.Contains("다 받았어요")
                    && !File.Exists(CaptureModels.PathOf(fake) + ".받는중"), string.Join(" → ", said.Distinct()));
                // 확인 표시만 없을 때는 다시 받지 않고 확인만
                File.Delete(CaptureModels.PathOf(fake) + ".ok");
                bool lost = !CaptureModels.Ready(fake);
                CaptureModels.LocalSource = delegate { throw new InvalidOperationException("다시 받으면 안 됨"); };
                CaptureModels.Prepare(fake, report, delegate { return false; });
                Check("모델 받기: 확인 표시만 없으면 파일을 다시 재서 표시만 되살린다(다시 받지 않는다)", lost && CaptureModels.Ready(fake), null);
                // 파일이 바뀌면(크기가 다르면) 준비되지 않은 것으로 본다
                File.WriteAllBytes(CaptureModels.PathOf(fake), new byte[10]);
                Check("모델 받기: 받아 둔 파일의 크기가 달라지면 준비되지 않은 것으로 본다", !CaptureModels.Ready(fake), null);
                CaptureModels.DeleteAll();
                Check("받은 AI 모델 지우기: 폴더째 지운다", !Directory.Exists(CaptureModels.Folder) && CaptureModels.UsedBytes() == 0, null);
                // 막혔을 때의 안내는 받는 곳(GitHub) 주소를 말한다(자동 자막은 Hugging Face 그대로)
                string blocked = WhisperModels.BlockedFor(fake.Words), hf = WhisperModels.BlockedFor(ModelWords.AutoSub);
                Check("모델 받기가 막혔을 때: 열어 달라고 할 주소가 받는 곳과 맞는다", blocked.Contains("github.com과 githubusercontent.com") && !blocked.Contains("huggingface") && hf.Contains("huggingface.co와 hf.co"), blocked);
            }
            finally
            {
                CaptureModels.LocalSource = null;
            }
        }

        /// 시험 그림: 흰 바탕에 글자와 선(작은 화면 캡처처럼)
        static BitmapSource AiDrawn(int w, int h)
        {
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h));
                var face = new Typeface(Theme.Font, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
                dc.DrawText(new FormattedText("가정통신문 2026", CultureInfo.GetCultureInfo("ko-KR"), FlowDirection.LeftToRight, face, 15, Brushes.Black, 1.0), new Point(8, 6));
                dc.DrawText(new FormattedText("현장 체험 학습 안내", CultureInfo.GetCultureInfo("ko-KR"), FlowDirection.LeftToRight, face, 11, Brushes.DarkBlue, 1.0), new Point(8, 30));
                dc.DrawRectangle(Brushes.Red, null, new Rect(8, 60, w - 16, 3));
                dc.DrawEllipse(Brushes.Green, null, new Point(w - 30, h - 30), 18, 18);
            }
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }

        static double AiMean(Bgra b, int x0, int y0, int x1, int y1, int channel)
        {
            double sum = 0;
            int n = 0;
            for (int y = y0; y < y1; y++)
            {
                for (int x = x0; x < x1; x++)
                {
                    sum += b.P[(y * b.W + x) * 4 + channel];
                    n++;
                }
            }
            return n == 0 ? 0 : sum / n;
        }

        static void AiSharpChecks()
        {
            var m = CaptureModels.Sharp;
            var clock = Stopwatch.StartNew();
            CaptureModels.Prepare(m, delegate { }, delegate { return false; });
            Check("화질 개선 모델: 시험 폴더의 공식 파일이 정해 둔 SHA-256과 같다", CaptureModels.Ready(m), clock.ElapsedMilliseconds + "ms");

            // 단색: 그대로 나와야 한다(가중치를 제자리에 옮겨 적었는지)
            int w = 200, h = 96;
            var gray = new Bgra(w, h);
            for (int i = 0; i < gray.P.Length; i += 4)
            {
                gray.P[i] = 90;
                gray.P[i + 1] = 140;
                gray.P[i + 2] = 200;
                gray.P[i + 3] = 255;
            }
            var seen = new List<double>();
            clock.Restart();
            var big = Bgra.From(CaptureSharp.Run(gray.ToBitmap(), 4, delegate (double p) { seen.Add(p); }, delegate { return false; }));
            long first = clock.ElapsedMilliseconds;
            double bm = AiMean(big, 0, 0, big.W, big.H, 0), gm = AiMean(big, 0, 0, big.W, big.H, 1), rm = AiMean(big, 0, 0, big.W, big.H, 2);
            Check("화질 개선: 단색 그림은 4배 크기의 같은 색으로 나온다(가중치가 제자리에 있다)", big.W == 800 && big.H == 384 && Math.Abs(bm - 90) < 4 && Math.Abs(gm - 140) < 4 && Math.Abs(rm - 200) < 4 && big.P[3] == 255,
                big.W + "×" + big.H + " 파랑 " + bm.ToString("0.0") + " 초록 " + gm.ToString("0.0") + " 빨강 " + rm.ToString("0.0"));
            Check("화질 개선: 조각마다 진행률을 알린다", seen.Count == 2 && seen[0] == 0.5 && seen[1] == 1, string.Join(",", seen));
            long onnxSize = Directory.GetFiles(CaptureModels.Folder, "*.onnx").Select(f => new FileInfo(f).Length).FirstOrDefault();
            Check("화질 개선: 받은 파일에서 옮겨 적은 ONNX가 가중치 크기와 맞는다(약 4.9MB)", onnxSize > 4800000 && onnxSize < 4950000, onnxSize + "바이트");

            // 반은 검정, 반은 흰색: 경계가 흐려지지 않고, 조각 이음매(x = 160)에 줄이 생기지 않는다
            w = 320;
            h = 64;
            var edge = new Bgra(w, h);
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int i = (y * w + x) * 4;
                    byte v = (byte)(x < 100 ? 0 : 255);
                    edge.P[i] = edge.P[i + 1] = edge.P[i + 2] = v;
                    edge.P[i + 3] = 255;
                }
            }
            big = Bgra.From(CaptureSharp.Run(edge.ToBitmap(), 4, null, delegate { return false; }));
            double dark = AiMean(big, 0, 0, 380, big.H, 1), light = AiMean(big, 420, 0, big.W, big.H, 1);
            double seam = Math.Abs(AiMean(big, 636, 0, 640, big.H, 1) - AiMean(big, 640, 0, 644, big.H, 1));
            Check("화질 개선: 검정·흰색 경계가 그대로 또렷하고 조각 이음매에 줄이 없다", dark < 6 && light > 249 && seam < 1.5, "어두운 쪽 " + dark.ToString("0.0") + " · 밝은 쪽 " + light.ToString("0.0") + " · 이음매 차이 " + seam.ToString("0.00"));

            // 글자가 있는 그림: 가까운 점으로 키운 것과 전체 밝기는 비슷하되 똑같지는 않다(무언가를 했다), 2배도 된다
            var drawn = AiDrawn(200, 100);
            clock.Restart();
            var up4 = Bgra.From(CaptureSharp.Run(drawn, 4, null, delegate { return false; }));
            long ms = clock.ElapsedMilliseconds;
            var srcPx = Bgra.From(drawn);
            double diff = 0;
            long differs = 0;
            for (int y = 0; y < up4.H; y++)
            {
                for (int x = 0; x < up4.W; x++)
                {
                    int d = Math.Abs(up4.P[(y * up4.W + x) * 4 + 1] - srcPx.P[((y / 4) * srcPx.W + x / 4) * 4 + 1]);
                    diff += d;
                    if (d > 24) differs++;
                }
            }
            diff /= (double)up4.W * up4.H;
            Check("화질 개선: 글자가 있는 그림을 4배로(전체는 원본과 닮고, 글자 둘레는 새로 그린다)", up4.W == 800 && up4.H == 400 && diff < 12 && differs > 500, "평균 차이 " + diff.ToString("0.00") + " · 달라진 점 " + differs + "개 · " + ms + "ms(조각 2개)");
            var up2 = CaptureSharp.Run(drawn, 2, null, delegate { return false; });
            Check("화질 개선: 2배는 가로·세로가 두 배다", up2.PixelWidth == 400 && up2.PixelHeight == 200, up2.PixelWidth + "×" + up2.PixelHeight);
            File.WriteAllBytes(P("capture_ai_sharp_before.png"), CaptureUi.Encode(drawn, "png"));
            File.WriteAllBytes(P("capture_ai_sharp_after.png"), CaptureUi.Encode(up4.ToBitmap(), "png"));
            bool cancelled = false;
            try { CaptureSharp.Run(drawn, 4, null, delegate { return true; }); }
            catch (OperationCanceledException) { cancelled = true; }
            Check("화질 개선: 멈추면 그만둔다", cancelled, null);
            Cli.Print("       참고: 화질 개선 — 처음(모델 옮겨 적기 포함, 조각 2개) " + first + "ms, 그다음 조각 2개 " + ms + "ms → 조각 하나에 약 " + (ms / 2) + "ms. 풀 HD(조각 84개)는 약 " + (ms / 2 * 84 / 1000) + "초로 어림.");
        }

        static void AiCutChecks()
        {
            var m = CaptureModels.Cut;
            var clock = Stopwatch.StartNew();
            CaptureModels.Prepare(m, delegate { }, delegate { return false; });
            Check("배경 지우기 모델: 시험 폴더의 파일이 정해 둔 SHA-256과 같다", CaptureModels.Ready(m), clock.ElapsedMilliseconds + "ms(복사·확인)");
            // 옅은 바탕 한가운데에 또렷한 물건(컵 모양) 하나
            int w = 640, h = 480;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(232, 236, 240), Color.FromRgb(205, 212, 220), 90), null, new Rect(0, 0, w, h));
                var body = new SolidColorBrush(Color.FromRgb(196, 60, 48));
                dc.DrawRoundedRectangle(body, null, new Rect(230, 150, 180, 220), 18, 18);
                dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(120, 30, 24)), null, new Point(320, 152), 90, 16);
                dc.DrawEllipse(null, new Pen(body, 22), new Point(425, 250), 40, 55);
            }
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            long before = Process.GetCurrentProcess().PrivateMemorySize64;
            clock.Restart();
            var result = CaptureCut.Run(rtb, delegate { return false; });
            long ms = clock.ElapsedMilliseconds;
            Process.GetCurrentProcess().Refresh();
            long peak = Process.GetCurrentProcess().PeakWorkingSet64;
            var px = Bgra.From(result);
            double inside = AiMean(px, 260, 190, 380, 340, 3), corners = (AiMean(px, 0, 0, 80, 80, 3) + AiMean(px, w - 80, 0, w, 80, 3) + AiMean(px, 0, h - 80, 80, h, 3) + AiMean(px, w - 80, h - 80, w, h, 3)) / 4;
            Check("배경 지우기: 가운데 물건은 남기고 네 귀퉁이 바탕은 투명하게 한다", result.PixelWidth == w && result.PixelHeight == h && inside > 230 && corners < 20, "물건 속 " + inside.ToString("0") + " · 귀퉁이 " + corners.ToString("0") + " (0 투명 ~ 255 남김)");
            var srcPx = Bgra.From(rtb);
            int at = (260 * w + 320) * 4;
            Check("배경 지우기: 남긴 곳의 색은 원래 그대로다", Math.Abs(px.P[at] - srcPx.P[at]) <= 1 && Math.Abs(px.P[at + 2] - srcPx.P[at + 2]) <= 1, px.P[at + 2] + " / " + srcPx.P[at + 2]);
            File.WriteAllBytes(P("capture_ai_cut_before.png"), CaptureUi.Encode(rtb, "png"));
            File.WriteAllBytes(P("capture_ai_cut_after.png"), CaptureUi.Encode(result, "png"));
            // 결과 창에서 끝까지: 더 보기 → 배경 지우기 → 새 결과 창(모델이 받아져 있으니 묻지 않는다)
            var ed = CaptureEditor.ForTest(new CaptureResult { Image = rtb, Region = new System.Drawing.Rectangle(0, 0, w, h), Title = "컵", Time = new DateTime(2026, 12, 1, 13, 0, 0), Mode = "smart", Scale = 1 });
            try
            {
                var item = ed.MoreItems().First(x => x != null && x.Text == "배경 지우기");
                item.Run();
                bool busy = ReadPlain(ed.StatusForTest).Contains("Esc로 멈추기");
                Pump(delegate { return ed.LastAiForTest != null; }, 60000);
                var win = ed.LastAiForTest;
                bool clear = false;
                if (win != null)
                {
                    var outPx = Bgra.From(win.OutputForTest());
                    clear = outPx.P[3] == 0 && outPx.P[(240 * w + 320) * 4 + 3] == 255;
                }
                Check("결과 창: 더 보기 → 배경 지우기가 다른 스레드에서 돌고 새 결과 창에 투명한 그림을 연다", busy && win != null && clear && win.TitleForTest == "컵 · 배경 지움" && ReadPlain(win.StatusForTest).StartsWith("배경을 지웠어요"),
                    busy + " · " + (win == null ? "창 없음" : win.TitleForTest + " · " + clear));
                if (win != null) win.Close();
                string names = string.Join(",", ed.MoreItems().Where(x => x != null).Select(x => x.Text));
                Check("결과 창 더 보기: 받은 모델이 있으면 [받은 AI 모델 지우기 (크기)]가 나온다", names.Contains("받은 AI 모델 지우기 (1") && names.Contains("MB)"), names);
                // 돌리는 중에 Esc: 창을 닫지 않고 그 일만 멈춘다
                ed.LastAiForTest = null;
                item.Run();
                bool took = ed.HandleKey(System.Windows.Input.Key.Escape, System.Windows.Input.ModifierKeys.None);
                Pump(delegate { return ReadPlain(ed.StatusForTest).StartsWith("멈췄어요"); }, 60000);
                Check("결과 창: AI 도구가 도는 중에 Esc를 누르면 창은 그대로 두고 그 일만 멈춘다", took && ed.LastAiForTest == null && ReadPlain(ed.StatusForTest).StartsWith("멈췄어요"), ReadPlain(ed.StatusForTest));
            }
            finally
            {
                ed.Close();
            }
            string small = null;
            try { CaptureCut.Run(CapGradient(20, 20), delegate { return false; }); }
            catch (UserFacingException ex) { small = ex.Message; }
            Check("배경 지우기: 너무 작은 그림은 까닭을 알리고 하지 않는다", small != null && small.Contains("너무 작아서"), small);
            Cli.Print("       참고: 배경 지우기 — 640×480 한 장 " + ms + "ms(모델 열기 포함), 이 시험 프로세스의 메모리 최고 " + (peak / 1024 / 1024) + "MB(시작할 때 " + (before / 1024 / 1024) + "MB)");
        }
    }
}
