// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 영상 편집의 '사람만 남기기': 작은 화면으로 올린 영상에서 사람만 남기고 바탕을 투명하게 한다(초록 화면 없이 찍은 영상도).
// 윈도우에 들어 있는 Windows ML로 이 PC 안에서 돌린다. exe를 따로 켜지 않고, 모델(데이터 파일)은 처음 쓸 때 한 번만 받는다.
//  - 모델: Robust Video Matting의 공식 배포 파일 rvm_mobilenetv3_fp32.onnx(GPL-3.0)를 그대로 쓴다. 남의 코드는 들어가지 않는다.
//    넣는 것: 그림(빨강·초록·파랑 0~1), 앞 장에서 넘겨받은 기억 넷, 안에서 줄여 볼 비율. 나오는 것: 남길 정도(0~1), 다음 장에 넘길 기억 넷.
//    기억 덕분에 장마다 따로 볼 때보다 가장자리가 덜 떨린다. 그래서 영상을 차례로 훑으며 계산한다.
//  - 계산한 것(장마다 '남길 정도' 한 판)은 눌러서 캐시 파일에 차곡차곡 붙여 둔다. 미리 보기와 내보내기가 같은 판을 읽으므로 결과가 같다.
//    계산은 뒤에서 일꾼 하나가 하고, 다 된 구간을 파일에 적어 두어 멈췄다가도 이어서 한다.
//  - 2026-12-08 실측(i5-1135G7, CPU): 640×360 한 장에 약 0.1~0.13초(1분짜리 영상에 4분쯤), 메모리 약 130MB, 캐시는 1분에 몇 MB.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using WinML = Windows.AI.MachineLearning;

namespace Bakkum
{
    /// 사람 찾기 모델을 한 장씩 돌린다. 앞 장의 기억을 다음 장에 넘긴다(한 스레드에서만 쓴다).
    sealed class MatteEngine : IDisposable
    {
        static readonly string[] StateIn = { "r1i", "r2i", "r3i", "r4i" }, StateOut = { "r1o", "r2o", "r3o", "r4o" };
        WinML.LearningModelSession session;
        readonly float[][] state = new float[4][];
        readonly long[][] shape = new long[4][];
        int lastW, lastH;

        public MatteEngine(string modelPath)
        {
            string a, b;
            session = AiPixels.Open(modelPath, out a, out b);
            Reset();
        }

        /// 기억을 비운다(다른 영상, 이어지지 않는 곳에서 다시 시작할 때)
        public void Reset()
        {
            for (int i = 0; i < 4; i++)
            {
                state[i] = new float[1];
                shape[i] = new long[] { 1, 1, 1, 1 };
            }
        }

        /// rgb: 1×3×h×w(0~1). 돌려주는 것: 남길 정도 h×w(0 지움 ~ 1 남김)
        public float[] Run(float[] rgb, int w, int h, float ratio)
        {
            if (w != lastW || h != lastH)
            {
                Reset();
                lastW = w;
                lastH = h;
            }
            var b = new WinML.LearningModelBinding(session);
            var held = new List<IDisposable>();
            try
            {
                var src = WinML.TensorFloat.CreateFromArray(new long[] { 1, 3, h, w }, rgb);
                held.Add(src);
                b.Bind("src", src);
                for (int i = 0; i < 4; i++)
                {
                    var t = WinML.TensorFloat.CreateFromArray(shape[i], state[i]);
                    held.Add(t);
                    b.Bind(StateIn[i], t);
                }
                var k = WinML.TensorFloat.CreateFromArray(new long[] { 1 }, new[] { ratio });
                held.Add(k);
                b.Bind("downsample_ratio", k);
                var r = session.Evaluate(b, "");
                if (!r.Succeeded) throw new InvalidOperationException("평가 실패 0x" + r.ErrorStatus.ToString("X8"));
                float[] pha = null;
                foreach (var o in r.Outputs)
                {
                    var t = o.Value as WinML.TensorFloat;
                    if (t == null) continue;
                    try
                    {
                        if (o.Key == "pha") pha = AiPixels.Floats(t, (long)w * h);
                        int at = Array.IndexOf(StateOut, o.Key);
                        if (at >= 0)
                        {
                            var sh = t.Shape.ToArray();
                            long n = 1;
                            foreach (long d in sh) n *= d;
                            state[at] = AiPixels.Floats(t, n);
                            shape[at] = sh;
                        }
                    }
                    finally
                    {
                        t.Dispose();
                    }
                }
                if (pha == null || pha.Length != w * h) throw new InvalidOperationException("모델이 낸 판의 크기가 달라요");
                return pha;
            }
            finally
            {
                b.Clear();
                foreach (var d in held) d.Dispose();
            }
        }

