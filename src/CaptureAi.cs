// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 캡처의 AI 도구 둘: 배경 지우기(IS-Net)와 화질 개선(Real-ESRGAN). 윈도우에 들어 있는 Windows ML로 이 PC 안에서 돌린다.
// exe를 따로 켜지 않고, 모델(데이터 파일)은 그 기능을 처음 쓸 때 한 번만 받는다(받는 곳·크기를 먼저 보여 주고 묻는다).
// 받는 것은 정해 둔 파일 하나씩이고 SHA-256으로 확인한다. 받은 뒤에는 인터넷 없이 돌고, 그림은 PC 밖으로 나가지 않는다.
//  - 배경 지우기: rembg가 배포하는 isnet-general-use.onnx(IS-Net, Apache-2.0)를 그대로 쓴다. 앞뒤 처리는 rembg의 DIS 세션과 같다
//    (1024×1024로 맞추기 → 가장 큰 값으로 나누고 0.5 빼기 → 결과를 0~1로 펴기 → 원래 크기로).
//  - 화질 개선: Real-ESRGAN의 공식 파일 realesr-general-x4v3.pth(SRVGGNetCompact, BSD-3-Clause)에는 ONNX 판이 없어서,
//    받은 파일에서 가중치만 꺼내 이 PC에서 ONNX(3×3 합성곱 34개 + PReLU 33개)로 옮겨 적는다. 남의 코드는 들어가지 않는다.
//    마지막 두 걸음(픽셀 펴기 ×4, 가까운 점으로 키운 원본 더하기)은 여기서 직접 한다(오래된 Windows ML도 돌릴 수 있게 연산 두 가지만 쓴다).
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinML = Windows.AI.MachineLearning;

namespace Bakkum
{
    /// 받아 쓰는 모델 파일 하나(받는 곳은 배포 판으로 고정하고 SHA-256으로 확인한다)
    sealed class CaptureModel
    {
        public string Id, File, Url, Sha256, Source, Origin, License;
        /// 둘 곳(바꿈 자료 폴더 아래의 폴더 이름). 비우면 캡처 모델 폴더.
        public string Dir;
        public long Size;
        /// 돌릴 때 메모리(어림, 2026-12-01 실측)
        public long Memory;
        public ModelWords Words;
    }

    static class CaptureModels
    {
        const long MB = 1024 * 1024;
        const string GitHubHosts = "github.com과 githubusercontent.com";
        /// 시험용: 받지 않고 이 PC의 파일을 복사한다(경로를 돌려주면)
        internal static Func<CaptureModel, string> LocalSource;

        public static readonly CaptureModel Cut = new CaptureModel
        {
            Id = "cut",
            File = "isnet-general-use.onnx",
            Url = "https://github.com/danielgatis/rembg/releases/download/v0.0.0/isnet-general-use.onnx",
            Sha256 = "60920e99c45464f2ba57bee2ad08c919a52bbf852739e96947fbb4358c0d964a",
            Size = 178648008,
            Source = "GitHub의 danielgatis/rembg 배포 파일(v0.0.0)",
            Origin = "IS-Net(Xuebin Qin 외, DIS)",
            License = "Apache-2.0",
            Memory = 1200 * MB,
            Words = new ModelWords { Name = "배경 지우기 모델", Object = "배경 지우기 모델을", Again = "[배경 지우기]를", Hosts = GitHubHosts, Host = "github.com" }
        };

        public static readonly CaptureModel Sharp = new CaptureModel
        {
            Id = "sharp",
            File = "realesr-general-x4v3.pth",
            Url = "https://github.com/xinntao/Real-ESRGAN/releases/download/v0.2.5.0/realesr-general-x4v3.pth",
            Sha256 = "8dc7edb9ac80ccdc30c3a5dca6616509367f05fbc184ad95b731f05bece96292",
            Size = 4885111,
            Source = "GitHub의 xinntao/Real-ESRGAN 배포 파일(v0.2.5.0)",
            Origin = "Real-ESRGAN realesr-general-x4v3(Xintao Wang 외)",
            License = "BSD-3-Clause",
            Memory = 400 * MB,
            Words = new ModelWords { Name = "화질 개선 모델", Object = "화질 개선 모델을", Again = "[화질 개선]을", Hosts = GitHubHosts, Host = "github.com" }
        };

        public static readonly CaptureModel[] All = { Cut, Sharp };

        /// 받은 모델을 두는 곳(바꿈 자료 폴더 아래라서 프로그램을 지울 때 같이 지워진다)
        public static string Folder
        {
            get { return Path.Combine(AppInfo.CacheDir, "capturemodels"); }
        }

        public static string PathOf(CaptureModel m)
        {
            return Path.Combine(m.Dir == null ? Folder : Path.Combine(AppInfo.CacheDir, m.Dir), m.File);
        }

        static string MarkOf(CaptureModel m)
        {
            return PathOf(m) + ".ok";
        }

        static string PartOf(CaptureModel m)
        {
            return PathOf(m) + ".받는중";
        }

