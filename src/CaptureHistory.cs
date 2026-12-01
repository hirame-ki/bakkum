// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 최근 캡처 목록: 찍은 그림을 이 PC(AppData\Local\Bakkum\capture)에 최근 100장까지 남기고, 목록 창에서 다시 열고·저장하고·지운다.
// 파일 쓰기는 일꾼 스레드 하나가 차례로 한다(찍는 순간이 느려지지 않게). 그림은 이 PC 밖으로 나가지 않고, 바꿈을 지우면 같이 지워진다.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Box = System.Drawing.Rectangle;
using Ellipse = System.Windows.Shapes.Ellipse;

namespace Bakkum
{
    /// 목록 한 줄(list.json에 들어간다)
    public sealed class CaptureItem
    {
        public string Id { get; set; }
        /// yyyy-MM-dd HH:mm:ss
        public string Time { get; set; }
        public int W { get; set; }
        public int H { get; set; }
        /// 찍은 곳에 있던 창 이름
        public string Title { get; set; }
        public string Mode { get; set; }
        /// 찍은 곳 "x,y,w,h"(실제 픽셀)
        public string Region { get; set; }
        public double Scale { get; set; }
        /// 그림 파일 크기(바이트). 쓰기 전에는 0.
        public long Bytes { get; set; }

        public DateTime Taken()
        {
            DateTime t;
            if (DateTime.TryParseExact(Time ?? "", "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) return t;
            return DateTime.MinValue;
        }
    }

    /// 최근 캡처를 파일로 남기는 곳: {Id}.png(원본) · {Id}.thumb.jpg(목록 그림) · list.json(목록, 최신이 앞)
    static class CaptureStore
    {
        public const int MaxItems = 100;
        /// 목록 전체가 이보다 커지면 오래된 것부터 지운다(4K 화면을 100장 찍어도 디스크를 많이 차지하지 않게)
        public const long MaxBytes = 600L * 1024 * 1024;
        public const int ThumbSide = 360;

        static readonly object gate = new object();
        static List<CaptureItem> items;
        /// 아직 파일로 쓰지 않은 그림(찍자마자 목록에서 열 수 있게)
        static readonly Dictionary<string, BitmapSource> pending = new Dictionary<string, BitmapSource>();
        static BlockingCollection<Action> queue;
        static Thread worker;
        /// 맡겼지만 아직 끝나지 않은 일
        static int busyCount;

        /// 목록이 바뀌었다(화면 스레드에서 부른다. 화면이 없으면 일꾼 스레드에서)
        public static event Action Changed;

        public static string Folder
        {
            get { return Path.Combine(AppInfo.CacheDir, "capture"); }
        }

        internal static string ImagePath(string id)
        {
            return Path.Combine(Folder, id + ".png");
        }

        /// 목록 그림으로 쓸 곳: 아주 긴 그림(스크롤 캡처)은 통째로 줄이면 가는 띠가 되므로 위쪽만(가로의 1.6배 높이까지) 쓴다
        internal static BitmapSource ThumbSource(BitmapSource img)
        {
            int w = img.PixelWidth, h = img.PixelHeight, keep = (int)Math.Max(1, w * 1.6);
            if (keep >= h) return img;
            var top = new CroppedBitmap(img, new Int32Rect(0, 0, w, keep));
            top.Freeze();
            return top;
        }

        internal static string ThumbPath(string id)
        {
            return Path.Combine(Folder, id + ".thumb.jpg");
        }

        /// 이름은 숫자와 '-'만(목록 파일을 누가 고쳐도 다른 폴더를 건드리지 않게)
        internal static bool SafeId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 40) return false;
            foreach (char c in id)
            {
                if (!(c >= '0' && c <= '9') && c != '-') return false;
            }
            return true;
        }

        public static List<CaptureItem> List()
        {
            lock (gate)
            {
                EnsureLoaded();
                return new List<CaptureItem>(items);
            }
        }

        public static int Count
        {
            get
            {
                lock (gate)
                {
                    EnsureLoaded();
                    return items.Count;
                }
            }
        }

        /// 찍은 그림을 목록 맨 앞에 넣는다. 파일 쓰기는 뒤에서 한다.
        public static void Add(CaptureResult r)
        {
            if (r == null || r.Image == null) return;
            var img = r.Image;
            if (!img.IsFrozen)
            {
                if (!img.CanFreeze) return;
                img.Freeze();
            }
            CaptureItem item;
            List<string> drop;
            lock (gate)
            {
                EnsureLoaded();
                item = new CaptureItem
                {
                    Id = NewId(r.Time),
                    Time = r.Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    W = img.PixelWidth,
                    H = img.PixelHeight,
                    Title = Clip(r.Title, 120),
                    Mode = r.Mode ?? "",
                    Region = CaptureUi.FormatBox(r.Region),
                    Scale = r.Scale > 0 ? r.Scale : 1
                };
                items.Insert(0, item);
                pending[item.Id] = img;
                drop = Prune();
            }
            Enqueue(delegate
            {
                if (!Write(item, img)) Raise();
                Delete(drop);
                SaveIndex();
            });
            Raise();
        }

        static string NewId(DateTime t)
        {
            string id = t.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
            string baseId = id;
            int n = 1;
            while (pending.ContainsKey(id) || items.Any(x => x.Id == id)) id = baseId + "-" + n++;
            return id;
        }