        public void Dispose()
        {
            if (session != null) session.Dispose();
            session = null;
        }
    }

    /// 사람만 남기기: 모델, 계산해 둔 판(캐시), 뒤에서 계산하는 일꾼
    static class VMatte
    {
        const long MB = 1024 * 1024;

        public static readonly CaptureModel Model = new CaptureModel
        {
            Id = "person",
            Dir = "videomatte",
            File = "rvm_mobilenetv3_fp32.onnx",
            Url = "https://github.com/PeterL1n/RobustVideoMatting/releases/download/v1.0.0/rvm_mobilenetv3_fp32.onnx",
            Sha256 = "88d4531297118f595bf2fd60f6f566aec2e559393802d1f436c380f0cbbd2828",
            Size = 14975696,
            Source = "GitHub의 PeterL1n/RobustVideoMatting 배포 파일(v1.0.0)",
            Origin = "Robust Video Matting MobileNetV3(Shanchuan Lin 외)",
            License = "GPL-3.0",
            Memory = 300 * MB,
            Words = new ModelWords { Name = "사람 찾기 모델", Object = "사람 찾기 모델을", Again = "[사람만 남기기]를", Hosts = "github.com과 githubusercontent.com", Host = "github.com" }
        };

        /// 모델에 넣는 그림의 긴 변(이보다 큰 영상은 줄여서 본다)
        public const int Side = 640;
        /// 모델이 안에서 줄여 보는 긴 변
        public const int Inner = 384;
        /// 초당 이만큼까지만 계산한다(60장짜리 영상은 한 장 건너 한 장)
        const double MinStep = 1 / 32.0;
        /// 중간에서 시작할 때 이만큼 앞에서부터 보여 주어 모델이 장면에 익게 한다
        const double Warm = 0.4;
        /// 받은 지 이만큼 지난 캐시는 지운다
        const int KeepDays = 30;

        /// 받은 모델과 계산해 둔 판을 두는 곳(바꿈 자료 폴더 아래라서 프로그램을 지울 때 같이 지워진다)
        public static string Folder
        {
            get { return Path.Combine(AppInfo.CacheDir, "videomatte"); }
        }

        /// 처음 받기 전에 묻는 글: 받는 곳·원래 모델·라이선스·크기·이어 받기
        public static string AskBody()
        {
            var m = Model;
            return "처음 한 번만 받아요. 받은 뒤에는 인터넷 없이 이 PC 안에서 돌아가고, 영상은 PC 밖으로 나가지 않아요.\n\n"
                + "• 받는 곳: " + m.Source + "\n"
                + "• 원래 모델: " + m.Origin + " (" + m.License + " 라이선스)\n"
                + "• 크기: 약 " + WhisperModels.Words(m.Size) + "\n"
                + "• 받다가 [멈추기]를 누르면 다음에 이어서 받아요. 받은 모델은 작은 화면 설정 칸에서 지울 수 있어요.";
        }

        // ── 그림 ↔ 모델의 판 ──

        static int Turn(int rot)
        {
            int r = ((rot % 360) + 360) % 360;
            return r == 90 || r == 180 || r == 270 ? r : 0;
        }

        /// 바로 세운 그림의 크기. 모델은 사람이 서 있는 그림에서 잘 찾으므로, 돌려 찍은 영상(휴대폰 세로)은 바로 세워서 넣는다.
        internal static void Upright(int w, int h, int rot, out int uw, out int uh)
        {
            bool side = Turn(rot) % 180 != 0;
            uw = side ? h : w;
            uh = side ? w : h;
        }

        /// 모델이 안에서 줄여 볼 비율(긴 변이 Inner쯤 되게)
        internal static float RatioFor(int uw, int uh)
        {
            return (float)Math.Min(1.0, Inner / (double)Math.Max(1, Math.Max(uw, uh)));
        }

        /// 바로 세운 그림의 칸 (ux, uy)가 읽은 그림(w×h, 돌리기 전)의 몇 번째 칸인지.
        /// 바로 세운 그림 = 읽은 그림을 시계 방향으로 rot도 돌린 것(화면에 그릴 때 돌리는 방향과 같다).
        internal static int SourceIndex(int w, int h, int rot, int ux, int uy)
        {
            switch (Turn(rot))
            {
                case 90: return (h - 1 - ux) * w + uy;
                case 180: return (h - 1 - uy) * w + (w - 1 - ux);
                case 270: return ux * w + (w - 1 - uy);
                default: return uy * w + ux;
            }
        }