        /// 받아서 확인까지 마친 모델이 있는지(확인한 표시를 남겨 두어 쓸 때마다 178MB를 다시 재지 않는다)
        public static bool Ready(CaptureModel m)
        {
            try
            {
                string f = PathOf(m);
                return File.Exists(f) && new FileInfo(f).Length == m.Size && File.Exists(MarkOf(m)) && File.ReadAllText(MarkOf(m)).Trim() == m.Sha256;
            }
            catch
            {
                return false;
            }
        }

        /// 받은 모델이 디스크에 쓰는 크기(받다 만 것, 이 PC에 맞게 옮겨 적은 것 포함)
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

        /// 받은 모델과 받다 만 것을 모두 지운다
        public static void DeleteAll()
        {
            if (Directory.Exists(Folder)) Directory.Delete(Folder, true);
        }

        /// 결과 창 밖(사진 손질)에서 '받은 모델을 지우는 곳'을 말할 때
        public const string MoreInCapture = "화면 캡처 결과 창의 [더 보기]";

        /// 처음 받기 전에 묻는 글: 받는 곳·원래 모델·라이선스·크기·이어 받기.
        /// stop: 멈추는 법(결과 창은 Esc, 사진 손질은 알림의 닫기), more: 받은 모델을 지우는 곳
        public static string AskBody(CaptureModel m, string stop = "Esc를 누르면", string more = "결과 창의 [더 보기]")
        {
            return "처음 한 번만 받아요. 받은 뒤에는 인터넷 없이 이 PC 안에서 돌아가고, 그림은 PC 밖으로 나가지 않아요.\n\n"
                + "• 받는 곳: " + m.Source + "\n"
                + "• 원래 모델: " + m.Origin + " (" + m.License + " 라이선스)\n"
                + "• 크기: 약 " + WhisperModels.Words(m.Size) + "\n"
                + "• 받다가 " + stop + " 멈추고, 다음에 이어서 받아요. 받은 모델은 " + more + "에서 지울 수 있어요.";
        }

        public static string AskTitle(CaptureModel m)
        {
            return m.Words.Object + " 받을까요?";
        }

        /// 시험용: 받을지 묻는 창 대신 답한다
        internal static Func<CaptureModel, bool> AnswerForTest;

        /// 받지 않은 모델이면 받을지 묻는다(결과 창과 사진 손질이 같은 글로). 받아 두었거나 [받고 …]를 고르면 true.
        public static bool AskDownload(System.Windows.Window owner, Hue hue, string glyph, CaptureModel m, string title, string stop = "Esc를 누르면", string more = "결과 창의 [더 보기]")
        {
            if (Ready(m)) return true;
            if (AnswerForTest != null) return AnswerForTest(m);
            return Dialog.Ask(owner, hue, glyph, AskTitle(m), AskBody(m, stop, more), null, "그만두기", "받고 " + title) == 1;
        }

        /// 받기는 한 번에 하나만(결과 창과 사진 손질이 같은 받던 파일을 함께 쓰지 않게)
        static readonly object PrepareGate = new object();

        /// 받기 → 확인. report(할 일, 0~1). 멈추면 OperationCanceledException(받던 파일은 남겨 두어 다음에 이어 받는다).
        /// 다른 곳에서 받는 중이면 끝날 때까지 기다리고(기다리는 동안에도 멈출 수 있다), 그사이 다 받았으면 그대로 쓴다.
        public static void Prepare(CaptureModel m, Action<string, double> report, Func<bool> stop)
        {
            if (Ready(m)) return;
            bool told = false;
            while (!System.Threading.Monitor.TryEnter(PrepareGate, 200))
            {
                if (stop()) throw new OperationCanceledException();
                if (!told) report("다른 곳에서 모델을 받는 중이라 기다려요", 0);
                told = true;
            }
            try
            {
                PrepareNow(m, report, stop);
            }
            finally
            {
                System.Threading.Monitor.Exit(PrepareGate);
            }
        }

