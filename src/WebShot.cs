// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 창 없는 브라우저: 이 PC에 깔려 있는 브라우저(Edge → Chrome → 웨일)를 창 없이 켜서 HTML을 화면 그대로 그림·PDF로 만든다.
// 브라우저를 받거나 새로 만들지 않는다. 깔려 있는 것을 그대로 쓴다(한글·오피스를 불러 쓰는 것과 같다).
// 말은 이름 없는 파이프(바꿈과 그 브라우저 둘만 아는 통로)로 주고받는다. 네트워크 포트를 열지 않는다.
// 선생님이 쓰는 브라우저 프로필(로그인·쿠키·방문 기록)은 건드리지 않는다. 그때그때 빈 프로필로 켜고, 끝나면 지운다.
// 근거: Chrome DevTools Protocol(chromedevtools.github.io/devtools-protocol)의 Target·Page·Emulation·Input·Runtime,
//       Chromium의 --remote-debugging-pipe · --remote-debugging-io-pipes(윈도우에서 파이프 손잡이를 넘기는 방법).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace Bakkum
{
    /// 창 없는 브라우저 하나. 작업(Job) 동안 한 번 켜서 여러 파일에 쓰고, 작업이 끝나면 닫는다(job.Use).
    public sealed class WebShot : IDisposable
    {
        /// 시험용: null이 아니면 이 목록의 브라우저만 쓴다(빈 목록이면 브라우저가 없는 PC처럼 군다).
        internal static List<string> BrowserOverride;

        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        sealed class Waiter
        {
            public readonly ManualResetEvent Done = new ManualResetEvent(false);
            public string Raw;
        }

        readonly Process proc;
        readonly AnonymousPipeServerStream send, recv;
        readonly Thread reader;
        readonly object sendGate = new object();
        readonly Dictionary<int, Waiter> pending = new Dictionary<int, Waiter>();
        readonly ManualResetEvent budgetDone = new ManualResetEvent(false);
        readonly ManualResetEvent loadDone = new ManualResetEvent(false);
        readonly string profile;
        int nextId;
        string session;
        volatile bool closed, crashed;
        bool disposed;
        /// 받는 중인 것이 끝나지 않아 '시간 빨리 감기'가 멈춘 적이 있다. 그 뒤로는 받는 것을 기다리지 않는다.
        bool stuckNet;
        int failedStyle, failedScript, failedOther;

        /// 쪽에 먼저 심는 도우미 스크립트를 넣었는지(HtmlPage가 쓴다)
        internal bool Prepared;

        /// 그만두라고 했는지(작업의 [취소]). 기다리는 동안 틈틈이 보고, 그렇다면 OperationCanceledException으로 나간다.
        internal Func<bool> Cancelled;

        /// ms 동안 기다린다. 됐으면 true, 시간이 다 됐으면 false. 기다리는 중에 취소되면 바로 나간다.
        bool Wait(WaitHandle h, int ms)
        {
            var until = DateTime.UtcNow.AddMilliseconds(ms);
            while (true)
            {
                int left = (int)Math.Min(200, (until - DateTime.UtcNow).TotalMilliseconds);
                if (h.WaitOne(Math.Max(0, left))) return true;
                var c = Cancelled;
                if (c != null && c()) throw new OperationCanceledException();
                if (DateTime.UtcNow >= until) return false;
            }
        }

        /// 받는 것이 끝나지 않아 기다리기를 그만둔 적이 있는지(느린 서버·끊긴 인터넷)
        public bool Stuck
        {
            get { return stuckNet; }
        }

        /// 켠 브라우저의 이름(Edge · Chrome · 웨일)
        public string Name { get; private set; }

        /// 화면 모양을 정하는 파일(스타일·스크립트) 가운데 가져오지 못한 것의 수
        public int FailedLooks
        {
            get { return failedStyle + failedScript; }
        }

        public int FailedOther
        {
            get { return failedOther; }
        }

        public bool Alive
        {
            get { return !closed && !crashed; }
        }

        // ── 깔린 브라우저 찾기 ──

        static string AppPath(string exe)
        {
            foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                try
                {
                    using (var k = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + exe))
                    {
                        string v = k == null ? null : k.GetValue(null) as string;
                        if (!string.IsNullOrEmpty(v))
                        {
                            v = v.Trim().Trim('"');
                            if (File.Exists(v)) return v;
                        }
                    }
                }
                catch { }
            }
            return null;
        }

        static void AddBrowser(List<string> list, string exe, params string[] tails)
        {
            string found = AppPath(exe);
            if (found == null)
            {
                var roots = new[]
                {
                    Environment.GetEnvironmentVariable("ProgramFiles(x86)"), Environment.GetEnvironmentVariable("ProgramW6432"),
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
                };
                foreach (string root in roots)
                {
                    if (string.IsNullOrEmpty(root)) continue;
                    foreach (string tail in tails)
                    {
                        string p = Path.Combine(root, tail);
                        if (found == null && File.Exists(p)) found = p;
                    }
                }
            }
            if (found != null && !list.Any(x => string.Equals(x, found, StringComparison.OrdinalIgnoreCase))) list.Add(found);
        }

        /// 이 PC에서 쓸 수 있는 브라우저(쓰는 차례대로). Edge는 윈도우 10·11에 늘 있다.
        public static List<string> Installed()
        {
            if (BrowserOverride != null) return BrowserOverride.Where(File.Exists).ToList();
            var list = new List<string>();
            AddBrowser(list, "msedge.exe", @"Microsoft\Edge\Application\msedge.exe");
            AddBrowser(list, "chrome.exe", @"Google\Chrome\Application\chrome.exe");
            AddBrowser(list, "whale.exe", @"Naver\Naver Whale\Application\whale.exe");
            return list;
        }

        public static bool Available
        {
            get { return Installed().Count > 0; }
        }

        static string NameOf(string exe)
        {
            switch (Path.GetFileName(exe).ToLowerInvariant())
            {
                case "msedge.exe": return "Edge";
                case "chrome.exe": return "Chrome";
                case "whale.exe": return "웨일";
            }
            return Path.GetFileNameWithoutExtension(exe);
        }

        public const string MissingMessage = "HTML을 화면 그대로 바꾸려면 Edge나 Chrome 같은 브라우저가 있어야 해요. 이 PC에서 브라우저를 켜지 못했어요.";

        /// 깔린 브라우저를 차례로 켜 본다. 하나도 못 켜면 알기 쉬운 말로 알린다.
        public static WebShot Open(Job job)
        {
            var list = Installed();
            // 브라우저가 스스로 업데이트하는 중이거나 PC가 바쁠 때는 한 번 켜지지 않기도 한다(2026-12-05 이 PC의 Edge).
            // 깔린 브라우저를 모두 켜 보고도 안 되면 잠깐 쉬었다가 한 번 더 돌아본다.
            for (int round = 0; round < 2; round++)
            {
                if (round > 0)
                {
                    if (list.Count == 0) break;
                    for (int i = 0; i < 12; i++)
                    {
                        if (job != null) job.Check();
                        Thread.Sleep(100);
                    }
                }
                foreach (string exe in list)
                {
                    if (job != null) job.Check();
                    WebShot w = null;
                    try
                    {
                        w = new WebShot(exe);
                        if (job != null) w.Cancelled = () => job.Cancelled;
                        w.Attach();
                        if (round > 0) Log.Write("브라우저를 다시 켜서 됨(" + NameOf(exe) + ")");
                        return w;
                    }
                    catch (OperationCanceledException)
                    {
                        if (w != null) w.Dispose();
                        throw;
                    }
                    catch (Exception ex)
                    {
                        // 학교에서 관리하는 PC는 창 없는 방식이나 개발자 도구를 막아 둔 곳이 있다. 다음 브라우저로 넘어간다.
                        // 까닭(closed·crashed·시킨 일 이름)도 적는다. 파일 이름이나 주소는 들어 있지 않다.
                        Log.Write("브라우저 켜기 실패(" + NameOf(exe) + "): " + ex.GetType().Name + (ex is WebShotException || ex is TimeoutException ? " " + ex.Message : ""));
                        if (w != null) w.Dispose();
                    }
                }
            }
            throw new UserFacingException(MissingMessage);
        }

        static string CacheRoot
        {
            get { return Path.Combine(AppInfo.CacheDir, "web"); }
        }

        /// 지난번에 지우지 못한 빈 프로필(꺼질 때 남은 것)을 치운다. 한 시간이 지난 것만(다른 창의 바꿈이 쓰는 것은 두게).
        static void Sweep()
        {
            try
            {
                if (!Directory.Exists(CacheRoot)) return;
                foreach (string d in Directory.GetDirectories(CacheRoot, "p-*"))
                {
                    try
                    {
                        if (DateTime.UtcNow - Directory.GetLastWriteTimeUtc(d) > TimeSpan.FromHours(1)) Directory.Delete(d, true);
                    }
                    catch { }
                }
            }
            catch { }
        }

        WebShot(string exe)
        {
            Name = NameOf(exe);
            Sweep();
            profile = Path.Combine(CacheRoot, "p-" + Guid.NewGuid().ToString("N").Substring(0, 12));
            Directory.CreateDirectory(profile);
            send = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
            recv = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
            try
            {
                // --headless=new: 창을 띄우지 않는다. --remote-debugging-pipe: 포트 대신 넘겨준 파이프로만 말한다.
                // --user-data-dir: 선생님의 프로필이 아니라 방금 만든 빈 폴더를 쓴다. 확장 프로그램·동기화·자동 업데이트·소리는 끈다.
                string args = "--headless=new --remote-debugging-pipe --remote-debugging-io-pipes=" + send.GetClientHandleAsString() + "," + recv.GetClientHandleAsString()
                    + " --user-data-dir=" + Util.QuoteArg(profile)
                    + " --no-first-run --no-default-browser-check --disable-extensions --disable-component-update --disable-background-networking --disable-sync --disable-default-apps"
                    + " --mute-audio --hide-scrollbars --disable-gpu --force-color-profile=srgb --disable-logging --log-level=3 --window-size=1920,1080 about:blank";
                var psi = new ProcessStartInfo(exe, args)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true,
                    WorkingDirectory = Path.GetDirectoryName(exe)
                };
                proc = Process.Start(psi);
                // 브라우저가 적는 기록은 읽어서 버린다(쌓이면 브라우저가 멈춘다).
                proc.ErrorDataReceived += delegate { };
                proc.OutputDataReceived += delegate { };
                proc.BeginErrorReadLine();
                proc.BeginOutputReadLine();
            }
            finally
            {
                // 넘겨준 손잡이의 이쪽 사본을 닫아야 브라우저가 꺼졌을 때 읽기가 끝난다.
                try { send.DisposeLocalCopyOfClientHandle(); } catch { }
                try { recv.DisposeLocalCopyOfClientHandle(); } catch { }
            }
            reader = new Thread(ReadLoop) { IsBackground = true, Name = "webshot" };
            reader.Start();
        }

        void Attach()
        {
            // 답이 없으면(정책으로 막혔거나 바로 꺼졌으면) 오래 기다리지 않고 다음 브라우저로 넘어간다.
            Raw("Browser.getVersion", null, false, 20000);
            var made = Json.Parse(Raw("Target.createTarget", "{\"url\":\"about:blank\"}", false, 15000));
            string target = Json.S(Json.D(made, "result"), "targetId");
            if (string.IsNullOrEmpty(target)) throw new InvalidOperationException("no target");
            var at = Json.Parse(Raw("Target.attachToTarget", "{\"targetId\":" + Json.Str(target) + ",\"flatten\":true}", false, 15000));
            session = Json.S(Json.D(at, "result"), "sessionId");
            if (string.IsNullOrEmpty(session)) throw new InvalidOperationException("no session");
            Call("Page.enable", null);
            Call("Runtime.enable", null);
            Call("Network.enable", null);
            // 파일을 내려받게 하는 쪽은 받지 않는다.
            try { Raw("Browser.setDownloadBehavior", "{\"behavior\":\"deny\"}", false, 5000); } catch (Exception ex) { Log.Write("내려받기 막기 실패: " + ex.GetType().Name); }
        }

        // ── 말 주고받기 ──

        void ReadLoop()
        {
            var buf = new byte[1 << 16];
            var acc = new MemoryStream();
            try
            {
                while (true)
                {
                    int n = recv.Read(buf, 0, buf.Length);
                    if (n <= 0) break;
                    int start = 0;
                    for (int i = 0; i < n; i++)
                    {
                        if (buf[i] != 0) continue;
                        acc.Write(buf, start, i - start);
                        start = i + 1;
                        string msg = Utf8.GetString(acc.GetBuffer(), 0, (int)acc.Length);
                        acc.SetLength(0);
                        // 한 번에 아주 큰 답(화면 그림)을 받은 뒤에는 잡아 둔 칸을 돌려준다.
                        if (acc.Capacity > (8 << 20)) acc.Capacity = 0;
                        try { Dispatch(msg); }
                        catch (Exception ex) { Log.Write("브라우저 말 읽기 실패: " + ex.GetType().Name); }
                    }
                    if (start < n) acc.Write(buf, start, n - start);
                }
            }
            catch (Exception ex)
            {
                if (!disposed) Log.Write("브라우저 통로 끊김: " + ex.GetType().Name);
            }
            finally
            {
                closed = true;
                lock (pending)
                {
                    foreach (var w in pending.Values) w.Done.Set();
                    pending.Clear();
                }
                budgetDone.Set();
                loadDone.Set();
            }
        }

        void Dispatch(string msg)
        {
            const string idHead = "{\"id\":";
            if (msg.StartsWith(idHead, StringComparison.Ordinal))
            {
                int i = idHead.Length, id = 0;
                while (i < msg.Length && msg[i] >= '0' && msg[i] <= '9') id = id * 10 + (msg[i++] - '0');
                Waiter w;
                lock (pending)
                {
                    if (!pending.TryGetValue(id, out w)) return;
                    pending.Remove(id);
                }
                w.Raw = msg;
                w.Done.Set();
                return;
            }
            const string methodHead = "{\"method\":\"";
            if (!msg.StartsWith(methodHead, StringComparison.Ordinal)) return;
            int end = msg.IndexOf('"', methodHead.Length);
            if (end < 0) return;
            switch (msg.Substring(methodHead.Length, end - methodHead.Length))
            {
                case "Emulation.virtualTimeBudgetExpired":
                    budgetDone.Set();
                    break;
                case "Page.loadEventFired":
                    loadDone.Set();
                    break;
                case "Page.javascriptDialogOpening":
                    // 알림 창(alert·confirm)이 뜨면 그 쪽이 멈춘다. 확인을 눌러 넘긴다.
                    Post("Page.handleJavaScriptDialog", "{\"accept\":true}");
                    break;
                case "Inspector.targetCrashed":
                    crashed = true;
                    lock (pending)
                    {
                        foreach (var w in pending.Values) w.Done.Set();
                        pending.Clear();
                    }
                    budgetDone.Set();
                    loadDone.Set();
                    break;
                case "Network.loadingFailed":
                    {
                        var p = Json.D(Json.Parse(msg), "params");
                        if (p == null || Json.B(p, "canceled")) break;
                        string type = Json.S(p, "type");
                        if (type == "Stylesheet") Interlocked.Increment(ref failedStyle);
                        else if (type == "Script") Interlocked.Increment(ref failedScript);
                        else if (type != "Ping" && type != "Other" && type != "Prefetch") Interlocked.Increment(ref failedOther);
                        break;
                    }
            }
        }

        string Build(int id, string method, string prms, bool onPage)
        {
            var sb = new StringBuilder(64 + (prms == null ? 0 : prms.Length));
            sb.Append("{\"id\":").Append(id).Append(",\"method\":\"").Append(method).Append('"');
            if (prms != null) sb.Append(",\"params\":").Append(prms);
            if (onPage && session != null) sb.Append(",\"sessionId\":\"").Append(session).Append('"');
            sb.Append('}');
            return sb.ToString();
        }

        void Write(string text)
        {
            byte[] bytes = Utf8.GetBytes(text);
            lock (sendGate)
            {
                send.Write(bytes, 0, bytes.Length);
                send.WriteByte(0);
                send.Flush();
            }
        }

        /// 답을 기다리지 않고 보낸다(읽는 쪽 스레드에서 쓴다).
        void Post(string method, string prms)
        {
            try
            {
                int id;
                lock (pending) id = ++nextId;
                Write(Build(id, method, prms, true));
            }
            catch (Exception ex)
            {
                Log.Write("브라우저에 보내기 실패: " + ex.GetType().Name);
            }
        }

        /// 한 가지를 시키고 답(JSON 글 그대로)을 받는다. 브라우저가 실패를 알리면 WebShotException.
        string Raw(string method, string prms, bool onPage, int timeoutMs)
        {
            if (!Alive) throw new WebShotException(crashed ? "crashed" : "closed");
            var w = new Waiter();
            int id;
            lock (pending)
            {
                id = ++nextId;
                pending[id] = w;
            }
            try
            {
                Write(Build(id, method, prms, onPage));
            }
            catch (IOException)
            {
                lock (pending) pending.Remove(id);
                throw new WebShotException("closed");
            }
            catch (ObjectDisposedException)
            {
                lock (pending) pending.Remove(id);
                throw new WebShotException("closed");
            }
            bool answered;
            try { answered = Wait(w.Done, timeoutMs); }
            catch (OperationCanceledException)
            {
                lock (pending) pending.Remove(id);
                throw;
            }
            if (!answered)
            {
                lock (pending) pending.Remove(id);
                throw new TimeoutException(method);
            }
            string raw = w.Raw;
            if (raw == null) throw new WebShotException(crashed ? "crashed" : "closed");
            int at = raw.IndexOf(',');
            if (at > 0 && string.CompareOrdinal(raw, at + 1, "\"error\"", 0, 7) == 0)
            {
                string m = null;
                try { m = Json.S(Json.D(Json.Parse(raw), "error"), "message"); }
                catch (Exception ex) { Log.Write("브라우저 실패 답 읽기 실패: " + ex.GetType().Name); }
                throw new WebShotException(method + ": " + (m ?? "error"));
            }
            return raw;
        }

        /// 그 쪽(탭)에 시키고 result를 받는다.
        public Dictionary<string, object> Call(string method, string prms)
        {
            return Call(method, prms, 15000);
        }

        public Dictionary<string, object> Call(string method, string prms, int timeoutMs)
        {
            return Json.D(Json.Parse(Raw(method, prms, true, timeoutMs)), "result") ?? new Dictionary<string, object>();
        }

        // ── 쪽 다루기 ──

        public void SetViewport(int width, int height, double scale)
        {
            Call("Emulation.setDeviceMetricsOverride", "{\"width\":" + width + ",\"height\":" + height + ",\"deviceScaleFactor\":" + scale.ToString("0.###", CultureInfo.InvariantCulture) + ",\"mobile\":false}");
        }

        /// 쪽이 뜨기 전에 먼저 돌릴 스크립트(그 뒤로 여는 모든 쪽에 든다)
        public void AddStartScript(string source)
        {
            Call("Page.addScriptToEvaluateOnNewDocument", "{\"source\":" + Json.Str(source) + "}");
        }

        /// 주소를 연다. 시간은 멈춰 둔 채로 열고, 받을 것을 다 받은 뒤 virtualMs만큼만 흘린다(처음 등장 모션이 그만큼 나아간다).
        /// 열지 못하면 UserFacingException.
        public void Navigate(string url, int virtualMs, int realMs)
        {
            failedStyle = failedScript = failedOther = 0;
            stuckNet = false;
            Call("Emulation.setVirtualTimePolicy", "{\"policy\":\"pause\"}");
            loadDone.Reset();
            var r = Call("Page.navigate", "{\"url\":" + Json.Str(url) + "}", 30000);
            string err = Json.S(r, "errorText");
            if (!string.IsNullOrEmpty(err))
            {
                Log.Write("쪽 열기 실패: " + err);
                throw new UserFacingException("이 HTML 파일을 열지 못했어요.");
            }
            Advance(virtualMs, realMs);
            // 받을 것이 끝나지 않아 멈췄더라도 쪽 자체는 떴는지 본다.
            if (!loadDone.WaitOne(0))
            {
                var until = DateTime.UtcNow.AddMilliseconds(Math.Max(2000, realMs / 3));
                while (!loadDone.WaitOne(0) && DateTime.UtcNow < until && Alive) Advance(300, 2000);
            }
            if (!Alive) throw new UserFacingException("브라우저가 이 HTML을 여는 중에 멈췄어요.");
        }

        /// 시간을 virtualMs만큼 빨리 감는다(타이머·모션이 그만큼 나아간다). 진짜 시간으로 realMs 안에 끝나지 않으면 멈추고 false.
        public bool Advance(int virtualMs, int realMs)
        {
            budgetDone.Reset();
            string policy = stuckNet ? "advance" : "pauseIfNetworkFetchesPending";
            Call("Emulation.setVirtualTimePolicy", "{\"policy\":\"" + policy + "\",\"budget\":" + virtualMs + "}");
            bool ok = Wait(budgetDone, realMs);
            if (!Alive) throw new WebShotException(crashed ? "crashed" : "closed");
            if (!ok)
            {
                // 끝나지 않는 받기(느린 서버·끊긴 인터넷)나 아주 무거운 쪽. 시간을 세워 두고, 다음부터는 받기를 기다리지 않는다.
                stuckNet = true;
                try { Call("Emulation.setVirtualTimePolicy", "{\"policy\":\"pause\"}", 5000); }
                catch (TimeoutException) { }
            }
            return ok;
        }

        /// 그 쪽에서 자바스크립트를 돌리고 값을 글로 받는다(값이 글이 아니면 글로 바꾼다. 없으면 null).
        public string Eval(string expression, int timeoutMs)
        {
            var r = Call("Runtime.evaluate", "{\"expression\":" + Json.Str(expression) + ",\"returnByValue\":true,\"awaitPromise\":true}", timeoutMs);
            var ex = Json.D(r, "exceptionDetails");
            if (ex != null)
            {
                // 기록에 파일 경로가 남지 않게 첫 줄의 실패 이름까지만 쓴다(뒤에는 쪽 주소가 붙는다).
                string what = Json.S(Json.D(ex, "exception"), "description") ?? Json.S(ex, "text") ?? "error";
                int cut = what.IndexOfAny(new[] { '\n', ':' });
                throw new WebShotException("js: " + (cut > 0 ? what.Substring(0, cut) : what));
            }
            object v = Json.Get(Json.D(r, "result"), "value");
            if (v == null) return null;
            var s = v as string;
            return s ?? Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        public string Eval(string expression)
        {
            return Eval(expression, 15000);
        }

        /// 키 하나를 눌렀다 뗀다(진짜 키 입력처럼 그 쪽에 간다).
        public void Key(string key, string code, int vk, string text)
        {
            string head = "\"key\":" + Json.Str(key) + ",\"code\":" + Json.Str(code) + ",\"windowsVirtualKeyCode\":" + vk + ",\"nativeVirtualKeyCode\":" + vk;
            if (text != null) Call("Input.dispatchKeyEvent", "{\"type\":\"keyDown\"," + head + ",\"text\":" + Json.Str(text) + "}");
            else Call("Input.dispatchKeyEvent", "{\"type\":\"rawKeyDown\"," + head + "}");
            Call("Input.dispatchKeyEvent", "{\"type\":\"keyUp\"," + head + "}");
        }

        /// 한 곳을 마우스로 누른다.
        public void Click(double x, double y)
        {
            string at = "\"x\":" + x.ToString("0.#", CultureInfo.InvariantCulture) + ",\"y\":" + y.ToString("0.#", CultureInfo.InvariantCulture) + ",\"button\":\"left\",\"clickCount\":1";
            Call("Input.dispatchMouseEvent", "{\"type\":\"mousePressed\"," + at + "}");
            Call("Input.dispatchMouseEvent", "{\"type\":\"mouseReleased\"," + at + "}");
        }

        static byte[] DataOf(string raw)
        {
            const string head = "\"data\":\"";
            int a = raw.IndexOf(head, StringComparison.Ordinal);
            if (a < 0) throw new WebShotException("no data");
            a += head.Length;
            int b = raw.IndexOf('"', a);
            if (b < 0) throw new WebShotException("no data");
            return Convert.FromBase64String(raw.Substring(a, b - a));
        }

        /// 지금 보이는 화면을 PNG로. fast면 덜 눌러서 빨리 만든다(크기는 커진다. 나중에 다시 누른다).
        public byte[] Screenshot(bool fast)
        {
            return DataOf(Raw("Page.captureScreenshot", "{\"format\":\"png\",\"optimizeForSpeed\":" + (fast ? "true" : "false") + "}", true, 60000));
        }

        /// 화면의 한 곳만 PNG로(화면 점 단위).
        public byte[] Screenshot(double x, double y, double w, double h, bool fast)
        {
            Func<double, string> n = v => v.ToString("0.###", CultureInfo.InvariantCulture);
            return DataOf(Raw("Page.captureScreenshot", "{\"format\":\"png\",\"optimizeForSpeed\":" + (fast ? "true" : "false") + ",\"clip\":{\"x\":" + n(x) + ",\"y\":" + n(y) + ",\"width\":" + n(w) + ",\"height\":" + n(h) + ",\"scale\":1}}", true, 60000));
        }

        /// 화면용 모양(screen)으로 볼지 인쇄용 모양(print)으로 볼지. 빈 글이면 브라우저가 정한 대로(인쇄할 때는 인쇄용).
        public void SetMedia(string media)
        {
            Call("Emulation.setEmulatedMedia", "{\"media\":" + Json.Str(media ?? "") + "}");
        }

        /// 지금 쪽을 인쇄하듯 PDF로(글자는 글자로 남는다). 크기와 여백은 인치, scale은 쪽에 그릴 배율(0.1~2).
        /// 머리글·바닥글(파일 주소·날짜)은 넣지 않고, 바탕색·바탕 그림은 넣는다.
        public byte[] PrintPdf(double paperW, double paperH, double top, double bottom, double left, double right, double scale, bool cssPageSize)
        {
            Func<double, string> n = v => v.ToString("0.####", CultureInfo.InvariantCulture);
            string prms = "{\"printBackground\":true,\"displayHeaderFooter\":false,\"paperWidth\":" + n(paperW) + ",\"paperHeight\":" + n(paperH)
                + ",\"marginTop\":" + n(top) + ",\"marginBottom\":" + n(bottom) + ",\"marginLeft\":" + n(left) + ",\"marginRight\":" + n(right)
                + ",\"scale\":" + n(Math.Max(0.1, Math.Min(2, scale))) + ",\"preferCSSPageSize\":" + (cssPageSize ? "true" : "false") + "}";
            return DataOf(Raw("Page.printToPDF", prms, true, 180000));
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                if (!closed) Post("Browser.close", null);
            }
            catch { }
            // 닫으라는 말을 듣고 스스로 꺼지기를 잠깐 기다린다. 통로를 닫아도 꺼진다. 그래도 남으면 아랫 프로세스까지 끝낸다.
            bool gone = false;
            try { gone = proc == null || proc.WaitForExit(2500); } catch { }
            long t1 = clock.ElapsedMilliseconds;
            bool first = gone;
            try { send.Dispose(); } catch { }
            try
            {
                if (!gone) gone = proc.WaitForExit(1500);
                if (!gone) Util.KillTree(proc.Id);
            }
            catch { }
            try { recv.Dispose(); } catch { }
            try
            {
                if (proc != null)
                {
                    proc.WaitForExit(2000);
                    proc.Dispose();
                }
            }
            catch { }
            long t2 = clock.ElapsedMilliseconds;
            // 브라우저의 아랫 프로세스가 파일을 놓을 때까지 잠깐 걸린다. 못 지운 것은 다음에 켤 때 치운다(Sweep).
            for (int i = 0; i < 25; i++)
            {
                try
                {
                    if (!Directory.Exists(profile)) break;
                    Directory.Delete(profile, true);
                    break;
                }
                catch
                {
                    Thread.Sleep(150);
                }
            }
            StatClose = "닫기 " + t1 + "ms(" + (first ? "스스로 꺼짐" : "안 꺼짐") + ") · 끝내기 " + (t2 - t1) + "ms · 프로필 지우기 " + (clock.ElapsedMilliseconds - t2) + "ms";
        }

        /// 마지막으로 브라우저를 닫는 데 걸린 시간(시험에서 본다)
        internal static string StatClose = "";
    }

    /// 브라우저가 알린 실패(쪽이 죽었다, 시킨 일을 못 했다). 사용자에게 보일 말은 부르는 쪽이 정한다.
    public sealed class WebShotException : Exception
    {
        public WebShotException(string message) : base(message) { }
    }
}