        /// 읽은 그림(BGRA, w×h)을 모델에 넣을 판(1×3×uh×uw, 빨강·초록·파랑 0~1)으로. reuse의 크기가 맞으면 다시 쓴다.
        internal static float[] InputFor(byte[] px, int w, int h, int rot, float[] reuse)
        {
            int uw, uh;
            Upright(w, h, rot, out uw, out uh);
            int n = uw * uh;
            var o = reuse != null && reuse.Length == n * 3 ? reuse : new float[n * 3];
            const float k = 1 / 255f;
            if (Turn(rot) == 0)
            {
                for (int i = 0, p = 0; i < n; i++, p += 4)
                {
                    o[i] = px[p + 2] * k;
                    o[n + i] = px[p + 1] * k;
                    o[2 * n + i] = px[p] * k;
                }
                return o;
            }
            for (int uy = 0, i = 0; uy < uh; uy++)
            {
                for (int ux = 0; ux < uw; ux++, i++)
                {
                    int p = SourceIndex(w, h, rot, ux, uy) * 4;
                    o[i] = px[p + 2] * k;
                    o[n + i] = px[p + 1] * k;
                    o[2 * n + i] = px[p] * k;
                }
            }
            return o;
        }

        /// 모델이 낸 남길 정도(바로 세운 uh×uw, 0~1)를 읽은 그림 자리(w×h)의 판(0~255)으로.
        /// 거의 0·거의 1은 딱 0·255로 맞추고(바탕에 옅은 얼룩이 남지 않게), 그 사이는 32단계로 나눈다(눈에 띄지 않고 파일이 잘 눌린다).
        internal static byte[] AlphaFor(float[] pha, int w, int h, int rot)
        {
            int uw, uh;
            Upright(w, h, rot, out uw, out uh);
            var o = new byte[w * h];
            bool straight = Turn(rot) == 0;
            for (int uy = 0, i = 0; uy < uh; uy++)
            {
                for (int ux = 0; ux < uw; ux++, i++)
                {
                    float v = pha[i];
                    byte a = !(v > 0.02f) ? (byte)0 : v >= 0.98f ? (byte)255 : (byte)(((int)(v * 31f + 0.5f) * 255 + 15) / 31);
                    o[straight ? i : SourceIndex(w, h, rot, ux, uy)] = a;
                }
            }
            return o;
        }

        internal static byte[] Pack(byte[] alpha)
        {
            using (var ms = new MemoryStream())
            {
                using (var z = new DeflateStream(ms, CompressionLevel.Optimal, true)) z.Write(alpha, 0, alpha.Length);
                return ms.ToArray();
            }
        }

        internal static byte[] Unpack(byte[] packed, int n)
        {
            var o = new byte[n];
            using (var z = new DeflateStream(new MemoryStream(packed), CompressionMode.Decompress))
            {
                int got = 0;
                while (got < n)
                {
                    int r = z.Read(o, got, n - got);
                    if (r <= 0) break;
                    got += r;
                }
                if (got != n) throw new InvalidDataException("판의 크기가 달라요");
            }
            return o;
        }

        // ── 계산해 둔 판(영상 파일 하나에 캐시 파일 하나) ──

        /// 캐시 파일: "BKM1" 뒤에 기록이 이어진다. D(너비, 높이) · F(시각, 길이, 눌린 판) · S(다 된 구간의 처음, 끝).
        /// 쓰다가 꺼져서 끝이 잘린 기록은 읽을 때 버린다.
        internal sealed class Store : IDisposable
        {
            public readonly string Source, File;
            readonly object gate = new object();
            int w, h;
            readonly List<double> times = new List<double>();
            readonly List<long> offs = new List<long>();
            readonly List<int> lens = new List<int>();
            readonly List<double[]> spans = new List<double[]>();
            FileStream fs;
            long end;
            readonly int[] hotAt = { -1, -1, -1 };
            readonly byte[][] hot = new byte[3][];
            int hotNext;
            /// 사용자에게 보일 말(계산하지 못한 까닭). 있으면 다시 시키기 전에는 계산하지 않는다.
            public volatile string Problem;
            public long Checked;

            public Store(string source, string file)
            {
                Source = source;
                File = file;
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                fs = new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, 1 << 16);
                Load();
                try { System.IO.File.SetLastWriteTimeUtc(file, DateTime.UtcNow); } catch { }
            }