        static void PrepareNow(CaptureModel m, Action<string, double> report, Func<bool> stop)
        {
            if (Ready(m)) return;
            string dst = PathOf(m), part = PartOf(m);
            Directory.CreateDirectory(Path.GetDirectoryName(dst));
            // 파일은 온전한데 확인 표시만 없을 때(표시를 쓰기 전에 꺼졌을 때)
            if (File.Exists(dst) && new FileInfo(dst).Length == m.Size && WhisperModels.Sha256Of(dst) == m.Sha256)
            {
                File.WriteAllText(MarkOf(m), m.Sha256);
                return;
            }
            long have = File.Exists(part) ? new FileInfo(part).Length : 0;
            if (have > m.Size)
            {
                File.Delete(part);
                have = 0;
            }
            try
            {
                var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(part)));
                long need = m.Size - have + 200 * MB;
                if (drive.IsReady && drive.AvailableFreeSpace < need)
                    throw new UserFacingException("디스크 공간이 모자라요. " + m.Words.Object + " 받으려면 약 " + WhisperModels.Words(need) + "가 비어 있어야 해요(지금 " + WhisperModels.Words(drive.AvailableFreeSpace) + ").");
            }
            catch (UserFacingException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Log.Write(m.Words.Name + ": 빈 공간 확인 실패 " + ex.GetType().Name);
            }
            if (stop()) throw new OperationCanceledException();
            if (have != m.Size)
            {
                string local = LocalSource != null ? LocalSource(m) : null;
                if (local != null) File.Copy(local, part, true);
                else WhisperModels.Fetch(m.Url, part, m.Size, delegate (long n) { report(m.Words.Object + " 받는 중", 0.95 * n / m.Size); }, stop, m.Words);
            }
            report("받은 파일을 확인하는 중", 0.97);
            if (WhisperModels.Sha256Of(part) != m.Sha256)
            {
                File.Delete(part);
                throw new UserFacingException("받은 파일이 원래 파일과 달라요(" + m.File + "). 다시 눌러 주세요. 계속 그러면 학교 인터넷이 파일을 바꾸는지 확인해 주세요.");
            }
            if (File.Exists(dst)) File.Delete(dst);
            File.Move(part, dst);
            File.WriteAllText(MarkOf(m), m.Sha256);
            report("다 받았어요", 1);
        }

        /// 메모리가 모자라 보이면 미리 알린다(모르면 그냥 간다)
        public static void CheckMemory(CaptureModel m)
        {
            long total, avail;
            WhisperModels.MemoryInfo(out total, out avail);
            if (avail > 0 && avail < m.Memory)
                throw new UserFacingException("메모리가 모자라요. 다른 프로그램을 닫은 뒤 다시 해 주세요(약 " + WhisperModels.Words(m.Memory) + "가 필요한데 지금 " + WhisperModels.Words(avail) + " 남았어요).");
        }

        /// 모델 여는 데 실패했을 때 사용자에게 보일 말
        /// more: 받은 모델을 지우는 곳(결과 창은 [더 보기])
        internal static UserFacingException OpenFailed(CaptureModel m, Exception ex, string more = "[더 보기]")
        {
            Log.Write(m.Words.Name + " 열기 실패: " + ex.GetType().Name + " 0x" + ex.HResult.ToString("X8"));
            if (ex is OutOfMemoryException || ex.HResult == unchecked((int)0x8007000E)) return new UserFacingException("메모리가 모자라 " + m.Words.Object + " 열지 못했어요. 다른 프로그램을 닫은 뒤 다시 해 주세요.");
            return new UserFacingException(m.Words.Object + " 이 PC에서 열지 못했어요. 윈도우가 오래된 판이면 이 기능을 쓸 수 없어요(윈도우 11 권장). 윈도우가 새 판인데도 안 되면 " + more + "의 [받은 AI 모델 지우기]를 누른 뒤 다시 받아 주세요.");
        }
    }

    /// 그림을 숫자 판(색마다 한 장, 줄마다 왼쪽에서 오른쪽)으로 다루는 도우미
    static class AiPixels
    {
        sealed class Taps
        {
            public int[] Start;
            public float[][] W;
        }

        /// 길이 s를 d로 맞출 때 점마다 볼 원본 점과 그 무게. 줄일 때는 덮는 넓이만큼 고루(넓이 평균), 늘릴 때는 두 점 사이를 잇는다.
        static Taps Make(int s, int d)
        {
            var t = new Taps { Start = new int[d], W = new float[d][] };
            double ratio = (double)s / d;
            for (int i = 0; i < d; i++)
            {
                if (ratio > 1)
                {
                    double a = i * ratio, b = (i + 1) * ratio;
                    int i0 = (int)Math.Floor(a), i1 = Math.Min(s, (int)Math.Ceiling(b));
                    if (i1 <= i0) i1 = i0 + 1;
                    var w = new float[i1 - i0];
                    double sum = 0;
                    for (int j = i0; j < i1; j++)
                    {
                        double cover = Math.Min(b, j + 1) - Math.Max(a, j);
                        w[j - i0] = (float)Math.Max(0, cover);
                        sum += w[j - i0];
                    }
                    for (int j = 0; j < w.Length; j++) w[j] = (float)(w[j] / sum);
                    t.Start[i] = i0;
                    t.W[i] = w;
                }
                else
                {
                    double c = (i + 0.5) * ratio - 0.5;
                    int j = (int)Math.Floor(c);
                    double f = c - j;
                    if (j < 0)
                    {
                        t.Start[i] = 0;
                        t.W[i] = new[] { 1f };
                    }
                    else if (j >= s - 1)
                    {
                        t.Start[i] = s - 1;
                        t.W[i] = new[] { 1f };
                    }
                    else
                    {
                        t.Start[i] = j;
                        t.W[i] = new[] { (float)(1 - f), (float)f };
                    }
                }
            }
            return t;
        }

        /// 판 하나의 크기를 바꾼다(가로 먼저, 세로 다음)
        public static float[] Resize(float[] src, int sw, int sh, int dw, int dh)
        {
            if (sw == dw && sh == dh) return (float[])src.Clone();
            var tx = Make(sw, dw);
            var mid = new float[dw * sh];
            for (int y = 0; y < sh; y++)
            {
                int row = y * sw, o = y * dw;
                for (int x = 0; x < dw; x++)
                {
                    var w = tx.W[x];
                    int s0 = row + tx.Start[x];
                    float v = 0;
                    for (int k = 0; k < w.Length; k++) v += src[s0 + k] * w[k];
                    mid[o + x] = v;
                }
            }
            var ty = Make(sh, dh);
            var dst = new float[dw * dh];
            for (int y = 0; y < dh; y++)
            {
                var w = ty.W[y];
                int s0 = ty.Start[y], o = y * dw;
                for (int k = 0; k < w.Length; k++)
                {
                    float wk = w[k];
                    int row = (s0 + k) * dw;
                    for (int x = 0; x < dw; x++) dst[o + x] += mid[row + x] * wk;
                }
            }
            return dst;
        }

        /// 그림(BGRA) → 빨강·초록·파랑 판(0~255). 투명한 곳은 흰 바탕에 놓은 색으로.
        public static float[][] Planes(Bgra b)
        {
            int n = b.W * b.H;
            var r = new float[n];
            var g = new float[n];
            var bl = new float[n];
            for (int i = 0, p = 0; i < n; i++, p += 4)
            {
                int a = b.P[p + 3];
                if (a == 255)
                {
                    bl[i] = b.P[p];
                    g[i] = b.P[p + 1];
                    r[i] = b.P[p + 2];
                }
                else
                {
                    float k = a / 255f, w = 255f * (1 - k);
                    bl[i] = b.P[p] * k + w;
                    g[i] = b.P[p + 1] * k + w;
                    r[i] = b.P[p + 2] * k + w;
                }
            }
            return new[] { r, g, bl };
        }

        public static byte ToByte(float v)
        {
            return v <= 0 ? (byte)0 : v >= 255 ? (byte)255 : (byte)(v + 0.5f);
        }

        /// 텐서를 한 번에 복사한다
        public static float[] Floats(WinML.TensorFloat t, long count)
        {
            var reference = t.CreateReference();
            try
            {
                IntPtr p;
                uint capacity;
                ((IMemoryBufferByteAccess)(object)reference).GetBuffer(out p, out capacity);
                var a = new float[Math.Min(count, capacity / 4)];
                Marshal.Copy(p, a, 0, a.Length);
                return a;
            }
            finally
            {
                reference.Dispose();
                Marshal.FinalReleaseComObject(reference);
            }
        }

        /// 모델 하나를 연다(CPU). 들어가고 나오는 이름은 세션이 모델을 넘겨받기 전에 읽어 둔다.
        public static WinML.LearningModelSession Open(string path, out string input, out string output)
        {
            var model = WinML.LearningModel.LoadFromFilePath(path);
            input = model.InputFeatures.Select(f => f.Name).FirstOrDefault();
            output = model.OutputFeatures.Select(f => f.Name).FirstOrDefault();
            var options = new WinML.LearningModelSessionOptions();
            try
            {
                options.CloseModelOnSessionCreation = true;
            }
            catch { }
            return new WinML.LearningModelSession(model, new WinML.LearningModelDevice(WinML.LearningModelDeviceKind.Cpu), options);
        }

        /// 판 하나(1×채널×높이×너비)를 넣어 한 번 돌리고 그 출력을 배열로
        public static float[] Eval(WinML.LearningModelSession s, string input, string output, long[] shape, float[] data, long outCount)
        {
            var b = new WinML.LearningModelBinding(s);
            var x = WinML.TensorFloat.CreateFromArray(shape, data);
            try
            {
                b.Bind(input, x);
                var r = s.Evaluate(b, "");
                if (!r.Succeeded) throw new InvalidOperationException("평가 실패 0x" + r.ErrorStatus.ToString("X8"));
                var t = (WinML.TensorFloat)r.Outputs[output];
                try
                {
                    return Floats(t, outCount);
                }
                finally
                {
                    t.Dispose();
                }
            }
            finally
            {
                b.Clear();
                x.Dispose();
            }
        }
    }

    /// 배경 지우기: 그림에서 가운데 되는 것만 남기고 나머지를 투명하게
    static class CaptureCut
    {
        const int Side = 1024;
        /// 짧은 변이 이보다 작으면 알아볼 것이 없다
        public const int Smallest = 32;

        /// 모델이 낸 값(1024×1024, 0~1 근처)을 0~1로 펴서 그림 크기로 맞춘 '남길 정도'(0 지움 ~ 1 남김)
        internal static float[] MaskFor(float[] raw, int w, int h)
        {
            float lo = float.MaxValue, hi = float.MinValue;
            foreach (float v in raw)
            {
                if (v < lo) lo = v;
                if (v > hi) hi = v;
            }
            var norm = new float[raw.Length];
            float span = hi - lo;
            // 온통 같은 값이면(아무것도 못 찾음) 펴지 않는다
            if (span > 1e-4f)
            {
                for (int i = 0; i < raw.Length; i++) norm[i] = (raw[i] - lo) / span;
            }
            else
            {
                for (int i = 0; i < raw.Length; i++) norm[i] = raw[i] > 0.5f ? 1 : 0;
            }
            return AiPixels.Resize(norm, Side, Side, w, h);
        }

        /// 모델에 넣을 판(1×3×1024×1024, 빨강·초록·파랑): 1024×1024로 맞추고, 가장 큰 값으로 나눈 뒤 0.5를 뺀다
        internal static float[] InputFor(Bgra b)
        {
            var planes = AiPixels.Planes(b);
            var input = new float[3 * Side * Side];
            float max = 1;
            var small = new float[3][];
            for (int c = 0; c < 3; c++)
            {
                small[c] = AiPixels.Resize(planes[c], b.W, b.H, Side, Side);
                foreach (float v in small[c])
                {
                    if (v > max) max = v;
                }
            }
            for (int c = 0; c < 3; c++)
            {
                int o = c * Side * Side;
                var p = small[c];
                for (int i = 0; i < p.Length; i++) input[o + i] = p[i] / max - 0.5f;
            }
            return input;
        }

        /// 남길 정도를 그림의 투명도로 얹는다(이미 투명하던 곳은 그대로 투명). 남은 것이 거의 없으면 null.
        internal static BitmapSource Apply(Bgra b, float[] mask)
        {
            var o = new Bgra(b.W, b.H);
            Buffer.BlockCopy(b.P, 0, o.P, 0, b.P.Length);
            long kept = 0;
            for (int i = 0, p = 3; i < mask.Length; i++, p += 4)
            {
                float m = mask[i];
                // 아주 옅은 얼룩과 거의 다 남은 곳은 딱 잘라, 바탕에 옅은 그림자가 남거나 속이 비쳐 보이지 않게
                m = m < 0.04f ? 0 : m > 0.96f ? 1 : m;
                int a = (int)(b.P[p] * m + 0.5f);
                o.P[p] = (byte)a;
                if (a >= 128) kept++;
            }
            if (kept * 200 < mask.Length) return null;
            return o.ToBitmap();
        }

        /// 한 번 연 배경 지우기 모델. 여러 장을 돌리고 다 쓰면 놓는다(메모리를 1GB 넘게 쓴다).
        public sealed class Model : IDisposable
        {
            internal WinML.LearningModelSession Session;
            internal string In, Out;
            /// 받은 모델을 지우는 곳(오류 글에 쓴다)
            internal string More;

            public void Dispose()
            {
                var s = Session;
                Session = null;
                if (s == null) return;
                WinRtCall.Mta(delegate
                {
                    s.Dispose();
                    GC.Collect();
                    return true;
                });
            }
        }

        /// 받아 둔 모델을 연다. 못 열면 UserFacingException. more: 받은 모델을 지우는 곳(오류 글에 쓴다)
        public static Model Open(string more)
        {
            var m = CaptureModels.Cut;
            string path = CaptureModels.PathOf(m);
            return WinRtCall.Mta(delegate
            {
                try
                {
                    var r = new Model { More = more };
                    r.Session = AiPixels.Open(path, out r.In, out r.Out);
                    return r;
                }
                catch (Exception ex)
                {
                    GC.Collect();
                    throw CaptureModels.OpenFailed(m, ex, more);
                }
            });
        }

        static void CheckSize(BitmapSource img)
        {
            if (img.PixelWidth < Smallest || img.PixelHeight < Smallest) throw new UserFacingException("그림이 너무 작아서 배경을 지울 수 없어요.");
        }

        static float[] Eval(Model model, float[] input)
        {
            return WinRtCall.Mta(delegate { return AiPixels.Eval(model.Session, model.In, model.Out, new long[] { 1, 3, Side, Side }, input, (long)Side * Side); });
        }

        static BitmapSource Finish(Bgra b, float[] raw, Func<bool> stop, string more)
        {
            if (stop()) throw new OperationCanceledException();
            if (raw.Length != Side * Side) throw new UserFacingException("배경 지우기 모델 모양이 예상과 달라요. " + more + "의 [받은 AI 모델 지우기]를 누른 뒤 다시 받아 주세요.");
            var result = Apply(b, MaskFor(raw, b.W, b.H));
            if (result == null) throw new UserFacingException("남길 것을 찾지 못했어요. 사람이나 물건이 또렷이 보이는 그림에서 잘 돼요.");
            return result;
        }

        /// 연 모델로 한 장(여러 장을 이어서 돌릴 때). 메모리 확인은 부르는 쪽이 모델을 열기 전에 한다.
        public static BitmapSource Run(Model model, BitmapSource img, Func<bool> stop)
        {
            CheckSize(img);
            var b = Bgra.From(img);
            float[] input = InputFor(b);
            if (stop()) throw new OperationCanceledException();
            return Finish(b, Eval(model, input), stop, model.More);
        }

        /// 배경을 지운 그림(투명한 곳이 있는 BGRA). 모델은 받아 둔 것이어야 한다. 한 장마다 열고 끝나면 놓는다(결과 창).
        public static BitmapSource Run(BitmapSource img, Func<bool> stop)
        {
            CheckSize(img);
            CaptureModels.CheckMemory(CaptureModels.Cut);
            var b = Bgra.From(img);
            float[] input = InputFor(b);
            if (stop()) throw new OperationCanceledException();
            float[] raw;
            using (var model = Open("[더 보기]")) raw = Eval(model, input);
            return Finish(b, raw, stop, "[더 보기]");
        }
    }

    /// 화질 개선: 작은 그림·흐린 그림을 4배로 키우며 또렷하게(2배는 4배로 만든 뒤 반으로 줄인다)
    static class CaptureSharp
    {
        /// 한 번에 돌리는 조각: 가운데 Core를 쓰고 둘레 Pad는 이웃을 보기만 한다(조각 이음매가 보이지 않게)
        internal const int Core = 160, Pad = 16, Tile = Core + Pad * 2;
        const int Convs = 34, Channels = 64, Last = 48;
        /// 넣을 수 있는 가장 큰 그림(픽셀 수). 4배로 키우면 16배가 되므로 풀 HD 한 장까지만.
        public const long LargestInput = 1920L * 1080;
        public const int Smallest = 8;

        static string OnnxPath
        {
            get { return Path.Combine(CaptureModels.Folder, "realesr-general-x4v3-" + Tile + ".onnx"); }
        }

        // ── 받은 파일(.pth) → ONNX ──
        // .pth는 압축하지 않은 zip이고, 가중치는 …/data/0, 1, 2… 에 float32 그대로 들어 있다(이 파일은 SHA-256으로 고정했으므로 차례도 고정이다):
        //   3k = k번째 합성곱의 무게(나가는 수×들어오는 수×3×3), 3k+1 = 치우침, 3k+2 = 그 뒤 PReLU의 기울기(64). 마지막(33번째) 합성곱 뒤에는 PReLU가 없다.

        static void Varint(Stream s, ulong n)
        {
            while (n >= 0x80)
            {
                s.WriteByte((byte)(n | 0x80));
                n >>= 7;
            }
            s.WriteByte((byte)n);
        }

        static void Num(Stream s, int field, long v)
        {
            Varint(s, (ulong)(field << 3));
            Varint(s, (ulong)v);
        }

        static void Ld(Stream s, int field, byte[] payload)
        {
            Varint(s, (ulong)((field << 3) | 2));
            Varint(s, (ulong)payload.Length);
            s.Write(payload, 0, payload.Length);
        }

        static void Str(Stream s, int field, string text)
        {
            Ld(s, field, Encoding.UTF8.GetBytes(text));
        }

        static byte[] Msg(Action<Stream> write)
        {
            var ms = new MemoryStream();
            write(ms);
            return ms.ToArray();
        }

        /// TensorProto: dims 1 · data_type 2(FLOAT = 1) · name 8 · raw_data 9
        static byte[] Tensor(string name, long[] dims, byte[] raw)
        {
            return Msg(delegate (Stream s)
            {
                foreach (long d in dims) Num(s, 1, d);
                Num(s, 2, 1);
                Str(s, 8, name);
                Ld(s, 9, raw);
            });
        }

        /// ValueInfoProto: name 1 · type 2 { tensor_type 1 { elem_type 1 · shape 2 { dim 1 { dim_value 1 } } } }
        static byte[] Info(string name, long[] dims)
        {
            byte[] shape = Msg(delegate (Stream s)
            {
                foreach (long d in dims)
                {
                    long v = d;
                    Ld(s, 1, Msg(delegate (Stream x) { Num(x, 1, v); }));
                }
            });
            byte[] tensor = Msg(delegate (Stream s)
            {
                Num(s, 1, 1);
                Ld(s, 2, shape);
            });
            byte[] type = Msg(delegate (Stream s) { Ld(s, 1, tensor); });
            return Msg(delegate (Stream s)
            {
                Str(s, 1, name);
                Ld(s, 2, type);
            });
        }

        /// AttributeProto(정수 여럿): name 1 · ints 8 · type 20(INTS = 7)
        static byte[] Ints(string name, params long[] values)
        {
            return Msg(delegate (Stream s)
            {
                Str(s, 1, name);
                foreach (long v in values) Num(s, 8, v);
                Num(s, 20, 7);
            });
        }

        /// NodeProto: input 1 · output 2 · name 3 · op_type 4 · attribute 5
        static byte[] Node(string op, string name, string[] inputs, string output, params byte[][] attrs)
        {
            return Msg(delegate (Stream s)
            {
                foreach (string i in inputs) Str(s, 1, i);
                Str(s, 2, output);
                Str(s, 3, name);
                Str(s, 4, op);
                foreach (var a in attrs) Ld(s, 5, a);
            });
        }

        static byte[] Entry(ZipArchive zip, int n, long bytes)
        {
            string tail = "/data/" + n;
            var e = zip.Entries.FirstOrDefault(x => x.FullName.EndsWith(tail, StringComparison.Ordinal));
            if (e == null || e.Length != bytes) throw new InvalidDataException("가중치 " + n + "번의 크기가 다름");
            var buf = new byte[bytes];
            using (var s = e.Open())
            {
                int got = 0;
                while (got < buf.Length)
                {
                    int r = s.Read(buf, got, buf.Length - got);
                    if (r <= 0) throw new EndOfStreamException();
                    got += r;
                }
            }
            return buf;
        }

        /// 받은 .pth에서 가중치를 꺼내 ONNX 파일을 쓴다. 입력 input(1×3×tile×tile, 0~1), 출력 output(1×48×tile×tile).
        /// 연산은 Conv와 PRelu뿐이고 형식은 가장 낮은 것(IR 3, opset 7)이라 오래된 Windows ML도 읽는다.
        internal static void BuildOnnx(string pth, string onnx, int tile)
        {
            byte[] graph;
            using (var zip = new ZipArchive(File.OpenRead(pth), ZipArchiveMode.Read))
            {
                var z = zip;
                graph = Msg(delegate (Stream g)
                {
                    var inputs = new List<byte[]> { Info("input", new long[] { 1, 3, tile, tile }) };
                    string cur = "input";
                    for (int k = 0; k < Convs; k++)
                    {
                        int cin = k == 0 ? 3 : Channels, cout = k == Convs - 1 ? Last : Channels;
                        string w = "w" + k, b = "b" + k, conv = k == Convs - 1 ? "output" : "c" + k;
                        Ld(g, 5, Tensor(w, new long[] { cout, cin, 3, 3 }, Entry(z, k * 3, (long)cout * cin * 9 * 4)));
                        Ld(g, 5, Tensor(b, new long[] { cout }, Entry(z, k * 3 + 1, cout * 4L)));
                        // IR 3에서는 고정값도 입력 목록에 적어야 한다
                        inputs.Add(Info(w, new long[] { cout, cin, 3, 3 }));
                        inputs.Add(Info(b, new long[] { cout }));
                        Ld(g, 1, Node("Conv", "conv" + k, new[] { cur, w, b }, conv, Ints("kernel_shape", 3, 3), Ints("pads", 1, 1, 1, 1)));
                        cur = conv;
                        if (k == Convs - 1) break;
                        string a = "a" + k, act = "p" + k;
                        Ld(g, 5, Tensor(a, new long[] { Channels, 1, 1 }, Entry(z, k * 3 + 2, Channels * 4L)));
                        inputs.Add(Info(a, new long[] { Channels, 1, 1 }));
                        Ld(g, 1, Node("PRelu", "prelu" + k, new[] { cur, a }, act));
                        cur = act;
                    }
                    Str(g, 2, "realesr-general-x4v3");
                    foreach (var i in inputs) Ld(g, 11, i);
                    Ld(g, 12, Info("output", new long[] { 1, Last, tile, tile }));
                });
            }
            string tmp = onnx + ".쓰는중";
            using (var f = File.Create(tmp))
            {
                // ModelProto: ir_version 1 · producer_name 2 · graph 7 · opset_import 8 { version 2 }
                Num(f, 1, 3);
                Str(f, 2, AppInfo.Id);
                Ld(f, 7, graph);
                Ld(f, 8, Msg(delegate (Stream s) { Num(s, 2, 7); }));
            }
            if (File.Exists(onnx)) File.Delete(onnx);
            File.Move(tmp, onnx);
        }

        // ── 돌리기 ──

        /// 조각을 놓을 자리(왼쪽 위)들: 그림을 Core 크기로 빈틈없이 덮는다
        internal static List<int> Starts(int length)
        {
            var list = new List<int>();
            for (int at = 0; at < length; at += Core) list.Add(at);
            return list;
        }

        /// 조각 하나의 입력(1×3×Tile×Tile, 0~1). 그림 밖은 가장자리 색을 늘여 채운다.
        internal static void FillTile(float[][] planes, int w, int h, int x0, int y0, float[] input)
        {
            int area = Tile * Tile;
            for (int c = 0; c < 3; c++)
            {
                var p = planes[c];
                int o = c * area;
                for (int y = 0; y < Tile; y++)
                {
                    int sy = Math.Max(0, Math.Min(h - 1, y0 - Pad + y)) * w;
                    for (int x = 0; x < Tile; x++)
                    {
                        int sx = Math.Max(0, Math.Min(w - 1, x0 - Pad + x));
                        input[o + y * Tile + x] = p[sy + sx] / 255f;
                    }
                }
            }
        }

        /// 조각의 출력(48장)을 4배 그림에 놓는다: 16장씩 4×4로 펴고(픽셀 펴기), 가까운 점으로 4배 한 원본을 더한다.
        internal static void PlaceTile(float[] output, float[] input, int w, int h, int x0, int y0, byte[] dst)
        {
            int area = Tile * Tile, dw = w * 4;
            int cw = Math.Min(Core, w - x0), ch = Math.Min(Core, h - y0);
            for (int c = 0; c < 3; c++)
            {
                // 그림은 파랑·초록·빨강 차례, 모델은 빨강·초록·파랑 차례
                int channel = 2 - c;
                for (int y = 0; y < ch; y++)
                {
                    int ty = (y + Pad) * Tile;
                    for (int x = 0; x < cw; x++)
                    {
                        int t = ty + x + Pad;
                        float basis = input[c * area + t];
                        for (int i = 0; i < 4; i++)
                        {
                            int row = ((y0 + y) * 4 + i) * dw;
                            for (int j = 0; j < 4; j++)
                            {
                                float v = output[(c * 16 + i * 4 + j) * area + t] + basis;
                                dst[(row + (x0 + x) * 4 + j) * 4 + channel] = AiPixels.ToByte(v * 255f);
                            }
                        }
                    }
                }
            }
        }

        /// 4배로 키운 그림을 반으로 줄인다(2배 결과): 네 점 평균
        internal static Bgra Halve(Bgra b)
        {
            int w = b.W / 2, h = b.H / 2;
            var o = new Bgra(w, h);
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int s = (y * 2 * b.W + x * 2) * 4, d = (y * w + x) * 4;
                    for (int k = 0; k < 4; k++) o.P[d + k] = (byte)((b.P[s + k] + b.P[s + 4 + k] + b.P[s + b.W * 4 + k] + b.P[s + b.W * 4 + 4 + k] + 2) / 4);
                }
            }
            return o;
        }

        /// 이 크기의 그림을 키울 수 있는지. 못 하면 사용자에게 보일 까닭.
        public static string WhyNot(int w, int h)
        {
            if (w < Smallest || h < Smallest) return "그림이 너무 작아서 키울 수 없어요.";
            if ((long)w * h > LargestInput) return "그림이 커서 화질 개선을 할 수 없어요(" + w + " × " + h + "). 필요한 곳만 남게 자르거나 [더 보기]에서 저장 크기를 줄인 뒤 다시 해 주세요. 풀 HD(1920 × 1080) 넓이까지 돼요.";
            return null;
        }

        /// 걸릴 조각 수(진행률·걸리는 시간 어림에 쓴다)
        public static int TileCount(int w, int h)
        {
            return Starts(w).Count * Starts(h).Count;
        }

        /// scale배(2 또는 4)로 키운 그림. report(0~1). 모델은 받아 둔 것이어야 한다. 끝나면 모델을 놓는다.
        public static BitmapSource Run(BitmapSource img, int scale, Action<double> report, Func<bool> stop)
        {
            int w = img.PixelWidth, h = img.PixelHeight;
            string why = WhyNot(w, h);
            if (why != null) throw new UserFacingException(why);
            var m = CaptureModels.Sharp;
            CaptureModels.CheckMemory(m);
            var src = Bgra.From(img);
            var planes = AiPixels.Planes(src);
            string onnx = OnnxPath;
            if (!File.Exists(onnx))
            {
                try
                {
                    BuildOnnx(CaptureModels.PathOf(m), onnx, Tile);
                }
                catch (Exception ex)
                {
                    Log.Write("화질 개선 모델 옮겨 적기 실패: " + ex.GetType().Name);
                    throw new UserFacingException("화질 개선 모델을 준비하지 못했어요. [더 보기]의 [받은 AI 모델 지우기]를 누른 뒤 다시 받아 주세요.");
                }
            }
            var big = new Bgra(w * 4, h * 4);
            // 투명도는 가까운 점 그대로 4배(캡처는 보통 불투명하다)
            for (int y = 0; y < big.H; y++)
            {
                int sy = (y / 4) * w;
                for (int x = 0; x < big.W; x++) big.P[(y * big.W + x) * 4 + 3] = src.P[(sy + x / 4) * 4 + 3];
            }
            var xs = Starts(w);
            var ys = Starts(h);
            int total = xs.Count * ys.Count;
            WinRtCall.Mta(delegate
            {
                WinML.LearningModelSession s = null;
                try
                {
                    string inName, outName;
                    try
                    {
                        s = AiPixels.Open(onnx, out inName, out outName);
                    }
                    catch (Exception ex)
                    {
                        throw CaptureModels.OpenFailed(m, ex);
                    }
                    var input = new float[3 * Tile * Tile];
                    var shape = new long[] { 1, 3, Tile, Tile };
                    int done = 0;
                    foreach (int y0 in ys)
                    {
                        foreach (int x0 in xs)
                        {
                            if (stop()) throw new OperationCanceledException();
                            FillTile(planes, w, h, x0, y0, input);
                            float[] output = AiPixels.Eval(s, inName, outName, shape, input, (long)Last * Tile * Tile);
                            if (output.Length != Last * Tile * Tile) throw new UserFacingException("화질 개선 모델 모양이 예상과 달라요. [더 보기]의 [받은 AI 모델 지우기]를 누른 뒤 다시 받아 주세요.");
                            PlaceTile(output, input, w, h, x0, y0, big.P);
                            done++;
                            if (report != null) report((double)done / total);
                        }
                    }
                    return true;
                }
                finally
                {
                    if (s != null) s.Dispose();
                    GC.Collect();
                }
            });
            return (scale == 2 ? Halve(big) : big).ToBitmap();
        }
    }
}
