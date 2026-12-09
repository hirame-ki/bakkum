// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 영상 편집 내보내기 용량(#128): 가볍게 압축된 원본이 몇 배로 불어나지 않게, 원본의 초당 비트에 맞춘 천장을 둔다.
//  - ExportSizePlanTests: 셈만 본다(파일을 만들지 않는다. video 묶음에서 돈다).
//  - ExportSizeTests(묶음 exportsize, 기본 묶음에는 넣지 않는다: 1080p 영상을 여러 번 만들어 무겁다):
//    지어낸 '수업 화면'(글자·움직임 적음)과 '무늬·움직임 많은 영상'을 가볍게 압축해 원본으로 삼고,
//    원본의 1·1.2·1.5·2·3배와 옛 규칙(화면 크기로만 셈한 값)으로 다시 내보내 크기와 화질(원본과 견준 PSNR)을 적는다.
//    여유(VideoExport.SourceHeadroom)는 이 숫자로 정한다.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Bakkum
{
    static partial class ToolTest
    {
        static MediaProbe FakeProbe(int w, int h, double fps, double seconds, double videoBps, string codec, bool audio)
        {
            double all = audio ? videoBps + 160000 : videoBps;
            return new MediaProbe
            {
                HasVideo = true, HasAudio = audio, Width = w, Height = h, FpsN = (uint)Math.Round(fps * 1000), FpsD = 1000,
                Seconds = seconds, Bytes = (long)(all * seconds / 8), VideoCodec = codec
            };
        }

        /// 셈: 원본에 맞춘 천장이 언제 얼마로 걸리는지
        static void ExportSizePlanTests()
        {
            Cli.Print("[영상 편집: 내보내기 용량 셈]");
            // 제보(#128): 1080p·30장·1시간·400MB쯤(초당 약 0.9Mbps, 소리 포함) → 옛 규칙은 6.2Mbps(약 2.8GB)
            var lecture = FakeProbe(1920, 1080, 30, 3600, 740000, "H264", true);
            double mid = VideoExport.SourceRoom(lecture, 1920, 1080, 30, "mid");
            double old = 1920.0 * 1080 * 30 * 0.1;
            Check("가벼운 원본(1080p 0.74Mbps): 중간 화질의 천장은 원본의 " + VideoExport.SourceHeadroom("mid").ToString("0.0#") + "배",
                Near(mid, 740000 * VideoExport.SourceHeadroom("mid"), 1) && mid < old / 3, (mid / 1e6).ToString("0.00") + "Mbps (옛 규칙 " + (old / 1e6).ToString("0.00") + "Mbps)");
            double lo = VideoExport.SourceRoom(lecture, 1920, 1080, 30, "low"), hi = VideoExport.SourceRoom(lecture, 1920, 1080, 30, "high"), mx = VideoExport.SourceRoom(lecture, 1920, 1080, 30, "max");
            Check("화질 단계가 높을수록 천장도 높다(낮음 < 중간 < 높음 < 최고)", lo < mid && mid < hi && hi < mx && lo >= 740000,
                (lo / 1e6).ToString("0.00") + " · " + (mid / 1e6).ToString("0.00") + " · " + (hi / 1e6).ToString("0.00") + " · " + (mx / 1e6).ToString("0.00") + "Mbps");
            var hevc = FakeProbe(1920, 1080, 30, 3600, 740000, "HEVC", true);
            var unknown = FakeProbe(1920, 1080, 30, 3600, 740000, "", true);
            Check("H.264가 아닌 원본(HEVC·모르는 방식)은 여유를 더 준다",
                Near(VideoExport.SourceRoom(hevc, 1920, 1080, 30, "mid"), mid * VideoExport.OtherCodecHeadroom, 1) &&
                Near(VideoExport.SourceRoom(unknown, 1920, 1080, 30, "mid"), mid * VideoExport.OtherCodecHeadroom, 1) &&
                FakeProbe(1, 1, 30, 1, 1000, "avc1", false).IsH264, null);
            double half = VideoExport.SourceRoom(lecture, 1280, 720, 30, "mid"), up = VideoExport.SourceRoom(FakeProbe(1280, 720, 30, 60, 740000, "H264", false), 1920, 1080, 30, "mid");
            Check("작게 내보내면 천장도 내려가지만 화소 수만큼 다 내리지는 않고, 키워 내보내면 올라간다",
                half < mid && half > mid * (1280.0 * 720) / (1920.0 * 1080) && up > 740000 * VideoExport.SourceHeadroom("mid") && up < 740000 * VideoExport.SourceHeadroom("mid") * 2.25,
                (half / 1e6).ToString("0.00") + " · " + (up / 1e6).ToString("0.00") + "Mbps");
            Check("원본 정보를 모르면(길이 0·크기 0·장수 0) 천장을 두지 않는다",
                VideoExport.SourceRoom(FakeProbe(1920, 1080, 30, 0, 740000, "H264", true), 1920, 1080, 30, "mid") == 0 &&
                VideoExport.SourceRoom(FakeProbe(0, 0, 30, 60, 740000, "H264", true), 1920, 1080, 30, "mid") == 0 &&
                VideoExport.SourceRoom(FakeProbe(1920, 1080, 0, 60, 740000, "H264", true), 1920, 1080, 30, "mid") == 0, null);

            // 계획: 편집 전체로 셈한다. 파일은 빈 파일이고 정보만 넣어 둔다(진짜 영상은 묶음 exportsize에서).
            string pd = P("sizeplan");
            if (Directory.Exists(pd)) Directory.Delete(pd, true);
            Directory.CreateDirectory(pd);
            string fLecture = Path.Combine(pd, "수업.mp4"), fPhone = Path.Combine(pd, "휴대폰.mp4"), fTiny = Path.Combine(pd, "아주가벼움.mp4"), fUnknown = Path.Combine(pd, "모름.mp4"), fPhoto = Path.Combine(pd, "사진.jpg");
            foreach (string f in new[] { fLecture, fPhone, fTiny, fUnknown, fPhoto }) File.WriteAllBytes(f, new byte[0]);
            VMedia.Remember(fLecture, lecture);
            VMedia.Remember(fPhone, FakeProbe(1920, 1080, 30, 60, 17000000, "H264", true));
            VMedia.Remember(fTiny, FakeProbe(1920, 1080, 30, 3600, 100000, "H264", false));
            VMedia.Remember(fUnknown, null);
            try
            {
                Func<VProject> make = delegate
                {
                    var q = new VProject { Aspect = "16:9", SourceW = 1920, SourceH = 1080, Fps = 30 };
                    q.Opened.Add(fLecture);
                    return q;
                };
                Func<string, double, VClip> clip = delegate (string path, double sec) { return new VClip { Kind = "video", Path = path, In = 0, Out = sec }; };
                double rule = 1920.0 * 1080 * 30 * 0.1, cap = 740000 * VideoExport.SourceHeadroom("mid");

                var one = make();
                one.Clips.Add(clip(fLecture, 3600));
                var plan = VideoExport.Plan(one, "mid");
                Check("제보한 꼴(1시간 · 약 400MB 수업 영상에 자막): 예상 크기가 원본의 2배를 넘지 않는다(예전에는 약 7배)",
                    plan.W == 1920 && Near(plan.VideoBps, cap, 2) && plan.EstimatedBytes < lecture.Bytes * 2 && plan.EstimatedBytes > lecture.Bytes,
                    "원본 " + Conversions.Size(lecture.Bytes) + " → 예상 " + Conversions.Size(plan.EstimatedBytes) + " (" + (plan.VideoBps / 1e6).ToString("0.00") + "Mbps, 예전 셈이면 " + Conversions.Size((long)((rule / 8 + 24000) * 3600 * 1.03)) + ")");
                var bpsBy = VideoExport.Qualities.Select(x => (double)VideoExport.Plan(one, x[0]).VideoBps).ToList();
                bool distinct = true;
                for (int i = 1; i < bpsBy.Count; i++) if (Math.Abs(bpsBy[i] - bpsBy[i - 1]) < 50000) distinct = false;
                Check("화질 단계마다 값이 다르고, 어느 단계도 예전 셈을 넘지 않는다", distinct && bpsBy.Count == 4 && bpsBy.Max() < rule,
                    string.Join(" · ", VideoExport.Qualities.Select((x, i) => x[1] + " " + (bpsBy[i] / 1e6).ToString("0.00"))) + "Mbps");

                var phone = make();
                phone.Clips.Add(clip(fPhone, 60));
                var mixed = make();
                mixed.Clips.Add(clip(fLecture, 3600));
                mixed.Clips.Add(clip(fPhone, 60));
                Check("넉넉하게 압축된 원본(휴대폰 17Mbps)은 예전 셈 그대로이고, 가벼운 영상과 섞여도 좋은 쪽에 맞춘다",
                    Near(VideoExport.Plan(phone, "mid").VideoBps, rule, 2) && Near(VideoExport.Plan(mixed, "mid").VideoBps, rule, 2), (VideoExport.Plan(mixed, "mid").VideoBps / 1e6).ToString("0.00") + "Mbps");

                var title = make();
                title.Clips.Add(new VClip { Kind = "photo", Path = fPhoto, Dur = 4 });
                title.Clips.Add(clip(fLecture, 3600));
                var album = make();
                for (int i = 0; i < 9; i++) album.Clips.Add(new VClip { Kind = "photo", Path = fPhoto, Dur = 4 });
                album.Clips.Add(clip(fLecture, 4));
                double tb = VideoExport.Plan(title, "mid").VideoBps, ab = VideoExport.Plan(album, "mid").VideoBps;
                Check("사진 조각은 그 시간만큼 예전 셈으로: 제목 사진 한 장은 거의 그대로, 사진이 대부분이면 예전 셈에 가깝다",
                    tb > cap && tb < cap * 1.02 && Near(ab, (cap * 4 + rule * 36) / 40, 2), (tb / 1e6).ToString("0.000") + " · " + (ab / 1e6).ToString("0.00") + "Mbps");

                var pip = make();
                pip.Clips.Add(clip(fLecture, 3600));
                pip.Items.Add(new VItem { Kind = "pip", Path = fPhone, Start = 0, End = 60, X = 0.8, Y = 0.2, W = 0.3 });
                double pb = VideoExport.Plan(pip, "mid").VideoBps, pipShare = VideoExport.SourceRoom(VMedia.Probe(fPhone), 576, 324, 30, "mid");
                Check("작은 화면으로 얹은 영상은 차지하는 크기만큼 더한다", Near(pb, cap + pipShare, 2) && pipShare > 500000 && pb < rule, (pb / 1e6).ToString("0.00") + "Mbps (작은 화면 몫 " + (pipShare / 1e6).ToString("0.00") + ")");

                var fast = make();
                fast.Clips.Add(new VClip { Kind = "video", Path = fLecture, In = 0, Out = 3600, Speed = 2 });
                var veryFast = make();
                veryFast.Clips.Add(new VClip { Kind = "video", Path = fLecture, In = 0, Out = 3600, Speed = 8 });
                var slow = make();
                slow.Clips.Add(new VClip { Kind = "video", Path = fLecture, In = 0, Out = 3600, Speed = 0.5 });
                Check("빠르게 돌린 조각은 더 준다(2배 빠르기 1.41배, 많이 빨라도 2배까지), 느리게는 그대로",
                    Near(VideoExport.Plan(fast, "mid").VideoBps, cap * Math.Sqrt(2), 2) && Near(VideoExport.Plan(veryFast, "mid").VideoBps, cap * 2, 2) && Near(VideoExport.Plan(slow, "mid").VideoBps, cap, 2), null);

                var tiny = make();
                tiny.Clips.Add(clip(fTiny, 3600));
                Check("아주 가벼운 원본(1080p 0.1Mbps)도 바닥(0.31Mbps) 아래로는 내리지 않는다", Near(VideoExport.Plan(tiny, "mid").VideoBps, 1920.0 * 1080 * 30 * 0.005, 2) && Near(VideoExport.Plan(tiny, "max").VideoBps, 1920.0 * 1080 * 30 * 0.005, 2),
                    (VideoExport.Plan(tiny, "mid").VideoBps / 1e6).ToString("0.00") + "Mbps");

                var lost = make();
                lost.Clips.Add(clip(fLecture, 3600));
                lost.Clips.Add(clip(fUnknown, 60));
                Check("정보를 못 읽은 영상 조각이 하나라도 있으면 예전 셈 그대로", Near(VideoExport.Plan(lost, "mid").VideoBps, rule, 2), (VideoExport.Plan(lost, "mid").VideoBps / 1e6).ToString("0.00") + "Mbps");

                var small = make();
                small.Clips.Add(clip(fLecture, 3600));
                small.Export.Preset = "youtube";
                small.Export.Height = 720;
                var kakao = make();
                kakao.Clips.Add(clip(fLecture, 3600));
                kakao.Export.Preset = "kakao";
                double sb = VideoExport.Plan(small, "mid").VideoBps;
                Check("작게 내보내면(유튜브 720p · 카톡) 그만큼 더 가볍다", sb < cap && Near(sb, half, 2) && VideoExport.Plan(small, "mid").H == 720 && VideoExport.Plan(kakao, "mid").VideoBps <= sb, (sb / 1e6).ToString("0.00") + "Mbps");

                var target = make();
                target.Clips.Add(clip(fLecture, 3600));
                target.Export.Preset = "size";
                target.Export.TargetMb = 2000;
                Check("용량 맞추기는 고른 용량을 그대로 따른다(원본에 맞추지 않는다)", VideoExport.Plan(target, "mid").VideoBps > cap * 2, (VideoExport.Plan(target, "mid").VideoBps / 1e6).ToString("0.00") + "Mbps");

                // 사진·색 바탕만 있으면 예전 그대로
                var plain = make();
                plain.Clips.Add(new VClip { Kind = "color", Rgb = 0x204060, Dur = 10 });
                plain.Clips.Add(new VClip { Kind = "photo", Path = fPhoto, Dur = 4 });
                Check("영상 조각이 없는 편집(색 바탕·사진)은 예전 셈 그대로", Near(VideoExport.Plan(plain, "mid").VideoBps, rule, 2), (VideoExport.Plan(plain, "mid").VideoBps / 1e6).ToString("0.00") + "Mbps");
            }
            finally
            {
                foreach (string f in new[] { fLecture, fPhone, fTiny, fUnknown }) VMedia.Forget(f);
                try { Directory.Delete(pd, true); } catch (Exception) { }
            }
        }

        /// 글자가 많은 수업 화면 흉내(지어낸 문장)
        static VProject LectureLike(double sec)
        {
            var p = new VProject { Aspect = "16:9", SourceW = 1920, SourceH = 1080, Fps = 30, Duck = false };
            p.Clips.Add(new VClip { Kind = "color", Rgb = 0x1E2430, Dur = sec });
            string[] lines =
            {
                "물질의 상태 변화", "고체가 액체로 변하는 것을 융해라고 합니다", "액체가 기체로 변하는 것은 기화입니다",
                "기체가 액체로 돌아오면 액화라고 부릅니다", "온도와 압력에 따라 상태가 달라집니다", "오늘의 실험: 얼음이 녹는 시간 재기", "다음 시간에는 끓는점을 알아봅니다"
            };
            int slides = (int)Math.Ceiling(sec / 3);
            for (int s = 0; s < slides; s++)
            {
                for (int l = 0; l < lines.Length; l++)
                {
                    p.Items.Add(new VItem
                    {
                        // 첫 줄은 제목, 나머지는 쪽마다 한 줄씩 돌려 쓴다(쪽이 바뀔 때 글자가 다 바뀌게)
                        Kind = "text", Text = l == 0 ? (s + 1) + "차시 · " + lines[0] : l + ". " + lines[1 + (l - 1 + s) % (lines.Length - 1)],
                        Start = s * 3, End = Math.Min(sec, s * 3 + 3), X = 0.5, Y = 0.12 + 0.125 * l, Size = l == 0 ? 0.07 : 0.045, In = "none", Out = "none"
                    });
                }
            }
            var pointer = new VItem { Kind = "sticker", Sticker = "star", Start = 0, End = sec, X = 0.1, Y = 0.2, W = 0.04, In = "none", Out = "none" };
            pointer.Keys.Add(new VKey { T = 0, X = 0.1, Y = 0.2 });
            pointer.Keys.Add(new VKey { T = sec / 2, X = 0.85, Y = 0.6 });
            pointer.Keys.Add(new VKey { T = sec, X = 0.2, Y = 0.9 });
            p.Items.Add(pointer);
            return p;
        }

        /// 무늬가 많고 천천히 옆으로 흐르는 화면 + 움직이는 막대(압축하기 어려운 쪽)
        static void MakeBusy(string path, double seconds, uint bps)
        {
            const int W = 1920, H = 1080;
            if (File.Exists(path)) File.Delete(path);
            var tex = BlockNoise(W, H, 12, 9);
            var enc = new VEncoder(path, W, H, 30, bps, 0, null, 0, seconds, () => false) { KeyEvery = 150 };
            enc.Start();
            var buffers = new Queue<byte[]>();
            int n = (int)Math.Round(seconds * 30);
            try
            {
                for (int i = 0; i < n; i++)
                {
                    byte[] px;
                    lock (buffers) px = buffers.Count > 0 ? buffers.Dequeue() : new byte[W * H * 4];
                    int shift = (i * 3) % W;
                    for (int y = 0; y < H; y++)
                    {
                        Buffer.BlockCopy(tex, (y * W + shift) * 4, px, y * W * 4, (W - shift) * 4);
                        if (shift > 0) Buffer.BlockCopy(tex, y * W * 4, px, (y * W + W - shift) * 4, shift * 4);
                    }
                    int bar = (i * 23) % (W - 60);
                    for (int y = 200; y < 880; y++)
                    {
                        for (int x = bar, o = (y * W + bar) * 4; x < bar + 60; x++, o += 4) { px[o] = 40; px[o + 1] = 200; px[o + 2] = 240; }
                    }
                    enc.AddVideo(px, i, delegate (byte[] done) { lock (buffers) buffers.Enqueue(done); });
                }
            }
            finally
            {
                enc.Finish();
            }
        }

        /// 두 영상의 같은 시각 장끼리 견준 PSNR(dB): 평균과 가장 나쁜 장. 못 읽으면 -1.
        static double Psnr(string a, string b, double seconds, int frames, out double worst)
        {
            worst = -1;
            double sum = 0;
            int n = 0;
            using (var ra = new VideoReader(a, 1920, 1920, false))
            using (var rb = new VideoReader(b, 1920, 1920, false))
            {
                for (int i = 0; i < frames; i++)
                {
                    double t = (Math.Floor((i + 0.5) * seconds * 30 / frames) + 0.5) / 30, ft;
                    var pa = ra.At(t, out ft);
                    if (pa == null) continue;
                    var ca = (byte[])pa.Clone();
                    var pb = rb.At(t, out ft);
                    if (pb == null || pb.Length != ca.Length) continue;
                    double se = 0;
                    for (int k = 0; k < ca.Length; k += 4)
                    {
                        int d0 = ca[k] - pb[k], d1 = ca[k + 1] - pb[k + 1], d2 = ca[k + 2] - pb[k + 2];
                        se += d0 * d0 + d1 * d1 + d2 * d2;
                    }
                    double mse = se / (ca.Length / 4 * 3);
                    double db = mse <= 0 ? 99 : 10 * Math.Log10(255.0 * 255.0 / mse);
                    sum += db;
                    n++;
                    if (worst < 0 || db < worst) worst = db;
                }
            }
            return n == 0 ? -1 : sum / n;
        }

        static void ExportSizeTests()
        {
            Cli.Print("[내보내기 용량: 원본에 맞춘 여유 재기]");
            if (string.IsNullOrEmpty(AppInfo.DataDirOverride))
            {
                Check("자료 폴더를 임시로 바꾸고 시험한다", false, "선생님의 진짜 자료 폴더를 건드리지 않으려고 멈췄어요.");
                return;
            }
            string w = P("sizejob");
            if (Directory.Exists(w)) Directory.Delete(w, true);
            Directory.CreateDirectory(w);
            VWaveOut.Silent = true;
            const double Sec = 12;

            // 원본 둘: 가볍게 압축한 수업 화면(1080p 0.75Mbps), 무늬·움직임 많은 영상(1080p 3Mbps)
            string lecture = Path.Combine(w, "원본_수업화면.mp4"), busy = Path.Combine(w, "원본_무늬많음.mp4");
            var lj = ExportNow(LectureLike(Sec), new VExportPlan { Kind = "video", W = 1920, H = 1080, Fps = 30, VideoBps = 750000, AudioBytesPerSec = 0, From = 0, To = Sec, Output = lecture, Label = "시험" }, null);
            MakeBusy(busy, Sec, 3000000);
            var lp = Probe(lecture);
            var bp = Probe(busy);
            Check("재료: 수업 화면·무늬 많은 영상(1080p 12초)", lp != null && bp != null && lp.Width == 1920 && bp.Width == 1920 && lp.IsH264 && bp.IsH264 && lj.Problems.Count == 0,
                Say(lp) + " / " + Say(bp) + " " + string.Join(" / ", lj.Problems));
            if (lp == null || bp == null) return;

            double oldRule = 1920.0 * 1080 * 30 * 0.1;
            foreach (var src in new[] { new KeyValuePair<string, string>("수업 화면", lecture), new KeyValuePair<string, string>("무늬 많음", busy) })
            {
                var pr = Probe(src.Value);
                double srcBps = pr.VideoBitrate;
                Cli.Print("  원본 · " + src.Key + ": " + Conversions.Size(pr.Bytes) + " · " + (srcBps / 1e6).ToString("0.00") + "Mbps · " + pr.VideoCodec);
                foreach (bool cpu in new[] { false, true })
                {
                    VEncoder.CpuOnly = cpu;
                    try
                    {
                        foreach (double k in new[] { 1.0, 1.2, 1.5, 2.0, 3.0, 0 })
                        {
                            double bps = k > 0 ? srcBps * k : oldRule;
                            var p = new VProject { Aspect = "16:9", SourceW = 1920, SourceH = 1080, Fps = 30, Duck = false };
                            p.Clips.Add(new VClip { Kind = "video", Path = src.Value, In = 0, Out = Sec, Dur = Sec, Fit = "fill" });
                            string outp = Path.Combine(w, src.Key.Replace(' ', '_') + (cpu ? "_cpu_" : "_gpu_") + (k > 0 ? k.ToString("0.0") : "옛규칙") + ".mp4");
                            var plan = new VExportPlan { Kind = "video", W = 1920, H = 1080, Fps = 30, VideoBps = (uint)bps, AudioBytesPerSec = 0, From = 0, To = Sec, Output = outp, Label = "시험" };
                            var job = ExportNow(p, plan, null);
                            var made = Probe(outp);
                            double worst = -1;
                            double psnr = made == null ? -1 : Psnr(src.Value, outp, Sec, 24, out worst);
                            Check("다시 내보내기 · " + src.Key + " · " + (cpu ? "CPU 인코더" : "그래픽 인코더") + " · " + (k > 0 ? "원본의 " + k.ToString("0.0") + "배" : "옛 규칙(6.2Mbps)"),
                                made != null && psnr > 0 && job.Problems.Count == 0,
                                (bps / 1e6).ToString("0.00") + "Mbps → " + (made == null ? "없음" : Conversions.Size(made.Bytes) + " (원본의 " + (made.Bytes / (double)pr.Bytes).ToString("0.00") + "배)") +
                                " · PSNR 평균 " + psnr.ToString("0.0") + "dB · 가장 나쁜 장 " + worst.ToString("0.0") + "dB " + string.Join(" / ", job.Problems));
                        }
                    }
                    finally { VEncoder.CpuOnly = false; }
                }
            }

            // 지금 셈으로 계획을 세우면: 원본보다 크게 불어나지 않는다
            foreach (string q in new[] { "low", "mid", "high", "max" })
            {
                var p = new VProject { Aspect = "16:9", SourceW = 1920, SourceH = 1080, Fps = 30, Duck = false };
                p.Clips.Add(new VClip { Kind = "video", Path = lecture, In = 0, Out = Sec, Dur = Sec, Fit = "fill" });
                p.Opened.Add(lecture);
                var plan = VideoExport.Plan(p, q);
                plan.Output = Path.Combine(w, "계획_" + q + ".mp4");
                plan.AudioBytesPerSec = 0;
                var job = ExportNow(p, plan, null);
                var made = Probe(plan.Output);
                double ratio = made == null ? 0 : made.Bytes / (double)lp.Bytes;
                Check("수업 화면을 화질 '" + VideoExport.Qualities.First(x => x[0] == q)[1] + "' 내보내기는 원본의 " + (VideoExport.SourceHeadroom(q) * 1.25).ToString("0.0#") + "배를 넘지 않는다",
                    made != null && ratio > 0.5 && ratio <= VideoExport.SourceHeadroom(q) * 1.25 && job.Problems.Count == 0,
                    (plan.VideoBps / 1e6).ToString("0.00") + "Mbps → " + (made == null ? "없음" : Conversions.Size(made.Bytes)) + " (원본의 " + ratio.ToString("0.00") + "배, 옛 규칙이면 " + (oldRule / lp.VideoBitrate).ToString("0.0") + "배) " + string.Join(" / ", job.Problems));
            }
        }
    }
}