            void Load()
            {
                long good = 0;
                try
                {
                    var head = new byte[4];
                    if (fs.Length >= 4 && fs.Read(head, 0, 4) == 4 && head[0] == 'B' && head[1] == 'K' && head[2] == 'M' && head[3] == '1')
                    {
                        good = 4;
                        var r = new BinaryReader(fs);
                        while (fs.Position < fs.Length)
                        {
                            int kind = r.ReadByte();
                            if (kind == 'D')
                            {
                                w = r.ReadInt32();
                                h = r.ReadInt32();
                                if (w < 2 || h < 2 || w > 4096 || h > 4096) break;
                            }
                            else if (kind == 'F')
                            {
                                double t = r.ReadDouble();
                                int n = r.ReadInt32();
                                long at = fs.Position;
                                if (n <= 0 || at + n > fs.Length || w == 0) break;
                                fs.Position = at + n;
                                Insert(t, at, n);
                            }
                            else if (kind == 'S')
                            {
                                double a = r.ReadDouble(), b = r.ReadDouble();
                                Merge(a, b);
                            }
                            else break;
                            good = fs.Position;
                        }
                    }
                }
                catch (EndOfStreamException) { }
                if (good < 4)
                {
                    fs.SetLength(0);
                    fs.Write(new[] { (byte)'B', (byte)'K', (byte)'M', (byte)'1' }, 0, 4);
                    fs.Flush();
                    good = 4;
                    w = h = 0;
                    times.Clear();
                    offs.Clear();
                    lens.Clear();
                    spans.Clear();
                }
                else if (good < fs.Length) fs.SetLength(good);
                end = good;
            }

            void Insert(double t, long at, int n)
            {
                int i = times.BinarySearch(t);
                if (i >= 0)
                {
                    offs[i] = at;
                    lens[i] = n;
                    return;
                }
                i = ~i;
                times.Insert(i, t);
                offs.Insert(i, at);
                lens.Insert(i, n);
                for (int k = 0; k < hotAt.Length; k++) hotAt[k] = -1;
            }

            void Merge(double a, double b)
            {
                if (!(b >= a)) return;
                spans.Add(new[] { a, b });
                spans.Sort((x, y) => x[0].CompareTo(y[0]));
                for (int i = 0; i + 1 < spans.Count;)
                {
                    if (spans[i + 1][0] <= spans[i][1] + 1e-3)
                    {
                        spans[i][1] = Math.Max(spans[i][1], spans[i + 1][1]);
                        spans.RemoveAt(i + 1);
                    }
                    else i++;
                }
            }

            public int Count
            {
                get { lock (gate) return times.Count; }
            }

            public long Bytes
            {
                get { lock (gate) return end; }
            }

            /// 한 장의 판을 붙인다(같은 시각이 이미 있으면 그대로 둔다)
            public void Add(double t, byte[] alpha, int aw, int ah)
            {
                var packed = Pack(alpha);
                lock (gate)
                {
                    if (fs == null) return;
                    if (w == 0)
                    {
                        w = aw;
                        h = ah;
                        fs.Position = end;
                        var d = new BinaryWriter(fs);
                        d.Write((byte)'D');
                        d.Write(w);
                        d.Write(h);
                        d.Flush();
                        end = fs.Position;
                    }
                    if (aw != w || ah != h) throw new InvalidOperationException("판의 크기가 앞의 것과 달라요");
                    int i = times.BinarySearch(t);
                    if (i >= 0) return;
                    fs.Position = end;
                    var bw = new BinaryWriter(fs);
                    bw.Write((byte)'F');
                    bw.Write(t);
                    bw.Write(packed.Length);
                    long at = fs.Position;
                    bw.Write(packed);
                    bw.Flush();
                    end = fs.Position;
                    Insert(t, at, packed.Length);
                }
                Interlocked.Increment(ref serial);
            }

            /// a~b에서 보이는 장은 다 계산했다고 적는다
            public void AddSpan(double a, double b)
            {
                lock (gate)
                {
                    if (fs == null || !(b >= a)) return;
                    fs.Position = end;
                    var bw = new BinaryWriter(fs);
                    bw.Write((byte)'S');
                    bw.Write(a);
                    bw.Write(b);
                    bw.Flush();
                    fs.Flush();
                    end = fs.Position;
                    Merge(a, b);
                }
                Interlocked.Increment(ref serial);
            }

            /// a~b 가운데 아직 계산하지 않은 구간들
            public List<double[]> Missing(double a, double b)
            {
                var o = new List<double[]>();
                lock (gate)
                {
                    double at = a;
                    foreach (var s in spans)
                    {
                        if (s[1] < at - 1e-3) continue;
                        if (s[0] > b) break;
                        if (s[0] > at + 1e-3) o.Add(new[] { at, Math.Min(b, s[0]) });
                        at = Math.Max(at, s[1]);
                        if (at >= b - 1e-3) break;
                    }
                    if (at < b - 1e-3) o.Add(new[] { at, b });
                }
                return o;
            }

