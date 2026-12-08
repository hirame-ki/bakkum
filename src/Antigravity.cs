// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// Antigravity 연결: 선생님이 직접 깔고 구글 계정으로 로그인한 공식 Antigravity CLI(agy)를 불러 Gemini에게 묻는다.
// 바꿈은 구글 로그인 정보(토큰)를 보지도, 꺼내 쓰지도, 저장하지도 않는다. 로그인은 agy가 여는 구글 화면에서 한다.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Bakkum
{
    // ── Antigravity CLI ──
    // 근거(2026-12-09 읽음): 구글 Antigravity 문서
    //   antigravity.google/docs/cli/acp · /docs/ide/extensions/acp(ACP 서버 'agy acp', 인증, 플래그)
    //   antigravity.google/terms · /docs/faq(고치지 않은 Antigravity를 지원되는 길 — ACP로 감싸기, 다른 실행 환경에서 부르기 — 로 돌리는 것은 허용.
    //   공식 프로그램 밖에서 로그인 토큰을 직접 쓰는 것, 단순 모델 대리 통로로 쓰는 것은 금지)
    //   그리고 Agent Client Protocol 1판(agentclientprotocol.com): 한 줄에 JSON-RPC 하나를 표준 입출력으로 주고받는다.
    //  - 'agy acp --sandbox --disable-telemetry'를 빈 임시 폴더에서 켠다(샌드박스를 못 쓰는 PC라 시작하지 못하면 --sandbox 없이 한 번 더).
    //  - initialize → session/new → session/prompt(쪽 그림 + 글) 한 번. 답 글은 session/update 알림(agent_message_chunk)으로 온다.
    //  - 도구는 쓰지 못하게 한다: 파일·터미널 능력을 주지 않고, MCP 서버를 주지 않고, 권한 질문(session/request_permission)에는 거절로 답하고,
    //    도구를 쓰려는 조짐(tool_call 알림·권한 질문·그 밖의 요청)이 보이면 그 자리에서 끈다. 바꿈은 글을 받아 올 뿐이다.
    //  - 사용자의 설정 파일(~/.gemini/antigravity-cli/settings.json)은 읽지도 고치지도 않는다. 세션이 'default'가 아닌 실행 모드로 열리면 default로 바꿔 달라고 한다.
    //  - 키로 돌지 않게 한다: 자식 프로세스에서 GEMINI_API_KEY 같은 변수를 뺀다(선생님 모르게 키 요금이 나가지 않게).
    //  - 로그인이 없으면 요청이 -32000(Authentication required)으로 실패한다. 로그인 창은 'agy acp --login'.
    //  - 요금제는 session/new 답의 _meta.antigravity.tier.id로 본다(문서에는 없고 실제 답에서 본 모양: 개인 요금제는 'g1-…').
    //    이 값이 없으면 개인 요금제인지 알 수 없으니 선생님이 '그래도 쓰기'를 켜야 보낸다.
    public static class Antigravity
    {
        public class StatusInfo
        {
            public bool Found;      // 이 PC에 Antigravity CLI가 있다
            public bool LoggedIn;   // 로그인돼 있다
            public bool Personal;   // 개인 구글 계정 요금제(무료·Plus·Pro·Ultra)로 확인됐다
            public string Plan;     // 요금제 이름(알 때만)
            public string Problem;  // 상태를 읽지 못했으면 그 까닭(쉬운 말)
        }

        /// 구글의 설치 안내(CLI 탭). 설치 명령은 구글이 바꿀 수 있어 바꿈 안에 적어 두지 않는다.
        public const string InstallPage = "https://antigravity.google/docs/getting-started/?tab=cli";

        const int AuthRequired = -32000;
        const string Outdated = "이 PC의 Antigravity CLI가 오래된 버전이에요. PowerShell에서 agy update 를 실행한 뒤 다시 해 주세요.";
        static readonly Regex OldVersion = new Regex(@"unknown (?:option|command|argument|flag)|unrecognized|flag provided but not defined", RegexOptions.IgnoreCase);
        static readonly Regex NoSandbox = new Regex(@"sandbox", RegexOptions.IgnoreCase);
        static readonly Regex SignedOut = new Regex(@"authentication required|not (?:signed|logged) in|sign in again|unauthenticated|\b401\b", RegexOptions.IgnoreCase);
        static readonly Regex Blocked = new Regex(@"TOS_VIOLATION|PERMISSION_DENIED|\b403\b|suspended|not eligible|ineligible|disabled for this account", RegexOptions.IgnoreCase);
        static readonly Regex TooLong = new Regex(@"too long|too large|context (?:window|limit|length)|token limit|exceeds the maximum", RegexOptions.IgnoreCase);
        static readonly Regex LimitHit = new Regex(@"quota|rate.?limit|resource.?exhausted|usage limit|limit reached|\b429\b", RegexOptions.IgnoreCase);
        static readonly Regex Busy = new Regex(@"overloaded|unavailable|\b50[023]\b|server error", RegexOptions.IgnoreCase);
        // 로그인 계정 대신 키·클라우드 프로젝트로 돌게 만드는 변수들(Antigravity 인증 문서)
        static readonly string[] Stripped =
        {
            "GEMINI_API_KEY", "GOOGLE_API_KEY", "GOOGLE_GEMINI_BASE_URL", "AGY_ADC_AUTH",
            "GOOGLE_CLOUD_PROJECT", "GOOGLE_CLOUD_QUOTA_PROJECT", "GOOGLE_CLOUD_LOCATION", "GOOGLE_GENAI_USE_VERTEXAI",
        };

        static string testExe;
        static readonly object statusGate = new object();
        static volatile StatusInfo lastStatus;
        static DateTime lastStatusAt;

        /// 자체 시험: 가짜 agy(tools\mock_agy.py를 부르는 .cmd)를 쓴다. null이면 원래대로.
        public static void UseTestExe(string path)
        {
            testExe = path;
            Forget();
        }

        /// 공식 설치 위치(%LOCALAPPDATA%\agy\bin\agy.exe) → PATH(이 프로그램·사용자·컴퓨터) 순서로 찾는다. 없으면 null.
        public static string FindExe()
        {
            if (testExe != null) return File.Exists(testExe) ? testExe : null;
            var places = new List<string>();
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(local)) places.Add(Path.Combine(local, "agy", "bin", "agy.exe"));
            foreach (string dir in ClaudeCode.PathDirs())
            {
                places.Add(Path.Combine(dir, "agy.exe"));
                places.Add(Path.Combine(dir, "agy.cmd"));
            }
            foreach (string place in places)
            {
                try { if (File.Exists(place)) return place; }
                catch { }
            }
            return null;
        }

        /// 로그인 상태(5분 동안 기억한다). 설정 창의 [다시 확인]은 Forget() 뒤에 다시 부른다.
        public static StatusInfo Status()
        {
            lock (statusGate)
            {
                var known = lastStatus;
                if (known != null && DateTime.UtcNow - lastStatusAt < TimeSpan.FromMinutes(5)) return known;
                var st = ReadStatus();
                lastStatusAt = DateTime.UtcNow;
                lastStatus = st;
                return st;
            }
        }

        public static void Forget()
        {
            lastStatus = null;
        }

        /// 세션을 하나 열어 보고 닫는다(묻지 않으니 사용량은 들지 않는다).
        static StatusInfo ReadStatus()
        {
            var st = new StatusInfo();
            string exe = FindExe();
            if (exe == null) return st;
            st.Found = true;
            string work = NewWorkDir();
            Opened o = null;
            try
            {
                o = Open(exe, work, null, TimeSpan.FromSeconds(60));
                st.LoggedIn = true;
                st.Plan = PlanOf(o.Tier);
                st.Personal = st.Plan != null;
            }
            catch (Trouble t)
            {
                if (t.Kind == "signedout") return st;
                Log.Write("Antigravity 상태를 읽지 못함: " + t.Kind + " · " + ClaudeCode.Clip(t.Detail, 160));
                if (t.Kind == "old") st.Problem = Outdated;
                else if (t.Kind == "blocked") st.Problem = "Google이 이 계정의 Antigravity 사용을 막아 두었어요. Antigravity 화면에서 계정 상태를 확인해 주세요.";
                else if (t.Kind == "timeout") st.Problem = "Antigravity CLI가 답하지 않아요. 잠시 뒤 [다시 확인]을 눌러 주세요.";
                else st.Problem = "Antigravity CLI의 로그인 상태를 읽지 못했어요. [다시 확인]을 눌러 보세요.";
            }
            catch (Exception ex)
            {
                Log.Write("Antigravity 상태 확인 실행 실패: " + ex.GetType().Name);
                st.Problem = "Antigravity CLI를 실행하지 못했어요. [다시 확인]을 눌러 보세요.";
            }
            finally
            {
                if (o != null) o.Session.Dispose();
                Util.TryDeleteDir(work);
            }
            return st;
        }

        /// 개인 요금제 표시('g1-…')에서 이름을 읽는다. 모르는 모양이면 null(개인 요금제로 보지 않는다).
        internal static string PlanOf(string tier)
        {
            if (string.IsNullOrEmpty(tier) || !tier.StartsWith("g1-", StringComparison.OrdinalIgnoreCase) || tier.Length > 40) return null;
            string t = tier.ToLowerInvariant();
            if (t.Contains("ultra")) return "Google AI Ultra";
            if (t.Contains("pro")) return "Google AI Pro";
            if (t.Contains("plus")) return "Google AI Plus";
            if (t.Contains("free")) return "무료";
            return "개인";
        }

        /// 로그인은 Antigravity CLI 자체 화면에서 한다: 'agy acp --login'(구글 로그인 뒤 끝남)을 새 명령 창으로 연다.
        public static bool OpenLogin()
        {
            string exe = FindExe();
            if (exe == null) return false;
            try
            {
                var psi = ClaudeCode.Launch(exe, "acp --login");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = false;
                psi.WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                using (Process.Start(psi)) { }
                Forget();
                return true;
            }
            catch (Exception ex)
            {
                Log.Write("Antigravity 로그인 창 열기 실패: " + ex.GetType().Name);
                return false;
            }
        }

        /// 쪽 그림(JPEG)과 질문을 보내고 답 글을 받는다. limit 안에 끝나지 않거나 작업을 취소하면 끈다.
        public static string Run(string system, string prompt, IList<byte[]> jpegs, TimeSpan limit, Job job)
        {
            job.Check();
            string exe = FindExe();
            if (exe == null) throw new UserFacingException("이 PC에서 Antigravity CLI를 찾지 못했어요. 설정 → AI 연결을 확인해 주세요.");
            string work = NewWorkDir();
            Opened o = null;
            Reply reply = null;
            string stopped = null;
            var began = DateTime.UtcNow;
            try
            {
                job.Report("Antigravity 준비 중", -1);
                try { o = Open(exe, work, job, limit); }
                catch (Trouble t) { throw Explain(t, limit); }
                var s = o.Session;
                if (jpegs.Count > 0 && !o.Images)
                    throw new UserFacingException("이 PC의 Antigravity CLI는 그림을 받지 못해요. PowerShell에서 agy update 를 실행한 뒤 다시 해 주세요.");
                reply = s.Ask("session/prompt", PromptParams(o.SessionId, system, prompt, jpegs));
                var left = limit - (DateTime.UtcNow - began);
                stopped = s.Wait(reply, left > TimeSpan.Zero ? left : TimeSpan.Zero, job, true);
                if (stopped == "cancel") s.Tell("session/cancel", "{\"sessionId\":" + Json.Str(o.SessionId) + "}");
                return Outcome(s, reply, stopped, limit, job);
            }
            finally
            {
                if (o != null) o.Session.Dispose();
                Util.TryDeleteDir(work);
            }
        }

        static string Outcome(Session s, Reply reply, string stopped, TimeSpan limit, Job job)
        {
            if (s.Unsafe != null)
            {
                Log.Write("Antigravity CLI를 멈춤: " + s.Unsafe);
                throw new UserFacingException("Gemini가 이 프로그램이 허락하지 않은 일(도구 쓰기)을 하려 해서 바로 멈췄어요. 다시 해도 같으면 다른 AI 연결을 써 주세요.");
            }
            job.Check();
            if (stopped == "timeout") throw Explain(new Trouble("timeout", null), limit);
            string text = s.Text;
            if (stopped == null && reply.Error == null)
            {
                string why = Json.S(reply.Result, "stopReason") ?? "";
                if (why == "refusal") throw new UserFacingException("Gemini가 이 내용에는 답하지 않겠다고 했어요. 문서 내용을 확인하거나 다른 AI 연결을 써 주세요.");
                if (why == "end_turn" || why == "max_tokens")
                {
                    if (string.IsNullOrWhiteSpace(text)) throw new UserFacingException("Gemini가 빈 답을 보냈어요. 다시 해 보세요.");
                    return why == "max_tokens" ? text.TrimEnd() + "\n\n(답이 길어서 여기서 끊겼어요)" : text;
                }
                Log.Write("Antigravity CLI가 끝난 까닭: " + ClaudeCode.Clip(why, 60));
                throw new UserFacingException("Antigravity CLI가 답을 주지 못하고 끝났어요. 잠시 뒤 다시 해 보세요.");
            }
            string said = (reply.Error != null ? Json.S(reply.Error, "message") + " " + ErrorData(reply.Error) : "") + "\n" + s.Errors;
            int code = reply.Error != null ? Json.I(reply.Error, "code") : 0;
            throw Explain(new Trouble(Sort(code, said, stopped == "exit" ? "exit" : "error"), said), limit);
        }

        static string ErrorData(Dictionary<string, object> error)
        {
            object data = Json.Get(error, "data");
            if (data is string) return (string)data;
            var d = Json.Obj(data);
            return d == null ? "" : (Json.S(d, "message") ?? Json.S(d, "details") ?? "");
        }

        /// 실패 글에서 까닭을 가린다. '너무 김'은 한도보다 먼저 본다.
        static string Sort(int code, string said, string otherwise)
        {
            if (code == AuthRequired || SignedOut.IsMatch(said)) return "signedout";
            if (Blocked.IsMatch(said)) return "blocked";
            if (TooLong.IsMatch(said)) return "toolong";
            if (LimitHit.IsMatch(said)) return "limit";
            if (Busy.IsMatch(said)) return "busy";
            if (OldVersion.IsMatch(said)) return "old";
            return otherwise;
        }

        static UserFacingException Explain(Trouble t, TimeSpan limit)
        {
            switch (t.Kind)
            {
                case "old": return new UserFacingException(Outdated);
                case "signedout":
                    Forget();
                    return new UserFacingException("Antigravity 로그인이 필요해요. 설정 → AI 연결에서 [로그인 창 열기]를 눌러 구글 계정으로 로그인해 주세요.");
                case "blocked":
                    Forget();
                    return new UserFacingException("Google이 이 계정의 Antigravity 사용을 막아 두었어요. Antigravity 화면에서 계정 상태를 확인하고, 그동안은 다른 AI 연결을 써 주세요.");
                case "toolong": return new UserFacingException("문서가 Gemini가 한 번에 읽을 수 있는 양보다 길어요. 쪽 수를 줄이거나 파일을 나눠서 해 주세요.");
                case "limit": return new UserFacingException("Antigravity 사용 한도에 닿았어요. 한도가 다시 채워진 뒤 해 주세요(남은 양은 Antigravity 설정에서 볼 수 있어요).");
                case "busy": return new UserFacingException("지금 Google 쪽이 붐벼요. 잠시 뒤 다시 해 보세요.");
                case "unsafe":
                    return new UserFacingException("Gemini가 이 프로그램이 허락하지 않은 일(도구 쓰기)을 하려 해서 바로 멈췄어요. 다시 해도 같으면 다른 AI 연결을 써 주세요.");
                case "start": return new UserFacingException("Antigravity CLI를 실행하지 못했어요. 설정 → AI 연결에서 [다시 확인]을 눌러 보세요.");
                case "timeout":
                    return new UserFacingException("Gemini가 " + (int)Math.Ceiling(limit.TotalMinutes) + "분 안에 답을 끝내지 못해 멈췄어요. 쪽 수를 줄이거나 잠시 뒤 다시 해 보세요.");
            }
            Log.Write("Antigravity CLI 실패: " + t.Kind + " · " + ClaudeCode.Clip(t.Detail, 200));
            return new UserFacingException("Antigravity CLI가 답을 주지 못하고 끝났어요. 잠시 뒤 다시 해 보세요.");
        }

        static string NewWorkDir()
        {
            string work = Path.Combine(Path.GetTempPath(), "bakkum-agy-" + Guid.NewGuid().ToString("N").Substring(0, 12));
            Directory.CreateDirectory(work);
            return work;
        }

        /// session/prompt의 params: 쪽 그림들 다음에 안내 글과 질문. JSON은 ASCII로만 쓴다(Json.Str이 한글을 \uXXXX로 바꾼다).
        static string PromptParams(string sessionId, string system, string prompt, IList<byte[]> jpegs)
        {
            var sb = new StringBuilder("{\"sessionId\":").Append(Json.Str(sessionId)).Append(",\"prompt\":[");
            foreach (byte[] jpg in jpegs)
            {
                sb.Append("{\"type\":\"image\",\"mimeType\":\"image/jpeg\",\"data\":\"");
                sb.Append(Convert.ToBase64String(jpg));
                sb.Append("\"},");
            }
            string text = string.IsNullOrEmpty(system) ? prompt : system + "\n\n" + prompt;
            sb.Append("{\"type\":\"text\",\"text\":").Append(Json.Str(text)).Append("}]}");
            return sb.ToString();
        }

        sealed class Trouble : Exception
        {
            public readonly string Kind;    // old · signedout · blocked · toolong · limit · busy · timeout · cancel · exit · error
            public readonly string Detail;
            public Trouble(string kind, string detail) : base(kind)
            {
                Kind = kind;
                Detail = detail ?? "";
            }
        }

        sealed class Opened
        {
            public Session Session;
            public string SessionId;
            public string Tier;
            public bool Images;
        }

        /// agy를 켜고 세션을 연다. 못 열면 Trouble.
        static Opened Open(string exe, string work, Job job, TimeSpan limit)
        {
            ClaudeCode.InputWithoutBom();
            Trouble last = null;
            foreach (bool sandbox in new[] { true, false })
            {
                Session s;
                try { s = new Session(exe, sandbox ? "acp --sandbox --disable-telemetry" : "acp --disable-telemetry", work); }
                catch (Exception ex) { throw new Trouble("start", ex.GetType().Name); }
                bool keep = false;
                try
                {
                    var init = s.Ask("initialize",
                        "{\"protocolVersion\":1,\"clientCapabilities\":{\"fs\":{\"readTextFile\":false,\"writeTextFile\":false},\"terminal\":false}," +
                        "\"clientInfo\":{\"name\":\"bakkum\",\"title\":\"Bakkum\",\"version\":" + Json.Str(AppInfo.Version) + "}}");
                    string stopped = s.Wait(init, Shorter(limit, 60), job, false);
                    if (stopped != null || init.Error != null)
                    {
                        string said = (init.Error != null ? Json.S(init.Error, "message") : "") + "\n" + s.Errors;
                        if (stopped == "exit" && sandbox && NoSandbox.IsMatch(said) && !OldVersion.IsMatch(said))
                        {
                            Log.Write("Antigravity CLI가 샌드박스로 시작하지 못해 샌드박스 없이 다시 켬");
                            last = new Trouble("exit", said);
                            continue;
                        }
                        throw new Trouble(stopped == "timeout" || stopped == "cancel" ? stopped : Sort(Json.I(init.Error, "code"), said, stopped ?? "error"), said);
                    }
                    var caps = Json.D(Json.D(init.Result, "agentCapabilities"), "promptCapabilities");

                    var made = s.Ask("session/new", "{\"cwd\":" + Json.Str(work) + ",\"mcpServers\":[]}");
                    stopped = s.Wait(made, Shorter(limit, 60), job, false);
                    if (stopped != null || made.Error != null)
                    {
                        string said = (made.Error != null ? Json.S(made.Error, "message") + " " + ErrorData(made.Error) : "") + "\n" + s.Errors;
                        throw new Trouble(stopped == "timeout" || stopped == "cancel" ? stopped : Sort(Json.I(made.Error, "code"), said, stopped ?? "error"), said);
                    }
                    string id = Json.S(made.Result, "sessionId");
                    if (string.IsNullOrEmpty(id)) throw new Trouble("error", "sessionId 없음");

                    // 묻지 않고 일하는 실행 모드(auto 등)로 열렸으면 default로 돌려 달라고 한다. 안 되면 그대로 둔다(도구 조짐이 보이면 어차피 끈다).
                    var modes = Json.D(made.Result, "modes");
                    string mode = Json.S(modes, "currentModeId");
                    if (!string.IsNullOrEmpty(mode) && mode != "default" && HasMode(modes, "default"))
                    {
                        var set = s.Ask("session/set_mode", "{\"sessionId\":" + Json.Str(id) + ",\"modeId\":\"default\"}");
                        string waited = s.Wait(set, TimeSpan.FromSeconds(15), job, false);
                        if (waited != null || set.Error != null) Log.Write("Antigravity 실행 모드를 default로 바꾸지 못함(" + ClaudeCode.Clip(mode, 30) + ")");
                    }

                    keep = true;
                    return new Opened
                    {
                        Session = s,
                        SessionId = id,
                        Images = Json.B(caps, "image"),
                        Tier = Json.S(Json.D(Json.D(Json.D(made.Result, "_meta"), "antigravity"), "tier"), "id"),
                    };
                }
                finally
                {
                    if (!keep) s.Dispose();
                }
            }
            throw last ?? new Trouble("error", "");
        }

        static TimeSpan Shorter(TimeSpan limit, int seconds)
        {
            var cap = TimeSpan.FromSeconds(seconds);
            return limit < cap ? limit : cap;
        }

        static bool HasMode(Dictionary<string, object> modes, string id)
        {
            foreach (object o in Json.A(modes, "availableModes") ?? new object[0])
            {
                if (Json.S(Json.Obj(o), "id") == id) return true;
            }
            return false;
        }

        sealed class Reply
        {
            public readonly ManualResetEvent Done = new ManualResetEvent(false);
            public Dictionary<string, object> Result;
            public Dictionary<string, object> Error;
        }

        /// 켜 둔 'agy acp' 하나와 주고받는 줄. 읽기는 읽는 스레드 하나가, 쓰기는 쓰는 스레드 하나가 한다.
        sealed class Session : IDisposable
        {
            readonly Process p;
            readonly Thread readOut, readErr, write;
            readonly BlockingCollection<string> outbox = new BlockingCollection<string>();
            readonly Dictionary<int, Reply> waiting = new Dictionary<int, Reply>();
            readonly StringBuilder text = new StringBuilder();
            readonly StringBuilder errors = new StringBuilder();
            int nextId;
            bool disposed;

            public volatile string Unsafe;      // 끈 까닭(도구·권한)
            public volatile int Received;       // 받은 글자 수(진행 표시)
            public volatile bool OutputEnded;   // 표준 출력이 닫혔다(프로그램이 끝났다)

            public Session(string exe, string args, string work)
            {
                p = Process.Start(StartInfo(exe, args, work));
                readOut = Pump(p.StandardOutput, Take, delegate { OutputEnded = true; });
                readErr = Pump(p.StandardError, TakeError, null);
                // 입력이 커도(그림 여러 장) 기다리는 동안 시간·취소를 볼 수 있게 따로 쓴다.
                write = new Thread(delegate ()
                {
                    try
                    {
                        foreach (string line in outbox.GetConsumingEnumerable())
                        {
                            p.StandardInput.Write(line);
                            p.StandardInput.Write('\n');
                            p.StandardInput.Flush();
                        }
                    }
                    catch (Exception ex) { TakeError("입력 실패: " + ex.GetType().Name); }
                });
                write.IsBackground = true;
                write.Start();
            }

            public string Text
            {
                get { lock (text) return text.ToString(); }
            }

            public string Errors
            {
                get { lock (errors) return errors.ToString(); }
            }

            /// 요청을 보내고 답을 받을 자리를 돌려준다.
            public Reply Ask(string method, string paramsJson)
            {
                var r = new Reply();
                int id;
                lock (waiting)
                {
                    id = ++nextId;
                    waiting[id] = r;
                }
                Put("{\"jsonrpc\":\"2.0\",\"id\":" + id.ToString(CultureInfo.InvariantCulture) + ",\"method\":" + Json.Str(method) + ",\"params\":" + paramsJson + "}");
                return r;
            }

            /// 답이 없는 알림
            public void Tell(string method, string paramsJson)
            {
                Put("{\"jsonrpc\":\"2.0\",\"method\":" + Json.Str(method) + ",\"params\":" + paramsJson + "}");
            }

            void Put(string line)
            {
                try { outbox.Add(line); }
                catch (InvalidOperationException) { }   // 이미 닫는 중
            }

            /// 답을 기다린다. 답이 오면 null, 아니면 멈춘 까닭(cancel · unsafe · timeout · exit).
            public string Wait(Reply r, TimeSpan limit, Job job, bool progress)
            {
                var began = DateTime.UtcNow;
                var shown = DateTime.MinValue;
                while (!r.Done.WaitOne(100))
                {
                    var now = DateTime.UtcNow;
                    if (job != null && job.Cancelled) return "cancel";
                    if (Unsafe != null) return "unsafe";
                    if (now - began > limit) return "timeout";
                    if (OutputEnded)
                    {
                        if (r.Done.WaitOne(0)) break;
                        return "exit";
                    }
                    if (progress && job != null && now - shown > TimeSpan.FromSeconds(1))
                    {
                        shown = now;
                        int n = Received;
                        job.Report(n > 0 ? "Gemini가 읽는 중 · " + n.ToString("N0") + "자" : "Gemini가 읽는 중", -1);
                    }
                }
                return Unsafe != null ? "unsafe" : null;
            }

            void TakeError(string line)
            {
                lock (errors)
                {
                    if (errors.Length < 4000) errors.AppendLine(line);
                }
            }

            /// agy가 한 줄씩 내보내는 JSON-RPC를 읽는다(읽는 스레드 하나만 부른다).
            void Take(string line)
            {
                if (string.IsNullOrWhiteSpace(line)) return;
                Dictionary<string, object> m;
                try { m = Json.Parse(line); }
                catch { return; }   // JSON이 아닌 줄은 넘긴다
                if (m == null) return;
                string method = Json.S(m, "method");
                object id = Json.Get(m, "id");
                if (method == null)
                {
                    // 우리 요청의 답
                    Reply r;
                    lock (waiting)
                    {
                        int key = Json.I(m, "id");
                        if (id == null || !waiting.TryGetValue(key, out r)) return;
                        waiting.Remove(key);
                    }
                    r.Error = Json.D(m, "error");
                    r.Result = Json.D(m, "result") ?? new Dictionary<string, object>();
                    r.Done.Set();
                    return;
                }
                if (id != null)
                {
                    // agy가 우리에게 묻는 것. 바꿈은 도구를 허락하지 않는다.
                    string idJson = id is string ? Json.Str((string)id) : Convert.ToString(id, CultureInfo.InvariantCulture);
                    var ps = Json.D(m, "params");
                    if (method == "session/request_permission")
                    {
                        // 거절 답을 먼저 줄에 올린 뒤 멈춤 표시를 한다(멈춤을 본 쪽이 줄을 닫기 전에 답이 들어가 있게)
                        string reject = null;
                        foreach (object o in Json.A(ps, "options") ?? new object[0])
                        {
                            var opt = Json.Obj(o);
                            string kind = Json.S(opt, "kind") ?? "";
                            if (kind == "reject_once" || (reject == null && kind.StartsWith("reject"))) reject = Json.S(opt, "optionId");
                        }
                        Put("{\"jsonrpc\":\"2.0\",\"id\":" + idJson + ",\"result\":{\"outcome\":" +
                            (reject != null ? "{\"outcome\":\"selected\",\"optionId\":" + Json.Str(reject) + "}" : "{\"outcome\":\"cancelled\"}") + "}}");
                        Stop("권한 질문: " + ClaudeCode.Clip(Json.S(Json.D(ps, "toolCall"), "title") ?? Json.S(Json.D(ps, "toolCall"), "kind"), 60));
                    }
                    else
                    {
                        Put("{\"jsonrpc\":\"2.0\",\"id\":" + idJson + ",\"error\":{\"code\":-32601,\"message\":\"Method not supported by this client\"}}");
                        Stop("요청: " + ClaudeCode.Clip(method, 60));
                    }
                    return;
                }
                if (method != "session/update") return;
                var update = Json.D(Json.D(m, "params"), "update");
                string what = Json.S(update, "sessionUpdate") ?? "";
                if (what == "agent_message_chunk")
                {
                    var content = Json.D(update, "content");
                    if (Json.S(content, "type") != "text") return;
                    string piece = Json.S(content, "text") ?? "";
                    lock (text) text.Append(piece);
                    Received += piece.Length;
                }
                else if (what == "tool_call" || what == "tool_call_update")
                {
                    Stop("도구: " + ClaudeCode.Clip(Json.S(update, "title") ?? Json.S(update, "kind"), 60));
                }
            }

            void Stop(string why)
            {
                if (Unsafe == null) Unsafe = why;
            }

            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                try { outbox.CompleteAdding(); } catch { }
                try
                {
                    write.Join(1000);
                    // 입력을 닫고 스스로 끝나기를 잠깐 기다린 뒤 끈다. 도구 조짐으로 멈춘 것이면 거절 답이 건너갈 틈만 주고 바로 끈다.
                    try { p.StandardInput.Close(); } catch { }
                    if (!p.WaitForExit(Unsafe != null ? 300 : 1500))
                    {
                        Util.KillTree(p.Id);
                        p.WaitForExit(5000);
                    }
                }
                catch { }
                readOut.Join(3000);
                readErr.Join(3000);
                try { p.Dispose(); } catch { }
            }

            static ProcessStartInfo StartInfo(string exe, string args, string workDir)
            {
                var psi = ClaudeCode.Launch(exe, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardInput = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = new UTF8Encoding(false);
                psi.StandardErrorEncoding = new UTF8Encoding(false);
                psi.WorkingDirectory = workDir;
                foreach (string name in Stripped)
                {
                    if (psi.EnvironmentVariables.ContainsKey(name)) psi.EnvironmentVariables.Remove(name);
                }
                return psi;
            }

            static Thread Pump(StreamReader from, Action<string> to, Action ended)
            {
                var t = new Thread(delegate ()
                {
                    try
                    {
                        string l;
                        while ((l = from.ReadLine()) != null) to(l);
                    }
                    catch (Exception ex) { Log.Write("Antigravity 출력 읽기 멈춤: " + ex.GetType().Name); }
                    if (ended != null) ended();
                });
                t.IsBackground = true;
                t.Start();
                return t;
            }
        }
    }
}