        static string Clip(string s, int max)
        {
            s = (s ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
            return s.Length > max ? s.Substring(0, max) : s;
        }

        /// 100장·600MB를 넘는 오래된 것을 목록에서 뺀다(파일은 일꾼이 지운다). gate 안에서 부른다.
        static List<string> Prune()
        {
            var drop = new List<string>();
            long total = items.Sum(x => Math.Max(0, x.Bytes));
            while (items.Count > MaxItems || (items.Count > 1 && total > MaxBytes))
            {
                var last = items[items.Count - 1];
                items.RemoveAt(items.Count - 1);
                pending.Remove(last.Id);
                total -= Math.Max(0, last.Bytes);
                drop.Add(last.Id);
            }
            return drop;
        }

        public static void Remove(ICollection<string> ids)
        {
            var drop = new List<string>();
            lock (gate)
            {
                EnsureLoaded();
                foreach (var id in ids)
                {
                    int i = items.FindIndex(x => x.Id == id);
                    if (i < 0) continue;
                    items.RemoveAt(i);
                    pending.Remove(id);
                    drop.Add(id);
                }
            }
            if (drop.Count == 0) return;
            Enqueue(delegate
            {
                Delete(drop);
                SaveIndex();
            });
            Raise();
        }

        public static void Clear()
        {
            Remove(List().Select(x => x.Id).ToList());
        }

        /// 원본 그림(없으면 null)
        public static BitmapSource Load(CaptureItem item)
        {
            if (item == null) return null;
            lock (gate)
            {
                BitmapSource p;
                if (pending.TryGetValue(item.Id, out p)) return p;
            }
            if (!SafeId(item.Id)) return null;
            return ReadImage(ImagePath(item.Id), 0);
        }

        /// 목록 그림(없으면 원본을 작게, 그것도 없으면 null)
        public static BitmapSource Thumb(CaptureItem item)
        {
            if (item == null) return null;
            lock (gate)
            {
                BitmapSource p;
                if (pending.TryGetValue(item.Id, out p)) return Imaging.Fit(ThumbSource(p), ThumbSide);
            }
            if (!SafeId(item.Id)) return null;
            string t = ThumbPath(item.Id);
            if (File.Exists(t)) return ReadImage(t, 0);
            string full = ImagePath(item.Id);
            return File.Exists(full) ? ReadImage(full, ThumbSide) : null;
        }

        /// 파일을 잡아 두지 않고 다 읽어 들인 그림
        static BitmapSource ReadImage(string path, int decodeWidth)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    var bi = new BitmapImage();
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                    if (decodeWidth > 0) bi.DecodePixelWidth = decodeWidth;
                    bi.StreamSource = fs;
                    bi.EndInit();
                    bi.Freeze();
                    return bi;
                }
            }
            catch (Exception ex)
            {
                Log.Write("캡처 목록 그림 읽기 실패: " + ex.GetType().Name);
                return null;
            }
        }

        /// 목록 한 줄을 결과 창에 담을 꼴로
        public static CaptureResult ToResult(CaptureItem item, BitmapSource img)
        {
            Box region;
            if (!CaptureUi.TryParseBox(item.Region, out region)) region = new Box(0, 0, img.PixelWidth, img.PixelHeight);
            DateTime t = item.Taken();
            return new CaptureResult
            {
                Image = img,
                Region = region,
                Title = item.Title ?? "",
                Time = t == DateTime.MinValue ? DateTime.Now : t,
                Mode = item.Mode ?? "",
                Scale = item.Scale > 0 ? item.Scale : 1
            };
        }

        /// 여러 장을 dir에 PNG로 저장한다(목록에 둔 파일을 그대로 복사한다). 저장한 장 수를 돌려준다.
        /// 오래된 것부터 저장해 파일 이름 순서가 찍은 순서와 같게 하고, 같은 이름이 있으면 번호를 붙인다(덮어쓰지 않는다).
        /// failed: 저장하지 못한 장 수. last: 마지막으로 저장한 파일.
        public static int SaveAll(IList<CaptureItem> list, string dir, out int failed, out string last)
        {
            return SaveAll(list, dir, out failed, out last, null);
        }

        /// saved: 저장한 파일들을 찍은 차례(오래된 것부터)로 받을 곳
        public static int SaveAll(IList<CaptureItem> list, string dir, out int failed, out string last, List<string> saved)
        {
            failed = 0;
            last = null;
            int ok = 0;
            // 방금 찍어 아직 쓰는 중인 그림을 기다린다
            WaitIdle(8000);
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var it = list[i];
                try
                {
                    DateTime t = it.Taken();
                    if (t == DateTime.MinValue) t = DateTime.Now;
                    string path = Util.UniquePath(Path.Combine(dir, CaptureUi.FileName(t, ".png")));
                    string from = SafeId(it.Id) ? ImagePath(it.Id) : null;
                    if (from != null && File.Exists(from)) File.Copy(from, path);
                    else
                    {
                        var img = Load(it);
                        if (img == null)
                        {
                            failed++;
                            continue;
                        }
                        File.WriteAllBytes(path, CaptureUi.Encode(img, "png"));
                    }
                    last = path;
                    if (saved != null) saved.Add(path);
                    ok++;
                }
                catch (Exception ex)
                {
                    Log.Write("캡처 여러 장 저장 실패: " + ex.GetType().Name);
                    failed++;
                }
            }
            return ok;
        }

        /// 맡긴 일이 다 끝날 때까지 기다린다(시험·끝낼 때). 다 끝났으면 true.
        public static bool WaitIdle(int ms)
        {
            DateTime until = DateTime.UtcNow.AddMilliseconds(ms);
            lock (gate)
            {
                while (busyCount > 0)
                {
                    int left = (int)(until - DateTime.UtcNow).TotalMilliseconds;
                    if (left <= 0) return false;
                    Monitor.Wait(gate, left);
                }
                return true;
            }
        }

        /// 프로그램을 끝낼 때: 쓰던 그림을 마저 쓴다(오래 걸리면 그만둔다)
        public static void Flush()
        {
            WaitIdle(4000);
        }

        /// 시험용: 폴더를 바꾼 뒤 목록을 다시 읽게 한다
        internal static void Reset()
        {
            WaitIdle(10000);
            lock (gate)
            {
                items = null;
                pending.Clear();
            }
        }

        // ── 뒤에서 하는 일 ──

        /// gate 안에서 부른다
        static void EnsureLoaded()
        {
            if (items != null) return;
            items = new List<CaptureItem>();
            bool read = false;
            try
            {
                string index = Path.Combine(Folder, "list.json");
                if (File.Exists(index))
                {
                    var list = new JavaScriptSerializer().Deserialize<List<CaptureItem>>(File.ReadAllText(index, Encoding.UTF8));
                    if (list != null)
                    {
                        read = true;
                        var seen = new HashSet<string>();
                        foreach (var it in list)
                        {
                            if (it == null || !SafeId(it.Id) || !seen.Add(it.Id)) continue;
                            if (!File.Exists(ImagePath(it.Id))) continue;
                            items.Add(it);
                            if (items.Count >= MaxItems) break;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Write("캡처 목록 읽기 실패: " + ex.GetType().Name);
            }
            if (!read)
            {
                // 목록 파일이 없거나 깨졌다(쓰는 도중 꺼짐 등): 남은 그림을 지우지 않고 목록을 다시 만든다
                items = Recover();
                if (items.Count > 0)
                {
                    Log.Write("캡처 목록을 그림 파일로 다시 만듦: " + items.Count + "장");
                    Enqueue(SaveIndex);
                }
            }
            // 목록에 없는 파일(꺼질 때 쓰다 만 것)은 일꾼이 치운다
            Enqueue(Tidy);
        }

        /// 이름에서 찍은 때(yyyyMMdd-HHmmss-fff)만
        static string StampOf(string id)
        {
            return id.Length > 19 ? id.Substring(0, 19) : id;
        }

        /// 같은 때에 찍은 것 중 몇째인지(이름 끝의 -1, -2 …. 없으면 0)
        static int NthOf(string id)
        {
            int n;
            return id.Length > 20 && int.TryParse(id.Substring(20), NumberStyles.None, CultureInfo.InvariantCulture, out n) ? n : 0;
        }

        /// 폴더에 남은 그림으로 만든 목록(최신이 앞). 이름이 찍은 때라서 차례와 때를 알 수 있다.
        static List<CaptureItem> Recover()
        {
            var list = new List<CaptureItem>();
            try
            {
                string dir = Folder;
                if (!Directory.Exists(dir)) return list;
                // 이름은 '찍은 때' 또는 '찍은 때-몇째'(같은 때에 여러 장): 때가 늦은 것, 같은 때면 뒤에 찍은 것이 앞
                var files = Directory.GetFiles(dir, "*.png")
                    .Where(f => SafeId(Path.GetFileNameWithoutExtension(f)))
                    .OrderByDescending(f => StampOf(Path.GetFileNameWithoutExtension(f)), StringComparer.Ordinal)
                    .ThenByDescending(f => NthOf(Path.GetFileNameWithoutExtension(f)))
                    .ToList();
                foreach (var f in files)
                {
                    string id = Path.GetFileNameWithoutExtension(f);
                    try
                    {
                        int w, h;
                        using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        {
                            var frame = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
                            w = frame.PixelWidth;
                            h = frame.PixelHeight;
                        }
                        DateTime t;
                        if (id.Length < 19 || !DateTime.TryParseExact(id.Substring(0, 19), "yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) t = File.GetLastWriteTime(f);
                        list.Add(new CaptureItem
                        {
                            Id = id,
                            Time = t.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                            W = w,
                            H = h,
                            Title = "",
                            Mode = "",
                            Region = "",
                            Scale = 1,
                            Bytes = new FileInfo(f).Length
                        });
                        if (list.Count >= MaxItems) break;
                    }
                    catch (Exception ex)
                    {
                        // 쓰다 만 그림은 건너뛴다(뒤에서 치운다)
                        Log.Write("캡처 그림 읽기 실패: " + ex.GetType().Name);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Write("캡처 목록 되살리기 실패: " + ex.GetType().Name);
            }
            return list;
        }

        static void Enqueue(Action job)
        {
            lock (gate)
            {
                if (queue == null)
                {
                    queue = new BlockingCollection<Action>();
                    worker = new Thread(Work) { IsBackground = true, Name = "캡처 목록" };
                    worker.SetApartmentState(ApartmentState.STA);
                    worker.Start();
                }
                busyCount++;
            }
            queue.Add(job);
        }

        static void Work()
        {
            foreach (var job in queue.GetConsumingEnumerable())
            {
                try
                {
                    job();
                }
                catch (Exception ex)
                {
                    Log.Write("캡처 목록 일 실패: " + ex.GetType().Name);
                }
                lock (gate)
                {
                    busyCount--;
                    Monitor.PulseAll(gate);
                }
            }
        }

        static bool Write(CaptureItem item, BitmapSource img)
        {
            lock (gate)
            {
                if (!items.Contains(item)) return true;
            }
            try
            {
                Directory.CreateDirectory(Folder);
                byte[] png = PhotoRender.Encode(img, "png", 0);
                File.WriteAllBytes(ImagePath(item.Id), png);
                File.WriteAllBytes(ThumbPath(item.Id), Imaging.Jpeg(Imaging.Fit(ThumbSource(img), ThumbSide), 85));
                lock (gate)
                {
                    item.Bytes = png.Length;
                    pending.Remove(item.Id);
                }
                return true;
            }
            catch (Exception ex)
            {
                Log.Write("캡처 목록 저장 실패: " + ex.GetType().Name);
                lock (gate)
                {
                    items.Remove(item);
                    pending.Remove(item.Id);
                }
                Delete(new List<string> { item.Id });
                return false;
            }
        }

        static void Delete(List<string> ids)
        {
            if (ids == null) return;
            foreach (var id in ids)
            {
                if (!SafeId(id)) continue;
                TryDelete(ImagePath(id));
                TryDelete(ThumbPath(id));
            }
        }

        static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception ex)
            {
                Log.Write("캡처 목록 파일 지우기 실패: " + ex.GetType().Name);
            }
        }

        static void SaveIndex()
        {
            List<CaptureItem> snap;
            lock (gate)
            {
                if (items == null) return;
                snap = new List<CaptureItem>(items);
            }
            try
            {
                Directory.CreateDirectory(Folder);
                string index = Path.Combine(Folder, "list.json");
                string tmp = index + ".tmp";
                File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(snap), new UTF8Encoding(false));
                // 한 번에 바꿔 쓴다(지우고 옮기는 사이에 꺼지면 목록 파일이 없어진다)
                if (File.Exists(index)) File.Replace(tmp, index, null);
                else File.Move(tmp, index);
            }
            catch (Exception ex)
            {
                Log.Write("캡처 목록 쓰기 실패: " + ex.GetType().Name);
            }
        }

        /// 목록에 없는 그림 파일을 지운다(하위 폴더는 건드리지 않는다)
        static void Tidy()
        {
            try
            {
                string dir = Folder;
                if (!Directory.Exists(dir)) return;
                HashSet<string> keep;
                lock (gate)
                {
                    keep = new HashSet<string>(items.Select(x => x.Id), StringComparer.OrdinalIgnoreCase);
                    foreach (var id in pending.Keys) keep.Add(id);
                }
                foreach (var f in Directory.GetFiles(dir))
                {
                    string name = Path.GetFileName(f);
                    if (name.Equals("list.json", StringComparison.OrdinalIgnoreCase)) continue;
                    string id = name.EndsWith(".thumb.jpg", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 10)
                        : name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 4) : null;
                    if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) id = "";
                    if (id == null || keep.Contains(id)) continue;
                    TryDelete(f);
                }
            }
            catch (Exception ex)
            {
                Log.Write("캡처 목록 치우기 실패: " + ex.GetType().Name);
            }
        }

        static void Raise()
        {
            var h = Changed;
            if (h == null) return;
            var app = Application.Current;
            if (app != null && !app.Dispatcher.CheckAccess()) app.Dispatcher.BeginInvoke(h);
            else h();
        }
    }

    /// 폴더 고르기: 윈도우의 새 파일 창(주소 줄·즐겨찾기가 있는 것). 안 되면 옛 폴더 창.
    static class FolderPicker
    {
        [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
        class FileOpenDialogCom
        {
        }

        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileDialog
        {
            [PreserveSig]
            int Show(IntPtr parent);
            void SetFileTypes(uint count, IntPtr specs);
            void SetFileTypeIndex(uint index);
            void GetFileTypeIndex(out uint index);
            void Advise(IntPtr sink, out uint cookie);
            void Unadvise(uint cookie);
            void SetOptions(uint options);
            void GetOptions(out uint options);
            void SetDefaultFolder(IShellItem item);
            void SetFolder(IShellItem item);
            void GetFolder(out IShellItem item);
            void GetCurrentSelection(out IShellItem item);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
            void GetResult(out IShellItem item);
            void AddPlace(IShellItem item, int where);
            void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string ext);
            void Close(int hr);
            void SetClientGuid(ref Guid guid);
            void ClearClientData();
            void SetFilter(IntPtr filter);
        }

        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(IntPtr bc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetParent(out IShellItem parent);
            void GetDisplayName(uint sigdn, [MarshalAs(UnmanagedType.LPWStr)] out string name);
            void GetAttributes(uint mask, out uint attribs);
            void Compare(IShellItem other, uint hint, out int order);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr bc, ref Guid riid, out IShellItem item);

        const uint FOS_PICKFOLDERS = 0x20, FOS_FORCEFILESYSTEM = 0x40, FOS_PATHMUSTEXIST = 0x800;
        const uint SIGDN_FILESYSPATH = 0x80058000;

        /// 고른 폴더(취소하면 null)
        public static string Pick(Window owner, string title, string start)
        {
            IntPtr hwnd = owner != null ? new WindowInteropHelper(owner).Handle : IntPtr.Zero;
            IFileDialog dlg = null;
            try
            {
                dlg = (IFileDialog)new FileOpenDialogCom();
            }
            catch (Exception ex)
            {
                Log.Write("새 폴더 창 열기 실패: " + ex.GetType().Name);
            }
            if (dlg == null) return PickOld(hwnd, title, start);
            try
            {
                uint opts;
                dlg.GetOptions(out opts);
                dlg.SetOptions(opts | FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST);
                if (!string.IsNullOrEmpty(title)) dlg.SetTitle(title);
                if (!string.IsNullOrEmpty(start) && Directory.Exists(start))
                {
                    try
                    {
                        Guid iid = typeof(IShellItem).GUID;
                        IShellItem folder;
                        SHCreateItemFromParsingName(start, IntPtr.Zero, ref iid, out folder);
                        if (folder != null) dlg.SetFolder(folder);
                    }
                    catch (Exception ex)
                    {
                        Log.Write("폴더 창 처음 폴더 정하기 실패: " + ex.GetType().Name);
                    }
                }
                int hr = dlg.Show(hwnd);
                if (hr != 0) return null;
                IShellItem item;
                dlg.GetResult(out item);
                string path;
                item.GetDisplayName(SIGDN_FILESYSPATH, out path);
                return string.IsNullOrEmpty(path) ? null : path;
            }
            catch (Exception ex)
            {
                Log.Write("새 폴더 창 실패: " + ex.GetType().Name);
                return PickOld(hwnd, title, start);
            }
            finally
            {
                try { Marshal.ReleaseComObject(dlg); }
                catch { }
            }
        }

        static string PickOld(IntPtr hwnd, string title, string start)
        {
            try
            {
                using (var d = new System.Windows.Forms.FolderBrowserDialog { Description = title ?? "", ShowNewFolderButton = true })
                {
                    if (!string.IsNullOrEmpty(start) && Directory.Exists(start)) d.SelectedPath = start;
                    var owner = hwnd != IntPtr.Zero ? new Win32Owner(hwnd) : null;
                    var r = owner != null ? d.ShowDialog(owner) : d.ShowDialog();
                    return r == System.Windows.Forms.DialogResult.OK && !string.IsNullOrEmpty(d.SelectedPath) ? d.SelectedPath : null;
                }
            }
            catch (Exception ex)
            {
                Log.Write("옛 폴더 창 실패: " + ex.GetType().Name);
                return null;
            }
        }

        sealed class Win32Owner : System.Windows.Forms.IWin32Window
        {
            readonly IntPtr handle;

            public Win32Owner(IntPtr h)
            {
                handle = h;
            }

            public IntPtr Handle
            {
                get { return handle; }
            }
        }
    }

    /// 캡처 목록 창: 최근 캡처를 그림 칸으로 보여 준다. 누르면 결과 창, 끌면 다른 프로그램으로, 오른쪽 단추로 더 보기.
    sealed class CaptureHistoryWindow : Window
    {
        static readonly Hue H = Theme.Indigo;
        static CaptureHistoryWindow current;
        const double TileW = 228, ThumbW = 208, ThumbH = 130;

        readonly Func<List<CaptureItem>> listOf;
        readonly Func<CaptureItem, BitmapSource> thumbOf;
        readonly bool live;
        readonly HashSet<string> chosen = new HashSet<string>();
        readonly Dictionary<string, BitmapSource> thumbs = new Dictionary<string, BitmapSource>();
        readonly Dictionary<string, Image> pictures = new Dictionary<string, Image>();
        readonly Dictionary<string, Border> faces = new Dictionary<string, Border>();
        readonly Dictionary<string, FrameworkElement> marks = new Dictionary<string, FrameworkElement>();
        List<CaptureItem> shown = new List<CaptureItem>();
        bool selecting;
        int thumbRound;

        StackPanel actions;
        TextBlock countText, hintText;
        ScrollViewer scroll;
        WrapPanel tiles;
        FrameworkElement empty;
        TextBlock emptyText;

        CaptureHistoryWindow(Func<List<CaptureItem>> listOf, Func<CaptureItem, BitmapSource> thumbOf)
        {
            live = listOf == null;
            this.listOf = listOf ?? new Func<List<CaptureItem>>(CaptureStore.List);
            this.thumbOf = thumbOf ?? new Func<CaptureItem, BitmapSource>(CaptureStore.Thumb);
            Title = "캡처 목록 · " + AppInfo.Name;
            Theme.Polish(this);
            try { Icon = App.WindowIcon; } catch { }
            Rect wa = SystemParameters.WorkArea;
            MinWidth = Math.Min(560, wa.Width);
            MinHeight = Math.Min(420, wa.Height);
            Width = Math.Max(MinWidth, Math.Min(wa.Width * 0.92, TileW * 4 + 16 * 3 + 80));
            Height = Math.Max(MinHeight, Math.Min(wa.Height * 0.9, 760));
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Content = BuildRoot();
            PreviewKeyDown += OnKey;
            if (live)
            {
                Action changed = OnStoreChanged;
                CaptureStore.Changed += changed;
                Closed += delegate
                {
                    CaptureStore.Changed -= changed;
                    if (current == this) current = null;
                };
            }
            Rebuild();
        }

        /// 열려 있으면 앞으로, 없으면 새로
        public static void Open()
        {
            if (current != null)
            {
                current.Reveal();
                return;
            }
            current = new CaptureHistoryWindow(null, null);
            current.Show();
            current.Activate();
        }

        void Reveal()
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            Topmost = true;
            Topmost = false;
        }

        /// 보기용(그림 확인): list · select · empty
        internal static Window Preview(string state)
        {
            var demo = new List<CaptureItem>();
            var pics = new Dictionary<string, BitmapSource>();
            if (state != "empty")
            {
                var desk = CaptureUi.DemoDesk();
                Box[] boxes =
                {
                    new Box(150, 120, 1000, 700), new Box(980, 420, 760, 520), new Box(0, 0, 1920, 1080),
                    new Box(150, 120, 1000, 52), new Box(990, 470, 740, 300), new Box(400, 300, 520, 360), new Box(150, 120, 600, 700)
                };
                string[] titles = { "가정통신문 초안 - 메모장", "학급 시간표", "", "가정통신문 초안 - 메모장", "학급 시간표", "가정통신문 초안 - 메모장", "가정통신문 초안 - 메모장" };
                var t0 = new DateTime(2026, 11, 30, 14, 5, 32);
                for (int i = 0; i < boxes.Length; i++)
                {
                    string id = "2026113" + i;
                    var when = i < 4 ? t0.AddMinutes(-i * 9) : t0.AddDays(-1).AddMinutes(-i * 23);
                    demo.Add(new CaptureItem { Id = id, Time = when.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), W = boxes[i].Width, H = boxes[i].Height, Title = titles[i], Mode = "smart", Scale = 1.5 });
                    pics[id] = Imaging.Fit(desk.Crop(boxes[i]), CaptureStore.ThumbSide);
                }
            }
            var w = new CaptureHistoryWindow(() => demo, it => pics[it.Id]);
            if (state == "select")
            {
                w.selecting = true;
                w.chosen.Add(demo[0].Id);
                w.chosen.Add(demo[2].Id);
                w.Rebuild();
            }
            return w;
        }

        // ── 틀 ──

        FrameworkElement BuildRoot()
        {
            var root = new Grid { Margin = new Thickness(24, 18, 12, 14) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var head = new DockPanel { Margin = new Thickness(0, 0, 12, 0) };
            actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(actions, Dock.Right);
            head.Children.Add(actions);
            head.Children.Add(Theme.DialogHead("캡처 목록", "최근 " + CaptureStore.MaxItems + "장까지 이 PC에만 남아요.", H, "book"));
            root.Children.Add(head);

            var bar = new DockPanel { Margin = new Thickness(2, 14, 12, 10) };
            var hint = Theme.MetaLabel("");
            hint.TextWrapping = TextWrapping.NoWrap;
            hint.TextTrimming = TextTrimming.CharacterEllipsis;
            hint.VerticalAlignment = VerticalAlignment.Center;
            hintText = hint;
            countText = Theme.Text("", 14, FontWeights.Bold, Theme.Ink2);
            countText.TextWrapping = TextWrapping.NoWrap;
            countText.VerticalAlignment = VerticalAlignment.Center;
            countText.Margin = new Thickness(0, 0, 16, 0);
            DockPanel.SetDock(countText, Dock.Left);
            bar.Children.Add(countText);
            bar.Children.Add(hint);
            Grid.SetRow(bar, 1);
            root.Children.Add(bar);

            tiles = new WrapPanel { Margin = new Thickness(0, 2, 0, 8) };
            scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = tiles,
                FocusVisualStyle = null
            };
            Grid.SetRow(scroll, 2);
            root.Children.Add(scroll);

            empty = BuildEmpty();
            Grid.SetRow(empty, 2);
            root.Children.Add(empty);
            return root;
        }

        FrameworkElement BuildEmpty()
        {
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 40), MaxWidth = 420 };
            var chip = Theme.GlyphChip("capture", H, 56);
            chip.HorizontalAlignment = HorizontalAlignment.Center;
            stack.Children.Add(chip);
            var title = Theme.Text("아직 찍은 캡처가 없어요", 17, FontWeights.Bold, Theme.Ink);
            title.TextAlignment = TextAlignment.Center;
            title.Margin = new Thickness(0, 14, 0, 6);
            stack.Children.Add(title);
            emptyText = Theme.MetaLabel("");
            emptyText.FontSize = 13.5;
            emptyText.TextAlignment = TextAlignment.Center;
            stack.Children.Add(emptyText);
            var settings = Theme.MakeButton("캡처 설정 열기", "Line");
            settings.HorizontalAlignment = HorizontalAlignment.Center;
            settings.Margin = new Thickness(0, 16, 0, 0);
            settings.Click += delegate { App.OpenSettings("capture"); };
            stack.Children.Add(settings);
            return stack;
        }

        void UpdateEmpty()
        {
            string key = CaptureUi.KeyOf("smart");
            string how = string.IsNullOrEmpty(key) ? "메뉴의 [화면 캡처·녹화]로 화면을 찍으면" : key + "를 누르거나 메뉴의 [화면 캡처·녹화]로 찍으면";
            if (live && !AppSettings.Current.CaptureHistory) emptyText.Text = Theme.Keep("캡처 목록 남기기가 꺼져 있어요. 설정에서 켜면 찍은 그림이 여기에 최근 " + CaptureStore.MaxItems + "장까지 남아요.");
            else emptyText.Text = Theme.Keep(how + " 여기에 최근 " + CaptureStore.MaxItems + "장까지 남아요.");
        }

        Button HeadButton(string text, string style, string glyph, Action click)
        {
            var b = Theme.MakeButton(text, style);
            if (glyph != null)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                var icon = Theme.Glyph(glyph, 17, Theme.Ink2, 2);
                icon.Margin = new Thickness(0, 0, 7, 0);
                icon.VerticalAlignment = VerticalAlignment.Center;
                var bind = new System.Windows.Data.Binding("Foreground") { Source = b };
                System.Windows.Data.BindingOperations.SetBinding(icon, System.Windows.Shapes.Shape.StrokeProperty, bind);
                row.Children.Add(icon);
                row.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
                b.Content = row;
            }
            b.Margin = new Thickness(8, 0, 0, 0);
            b.Click += delegate { click(); };
            return b;
        }

        void UpdateHead()
        {
            actions.Children.Clear();
            int n = shown.Count;
            if (selecting)
            {
                bool all = n > 0 && chosen.Count == n;
                actions.Children.Add(HeadButton(all ? "모두 풀기" : "모두 고르기", "Quiet", null, delegate { ChooseAll(!all); }));
                var del = HeadButton("지우기", "Quiet", "trash", delegate { DeleteChosen(); });
                del.IsEnabled = chosen.Count > 0;
                actions.Children.Add(del);
                actions.Children.Add(HeadButton("끝내기", "Quiet", null, delegate { SetSelecting(false); }));
                var send = HeadButton("바꿈 메뉴로", "Quiet", "export", delegate { SendMany(Chosen()); });
                send.ToolTip = "고른 캡처를 캡처 폴더에 그림 파일로 저장하고 바꿈 메뉴를 열어요. [PDF로]·[형식 바꾸기]에서 한 파일(PDF·PPT·워드)로 묶거나 [AI로] 보낼 수 있어요.";
                send.IsEnabled = chosen.Count > 0;
                actions.Children.Add(send);
                var save = HeadButton("저장", "Line", "save", delegate { SaveMany(Chosen()); });
                save.IsEnabled = chosen.Count > 0;
                actions.Children.Add(save);
                countText.Text = n + "장 중 " + chosen.Count + "장 골랐어요";
                hintText.Text = Theme.Keep("누르면 고르고, 다시 누르면 풀어요 · [바꿈 메뉴로]는 여러 장을 PDF·PPT·워드 한 파일로 · Ctrl+A 모두 고르기 · Delete 지우기 · Esc 끝내기");
            }
            else
            {
                var pick = HeadButton("선택", "Quiet", "check", delegate { SetSelecting(true); });
                pick.ToolTip = "여러 장을 골라 저장하거나 지워요 (Ctrl+누르기로도 골라요)";
                var clear = HeadButton("모두 삭제", "Quiet", "trash", DeleteAll);
                var save = HeadButton("모두 저장", "Line", "save", delegate { SaveMany(new List<CaptureItem>(shown)); });
                save.ToolTip = "고른 폴더에 PNG 파일로 모두 저장해요";
                pick.IsEnabled = clear.IsEnabled = save.IsEnabled = n > 0;
                actions.Children.Add(pick);
                actions.Children.Add(clear);
                actions.Children.Add(save);
                countText.Text = n > 0 ? n + "장" : "";
                // 빈 목록에는 누를 것이 없다(가운데 안내가 대신 말한다)
                hintText.Text = n > 0 ? Theme.Keep("누르면 결과 창에서 열려요 · 끌어서 다른 프로그램에 넣어요 · 오른쪽 단추로 더 보기") : "";
            }
        }

        // ── 칸 ──

        void OnStoreChanged()
        {
            Rebuild();
        }

        void Rebuild()
        {
            shown = listOf() ?? new List<CaptureItem>();
            var ids = new HashSet<string>(shown.Select(x => x.Id));
            chosen.RemoveWhere(id => !ids.Contains(id));
            foreach (var k in thumbs.Keys.Where(k => !ids.Contains(k)).ToList()) thumbs.Remove(k);
            pictures.Clear();
            faces.Clear();
            marks.Clear();
            tiles.Children.Clear();
            foreach (var it in shown) tiles.Children.Add(Tile(it));
            bool none = shown.Count == 0;
            if (none) selecting = false;
            empty.Visibility = none ? Visibility.Visible : Visibility.Collapsed;
            scroll.Visibility = none ? Visibility.Collapsed : Visibility.Visible;
            UpdateEmpty();
            UpdateHead();
            LoadThumbs();
        }

        FrameworkElement Tile(CaptureItem it)
        {
            var item = it;
            var pic = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(6) };
            RenderOptions.SetBitmapScalingMode(pic, BitmapScalingMode.HighQuality);
            BitmapSource known;
            if (thumbs.TryGetValue(it.Id, out known)) pic.Source = known;
            pictures[it.Id] = pic;
            var well = new Border
            {
                Width = ThumbW,
                Height = ThumbH,
                CornerRadius = new CornerRadius(10),
                Background = Theme.Frozen(Theme.Hex(0xF1EEE8)),
                Child = pic
            };
            var top = new Grid();
            top.Children.Add(well);
            var mark = ChooseMark(chosen.Contains(it.Id));
            mark.Visibility = selecting ? Visibility.Visible : Visibility.Collapsed;
            marks[it.Id] = mark;
            top.Children.Add(mark);

            var when = Theme.Text(WhenText(it.Taken()), 13.5, FontWeights.Bold, Theme.Ink);
            when.TextWrapping = TextWrapping.NoWrap;
            when.Margin = new Thickness(2, 8, 2, 0);
            var meta = Theme.MetaLabel(it.W + " × " + it.H + (string.IsNullOrEmpty(it.Title) ? "" : " · " + it.Title));
            meta.FontSize = 12.5;
            meta.TextWrapping = TextWrapping.NoWrap;
            meta.TextTrimming = TextTrimming.CharacterEllipsis;
            meta.Margin = new Thickness(2, 1, 2, 0);
            var stack = new StackPanel();
            stack.Children.Add(top);
            stack.Children.Add(when);
            stack.Children.Add(meta);

            var face = new Border
            {
                Width = TileW,
                Background = Theme.Sheet,
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(8, 8, 8, 10),
                BorderThickness = new Thickness(2),
                Margin = new Thickness(0, 0, 16, 16),
                Cursor = Cursors.Hand,
                Child = stack,
                ToolTip = it.W + " × " + it.H + (string.IsNullOrEmpty(it.Title) ? "" : " · " + it.Title)
            };
            faces[it.Id] = face;
            Restyle(it.Id);
            face.MouseEnter += delegate { Restyle(item.Id); };
            face.MouseLeave += delegate { Restyle(item.Id); };

            Point down = new Point();
            bool pressed = false;
            face.MouseLeftButtonDown += delegate (object sender, MouseButtonEventArgs e)
            {
                down = e.GetPosition(face);
                pressed = true;
                face.CaptureMouse();
                e.Handled = true;
            };
            face.MouseMove += delegate (object sender, MouseEventArgs e)
            {
                if (!pressed || e.LeftButton != MouseButtonState.Pressed) return;
                var p = e.GetPosition(face);
                if (Math.Abs(p.X - down.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(p.Y - down.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                pressed = false;
                face.ReleaseMouseCapture();
                DragOut(item, face);
            };
            face.MouseLeftButtonUp += delegate (object sender, MouseButtonEventArgs e)
            {
                if (!pressed) return;
                pressed = false;
                face.ReleaseMouseCapture();
                e.Handled = true;
                Clicked(item, (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0);
            };
            face.MouseRightButtonUp += delegate (object sender, MouseButtonEventArgs e)
            {
                e.Handled = true;
                ShowItemMenu(item, face);
            };
            return face;
        }

        /// 칸 하나를 눌렀다. multi: Ctrl·Shift를 누른 채(여러 장 고르기로 들어간다)
        void Clicked(CaptureItem item, bool multi)
        {
            if (selecting || multi)
            {
                if (!selecting) SetSelecting(true);
                Toggle(item.Id);
            }
            else OpenItem(item);
        }

        /// 고르기 동그라미(왼쪽 위)
        static FrameworkElement ChooseMark(bool on)
        {
            var g = new Grid { Width = 28, Height = 28, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8), IsHitTestVisible = false };
            g.Children.Add(new Ellipse { Fill = on ? H.VividBrush : Theme.Sheet, Stroke = on ? H.DeepBrush : Theme.Line2, StrokeThickness = 2 });
            if (on)
            {
                var check = Theme.Glyph("check", 16, Theme.Ink, 2.4);
                check.HorizontalAlignment = HorizontalAlignment.Center;
                check.VerticalAlignment = VerticalAlignment.Center;
                g.Children.Add(check);
            }
            return g;
        }

        void Restyle(string id)
        {
            Border face;
            if (!faces.TryGetValue(id, out face)) return;
            bool on = chosen.Contains(id);
            face.BorderBrush = on ? H.DeepBrush : face.IsMouseOver ? Theme.Line2 : Theme.Frozen(Theme.Hex(0xEFEAE2));
        }

        static string WhenText(DateTime t)
        {
            if (t == DateTime.MinValue) return "때 모름";
            var ko = CultureInfo.GetCultureInfo("ko-KR");
            if (t.Date == DateTime.Today) return "오늘 " + t.ToString("tt h:mm", ko);
            if (t.Date == DateTime.Today.AddDays(-1)) return "어제 " + t.ToString("tt h:mm", ko);
            if (t.Year == DateTime.Today.Year) return t.ToString("M월 d일 tt h:mm", ko);
            return t.ToString("yyyy년 M월 d일", ko);
        }

        /// 목록 그림은 창이 먼저 그려진 뒤 하나씩 읽는다(100장이어도 창이 바로 뜨게)
        void LoadThumbs()
        {
            int round = ++thumbRound;
            var todo = new Queue<CaptureItem>(shown.Where(x => !thumbs.ContainsKey(x.Id)));
            Action next = null;
            next = delegate
            {
                if (round != thumbRound || todo.Count == 0) return;
                var it = todo.Dequeue();
                BitmapSource b = null;
                try { b = thumbOf(it); }
                catch (Exception ex) { Log.Write("캡처 목록 그림 실패: " + ex.GetType().Name); }
                if (b != null)
                {
                    thumbs[it.Id] = b;
                    Image pic;
                    if (pictures.TryGetValue(it.Id, out pic)) pic.Source = b;
                }
                Dispatcher.BeginInvoke(next, DispatcherPriority.Background);
            };
            Dispatcher.BeginInvoke(next, DispatcherPriority.Background);
        }

        // ── 고르기 ──

        void SetSelecting(bool on)
        {
            if (selecting == on) return;
            selecting = on;
            if (!on) chosen.Clear();
            foreach (var it in shown) Remark(it.Id);
            UpdateHead();
        }

        void Toggle(string id)
        {
            if (!chosen.Remove(id)) chosen.Add(id);
            Remark(id);
            UpdateHead();
        }

        void ChooseAll(bool on)
        {
            chosen.Clear();
            if (on)
            {
                foreach (var it in shown) chosen.Add(it.Id);
            }
            foreach (var it in shown) Remark(it.Id);
            UpdateHead();
        }

        /// 고르기 동그라미와 테두리를 지금 상태로
        void Remark(string id)
        {
            FrameworkElement old;
            Border face;
            if (!marks.TryGetValue(id, out old) || !faces.TryGetValue(id, out face)) return;
            var top = old.Parent as Grid;
            if (top == null) return;
            int at = top.Children.IndexOf(old);
            var mark = ChooseMark(chosen.Contains(id));
            mark.Visibility = selecting ? Visibility.Visible : Visibility.Collapsed;
            top.Children.RemoveAt(at);
            top.Children.Insert(at, mark);
            marks[id] = mark;
            Restyle(id);
        }

        List<CaptureItem> Chosen()
        {
            return shown.Where(x => chosen.Contains(x.Id)).ToList();
        }

        // ── 한 장 ──

        BitmapSource Picture(CaptureItem it)
        {
            if (!live)
            {
                BitmapSource b;
                return thumbs.TryGetValue(it.Id, out b) ? b : null;
            }
            var img = CaptureStore.Load(it);
            if (img == null) App.Notify("캡처 목록", "이 캡처 파일을 찾지 못했어요. 목록에서 지울게요.", true);
            if (img == null) CaptureStore.Remove(new[] { it.Id });
            return img;
        }

        void OpenItem(CaptureItem it)
        {
            var img = Picture(it);
            if (img == null) return;
            CaptureEditor.Open(CaptureStore.ToResult(it, img), null, false);
        }

        void ShowItemMenu(CaptureItem it, FrameworkElement at)
        {
            var items = new List<CapMenuItem>
            {
                new CapMenuItem { Text = "결과 창에서 열기", Glyph = "capture", Run = delegate { OpenItem(it); } },
                new CapMenuItem { Text = "복사", Glyph = "copy", Run = delegate
                {
                    var img = Picture(it);
                    if (img != null && !CaptureUi.Copy(img)) App.Notify("캡처 목록", "다른 프로그램이 클립보드를 쓰고 있어서 복사하지 못했어요. 잠시 뒤 다시 해 주세요.", true);
                } },
                new CapMenuItem { Text = "화면에 고정", Glyph = "pin", Run = delegate
                {
                    var img = Picture(it);
                    if (img != null) CapturePin.Show(img, CaptureStore.ToResult(it, img).Time, it.Title);
                } },
                new CapMenuItem { Text = "다른 이름으로 저장", Glyph = "save", Run = delegate { SaveOne(it); } },
                new CapMenuItem { Text = "바꿈 메뉴로 보내기", Glyph = "export", Run = delegate { SendMany(selecting && chosen.Contains(it.Id) ? Chosen() : new List<CaptureItem> { it }); } },
                null,
                new CapMenuItem { Text = selecting && chosen.Contains(it.Id) ? "고르기 풀기" : "고르기", Glyph = "check", Run = delegate
                {
                    if (!selecting) SetSelecting(true);
                    Toggle(it.Id);
                } },
                new CapMenuItem { Text = "목록에서 지우기", Glyph = "trash", Run = delegate { CaptureStore.Remove(new[] { it.Id }); } }
            };
            CapMenu.Show(at, items, true);
        }

        void SaveOne(CaptureItem it)
        {
            var img = Picture(it);
            if (img == null) return;
            DateTime t = it.Taken();
            if (t == DateTime.MinValue) t = DateTime.Now;
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "캡처 저장",
                Filter = "PNG 그림 (*.png)|*.png|JPG 그림 (*.jpg)|*.jpg",
                FilterIndex = AppSettings.Current.CaptureFormat == "jpg" ? 2 : 1,
                FileName = Path.GetFileNameWithoutExtension(CaptureUi.FileName(t, ".png")),
                AddExtension = true,
                DefaultExt = AppSettings.Current.CaptureFormat == "jpg" ? ".jpg" : ".png",
                OverwritePrompt = true
            };
            try { dlg.InitialDirectory = CaptureUi.Folder(); }
            catch (Exception ex) { Log.Write("캡처 폴더 만들기 실패: " + ex.GetType().Name); }
            if (dlg.ShowDialog(this) != true) return;
            string path = dlg.FileName;
            string ext = Path.GetExtension(path).ToLowerInvariant();
            string fmt = ext == ".jpg" || ext == ".jpeg" ? "jpg" : ext == ".png" ? "png" : dlg.FilterIndex == 2 ? "jpg" : "png";
            if (ext != ".jpg" && ext != ".jpeg" && ext != ".png") path += "." + fmt;
            try
            {
                string src = live ? CaptureStore.ImagePath(it.Id) : null;
                if (fmt == "png" && src != null && File.Exists(src)) File.Copy(src, path, true);
                else File.WriteAllBytes(path, CaptureUi.Encode(img, fmt));
                string saved = path;
                Toast.ShowOffer("캡처를 저장했어요", Path.GetFileName(saved), "폴더 열기", delegate { Util.Reveal(saved); });
            }
            catch (Exception ex)
            {
                Log.Write("캡처 목록 저장 실패: " + ex.GetType().Name);
                App.Notify("캡처 목록", "저장하지 못했어요. 다른 폴더를 골라 주세요.", true);
            }
        }

        /// 여러 장을 고른 폴더에 PNG로(목록에 있는 파일을 그대로 복사한다)
        void SaveMany(List<CaptureItem> list)
        {
            // 보기용 창(예시 그림)에는 저장할 파일이 없다
            if (list.Count == 0 || !live) return;
            string start = null;
            try { start = CaptureUi.Folder(); }
            catch (Exception ex) { Log.Write("캡처 폴더 만들기 실패: " + ex.GetType().Name); }
            string dir = FolderPicker.Pick(this, list.Count + "장을 저장할 폴더 고르기", start);
            if (dir == null) return;
            int ok = 0, fail = 0;
            string last = null;
            Mouse.OverrideCursor = Cursors.Wait;
            try
            {
                ok = CaptureStore.SaveAll(list, dir, out fail, out last);
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }
            if (ok > 0)
            {
                string reveal = last;
                Toast.ShowOffer(ok + "장을 저장했어요", Path.GetFileName(dir) + (fail > 0 ? " · " + fail + "장은 저장하지 못했어요." : ""), "폴더 열기", delegate { Util.Reveal(reveal); });
            }
            else App.Notify("캡처 목록", "저장하지 못했어요. 다른 폴더를 골라 주세요.", true);
            if (selecting && ok > 0) SetSelecting(false);
        }

        /// 고른 캡처를 캡처 폴더에 그림 파일로 저장하고(찍은 차례대로) 그 파일들로 바꿈 메뉴를 연다.
        /// 여러 장을 PDF·PPT·워드 한 파일로 묶는 일, AI로 보내는 일은 메뉴가 늘 하던 대로 한다(AI로 보내기 전 확인 창도 그대로).
        internal void SendMany(List<CaptureItem> list)
        {
            // 보기용 창(예시 그림)에는 보낼 파일이 없다
            if (list.Count == 0 || !live) return;
            string dir;
            try
            {
                dir = CaptureUi.Folder();
            }
            catch (Exception ex)
            {
                Log.Write("캡처 폴더 만들기 실패: " + ex.GetType().Name);
                App.Notify("캡처 목록", "캡처 폴더에 저장하지 못했어요. 설정에서 저장 폴더를 확인해 주세요.", true);
                return;
            }
            var saved = new List<string>();
            int fail = 0;
            string last = null;
            Mouse.OverrideCursor = Cursors.Wait;
            try
            {
                CaptureStore.SaveAll(list, dir, out fail, out last, saved);
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }
            if (saved.Count == 0)
            {
                App.Notify("캡처 목록", "캡처 폴더에 저장하지 못했어요. 설정에서 저장 폴더를 확인해 주세요.", true);
                return;
            }
            if (fail > 0) App.Notify("캡처 목록", fail + "장은 파일을 찾지 못해 빼고 보냈어요.", true);
            if (selecting) SetSelecting(false);
            CaptureUi.SendToMenu(saved);
        }

        void DeleteChosen()
        {
            var list = Chosen();
            if (list.Count == 0) return;
            int a = Dialog.Ask(this, H, "trash", list.Count + "장을 목록에서 지울까요?", "지우면 되돌릴 수 없어요. 따로 저장한 파일은 그대로 남아요.", null, "취소", "지우기");
            if (a != 1) return;
            CaptureStore.Remove(list.Select(x => x.Id).ToList());
            SetSelecting(false);
        }

        void DeleteAll()
        {
            int n = shown.Count;
            if (n == 0) return;
            int a = Dialog.Ask(this, H, "trash", "캡처 목록을 모두 지울까요?", "목록의 " + n + "장이 이 PC에서 지워지고 되돌릴 수 없어요. 따로 저장한 파일은 그대로 남아요.", null, "취소", "모두 지우기");
            if (a != 1) return;
            if (live) CaptureStore.Clear();
        }

        void DragOut(CaptureItem it, DependencyObject from)
        {
            string path;
            try
            {
                DateTime t = it.Taken();
                if (t == DateTime.MinValue) t = DateTime.Now;
                string src = live ? CaptureStore.ImagePath(it.Id) : null;
                if (src != null && File.Exists(src))
                {
                    path = CaptureUi.DragPath(t);
                    File.Copy(src, path);
                }
                else
                {
                    var img = Picture(it);
                    if (img == null) return;
                    path = CaptureUi.DragFile(img, t);
                }
            }
            catch (Exception ex)
            {
                Log.Write("캡처 목록 끌기 파일 실패: " + ex.GetType().Name);
                return;
            }
            var data = new DataObject();
            data.SetFileDropList(new StringCollection { path });
            try
            {
                DragDrop.DoDragDrop(from, data, DragDropEffects.Copy);
            }
            catch (Exception ex)
            {
                Log.Write("캡처 목록 끌기 실패: " + ex.GetType().Name);
            }
        }

        // ── 키 ──

        void OnKey(object sender, KeyEventArgs e)
        {
            if (HandleKey(e.Key, Keyboard.Modifiers)) e.Handled = true;
        }

        /// 키 하나를 처리한다(자동 시험도 이 길로 누른다). 처리했으면 true.
        internal bool HandleKey(Key key, ModifierKeys mods)
        {
            if (key == Key.Escape)
            {
                if (selecting) SetSelecting(false);
                else Close();
                return true;
            }
            if (key == Key.A && mods == ModifierKeys.Control && shown.Count > 0)
            {
                if (!selecting) SetSelecting(true);
                ChooseAll(true);
                return true;
            }
            if (key == Key.Delete && selecting && chosen.Count > 0)
            {
                DeleteChosen();
                return true;
            }
            return false;
        }

        // ── 시험용 ──

        /// 화면에 띄우지 않은, 진짜 목록을 보는 창
        internal static CaptureHistoryWindow LiveForTest()
        {
            return new CaptureHistoryWindow(null, null);
        }

        internal int ShownCountForTest
        {
            get { return shown.Count; }
        }

        internal bool SelectingForTest
        {
            get { return selecting; }
        }

        internal List<string> ChosenForTest()
        {
            return shown.Where(x => chosen.Contains(x.Id)).Select(x => x.Id).ToList();
        }

        internal string CountTextForTest
        {
            get { return countText.Text; }
        }

        /// 머리의 단추들(왼쪽부터). 지금 모드(보통·고르기)에 보이는 것만.
        internal List<Button> HeadButtonsForTest()
        {
            return actions.Children.OfType<Button>().ToList();
        }

        /// Ctrl을 누른 채 칸을 눌렀다
        internal void CtrlClickForTest(string id)
        {
            var it = shown.FirstOrDefault(x => x.Id == id);
            if (it != null) Clicked(it, true);
        }
    }
}