            /// a~b 가운데 계산한 몫(0~1)
            public double Done(double a, double b)
            {
                if (b - a < 1e-6) return Missing(a, b).Count == 0 ? 1 : 0;
                double left = Missing(a, b).Sum(m => m[1] - m[0]);
                return Math.Max(0, Math.Min(1, 1 - left / (b - a)));
            }

            /// 원본 시각 t에서 보이는 장의 판(0 지움 ~ 255 남김). 아직 계산하지 않은 곳이면 null. 돌려준 배열은 고치지 않는다.
            public byte[] At(double t, out int mw, out int mh)
            {
                lock (gate)
                {
                    mw = w;
                    mh = h;
                    if (fs == null || times.Count == 0) return null;
                    bool inside = false;
                    foreach (var s in spans)
                    {
                        if (t >= s[0] - 0.02 && t <= s[1] + 0.02)
                        {
                            inside = true;
                            break;
                        }
                    }
                    if (!inside) return null;
                    // 그 시각이나 그 앞의 가장 가까운 장(영상 읽개가 장을 고르는 것과 같게)
                    int i = times.BinarySearch(t + 0.004);
                    if (i < 0) i = ~i - 1;
                    if (i < 0)
                    {
                        if (times[0] - t > 0.5) return null;
                        i = 0;
                    }
                    for (int k = 0; k < hotAt.Length; k++)
                        if (hotAt[k] == i && hot[k] != null) return hot[k];
                    try
                    {
                        var packed = new byte[lens[i]];
                        fs.Position = offs[i];
                        int got = 0;
                        while (got < packed.Length)
                        {
                            int r = fs.Read(packed, got, packed.Length - got);
                            if (r <= 0) break;
                            got += r;
                        }
                        var a = Unpack(packed, w * h);
                        hotAt[hotNext] = i;
                        hot[hotNext] = a;
                        hotNext = (hotNext + 1) % hot.Length;
                        return a;
                    }
                    catch (Exception ex)
                    {
                        Log.Write("사람만 남기기: 계산해 둔 판 읽기 실패 " + ex.GetType().Name);
                        return null;
                    }
                }
            }

            public void Dispose()
            {
                lock (gate)
                {
                    if (fs != null) fs.Dispose();
                    fs = null;
                }
            }
        }

        static int serial;

        /// 계산해 둔 판이 늘 때마다 바뀐다(미리 보기를 다시 그릴지 볼 때)
        public static int Serial
        {
            get { return Volatile.Read(ref serial); }
        }

        static readonly Dictionary<string, Store> Stores = new Dictionary<string, Store>(StringComparer.OrdinalIgnoreCase);
        static bool pruned;

