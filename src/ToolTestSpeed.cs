// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 영상 편집 내보내기 빠르기 재기(묶음 exportspeed, 기본 묶음에는 넣지 않는다: 1080p 영상을 여러 번 만들어 무겁다).
// 지어낸 1080p 영상(20초)을 그대로, 자막을 얹어, 색을 고쳐, 작은 화면을 얹어 내보내고 단계마다 걸린 시간을 적는다.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Bakkum
{
    static partial class ToolTest
    {
        static int MaxDiff(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return 999;
            int worst = 0;
            for (int i = 0; i < a.Length; i++)
            {
                int d = Math.Abs(a[i] - b[i]);
                if (d > worst) worst = d;
            }
            return worst;
        }

        /// 내보내기를 빠르게 하려고 넣은 지름길이 예전 길과 같은 그림을 내는지(영상 묶음에서 돈다)
        static void FastPathTests(string video)
        {
            Cli.Print("[영상 편집: 빠른 길]");
            // 1) 놓기: 같은 크기·자리 옮김·크기 바꿈·뒤집기·반투명
            const int SW = 320, SH = 180, DW = 400, DH = 240;
            var src = BlockNoise(SW, SH, 4, 21);
            var rnd = new Random(3);
            for (int i = 0; i < src.Length; i += 4)
            {
                src[i] = (byte)rnd.Next(256);
                src[i + 3] = 255;
            }
            var cases = new List<KeyValuePair<string, object[]>>();
            Func<double, double, double, double, System.Windows.Media.Matrix> mk = delegate (double sx, double sy, double tx, double ty)
            {
                var m = System.Windows.Media.Matrix.Identity;
                m.Scale(sx, sy);
                m.Translate(tx, ty);
                return m;
            };
            var whole = new System.Windows.Rect(0, 0, SW, SH);
            cases.Add(new KeyValuePair<string, object[]>("같은 크기", new object[] { mk(1, 1, 0, 0), whole, 1.0 }));
            cases.Add(new KeyValuePair<string, object[]>("자리 옮김", new object[] { mk(1, 1, 37, 21), whole, 1.0 }));
            cases.Add(new KeyValuePair<string, object[]>("밖으로 나감", new object[] { mk(1, 1, -50, -30), whole, 1.0 }));
            cases.Add(new KeyValuePair<string, object[]>("가장자리 자름", new object[] { mk(1, 1, 10, 5), new System.Windows.Rect(20, 10, 200, 120), 1.0 }));
            cases.Add(new KeyValuePair<string, object[]>("반 칸 옮김", new object[] { mk(1, 1, 10.5, 5.25), whole, 1.0 }));
            cases.Add(new KeyValuePair<string, object[]>("키움", new object[] { mk(1.37, 1.37, -20, -10), whole, 1.0 }));
            cases.Add(new KeyValuePair<string, object[]>("줄임", new object[] { mk(0.42, 0.42, 60, 40), new System.Windows.Rect(15.5, 8.25, 250, 150), 1.0 }));
            cases.Add(new KeyValuePair<string, object[]>("좌우 뒤집기", new object[] { mk(-1.2, 1.2, 390, 3), whole, 1.0 }));
            cases.Add(new KeyValuePair<string, object[]>("반투명", new object[] { mk(0.8, 0.8, 30, 20), whole, 0.45 }));
            var bad = new List<string>();
            bool copyExact = true;
            foreach (var c in cases)
            {
                var m = (System.Windows.Media.Matrix)c.Value[0];
                var clip = (System.Windows.Rect)c.Value[1];
                double op = (double)c.Value[2];
                var fast = new byte[DW * DH * 4];
                var slow = new byte[DW * DH * 4];
                for (int i = 0; i < fast.Length; i++) fast[i] = slow[i] = (byte)(i * 7 % 200);
                VPx.SlowOnly = false;
                VPx.Place(src, SW, SH, clip, fast, DW, DH, m, op, false, null);
                VPx.SlowOnly = true;
                try { VPx.Place(src, SW, SH, clip, slow, DW, DH, m, op, false, null); }
                finally { VPx.SlowOnly = false; }
                int d = MaxDiff(fast, slow);
                // 느린 길은 가로로 가며 자리를 더해 가서 끝자리가 아주 조금 다를 수 있다(밝기 1 이내)
                if (d > 1) bad.Add(c.Key + " " + d);
                if (d != 0 && (c.Key == "같은 크기" || c.Key == "자리 옮김" || c.Key == "밖으로 나감" || c.Key == "가장자리 자름")) copyExact = false;
            }
            Check("빠른 길 · 놓기: 예전 길과 같은 그림(9가지)", bad.Count == 0 && copyExact, string.Join(", ", bad));

            // 2) 얹기: 그린 칸만 얹어도 통째로 얹은 것과 같다
            var op2 = new VProject { Aspect = "16:9", SourceW = 640, SourceH = 360, Fps = 30 };
            op2.Clips.Add(new VClip { Kind = "color", Rgb = 0x204060, Dur = 4 });
            op2.Items.Add(new VItem { Kind = "text", Text = "빠른 길 시험", Start = 0, End = 4, X = 0.3, Y = 0.7, In = "none", Out = "none" });
            op2.Items.Add(new VItem { Kind = "sticker", Sticker = "star", Start = 0, End = 2, X = 0.8, Y = 0.2, W = 0.1, In = "none", Out = "none" });
            var orr = new VOverlayRenderer(640, 360);
            bool overOk = true, areaOk = true;
            string areas = "";
            foreach (double t in new[] { 1.0, 3.0, 1.0 })
            {
                var o = orr.Render(op2, 1, t);
                var a1 = new byte[640 * 360 * 4];
                var a2 = new byte[a1.Length];
                for (int i = 0; i < a1.Length; i++) a1[i] = a2[i] = (byte)(i % 251);
                VPx.Over(a1, o);
                VPx.Over(a2, o, 640, orr.Area);
                if (MaxDiff(a1, a2) != 0) overOk = false;
                // 칸 밖은 모두 투명해야 한다
                for (int y = 0; y < 360 && areaOk; y++)
                    for (int x = 0; x < 640; x++)
                    {
                        bool inside = x >= orr.Area.X && x < orr.Area.X + orr.Area.Width && y >= orr.Area.Y && y < orr.Area.Y + orr.Area.Height;
                        if (!inside && o[(y * 640 + x) * 4 + 3] != 0) { areaOk = false; break; }
                    }
                areas += orr.Area.Width + "×" + orr.Area.Height + " ";
            }
            Check("빠른 길 · 얹기: 그린 칸만 얹어도 같고, 칸 밖은 투명", overOk && areaOk && orr.Area.Width > 0 && orr.Area.Width < 640, areas);

            // 3) 읽기: 줄 단위로 바로 받기·다음 장 미리 옮기기가 예전 길과 같은 장을 낸다(차례로, 건너뛰며, 뒤로 갔다가)
            var times = new List<double>();
            for (int i = 0; i < 40; i++) times.Add(i / 30.0);
            for (int i = 0; i < 12; i++) times.Add(1.4 + i / 10.0);
            times.Add(0.5);
            for (int i = 0; i < 10; i++) times.Add(0.5 + i / 30.0);
            Func<bool, bool, bool, List<byte[]>> read = delegate (bool gpu, bool no2d, bool ahead)
            {
                var list = new List<byte[]>();
                VideoReader.No2D = no2d;
                try
                {
                    using (var r = new VideoReader(video, 640, 640, gpu) { Ahead = ahead })
                    {
                        foreach (double t in times)
                        {
                            double ft;
                            var px = r.At(t, out ft);
                            list.Add(px == null ? null : (byte[])px.Clone());
                        }
                    }
                }
                finally { VideoReader.No2D = false; }
                return list;
            };
            foreach (bool gpu in new[] { true, false })
            {
                var old = read(gpu, true, false);
                var now = read(gpu, false, false);
                var pre = read(gpu, false, true);
                int worstNow = 0, worstPre = 0, missing = 0;
                for (int i = 0; i < old.Count; i++)
                {
                    if (old[i] == null) { missing++; continue; }
                    worstNow = Math.Max(worstNow, MaxDiff(old[i], now[i]));
                    worstPre = Math.Max(worstPre, MaxDiff(old[i], pre[i]));
                }
                Check("빠른 길 · 읽기(" + (gpu ? "그래픽 장치" : "CPU") + "): 바로 받기·미리 옮기기가 같은 장을 낸다", missing == 0 && worstNow == 0 && worstPre == 0, old.Count + "장 · 차이 " + worstNow + "/" + worstPre);
            }
        }

        static void ExportSpeedTests()
        {
            Cli.Print("[내보내기 빠르기]");
            if (string.IsNullOrEmpty(AppInfo.DataDirOverride))
            {
                Check("자료 폴더를 임시로 바꾸고 시험한다", false, "선생님의 진짜 자료 폴더를 건드리지 않으려고 멈췄어요.");
                return;
            }
            string w = P("speedjob");
            if (Directory.Exists(w)) Directory.Delete(w, true);
            Directory.CreateDirectory(w);
            VWaveOut.Silent = true;
            const double Sec = 20;
            string src = Path.Combine(w, "원본1080.mp4"), beeps = Path.Combine(w, "삐.wav");
            bool taken;
            MakeLongGop(src, Sec, 30, out taken);
            WriteWav(beeps, Sec, delegate (double t) { return 0.2 * Math.Sin(2 * Math.PI * 440 * t); });
            var probe = Probe(src);
            Check("재료: 1080p 20초 영상", probe != null && probe.Width == 1920 && Near(probe.Seconds, Sec, 0.3), Say(probe));

            // 단계 따로 재기: 읽기(그래픽 장치로 풀어 받기) · 옮기기 · 놓기(화면 크기 그대로)
            {
                double f = Stopwatch.Frequency / 1000.0;
                foreach (bool gpu in new[] { true, false })
                {
                    VideoReader.StatRead = VideoReader.StatConvert = 0;
                    var sw0 = Stopwatch.StartNew();
                    int n = 0;
                    byte[] last = null;
                    using (var r = new VideoReader(src, 1920, 1920, gpu))
                    {
                        for (int i = 0; i < 300; i++)
                        {
                            double ft;
                            last = r.At(i / 30.0, out ft);
                            if (last != null) n++;
                        }
                        sw0.Stop();
                        Check("읽기 300장 (" + (r.Gpu ? "그래픽 장치" : "CPU") + ")", n == 300, "한 장에 " + (sw0.ElapsedMilliseconds / 300.0).ToString("0.0") + "ms (받기 " + (VideoReader.StatRead / f / 300).ToString("0.0") + " · 옮기기 " + (VideoReader.StatConvert / f / 300).ToString("0.0") + ")");
                        var dst = new byte[1920 * 1080 * 4];
                        var c0 = new VClip { Kind = "video", Path = src, In = 0, Out = Sec, Dur = Sec, Fit = "fill" };
                        System.Windows.Rect clip;
                        bool covers;
                        var m = VRenderer.PlaceOn(c0, 1, 1, 1920, 1080, 0, false, 1920, 1080, out clip, out covers);
                        var sw1 = Stopwatch.StartNew();
                        for (int i = 0; i < 100; i++) VPx.Place(last, 1920, 1080, clip, dst, 1920, 1080, m, 1, false, null);
                        sw1.Stop();
                        var sw2 = Stopwatch.StartNew();
                        for (int i = 0; i < 100; i++) VPx.MeanLuma(dst);
                        sw2.Stop();
                        if (gpu) Check("놓기 100번(같은 크기) · 밝기 재기", covers, "놓기 " + (sw1.ElapsedMilliseconds / 100.0).ToString("0.0") + "ms · 밝기 " + (sw2.ElapsedMilliseconds / 100.0).ToString("0.0") + "ms");
                    }
                }
            }

            Func<VProject> basic = delegate
            {
                var p = new VProject { Aspect = "16:9", SourceW = 1920, SourceH = 1080, Fps = 30, Duck = false };
                p.Clips.Add(new VClip { Kind = "video", Path = src, In = 0, Out = Sec, Dur = Sec, Fit = "fill" });
                p.Sounds.Add(new VSound { Kind = "file", Path = beeps, Start = 0, In = 0, Out = Sec });
                return p;
            };
            var cases = new List<KeyValuePair<string, VProject>>();
            cases.Add(new KeyValuePair<string, VProject>("그대로", basic()));
            var sub = basic();
            for (int i = 0; i < 10; i++) sub.Items.Add(new VItem { Kind = "text", Subtitle = true, Text = "자막 " + (i + 1) + "번입니다", Start = i * 2, End = i * 2 + 1.8, X = 0.5, Y = 0.85, In = "none", Out = "none" });
            cases.Add(new KeyValuePair<string, VProject>("자막 10개", sub));
            var moving = basic();
            var mv = new VItem { Kind = "text", Text = "움직이는 글자", Start = 0, End = Sec, X = 0.2, Y = 0.3, In = "none", Out = "none" };
            mv.Keys.Add(new VKey { T = 0, X = 0.2, Y = 0.3 });
            mv.Keys.Add(new VKey { T = Sec, X = 0.8, Y = 0.7 });
            moving.Items.Add(mv);
            cases.Add(new KeyValuePair<string, VProject>("움직이는 글자", moving));
            var color = basic();
            color.Clips[0].Bright = 0.2;
            color.Clips[0].Contrast = 0.2;
            cases.Add(new KeyValuePair<string, VProject>("색 고침", color));
            var pip = basic();
            pip.Items.Add(new VItem { Kind = "pip", Path = src, Start = 0, End = Sec, X = 0.75, Y = 0.25, W = 0.3, Mute = true, In = "none", Out = "none" });
            cases.Add(new KeyValuePair<string, VProject>("작은 화면", pip));

            foreach (var c in cases)
            {
                string outp = Path.Combine(w, c.Key.Replace(' ', '_') + ".mp4");
                var plan = new VExportPlan { Kind = "video", W = 1920, H = 1080, Fps = 30, VideoBps = 8000000, AudioBytesPerSec = 24000, From = 0, To = Sec, Output = outp, Label = "시험" };
                VideoExport.LastTiming = null;
                var sw = Stopwatch.StartNew();
                var job = ExportNow(c.Value, plan, null);
                sw.Stop();
                var made = Probe(outp);
                var tm = VideoExport.LastTiming;
                bool ok = made != null && made.Width == 1920 && Near(made.Seconds, Sec, 0.3) && job.Problems.Count == 0 && tm != null;
                Check("내보내기 빠르기 · " + c.Key, ok, (tm == null ? "" : tm.Line(1920, 1080, Sec, true)) + " · 모두 " + sw.Elapsed.TotalSeconds.ToString("0.0") + "초 " + string.Join(" / ", job.Problems));
            }
        }
    }
}
