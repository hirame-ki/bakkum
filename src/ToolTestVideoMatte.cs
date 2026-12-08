// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 영상 편집 '사람만 남기기' 시험: videomatte 묶음. 인터넷을 쓰지 않는다.
// 판 셈·캐시 파일·뒤에서 계산하기·그리기·내보내기·설정 칸은 모델 대신 가짜(밝은 곳을 사람으로 치는 것)로 본다.
// 진짜 모델은 시험 폴더의 video_matte\ 에 rvm_mobilenetv3_fp32.onnx가 있을 때만 돌린다(없으면 그 부분만 건너뛴다).
// 영상과 사람 그림은 이 자리에서 그린 것만 쓴다(진짜 사람 사진은 쓰지 않는다).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Bakkum
{
    static partial class ToolTest
    {
        static string MtDir
        {
            get { return P("videomattejob"); }
        }

        static string Mt(string name)
        {
            return Path.Combine(MtDir, name);
        }

        /// 가짜 사람 찾기: 밝은 곳(초록 값 128 넘는 곳)을 사람으로 친다
        static int mtCalls;
        static int mtSleep;

        static byte[] MtFake(byte[] px, int w, int h)
        {
            Interlocked.Increment(ref mtCalls);
            if (mtSleep > 0) Thread.Sleep(mtSleep);
            var a = new byte[w * h];
            for (int i = 0; i < a.Length; i++) a[i] = px[i * 4 + 1] > 128 ? (byte)255 : (byte)0;
            return a;
        }

        static bool MtWait(Func<bool> until, int ms)
        {
            var clock = Stopwatch.StartNew();
            while (!until() && clock.ElapsedMilliseconds < ms) Thread.Sleep(20);
            return until();
        }

        static void VideoMatteTests()
        {
            Cli.Print("[영상 편집: 사람만 남기기]");
            if (string.IsNullOrEmpty(AppInfo.DataDirOverride))
            {
                Check("자료 폴더를 임시로 바꾸고 시험한다", false, "선생님의 진짜 자료 폴더를 건드리지 않으려고 멈췄어요.");
                return;
            }
            if (Directory.Exists(MtDir)) Directory.Delete(MtDir, true);
            Directory.CreateDirectory(MtDir);
            Directory.CreateDirectory(P("videojob"));
            VWaveOut.Silent = true;
            try
            {
                MtMath();
                MtPlace();
                MtStore();
                // 어두운 바탕에 흰 네모가 왼쪽에서 오른쪽으로 가는 2초짜리 영상(가짜 사람 찾기는 흰 네모를 사람으로 친다)
                string white = Mt("흰네모.png");
                var wp = new byte[64 * 64 * 4];
                for (int i = 0; i < wp.Length; i++) wp[i] = 255;
                SavePng(white, 64, 64, wp);
                var mp = new VProject { Aspect = "16:9", SourceW = 320, SourceH = 180, Fps = 30, Duck = false };
                mp.Clips.Add(new VClip { Kind = "color", Rgb = 0x202840, Dur = 2 });
                var box = new VItem { Kind = "image", Path = white, Start = 0, End = 2, X = 0.3, Y = 0.5, W = 0.25, In = "none", Out = "none" };
                box.Keys.Add(new VKey { T = 0, X = 0.3, Y = 0.5 });
                box.Keys.Add(new VKey { T = 2, X = 0.7, Y = 0.5 });
                mp.Items.Add(box);
                string moving = Mt("네모가는영상.mp4");
                ExportNow(mp, PlanFor(moving, 320, 180, 0, 2), null);
                var pm = Probe(moving);
                Check("시험용 영상을 만든다(2초, 흰 네모가 움직인다)", pm != null && pm.HasVideo && Near(pm.Seconds, 2, 0.15), Say(pm));
                if (pm == null) return;
                VMatte.FakeForTest = MtFake;
                MtWorker(moving);
                MtRender(moving);
                MtExport(moving);
                MtPanel(moving);
                MtDelete(moving);
            }
            finally
            {
                VMatte.FakeForTest = null;
                mtSleep = 0;
                try { VMatte.DeleteAll(); } catch { }
            }
            MtReal();
        }

        static void MtMath()
        {
            // 4×2 그림: 칸마다 빨강 값이 다르다(10, 20, …, 80)
            const int w = 4, h = 2;
            var px = new byte[w * h * 4];
            for (int i = 0; i < w * h; i++)
            {
                px[i * 4 + 2] = (byte)((i + 1) * 10);
                px[i * 4 + 3] = 255;
            }
            var say = new List<string>();
            bool turnOk = true, backOk = true;
            foreach (int rot in new[] { 0, 90, 180, 270 })
            {
                int uw, uh;
                VMatte.Upright(w, h, rot, out uw, out uh);
                var input = VMatte.InputFor(px, w, h, rot, null);
                // 화면에 그릴 때와 같은 방향인지: 같은 그림을 같은 각도로 돌려 놓은 것과 견준다
                var canvas = new byte[uw * uh * 4];
                var m = Matrix.Identity;
                m.Translate(-w / 2.0, -h / 2.0);
                if (rot != 0) m.Rotate(rot);
                m.Translate(uw / 2.0, uh / 2.0);
                VPx.Place(px, w, h, new Rect(0, 0, w, h), canvas, uw, uh, m, 1, false, null);
                var a = new List<int>();
                var b = new List<int>();
                for (int i = 0; i < uw * uh; i++)
                {
                    a.Add((int)Math.Round(input[i] * 255));
                    b.Add(canvas[i * 4 + 2]);
                }
                if (!a.SequenceEqual(b)) turnOk = false;
                say.Add(rot + "도 " + uw + "×" + uh + " [" + string.Join(" ", a) + "]");
                // 모델이 낸 판을 읽은 그림 자리로 되돌리면 제자리다
                // (칸마다 다른 단계 1/31, 2/31, …을 넣어, 읽은 그림의 i번째 칸에 i+1단계가 돌아오는지 본다)
                var pha = new float[uw * uh];
                for (int i = 0; i < pha.Length; i++) pha[i] = (float)Math.Round(input[i] * 25.5) / 31f;
                var back = VMatte.AlphaFor(pha, w, h, rot);
                for (int i = 0; i < w * h; i++)
                    if (back[i] != ((i + 1) * 255 + 15) / 31) backOk = false;
            }
            Check("돌려 찍은 영상: 모델에는 바로 세운 그림을 넣는다(화면에 그릴 때 돌리는 방향과 같다)", turnOk, string.Join(" · ", say));
            Check("돌려 찍은 영상: 모델이 낸 판을 읽은 그림 자리로 되돌리면 제자리다(0·90·180·270도)", backOk, "");
            var q = VMatte.AlphaFor(new[] { 0.01f, 0.02f, 0.5f, 0.97f, 0.99f, float.NaN, -1f, 2f }, 4, 2, 0);
            Check("남길 정도: 거의 0은 0, 거의 1은 255로 맞추고 그 사이는 32단계로 나눈다(숫자가 아닌 값은 0)", q[0] == 0 && q[1] == 0 && q[2] == 132 && q[3] == 247 && q[4] == 255 && q[5] == 0 && q[6] == 0 && q[7] == 255, string.Join(" ", q));
            Check("안에서 줄여 볼 비율: 긴 변이 384쯤 되게, 작은 영상은 그대로", Near(VMatte.RatioFor(640, 360), 0.6, 0.0001) && Near(VMatte.RatioFor(360, 640), 0.6, 0.0001) && VMatte.RatioFor(320, 180) == 1f, VMatte.RatioFor(640, 360) + " · " + VMatte.RatioFor(320, 180));
            // 사람 꼴 판(640×360)은 작게 눌리고, 풀면 그대로다
            var big = new byte[640 * 360];
            for (int y = 0; y < 360; y++)
            {
                for (int x = 0; x < 640; x++)
                {
                    double d = Math.Sqrt((x - 320) * (x - 320) / 1.0 + (y - 200) * (y - 200) / 2.2);
                    big[y * 640 + x] = d < 100 ? (byte)255 : d < 104 ? (byte)(255 * (104 - d) / 4) : (byte)0;
                }
            }
            var packed = VMatte.Pack(big);
            var open = VMatte.Unpack(packed, big.Length);
            Check("판 누르기: 풀면 한 바이트도 다르지 않고, 사람 꼴 한 장(640×360)이 8KB를 넘지 않는다", open.SequenceEqual(big) && packed.Length < 8000, packed.Length + "바이트(원래 " + big.Length + ")");
            string k1 = VMatte.KeyOf(@"C:\시험\영상.mp4", 100, 5), k2 = VMatte.KeyOf(@"C:\시험\영상.mp4", 101, 5), k3 = VMatte.KeyOf(@"C:\시험\영상.mp4", 100, 6), k4 = VMatte.KeyOf(@"c:\시험\영상.MP4", 100, 5);
            Check("캐시 이름: 영상 파일이 바뀌면(크기·고친 시각) 달라지고, 대소문자만 다른 길은 같다", k1 != k2 && k1 != k3 && k1 == k4 && k1.Length == 24, k1);
            Check("받는 모델: GitHub의 정해 둔 배포 파일 하나, 바꿈 자료 폴더 아래에 둔다(프로그램을 지울 때 같이 지워진다)",
                VMatte.Model.Url.StartsWith("https://github.com/PeterL1n/RobustVideoMatting/releases/download/v1.0.0/") && VMatte.Model.Sha256.Length == 64 && VMatte.Model.Size == 14975696
                && CaptureModels.PathOf(VMatte.Model).StartsWith(Path.Combine(AppInfo.CacheDir, "videomatte"), StringComparison.OrdinalIgnoreCase) && VMatte.Folder.StartsWith(AppInfo.CacheDir, StringComparison.OrdinalIgnoreCase)
                && CaptureModels.PathOf(CaptureModels.Cut).StartsWith(CaptureModels.Folder, StringComparison.OrdinalIgnoreCase), CaptureModels.PathOf(VMatte.Model));
            string body = VMatte.AskBody();
            Check("받기 전에 묻는 글: 받는 곳·원래 모델·라이선스·크기·멈추기·지우는 곳을 알린다", body.Contains("GitHub의 PeterL1n/RobustVideoMatting") && body.Contains("GPL-3.0") && body.Contains("14MB") && body.Contains("[멈추기]") && body.Contains("작은 화면 설정 칸") && body.Contains("PC 밖으로 나가지 않아요"), "");
            var on = new VItem { Kind = "pip", Path = @"C:\시험\영상.mp4", Start = 3, End = 8, SrcIn = 1, SrcOut = 20, Cutout = true };
            var want = VMatte.WantOf(on);
            var shortSrc = VMatte.WantOf(new VItem { Kind = "pip", Path = @"C:\시험\영상.mp4", Start = 0, End = 30, SrcIn = 2, SrcOut = 7, Cutout = true });
            Check("계산할 구간: 작은 화면이 보여 주는 원본 구간만(켠 것만, 사진은 빼고)", want != null && Near(want.A, 1, 1e-9) && Near(want.B, 6, 1e-9) && shortSrc != null && Near(shortSrc.B, 7, 1e-9)
                && VMatte.WantOf(new VItem { Kind = "pip", Path = @"C:\시험\영상.mp4", Start = 0, End = 5 }) == null && VMatte.WantOf(new VItem { Kind = "pip", Path = @"C:\시험\사진.png", Start = 0, End = 5, Cutout = true }) == null
                && VMatte.WantOf(new VItem { Kind = "image", Path = @"C:\시험\영상.mp4", Cutout = true }) == null, want == null ? "없음" : want.A + "~" + want.B);
            Check("남은 시간 어림: 아직 재지 않았거나 곧 끝나면 말하지 않고, 길면 분·시간으로 말한다", VMatte.LeftText(0, 60, 0) == "" && VMatte.LeftText(0.9, 10, 0.1) == "" && VMatte.LeftText(0, 20, 0.1) == " (약 1분 남음)"
                && VMatte.LeftText(0.5, 600, 0.1) == " (약 20분 남음)" && VMatte.LeftText(0, 3600, 0.1) == " (약 3.9시간 남음)" && VMatte.LeftText(1, 600, 0.1) == "",
                VMatte.LeftText(0, 20, 0.1) + VMatte.LeftText(0.5, 600, 0.1) + VMatte.LeftText(0, 3600, 0.1));
            var proj = new VProject { Aspect = "16:9", SourceW = 320, SourceH = 180 };
            proj.Clips.Add(new VClip { Kind = "color", Rgb = 0x6496C8, Dur = 30 });
            proj.Items.Add(on);
            var part = VMatte.WantsOf(proj, 5, 6.5);
            var one = VMatte.WantsOf(proj, 4, 4);
            Check("계산할 구간: 일부만 내보낼 때는 그 구간에 보이는 만큼만, 표지 그림은 그 한 장만", part.Count == 1 && Near(part[0].A, 3, 1e-9) && Near(part[0].B, 4.5, 1e-9) && one.Count == 1 && Near(one[0].A, 2, 1e-9) && Near(one[0].B, 2.04, 1e-9)
                && VMatte.WantsOf(proj, 10, 12).Count == 0 && VMatte.WantsOf(proj).Count == 1 && Near(VMatte.WantsOf(proj)[0].B, 6, 1e-9), part.Count == 1 ? part[0].A + "~" + part[0].B : "없음");
            Check("테두리를 그리지 않는 경우에 '사람만 남기기'가 든다", new VItem { Kind = "pip", Cutout = true }.PipBare() && !new VItem { Kind = "pip" }.PipBare(), "");
            var keep = new VProject { Aspect = "16:9", SourceW = 320, SourceH = 180 };
            keep.Clips.Add(new VClip { Kind = "color", Rgb = 0x6496C8, Dur = 2 });
            keep.Items.Add(new VItem { Kind = "pip", Path = @"C:\시험\영상.mp4", Start = 0, End = 2, Cutout = true });
            string json = keep.ToJson();
            string old = json.Replace("\"Cutout\":true,", "");
            Check("저장했다 불러와도 남고, 예전에 저장한 편집(이 값이 없는 것)은 꺼진 채로 열린다", VProject.FromJson(json).Items[0].Cutout && old != json && !VProject.FromJson(old).Items[0].Cutout, "");
        }

        static void MtPlace()
        {
            // 빨간 그림 8×8을 파란 바탕 (4,4)에 놓는다. 판(4×4, 그림보다 작다)은 왼쪽 반이 0, 오른쪽 반이 255.
            var red = new byte[8 * 8 * 4];
            for (int i = 0; i < 64; i++)
            {
                red[i * 4 + 2] = 255;
                red[i * 4 + 3] = 255;
            }
            var matte = new byte[16];
            for (int y = 0; y < 4; y++)
            {
                matte[y * 4 + 2] = 255;
                matte[y * 4 + 3] = 255;
            }
            Func<byte[]> blue = delegate
            {
                var d = new byte[16 * 16 * 4];
                for (int i = 0; i < 256; i++)
                {
                    d[i * 4] = 255;
                    d[i * 4 + 3] = 255;
                }
                return d;
            };
            var m = Matrix.Identity;
            m.Translate(4, 4);
            var with = blue();
            VPx.Place(red, 8, 8, new Rect(0, 0, 8, 8), with, 16, 16, m, 1, false, null, 0, 0, matte, 4, 4);
            int[] left = PbAt(with, 16, 5, 8), right = PbAt(with, 16, 10, 8), mid = PbAt(with, 16, 7, 8), outside = PbAt(with, 16, 2, 8);
            Check("놓기 + 판: 지울 곳은 바탕 그대로, 남길 곳은 그림 그대로, 경계는 섞인다(판이 그림보다 작아도)", left[0] == 255 && left[2] == 0 && right[2] == 255 && right[0] == 0 && mid[2] > 20 && mid[2] < 235 && outside[0] == 255 && outside[2] == 0,
                "왼쪽 " + PbSay(left) + " · 가운데 " + PbSay(mid) + " · 오른쪽 " + PbSay(right));
            var without = blue();
            VPx.Place(red, 8, 8, new Rect(0, 0, 8, 8), without, 16, 16, m, 1, false, null, 0, 0, null, 0, 0);
            var old = blue();
            VPx.Place(red, 8, 8, new Rect(0, 0, 8, 8), old, 16, 16, m, 1, false, null, 0, 0);
            Check("놓기: 판이 없으면 예전 그림과 한 바이트도 다르지 않다", without.SequenceEqual(old) && PbAt(old, 16, 5, 8)[2] == 255, "");
            var half = blue();
            VPx.Place(red, 8, 8, new Rect(0, 0, 8, 8), half, 16, 16, m, 0.5, false, null, 0, 0, matte, 4, 4);
            int[] hr = PbAt(half, 16, 10, 8), hl = PbAt(half, 16, 5, 8);
            Check("놓기 + 판: 투명도가 함께 먹는다(50%면 남길 곳이 반만 덮인다)", Math.Abs(hr[2] - 127) <= 3 && Math.Abs(hr[0] - 127) <= 3 && hl[0] == 255 && hl[2] == 0, PbSay(hr));
            var full = new byte[16];
            for (int i = 0; i < 16; i++) full[i] = 255;
            var all = blue();
            VPx.Place(red, 8, 8, new Rect(0, 0, 8, 8), all, 16, 16, m, 1, false, null, 0, 0, full, 4, 4);
            Check("놓기 + 판: 다 남기는 판이면 판이 없을 때와 같다", all.SequenceEqual(without), "");
        }

        static void MtStore()
        {
            string src = Mt("가짜원본.bin");
            File.WriteAllBytes(src, new byte[100]);
            var s = VMatte.Get(src, true);
            var a0 = new byte[8 * 6];
            var a1 = new byte[8 * 6];
            var a2 = new byte[8 * 6];
            for (int i = 0; i < 48; i++)
            {
                a0[i] = (byte)i;
                a1[i] = (byte)(200 - i);
                a2[i] = 77;
            }
            s.Add(0.6, a2, 8, 6);
            s.Add(0.0, a0, 8, 6);
            s.Add(0.1, a1, 8, 6);
            s.AddSpan(0, 0.4);
            s.AddSpan(0.6, 1);
            var miss = s.Missing(0, 1);
            Check("캐시: 다 된 구간을 빼고 남은 구간을 안다", miss.Count == 1 && Near(miss[0][0], 0.4, 1e-9) && Near(miss[0][1], 0.6, 1e-9) && Near(s.Done(0, 1), 0.8, 1e-6) && s.Missing(0.05, 0.3).Count == 0 && s.Missing(0.9, 1.5).Count == 1,
                string.Join(" ", miss.Select(x => x[0] + "~" + x[1])) + " · " + s.Done(0, 1));
            int w, h;
            var at0 = s.At(0.05, out w, out h);
            var at1 = s.At(0.1, out w, out h);
            var at2 = s.At(0.3, out w, out h);
            var gap = s.At(0.5, out w, out h);
            var late = s.At(0.95, out w, out h);
            Check("캐시: 그 시각이나 그 앞의 가장 가까운 장을 준다(늦게 붙인 앞 장도), 계산하지 않은 곳은 없다고 한다", at0 != null && at0.SequenceEqual(a0) && at1 != null && at1.SequenceEqual(a1) && at2 != null && at2.SequenceEqual(a1) && gap == null && late != null && late.SequenceEqual(a2) && w == 8 && h == 6, "");
            s.Add(0.1, a2, 8, 6);
            Check("캐시: 같은 시각을 또 붙여도 앞의 것을 그대로 둔다", s.Count == 3 && s.At(0.1, out w, out h).SequenceEqual(a1), s.Count + "장");
            string file = s.File;
            long size = s.Bytes;
            VMatte.CloseForTest();
            // 쓰다가 꺼진 것처럼 끝에 반쪽 기록을 붙인다
            using (var f = new FileStream(file, FileMode.Append))
            {
                f.Write(new byte[] { (byte)'F', 1, 2, 3, 4, 5, 6 }, 0, 7);
            }
            var again = VMatte.Get(src);
            var b1 = again.At(0.3, out w, out h);
            Check("캐시: 닫았다 열어도 장과 구간이 남고, 쓰다 만 끝은 버린다", again.Count == 3 && b1 != null && b1.SequenceEqual(a1) && again.Missing(0, 1).Count == 1 && new FileInfo(file).Length == size && again.File == file, again.Count + "장 · " + new FileInfo(file).Length + "/" + size + "바이트");
            VMatte.CloseForTest();
            File.WriteAllBytes(src, new byte[101]);
            var other = VMatte.Get(src);
            bool none = other == null;
            other = VMatte.Get(src, true);
            Check("캐시: 영상 파일이 바뀌면 새로 계산한다(예전 판을 쓰지 않는다. 그리기만 할 때는 빈 캐시 파일을 만들지 않는다)", none && other != null && other.File != file && other.Count == 0 && other.Missing(0, 1).Count == 1, "");
            VMatte.CloseForTest();
            File.Delete(src);
            Check("캐시: 영상 파일이 없으면 없다고 한다", VMatte.Get(src) == null && VMatte.At(src, 0.1, out w, out h) == null, "");
        }

        static double MtProgress(string path, double a, double b)
        {
            return VMatte.Progress(new VMatte.Want { Path = path, A = a, B = b });
        }

        static void MtWorker(string moving)
        {
            var owner = new object();
            var want = new VMatte.Want { Path = moving, A = 0.5, B = 1.5 };
            mtCalls = 0;
            int serial0 = VMatte.Serial;
            VMatte.SetWants(owner, new List<VMatte.Want> { want });
            bool ready = MtWait(() => VMatte.Ready(want), 30000);
            int calls1 = mtCalls;
            var s = VMatte.Get(moving);
            Check("뒤에서 계산: 바라는 구간(0.5~1.5초)을 다 계산한다", ready && s != null && s.Count >= 30 && s.Count <= 33 && Near(MtProgress(moving, 0.5, 1.5), 1, 1e-6) && VMatte.Serial != serial0, (s == null ? 0 : s.Count) + "장 · 가짜 " + calls1 + "번");
            Check("뒤에서 계산: 앞쪽 조금(모델이 장면에 익는 구간)은 보기만 하고 붙이지 않는다", calls1 > (s == null ? 0 : s.Count) && calls1 <= 46, "가짜 " + calls1 + "번 · 붙인 것 " + (s == null ? 0 : s.Count) + "장");
            int w, h;
            var early = VMatte.At(moving, 0.2, out w, out h);
            var mid = VMatte.At(moving, 1.0, out w, out h);
            // 1.0초에 흰 네모(너비 80)는 가운데(가로 120~200, 세로 50~130)에 있다
            bool shape = mid != null && w == 320 && h == 180 && mid[90 * 320 + 160] == 255 && mid[90 * 320 + 60] == 0 && mid[90 * 320 + 260] == 0 && mid[20 * 320 + 160] == 0;
            Check("계산해 둔 판: 그 시각의 장면에 맞고(흰 네모만 남김), 계산하지 않은 시각은 없다고 한다", shape && early == null, w + "×" + h);
            // 구간을 넓히면 모자란 곳만 더 계산한다
            var wide = new VMatte.Want { Path = moving, A = 0, B = 2 };
            mtCalls = 0;
            VMatte.SetWants(owner, new List<VMatte.Want> { wide });
            bool ready2 = MtWait(() => VMatte.Ready(wide), 30000);
            int calls2 = mtCalls;
            Check("구간을 넓히면 모자란 앞뒤만 더 계산한다(이미 한 가운데는 다시 하지 않는다)", ready2 && s.Count >= 58 && s.Count <= 62 && calls2 >= 28 && calls2 <= 46, s.Count + "장 · 가짜 " + calls2 + "번 더");
            VMatte.SetWants(owner, null);

            // 멈추기와 이어 하기: 다른 파일(같은 영상의 사본)로, 한 장에 30ms씩 걸리게
            string copy = Mt("네모가는영상_사본.mp4");
            File.Copy(moving, copy, true);
            var all = new VMatte.Want { Path = copy, A = 0, B = 2 };
            mtCalls = 0;
            mtSleep = 30;
            VMatte.SetWants(owner, new List<VMatte.Want> { all });
            bool begun = MtWait(() => MtProgress(copy, 0, 2) > 0.15, 30000);
            VMatte.SetWants(owner, null);
            Thread.Sleep(400);
            double p1 = MtProgress(copy, 0, 2);
            int c1 = mtCalls;
            Thread.Sleep(400);
            double p2 = MtProgress(copy, 0, 2);
            int c2 = mtCalls;
            Check("바라는 곳이 없어지면(스위치를 끄거나 창을 닫으면) 계산을 멈추고, 한 데까지는 남긴다", begun && p1 > 0.1 && p1 < 1 && p1 == p2 && c1 == c2, "진행 " + p1.ToString("0.00") + " · 가짜 " + c1 + "번");
            VMatte.SetWants(owner, new List<VMatte.Want> { all });
            bool done = MtWait(() => VMatte.Ready(all), 30000);
            mtSleep = 0;
            var s2 = VMatte.Get(copy);
            Check("다시 바라면 남은 곳부터 이어서 한다(처음부터 다시 하지 않는다)", done && s2 != null && s2.Count >= 58 && s2.Count <= 62 && mtCalls <= 60 + 16, (s2 == null ? 0 : s2.Count) + "장 · 가짜 모두 " + mtCalls + "번");
            VMatte.SetWants(owner, null);

            // 못 읽는 파일: 까닭을 남기고 거듭 시도하지 않는다
            string broken = Mt("깨진영상.mp4");
            File.WriteAllBytes(broken, new byte[2000]);
            var bw = new VMatte.Want { Path = broken, A = 0, B = 1 };
            VMatte.SetWants(owner, new List<VMatte.Want> { bw });
            bool told = MtWait(() => VMatte.Problem(broken) != null, 15000);
            Check("읽지 못하는 영상: 까닭을 남기고 다 됐다고 하지 않는다", told && !VMatte.Ready(bw), VMatte.Problem(broken) ?? "까닭 없음");
            VMatte.SetWants(owner, null);
        }

        static void MtRender(string moving)
        {
            // 초록 바탕 위에 영상을 작은 화면으로 꽉 채워 얹는다: 판이 있으면 흰 네모만 남고 둘레는 초록 바탕이 보인다
            var pp = new VProject { Aspect = "16:9", SourceW = 320, SourceH = 180, Fps = 30, Duck = false };
            pp.Clips.Add(new VClip { Kind = "color", Rgb = 0x20C040, Dur = 2 });
            var pip = new VItem { Kind = "pip", Path = moving, Start = 0, End = 2, SrcIn = 0, SrcOut = 2, X = 0.5, Y = 0.5, W = 1, Border = false, In = "none", Out = "none", Cutout = true };
            pp.Items.Add(pip);
            var shots = new Dictionary<string, byte[]>();
            string err = null;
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
                            shots[name] = (byte[])r.Frame(1.0).Clone();
                        };
                        take("남기기");
                        pip.Cutout = false;
                        take("끔");
                        pip.Cutout = true;
                        pip.Opacity = 0.5;
                        take("반투명");
                        pip.Opacity = 1;
                        pip.W = 0.5;
                        take("반크기");
                    }
                    return 0;
                });
            }
            catch (Exception ex)
            {
                err = ex.GetType().Name + ": " + ex.Message;
            }
            Check("한 장면을 그린다(색 바탕 + 사람만 남긴 작은 화면)", err == null && shots.Count == 4, err ?? "");
            if (err != null || shots.Count != 4) return;
            int[] green = { 0x40, 0xC0, 0x20 }, whiteC = { 255, 255, 255 };
            int[] cBox = PbAt(shots["남기기"], 320, 160, 90), cSide = PbAt(shots["남기기"], 320, 40, 90), cTop = PbAt(shots["남기기"], 320, 160, 20);
            Check("사람만 남기기: 남길 곳(흰 네모)은 그대로, 나머지는 아래 화면(초록)이 보인다", PbNear(cBox, whiteC, 6) && PbNear(cSide, green, 6) && PbNear(cTop, green, 6), "네모 " + PbSay(cBox) + " · 옆 " + PbSay(cSide) + " · 위 " + PbSay(cTop));
            int[] oSide = PbAt(shots["끔"], 320, 40, 90);
            Check("스위치를 끄면 영상의 바탕이 그대로 덮는다", !PbNear(oSide, green, 40) && oSide[1] < 80, "옆 " + PbSay(oSide));
            int[] hBox = PbAt(shots["반투명"], 320, 160, 90), hSide = PbAt(shots["반투명"], 320, 40, 90);
            Check("투명도와 함께: 남긴 곳만 반쯤 비친다", Math.Abs(hBox[2] - (255 + 0x20) / 2) <= 6 && Math.Abs(hBox[1] - (255 + 0xC0) / 2) <= 6 && PbNear(hSide, green, 6), PbSay(hBox));
            // 반 크기: 작은 화면은 가로 80~240, 세로 45~135. 그 안의 흰 네모는 가로 140~180, 세로 70~110.
            int[] sBox = PbAt(shots["반크기"], 320, 160, 90), sIn = PbAt(shots["반크기"], 320, 100, 90), sOut = PbAt(shots["반크기"], 320, 40, 90);
            Check("작게 놓아도 판이 그림에 맞게 따라 줄어든다", PbNear(sBox, whiteC, 6) && PbNear(sIn, green, 6) && PbNear(sOut, green, 6), "네모 " + PbSay(sBox) + " · 작은 화면 안 " + PbSay(sIn));
            SavePng(Path.Combine(P("videojob"), "matte_fake_cut.png"), 320, 180, shots["남기기"]);

            // 아직 계산하지 않은 영상: 바탕째 그린다(아무것도 안 보이는 것보다 낫다. 내보내기는 다 계산하고 시작한다)
            string fresh = Mt("네모가는영상_아직.mp4");
            File.Copy(moving, fresh, true);
            pip.Path = fresh;
            pip.W = 1;
            byte[] raw = null;
            WinRtCall.Mta(delegate
            {
                using (var r = new VRenderer(320, 180, true))
                {
                    r.Use(VProject.FromJson(pp.ToJson()), 1);
                    raw = (byte[])r.Frame(1.0).Clone();
                }
                return 0;
            });
            int[] rSide = PbAt(raw, 320, 40, 90), rBox = PbAt(raw, 320, 160, 90);
            Check("아직 계산하지 않은 곳은 바탕째 그린다", !PbNear(rSide, green, 40) && PbNear(rBox, whiteC, 6), "옆 " + PbSay(rSide));
        }

        static void MtExport(string moving)
        {
            // 아직 계산하지 않은 사본을 얹어 내보낸다: 내보내기가 사람 찾기를 기다린 뒤에 그린다
            string src = Mt("네모가는영상_내보내기.mp4");
            File.Copy(moving, src, true);
            var pp = new VProject { Aspect = "16:9", SourceW = 320, SourceH = 180, Fps = 30, Duck = false };
            pp.Clips.Add(new VClip { Kind = "color", Rgb = 0x20C040, Dur = 2 });
            pp.Items.Add(new VItem { Kind = "pip", Path = src, Start = 0, End = 2, SrcIn = 0, SrcOut = 2, X = 0.5, Y = 0.5, W = 1, Border = false, In = "none", Out = "none", Cutout = true });
            string output = Mt("내보낸것.mp4");
            var said = new List<string>();
            mtCalls = 0;
            var job = ExportNow(pp, PlanFor(output, 320, 180, 0, 2), null);
            var po = Probe(output);
            bool cut = false;
            string note = "";
            if (po != null)
            {
                WinRtCall.Mta(delegate
                {
                    using (var r = new VideoReader(output, 320, 320, false))
                    {
                        double ft;
                        var px = r.At(1.0, out ft);
                        if (px != null)
                        {
                            int[] b = PbAt(px, r.Width, 160, 90), side = PbAt(px, r.Width, 40, 90), top = PbAt(px, r.Width, 160, 20);
                            cut = b[1] > 225 && b[2] > 225 && side[1] > 150 && side[2] < 90 && top[1] > 150 && top[2] < 90;
                            note = "네모 " + PbSay(b) + " · 옆 " + PbSay(side) + " · 위 " + PbSay(top);
                        }
                    }
                    return 0;
                });
            }
            var want = new VMatte.Want { Path = src, A = 0, B = 2 };
            Check("내보내기: 사람을 다 찾은 뒤에 그려서, 나온 영상에 바탕이 지워져 있다", po != null && job.Problems.Count == 0 && cut && VMatte.Ready(want) && mtCalls >= 58, note + " · 가짜 " + mtCalls + "번" + (job.Problems.Count > 0 ? " · " + job.Problems[0] : ""));

            // 모델이 없는 PC에서 연 편집: 바탕이 섞인 채 내보내지 않고, 할 일을 알린다
            var fake = VMatte.FakeForTest;
            VMatte.FakeForTest = null;
            try
            {
                string src2 = Mt("네모가는영상_모델없음.mp4");
                File.Copy(moving, src2, true);
                pp.Items[0].Path = src2;
                string output2 = Mt("내보내지않은것.mp4");
                var job2 = ExportNow(pp, PlanFor(output2, 320, 180, 0, 2), null);
                Check("내보내기: 사람 찾기 모델이 없으면 내보내지 않고 받는 법을 알린다", job2.Problems.Count == 1 && job2.Problems[0].Contains("사람 찾기 모델이 이 PC에 없어요") && job2.Problems[0].Contains("껐다 켜") && !File.Exists(output2), job2.Problems.Count > 0 ? job2.Problems[0] : "문제 없음");
                pp.Items[0].Cutout = false;
                var job3 = ExportNow(pp, PlanFor(output2, 320, 180, 0, 2), null);
                Check("내보내기: 스위치를 끈 편집은 모델이 없어도 그대로 내보낸다", job3.Problems.Count == 0 && File.Exists(output2), job3.Problems.Count > 0 ? job3.Problems[0] : "");
            }
            finally
            {
                VMatte.FakeForTest = fake;
            }
        }

        static CheckBox MtSwitch(VideoEditor w)
        {
            return PbFind<CheckBox>(w).FirstOrDefault(c => PbFind<TextBlock>(c).Any(t => t.Text != null && new string(t.Text.Where(char.IsLetter).ToArray()) == "사람만남기기"));
        }

        static string MtLine(VideoEditor w)
        {
            return PbFind<TextBlock>(w).Select(t => t.Text ?? "").Select(t => new string(t.Where(c => c != '\u2060' && c != '\u200B').ToArray())).FirstOrDefault(t => t.StartsWith("사람을 ") || t.StartsWith("사람 찾기 모델이")) ?? "";
        }

        static void MtPanel(string moving)
        {
            VideoEditor w = null;
            var fake = VMatte.FakeForTest;
            try
            {
                w = OpenEditorOffscreen(moving, 1280, 1180);
                string src = Mt("네모가는영상_칸.mp4");
                File.Copy(moving, src, true);
                var item = new VItem { Kind = "pip", Path = src, Start = 0, End = 2, SrcIn = 0, SrcOut = 2, X = 0.5, Y = 0.5, W = 0.4 };
                w.ProjectForTest.Items.Add(item);
                w.SelectForTest(item.Id);
                Settle();
                var sw = MtSwitch(w);
                Check("작은 화면(영상)을 고르면 설정 칸에 [사람만 남기기] 스위치가 있고 처음에는 꺼져 있다", sw != null && sw.IsChecked == false, "");
                if (sw == null) return;

                // 모델이 없을 때: 묻고, 그만두면 아무것도 받지 않고 스위치도 꺼진 채다
                VMatte.FakeForTest = null;
                int asked = 0;
                CaptureModels.AnswerForTest = delegate (CaptureModel m)
                {
                    if (m == VMatte.Model) asked++;
                    return false;
                };
                sw.IsChecked = true;
                sw.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Settle();
                sw = MtSwitch(w);
                Func<VItem> cur = () => w.ProjectForTest.Items.First(x => x.Id == item.Id);
                Check("모델이 없으면 받을지 묻고, 그만두면 받지 않고 스위치도 꺼진 채다", asked == 1 && sw != null && sw.IsChecked == false && !cur().Cutout && !File.Exists(CaptureModels.PathOf(VMatte.Model)), "물음 " + asked + "번");
                CaptureModels.AnswerForTest = null;

                // 모델이 있을 때(가짜): 켜면 뒤에서 찾기 시작하고, 진행을 한 줄로 알린다
                VMatte.FakeForTest = fake;
                mtSleep = 15;
                sw.IsChecked = true;
                sw.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Settle();
                string line1 = MtLine(w);
                sw = MtSwitch(w);
                Check("켜면 값이 들어가고, 스위치 아래에 찾는 중이라고 알린다", cur().Cutout && sw != null && sw.IsChecked == true && (line1.StartsWith("사람을 찾는 중") || line1.StartsWith("사람을 다 찾았어요")), line1);
                var want = VMatte.WantOf(cur());
                bool ready = false;
                var clock = Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < 30000 && !ready)
                {
                    Settle();
                    ready = VMatte.Ready(want);
                }
                mtSleep = 0;
                w.PollForTest();
                Settle();
                string line2 = MtLine(w);
                Check("다 찾으면 그렇게 알린다(사람이 아닌 것은 남지 않는다는 말과 함께)", ready && line2.StartsWith("사람을 다 찾았어요") && line2.Contains("사람이 아닌 것"), line2);
                w.ClickJumpForTest("고른 것");
                Settle();
                w.PanelOffsetForTest = w.PanelOffsetForTest + 330;
                Settle();
                ShotWindow(w, "panel_cutout.png");
                bool clear = PbFind<Button>(w).Any(b => (b.Content as string) != null && ((string)b.Content).StartsWith("받은 모델·찾아 둔 것 지우기 ("));
                Check("찾아 둔 것이 있으면 지우는 단추가 크기와 함께 보인다", clear && VMatte.UsedBytes() > 0, VMatte.UsedBytes() + "바이트");
                w.UndoForTest();
                Settle();
                Check("되돌리기로 스위치가 꺼진다", !cur().Cutout, "");
                Check("테두리 안내: 사람만 남기면 테두리를 그리지 않는다고 알린다(켰을 때)", new VItem { Kind = "pip", Cutout = true, Border = true }.PipBare(), "");
            }
            catch (Exception ex)
            {
                Check("설정 칸 시험이 끝까지 돈다", false, ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                CaptureModels.AnswerForTest = null;
                VMatte.FakeForTest = fake;
                mtSleep = 0;
                if (w != null) w.Close();
            }
        }

        static void MtDelete(string moving)
        {
            var owner = new object();
            string src = Mt("네모가는영상_지우기.mp4");
            File.Copy(moving, src, true);
            var want = new VMatte.Want { Path = src, A = 0, B = 2 };
            mtSleep = 20;
            VMatte.SetWants(owner, new List<VMatte.Want> { want });
            MtWait(() => MtProgress(src, 0, 2) > 0.1, 20000);
            long used = VMatte.UsedBytes();
            string err = null;
            try
            {
                // 계산하는 중에 지운다
                VMatte.SetWants(owner, null);
                VMatte.DeleteAll();
            }
            catch (Exception ex)
            {
                err = ex.GetType().Name + ": " + ex.Message;
            }
            mtSleep = 0;
            int w, h;
            Check("받은 모델·찾아 둔 것 지우기: 계산하던 중이어도 멈추고 폴더째 지운다", err == null && used > 0 && !Directory.Exists(VMatte.Folder) && VMatte.UsedBytes() == 0 && VMatte.At(src, 1.0, out w, out h) == null, err ?? (used + "바이트를 지움"));
            VMatte.SetWants(owner, new List<VMatte.Want> { want });
            bool again = MtWait(() => VMatte.Ready(want), 30000);
            Check("지운 뒤에 다시 켜면 처음부터 다시 계산한다", again, "");
            VMatte.SetWants(owner, null);
        }

        // ── 진짜 모델 ──

        /// 지어낸 사람 그림(머리·목·어깨·몸통·팔)을 교실 비슷한 바탕 위에. cx: 사람의 가로 자리(0~1), person이 false면 바탕만.
        static byte[] MtScene(int w, int h, double cx, bool person)
        {
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(214, 222, 205), Color.FromRgb(176, 190, 170), 90), null, new Rect(0, 0, w, h));
                // 칠판과 창문, 책상 줄
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(46, 92, 70)), new Pen(new SolidColorBrush(Color.FromRgb(120, 86, 50)), h * 0.02), new Rect(w * 0.08, h * 0.1, w * 0.5, h * 0.42));
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(190, 220, 240)), new Pen(Brushes.White, h * 0.015), new Rect(w * 0.7, h * 0.12, w * 0.22, h * 0.3));
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(150, 112, 70)), null, new Rect(0, h * 0.86, w, h * 0.14));
                for (int i = 0; i < 6; i++) dc.DrawRectangle(new SolidColorBrush(Color.FromRgb((byte)(120 + i * 9), 96, 60)), null, new Rect(w * (0.03 + i * 0.165), h * 0.8, w * 0.12, h * 0.07));
                if (person)
                {
                    double x = cx * w, s = h / 360.0;
                    var skin = new SolidColorBrush(Color.FromRgb(232, 190, 160));
                    var shirt = new SolidColorBrush(Color.FromRgb(60, 90, 170));
                    var hair = new SolidColorBrush(Color.FromRgb(40, 30, 28));
                    // 몸통·어깨(화면 아래까지)
                    var body = new StreamGeometry();
                    using (var g = body.Open())
                    {
                        g.BeginFigure(new Point(x - 95 * s, h), true, true);
                        g.BezierTo(new Point(x - 100 * s, 235 * s), new Point(x - 70 * s, 205 * s), new Point(x - 28 * s, 198 * s), true, true);
                        g.LineTo(new Point(x + 28 * s, 198 * s), true, true);
                        g.BezierTo(new Point(x + 70 * s, 205 * s), new Point(x + 100 * s, 235 * s), new Point(x + 95 * s, h), true, true);
                    }
                    dc.DrawGeometry(shirt, null, body);
                    // 목, 머리, 머리카락, 눈·입
                    dc.DrawRectangle(skin, null, new Rect(x - 16 * s, 165 * s, 32 * s, 42 * s));
                    dc.DrawEllipse(hair, null, new Point(x, 112 * s), 50 * s, 56 * s);
                    dc.DrawEllipse(skin, null, new Point(x, 125 * s), 42 * s, 50 * s);
                    dc.DrawEllipse(Brushes.Black, null, new Point(x - 16 * s, 118 * s), 4 * s, 4 * s);
                    dc.DrawEllipse(Brushes.Black, null, new Point(x + 16 * s, 118 * s), 4 * s, 4 * s);
                    dc.DrawLine(new Pen(new SolidColorBrush(Color.FromRgb(150, 60, 60)), 3 * s), new Point(x - 12 * s, 148 * s), new Point(x + 12 * s, 148 * s));
                }
            }
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            var px = new byte[w * h * 4];
            rtb.CopyPixels(px, w * 4, 0);
            return px;
        }

        static double MtMean(byte[] alpha, int w, int x0, int y0, int x1, int y1)
        {
            double sum = 0;
            int n = 0;
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                {
                    sum += alpha[y * w + x];
                    n++;
                }
            return n == 0 ? 0 : sum / n / 255.0;
        }

        static void MtSaveAlpha(string name, byte[] alpha, int w, int h)
        {
            var px = new byte[w * h * 4];
            for (int i = 0; i < w * h; i++)
            {
                px[i * 4] = px[i * 4 + 1] = px[i * 4 + 2] = alpha[i];
                px[i * 4 + 3] = 255;
            }
            SavePng(Mt(name), w, h, px);
        }

        static void MtReal()
        {
            string dirAi = P("video_matte");
            string file = Path.Combine(dirAi, VMatte.Model.File);
            if (!File.Exists(file))
            {
                Cli.Print("       참고: " + dirAi + " 에 모델 파일(" + VMatte.Model.File + ")이 없어 진짜 모델 시험은 건너뜀");
                return;
            }
            CaptureModels.LocalSource = delegate (CaptureModel m) { return m == VMatte.Model ? file : null; };
            try
            {
                var clock = Stopwatch.StartNew();
                CaptureModels.Prepare(VMatte.Model, delegate { }, delegate { return false; });
                Check("사람 찾기 모델: 시험 폴더의 공식 파일이 정해 둔 SHA-256과 같다", CaptureModels.Ready(VMatte.Model) && VMatte.ModelReady, clock.ElapsedMilliseconds + "ms");
                string err = null, sizes = "";
                double bodyMean = 0, backMean = 0, emptyMean = 0, sideways = 0, sidewaysBack = 1;
                var times = new List<long>();
                long mem0 = Process.GetCurrentProcess().PrivateMemorySize64, mem1 = mem0;
                try
                {
                    WinRtCall.Mta(delegate
                    {
                        using (var eng = new MatteEngine(CaptureModels.PathOf(VMatte.Model)))
                        {
                            // 여러 크기(가로·세로·네모·길쭉)에서 돌아가는지
                            foreach (var wh in new[] { new[] { 640, 360 }, new[] { 360, 640 }, new[] { 640, 480 }, new[] { 640, 272 }, new[] { 640, 640 }, new[] { 322, 182 }, new[] { 96, 54 } })
                            {
                                int w = wh[0], h = wh[1];
                                var px = MtScene(w, h, 0.5, true);
                                var a = VMatte.AlphaFor(eng.Run(VMatte.InputFor(px, w, h, 0, null), w, h, VMatte.RatioFor(w, h)), w, h, 0);
                                sizes += w + "×" + h + " ";
                            }
                            // 사람 그림 여섯 장을 차례로(조금씩 움직인다)
                            const int W = 640, H = 360;
                            byte[] last = null;
                            eng.Reset();
                            for (int i = 0; i < 6; i++)
                            {
                                var px = MtScene(W, H, 0.45 + i * 0.01, true);
                                var sw = Stopwatch.StartNew();
                                last = VMatte.AlphaFor(eng.Run(VMatte.InputFor(px, W, H, 0, null), W, H, VMatte.RatioFor(W, H)), W, H, 0);
                                times.Add(sw.ElapsedMilliseconds);
                                if (i == 5)
                                {
                                    MtSaveAlpha("진짜_사람_판.png", last, W, H);
                                    SavePng(Mt("진짜_사람_그림.png"), W, H, px);
                                }
                            }
                            mem1 = Process.GetCurrentProcess().PrivateMemorySize64;
                            // 마지막 장의 사람은 가로 0.5(320): 얼굴·가슴은 남고, 왼쪽 위 칠판·오른쪽 위 창문은 지운다
                            bodyMean = (MtMean(last, W, 300, 100, 340, 150) + MtMean(last, W, 290, 250, 350, 340)) / 2;
                            backMean = (MtMean(last, W, 40, 30, 200, 180) + MtMean(last, W, 470, 30, 620, 180)) / 2;
                            // 사람이 없는 장면
                            eng.Reset();
                            byte[] none = null;
                            for (int i = 0; i < 3; i++) none = VMatte.AlphaFor(eng.Run(VMatte.InputFor(MtScene(W, H, 0.5, false), W, H, 0, null), W, H, VMatte.RatioFor(W, H)), W, H, 0);
                            emptyMean = MtMean(none, W, 0, 0, W, H);
                            MtSaveAlpha("진짜_사람없음_판.png", none, W, H);
                            // 옆으로 누운 영상(휴대폰을 돌려 찍어, 읽은 그림 360×640이 90도 돌아가 있다): 바로 세워 넣으므로 사람을 찾는다
                            eng.Reset();
                            var up = MtScene(W, H, 0.5, true);
                            var lying = new byte[H * W * 4];
                            for (int uy = 0; uy < H; uy++)
                                for (int ux = 0; ux < W; ux++)
                                    Buffer.BlockCopy(up, (uy * W + ux) * 4, lying, VMatte.SourceIndex(H, W, 90, ux, uy) * 4, 4);
                            byte[] la = null;
                            for (int i = 0; i < 3; i++) la = VMatte.AlphaFor(eng.Run(VMatte.InputFor(lying, H, W, 90, null), W, H, VMatte.RatioFor(W, H)), H, W, 90);
                            MtSaveAlpha("진짜_누운영상_판.png", la, H, W);
                            // 바로 세운 그림의 얼굴(가로 300~340, 세로 100~150)과 칠판(가로 40~200, 세로 30~180)이 누운 그림의 어느 칸인지 찾아 본다
                            double sum = 0, off = 0;
                            int n = 0, m = 0;
                            for (int uy = 100; uy < 150; uy++)
                                for (int ux = 300; ux < 340; ux++)
                                {
                                    sum += la[VMatte.SourceIndex(H, W, 90, ux, uy)];
                                    n++;
                                }
                            for (int uy = 30; uy < 180; uy++)
                                for (int ux = 40; ux < 200; ux++)
                                {
                                    off += la[VMatte.SourceIndex(H, W, 90, ux, uy)];
                                    m++;
                                }
                            sideways = sum / n / 255.0;
                            sidewaysBack = off / m / 255.0;
                        }
                        return 0;
                    });
                }
                catch (Exception ex)
                {
                    err = ex.GetType().Name + ": " + ex.Message;
                }
                Check("진짜 모델: 가로·세로·네모·길쭉·아주 작은 그림에서 모두 돌아간다", err == null && sizes.Trim().Split(' ').Length == 7, err ?? sizes);
                if (err != null) return;
                Check("진짜 모델: 지어낸 사람 그림에서 사람(얼굴·가슴)은 남기고 뒤의 칠판·창문은 지운다", bodyMean > 0.8 && backMean < 0.1, "사람 " + bodyMean.ToString("0.00") + " · 바탕 " + backMean.ToString("0.00"));
                Check("진짜 모델: 사람이 없는 장면은 거의 다 지운다", emptyMean < 0.1, emptyMean.ToString("0.000"));
                Check("진짜 모델: 옆으로 누운 영상(휴대폰 세로)도 바로 세워 넣어 사람을 찾는다", sideways > 0.8 && sidewaysBack < 0.1, "얼굴 " + sideways.ToString("0.00") + " · 칠판 " + sidewaysBack.ToString("0.00"));
                Cli.Print("       참고: 640×360 한 장 " + string.Join(", ", times) + "ms · 메모리 " + (mem1 - mem0) / (1024 * 1024) + "MB 늘어남");

                // 끝까지: 사람이 움직이는 영상을 만들어 얹고 내보낸다
                string person = Mt("사람.png"), back = Mt("교실.png");
                SavePng(back, 640, 360, MtScene(640, 360, 0.5, false));
                var withP = MtScene(640, 360, 0.5, true);
                var noP = MtScene(640, 360, 0.5, false);
                // 사람만 든 투명 그림(바탕과 다른 칸만 남긴다)
                var only = new byte[withP.Length];
                for (int i = 0; i < withP.Length; i += 4)
                {
                    bool diff = withP[i] != noP[i] || withP[i + 1] != noP[i + 1] || withP[i + 2] != noP[i + 2];
                    if (!diff) continue;
                    only[i] = withP[i];
                    only[i + 1] = withP[i + 1];
                    only[i + 2] = withP[i + 2];
                    only[i + 3] = 255;
                }
                SavePng(person, 640, 360, only);
                var mp = new VProject { Aspect = "16:9", SourceW = 640, SourceH = 360, Fps = 30, Duck = false };
                mp.Clips.Add(new VClip { Kind = "photo", Path = back, Dur = 3, Ken = "none", Fit = "fill" });
                var walker = new VItem { Kind = "image", Path = person, Start = 0, End = 3, X = 0.4, Y = 0.5, W = 1, In = "none", Out = "none" };
                walker.Keys.Add(new VKey { T = 0, X = 0.4, Y = 0.5 });
                walker.Keys.Add(new VKey { T = 3, X = 0.6, Y = 0.5 });
                mp.Items.Add(walker);
                string talk = Mt("사람영상.mp4");
                ExportNow(mp, PlanFor(talk, 640, 360, 0, 3), null);
                var pt = Probe(talk);
                var pp = new VProject { Aspect = "16:9", SourceW = 640, SourceH = 360, Fps = 30, Duck = false };
                pp.Clips.Add(new VClip { Kind = "color", Rgb = 0xE02080, Dur = 3 });
                pp.Items.Add(new VItem { Kind = "pip", Path = talk, Start = 0, End = 3, SrcIn = 0, SrcOut = 3, X = 0.5, Y = 0.5, W = 1, Border = false, In = "none", Out = "none", Cutout = true });
                string output = Mt("사람만남긴것.mp4");
                clock.Restart();
                var job = ExportNow(pp, PlanFor(output, 640, 360, 0, 3), null);
                long took = clock.ElapsedMilliseconds;
                var po = Probe(output);
                bool ok = false;
                string note = "";
                if (pt != null && po != null)
                {
                    WinRtCall.Mta(delegate
                    {
                        using (var r = new VideoReader(output, 640, 640, false))
                        {
                            double ft;
                            var px = r.At(1.5, out ft);
                            if (px != null)
                            {
                                // 1.5초에 사람은 가운데(320): 얼굴은 살색, 가슴은 파란 옷, 뒤의 칠판·창문 자리는 분홍 바탕
                                int[] face = PbAt(px, 640, 320, 130), chest = PbAt(px, 640, 320, 300), board = PbAt(px, 640, 100, 100), win = PbAt(px, 640, 560, 100);
                                int[] pink = { 0x80, 0x20, 0xE0 };
                                ok = face[2] > 190 && face[1] > 150 && chest[0] > 130 && chest[2] < 110 && PbNear(board, pink, 30) && PbNear(win, pink, 30);
                                note = "얼굴 " + PbSay(face) + " · 가슴 " + PbSay(chest) + " · 칠판 자리 " + PbSay(board) + " · 창문 자리 " + PbSay(win);
                                SavePng(Mt("진짜_내보낸_장면.png"), 640, 360, (byte[])px.Clone());
                            }
                        }
                        return 0;
                    });
                }
                var s = VMatte.Get(talk);
                Check("진짜 모델: 사람이 움직이는 영상을 얹어 내보내면 사람만 남고 뒤는 아래 화면이 보인다", job.Problems.Count == 0 && ok, note + (job.Problems.Count > 0 ? " · " + job.Problems[0] : ""));
                Cli.Print("       참고: 3초(90장) 찾기 + 내보내기 " + took + "ms · 한 장 " + (VMatte.LastFrameSeconds * 1000).ToString("0") + "ms · 캐시 " + (s == null ? 0 : s.Bytes) + "바이트(" + (s == null ? 0 : s.Count) + "장)");
            }
            finally
            {
                CaptureModels.LocalSource = null;
                try { VMatte.DeleteAll(); } catch { }
            }
        }
    }
}