        /// 영상 파일이 바뀌면(크기·고친 시각) 다른 캐시 파일을 쓴다
        internal static string KeyOf(string path, long size, long ticks)
        {
            string text = Path.GetFullPath(path).ToLowerInvariant() + "|" + size + "|" + ticks + "|" + Model.Sha256.Substring(0, 12) + "|" + Side + "|" + Inner;
            using (var sha = SHA1.Create())
                return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(text)).Take(12).Select(b => b.ToString("x2")));
        }

        internal static Store Get(string path)
        {
            return Get(path, false);
        }

        /// create: 캐시 파일이 없으면 만든다(계산을 시작할 때만. 그리거나 물어볼 때는 없는 파일을 만들지 않는다)
        internal static Store Get(string path, bool create)
        {
            if (string.IsNullOrEmpty(path)) return null;
            lock (Stores)
            {
                Store s;
                long now = Environment.TickCount;
                if (Stores.TryGetValue(path, out s) && Math.Abs(now - s.Checked) < 2000) return s;
                try
                {
                    var fi = new FileInfo(path);
                    if (!fi.Exists)
                    {
                        if (s != null)
                        {
                            s.Dispose();
                            Stores.Remove(path);
                        }
                        return null;
                    }
                    string file = Path.Combine(Folder, KeyOf(path, fi.Length, fi.LastWriteTimeUtc.Ticks) + ".matte");
                    if (s != null && string.Equals(s.File, file, StringComparison.OrdinalIgnoreCase))
                    {
                        s.Checked = now;
                        return s;
                    }
                    if (s != null) s.Dispose();
                    Stores.Remove(path);
                    if (!create && !File.Exists(file)) return null;
                    if (!pruned)
                    {
                        pruned = true;
                        Prune();
                    }
                    s = new Store(path, file) { Checked = now };
                    Stores[path] = s;
                    return s;
                }
                catch (Exception ex)
                {
                    Log.Write("사람만 남기기: 캐시 열기 실패 " + ex.GetType().Name);
                    return null;
                }
            }
        }

        static void Prune()
        {
            try
            {
                if (!Directory.Exists(Folder)) return;
                foreach (var f in Directory.GetFiles(Folder, "*.matte"))
                {
                    if ((DateTime.UtcNow - File.GetLastWriteTimeUtc(f)).TotalDays > KeepDays) File.Delete(f);
                }
            }
            catch { }
        }

        /// 원본 시각 t의 판. 아직 없으면 null(그때는 바탕을 지우지 않고 그린다).
        public static byte[] At(string path, double t, out int w, out int h)
        {
            w = h = 0;
            var s = Get(path);
            return s == null ? null : s.At(t, out w, out h);
        }

        // ── 무엇을 계산할지 ──

        public sealed class Want
        {
            public string Path;
            public double A, B;
        }

        static readonly Dictionary<object, List<Want>> Wants = new Dictionary<object, List<Want>>();

        /// 이 작은 화면이 보여 주는 원본 구간
        public static Want WantOf(VItem it)
        {
            if (it == null || it.Kind != "pip" || !it.Cutout || string.IsNullOrEmpty(it.Path) || VMedia.IsImage(it.Path)) return null;
            double a = Math.Max(0, it.SrcIn), b = a + Math.Max(0, it.End - it.Start);
            if (it.SrcOut > it.SrcIn) b = Math.Min(b, it.SrcOut);
            return new Want { Path = it.Path, A = a, B = Math.Max(a, b) };
        }

        public static List<Want> WantsOf(VProject p)
        {
            return WantsOf(p, double.NegativeInfinity, double.PositiveInfinity);
        }

        /// 편집의 from~to(편집 시각)에 보이는 것만(내보내는 구간, 표지 한 장)
        public static List<Want> WantsOf(VProject p, double from, double to)
        {
            var o = new List<Want>();
            if (p == null) return o;
            foreach (var it in p.Items)
            {
                var w = WantOf(it);
                if (w == null || it.End < from || it.Start > to) continue;
                double a = w.A + Math.Max(0, from - it.Start), b = w.A + Math.Max(0, Math.Min(to, it.End) - it.Start);
                w.A = Math.Min(a, w.B);
                // 한 장만 바랄 때도(표지 그림) 그 장이 계산되게 조금의 길이를 둔다
                w.B = Math.Max(w.A + 0.04, Math.Min(b, w.B));
                o.Add(w);
            }
            return o;
        }

        /// owner(편집 창, 내보내기)가 바라는 구간을 통째로 바꾼다. 비우면 그 owner의 일은 멈춘다.
        public static void SetWants(object owner, List<Want> list)
        {
            bool any;
            lock (Wants)
            {
                if (list == null || list.Count == 0) Wants.Remove(owner);
                else Wants[owner] = list;
                any = Wants.Count > 0;
            }
            if (any) EnsureWorker();
            Wake.Set();
        }

        static bool Wanted(string path, double a, double b)
        {
            lock (Wants)
            {
                foreach (var l in Wants.Values)
                    foreach (var w in l)
                        if (string.Equals(w.Path, path, StringComparison.OrdinalIgnoreCase) && w.B >= a - 1e-3 && w.A <= b + 1e-3) return true;
            }
            return false;
        }

        public static bool ModelReady
        {
            get { return FakeForTest != null || CaptureModels.Ready(Model); }
        }

        /// 이 구간을 다 계산했는지
        public static bool Ready(Want w)
        {
            if (w == null) return true;
            var s = Get(w.Path);
            return s != null && s.Missing(w.A, w.B).Count == 0;
        }

        public static double Progress(Want w)
        {
            if (w == null) return 1;
            var s = Get(w.Path);
            return s == null ? 0 : s.Done(w.A, w.B);
        }

        /// 남은 시간을 어림한 말(" (약 3분 남음)"). 아직 재 보지 않았거나 곧 끝나면 빈 글.
        /// done: 한 몫(0~1), seconds: 구간 길이(초), perFrame: 한 장에 걸리는 시간(초)
        internal static string LeftText(double done, double seconds, double perFrame)
        {
            if (!(perFrame > 0) || !(seconds > 0)) return "";
            // 초당 30장까지 계산하고, 영상을 푸는 시간이 조금 더 든다
            double left = Math.Max(0, 1 - done) * seconds * 30 * perFrame * 1.3;
            if (left < 20) return "";
            if (left < 90) return " (약 1분 남음)";
            if (left < 3600) return " (약 " + Math.Round(left / 60) + "분 남음)";
            return " (약 " + (left / 3600).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "시간 남음)";
        }

        public static string LeftText(Want w)
        {
            return w == null ? "" : LeftText(Progress(w), w.B - w.A, LastFrameSeconds);
        }

        /// 계산하지 못한 까닭(없으면 null)
        public static string Problem(string path)
        {
            var s = Get(path);
            return s == null ? null : s.Problem;
        }

        /// 실패했던 것을 다시 해 보게 한다(스위치를 다시 켰을 때, 내보내기를 시작할 때)
        public static void Retry()
        {
            lock (Stores)
                foreach (var s in Stores.Values) s.Problem = null;
            Wake.Set();
        }

        // ── 뒤에서 계산하는 일꾼 ──

        static Thread worker;
        static readonly AutoResetEvent Wake = new AutoResetEvent(false);
        static volatile bool halt;
        /// 계산하는 동안 쥔다(지울 때는 이것을 쥐고 파일을 닫는다)
        static readonly object WorkGate = new object();
        /// 미리 보기를 재생하는 동안: 장 사이에 쉬어 재생이 끊기지 않게 한다
        public static volatile bool Gentle;
        /// 시험용: 모델 대신 쓸 것(읽은 그림 BGRA, 너비, 높이 → 판 0~255)
        internal static Func<byte[], int, int, byte[]> FakeForTest;
        /// 한 장을 계산하는 데 걸린 시간(초, 최근 것, 알아보려고)
        public static volatile float LastFrameSeconds;

        static void EnsureWorker()
        {
            lock (Wake)
            {
                if (worker != null && worker.IsAlive) return;
                worker = new Thread(Loop) { IsBackground = true, Name = "사람 찾기", Priority = ThreadPriority.BelowNormal };
                worker.SetApartmentState(ApartmentState.MTA);
                worker.Start();
            }
        }

        static bool Next(out Store store, out double a, out double b)
        {
            store = null;
            a = b = 0;
            if (!ModelReady) return false;
            List<Want> all;
            lock (Wants) all = Wants.Values.SelectMany(l => l).ToList();
            foreach (var w in all)
            {
                var s = Get(w.Path, true);
                if (s == null || s.Problem != null) continue;
                var miss = s.Missing(w.A, w.B);
                if (miss.Count == 0) continue;
                store = s;
                a = miss[0][0];
                b = miss[0][1];
                return true;
            }
            return false;
        }

        static void Loop()
        {
            MatteEngine eng = null;
            int idle = 0;
            while (true)
            {
                Store s = null;
                try
                {
                    bool did = false;
                    lock (WorkGate)
                    {
                        double a, b;
                        if (!halt && Next(out s, out a, out b))
                        {
                            idle = 0;
                            if (eng == null && FakeForTest == null) eng = OpenEngine();
                            Compute(eng, s, a, b);
                            did = true;
                        }
                    }
                    if (did) continue;
                }
                catch (Exception ex)
                {
                    string msg = ex is UserFacingException ? ex.Message : "이 영상에서는 사람을 찾지 못했어요. (" + ex.GetType().Name + ")";
                    Log.Write("사람만 남기기 실패: " + ex.GetType().Name + " 0x" + ex.HResult.ToString("X8") + " @ " + ex.TargetSite);
                    if (s != null) s.Problem = msg;
                    Interlocked.Increment(ref serial);
                    if (eng != null)
                    {
                        try { eng.Dispose(); } catch { }
                        eng = null;
                    }
                }
                // 할 일이 없으면 모델이 쥔 메모리를 돌려준다
                if ((halt || ++idle > 20) && eng != null)
                {
                    try { eng.Dispose(); } catch { }
                    eng = null;
                }
                Wake.WaitOne(500);
            }
        }

        static MatteEngine OpenEngine()
        {
            CaptureModels.CheckMemory(Model);
            try
            {
                return new MatteEngine(CaptureModels.PathOf(Model));
            }
            catch (Exception ex)
            {
                Log.Write("사람 찾기 모델 열기 실패: " + ex.GetType().Name + " 0x" + ex.HResult.ToString("X8"));
                if (ex is OutOfMemoryException || ex.HResult == unchecked((int)0x8007000E)) throw new UserFacingException("메모리가 모자라 사람 찾기 모델을 열지 못했어요. 다른 프로그램을 닫은 뒤 다시 해 주세요.");
                throw new UserFacingException("사람 찾기 모델을 이 PC에서 열지 못했어요. 윈도우가 오래된 판이면 이 기능을 쓸 수 없어요(윈도우 11 권장). 윈도우가 새 판인데도 안 되면 작은 화면 설정 칸의 [받은 모델·찾아 둔 것 지우기]를 누른 뒤 다시 받아 주세요.");
            }
        }

        /// 영상의 a~b에서 보이는 장을 차례로 계산해 붙인다. 바라는 곳이 없어지거나 멈추라고 하면 한 데까지만 적고 나온다.
        static void Compute(MatteEngine eng, Store s, double a, double b)
        {
            var probe = VMedia.Probe(s.Source);
            int rot = probe == null ? 0 : probe.Rotation;
            using (var r = new VideoReader(s.Source, Side, Side, true))
            {
                int w = r.Width, h = r.Height, uw, uh;
                Upright(w, h, rot, out uw, out uh);
                float ratio = RatioFor(uw, uh);
                double dur = r.Duration > 0 ? r.Duration : 1;
                if (eng != null) eng.Reset();
                float[] input = null;
                double t = Math.Max(0, a - Warm), last = -1, ran = -1, from = double.NaN, stored = double.NaN, ft;
                // a보다 앞선 마지막 장: a에서 보이는 장이다
                byte[] held = null;
                double heldT = 0;
                int added = 0;
                bool done = false;
                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (true)
                {
                    if (halt || !Wanted(s.Source, a, b)) break;
                    var px = r.At(t, out ft);
                    if (px == null || ft <= last + 1e-6)
                    {
                        // 새 장이 없다: b를 넘겼으면 b에서 보이는 장까지 다 한 것이다
                        if (px == null || t > b + 1e-4 || t > dur + 0.5)
                        {
                            done = true;
                            break;
                        }
                        t += r.Step;
                        continue;
                    }
                    last = ft;
                    bool first = held == null && double.IsNaN(from);
                    if (ft > b + 1e-4 && !first)
                    {
                        done = true;
                        break;
                    }
                    if (ft < ran + MinStep - 1e-4 && !first)
                    {
                        t = ft + r.Step;
                        continue;
                    }
                    ran = ft;
                    clock.Restart();
                    byte[] alpha;
                    if (FakeForTest != null) alpha = FakeForTest(px, w, h);
                    else
                    {
                        input = InputFor(px, w, h, rot, input);
                        alpha = AlphaFor(eng.Run(input, uw, uh, ratio), w, h, rot);
                    }
                    LastFrameSeconds = (float)clock.Elapsed.TotalSeconds;
                    if (ft <= a + 1e-4)
                    {
                        held = alpha;
                        heldT = ft;
                    }
                    else
                    {
                        if (held != null)
                        {
                            s.Add(heldT, held, w, h);
                            from = Math.Min(a, heldT);
                            held = null;
                        }
                        else if (double.IsNaN(from)) from = a;
                        s.Add(ft, alpha, w, h);
                        stored = ft;
                        if (++added % 15 == 0) s.AddSpan(from, ft);
                        if (ft > b + 1e-4)
                        {
                            // 영상의 첫 장이 b보다 뒤: 그 장이 a~b에서 보이는 장이다
                            done = true;
                            break;
                        }
                    }
                    t = ft + r.Step;
                    if (Gentle) Thread.Sleep(60);
                }
                if (done)
                {
                    if (held != null)
                    {
                        s.Add(heldT, held, w, h);
                        from = Math.Min(a, heldT);
                    }
                    s.AddSpan(double.IsNaN(from) ? a : from, b);
                }
                else if (!double.IsNaN(from) && !double.IsNaN(stored)) s.AddSpan(from, stored);
            }
        }

        /// 받은 모델과 계산해 둔 판이 디스크에 쓰는 크기
        public static long UsedBytes()
        {
            long sum = 0;
            try
            {
                if (Directory.Exists(Folder))
                    foreach (var f in Directory.GetFiles(Folder, "*", SearchOption.AllDirectories)) sum += new FileInfo(f).Length;
            }
            catch { }
            return sum;
        }

        /// 하던 계산을 멈추고 연 파일을 닫는다
        static void Quiet()
        {
            halt = true;
            Wake.Set();
            lock (WorkGate)
            {
                lock (Stores)
                {
                    foreach (var s in Stores.Values) s.Dispose();
                    Stores.Clear();
                }
            }
        }

        /// 받은 모델과 계산해 둔 판을 모두 지운다
        public static void DeleteAll()
        {
            try
            {
                Quiet();
                if (Directory.Exists(Folder)) Directory.Delete(Folder, true);
            }
            finally
            {
                halt = false;
                Interlocked.Increment(ref serial);
                Wake.Set();
            }
        }

        /// 시험용: 계산을 멈추고 연 파일을 닫는다(캐시 파일은 남긴다)
        internal static void CloseForTest()
        {
            try
            {
                Quiet();
            }
            finally
            {
                halt = false;
            }
        }
    }
}
