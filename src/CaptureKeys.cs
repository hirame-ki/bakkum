// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 화면 캡처 단축키: 바꿈이 켜져 있는 동안 어느 프로그램에서든 누르면 바로 찍는다(윈도우 RegisterHotKey).
// 메시지만 받는 숨은 창 하나로 받는다. 설정에서 키를 고르는 동안은 잠시 풀어 둔다(고르는 키가 캡처를 켜지 않게).
// 다른 프로그램이 이미 쓰는 키는 등록되지 않는다. 그때는 설정 화면과 알림으로 알려 다른 키를 고르게 한다.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace Bakkum
{
    /// 전역 단축키와 같은 조합을 자기 키로 쓰는 바꿈 창. 그 창이 앞에 있을 때 단축키가 오면 TakeKey로 먼저 묻는다.
    /// 그 조합으로 할 일을 했으면 true(그러면 캡처·확대는 켜지 않는다).
    interface IHotkeyTaker
    {
        bool TakeKey(Key key, ModifierKeys mods);
    }

    static class CaptureKeys
    {
        const int WM_HOTKEY = 0x0312;
        const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_WIN = 8, MOD_NOREPEAT = 0x4000;
        const int BaseId = 0xB100;

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        /// 단축키를 둘 수 있는 방식(CaptureUi.StartIds와 같은 차례)
        public static readonly string[] Modes = { "smart", "area", "window", "unit", "full", "fixed", "scroll", "pin", "zoom", "draw", "last", "delay", "history" };
        /// 처음 깔았을 때: 새 캡처 Ctrl+Alt+S, 화면 확대 Ctrl+Alt+Z, 화면에 그리기 Ctrl+Alt+D(PrtSc는 윈도우 캡처 도구에 둔다)
        public const string DefaultSmart = "Ctrl+Alt+S";
        public const string DefaultZoom = "Ctrl+Alt+Z";
        public const string DefaultDraw = "Ctrl+Alt+D";
        /// 대신 말하기(SayWindow) 창을 여닫는 키. 캡처 방식은 아니지만 같은 표에 두어 키가 겹치지 않게 한다.
        public const string DefaultSay = "Ctrl+Alt+M";

        /// 단축키 표에 둘 수 있는 것 모두: 캡처 방식들 + 대신 말하기
        public static readonly string[] All = Modes.Concat(new[] { "say" }).ToArray();

        /// 설정의 단축키 표에 그 방식이 아예 없을 때 쓰는 키. 화면 확대·그리기는 나중에 생겨서, 예전 설정 파일에는 없다.
        /// 끈 방식은 빈 글로 남으므로(With) '없음'과 '끔'이 섞이지 않는다.
        /// noTable: 단축키 표 자체가 없다(null). 그때만 새 캡처에도 처음 키를 붙인다(표가 있는데 새 캡처가 없으면 예전처럼 끈 것으로 본다).
        internal static string DefaultOf(string mode, bool noTable)
        {
            if (mode == "zoom") return DefaultZoom;
            if (mode == "draw") return DefaultDraw;
            if (mode == "say") return DefaultSay;
            if (mode == "smart" && noTable) return DefaultSmart;
            return null;
        }

        /// 사용자가 설정에 직접 둔 키인지(처음 키가 저절로 붙은 것이 아닌지)
        internal static bool Chosen(string mode)
        {
            var map = AppSettings.Current.CaptureKeys;
            string v;
            return map != null && map.TryGetValue(mode ?? "", out v) && !string.IsNullOrEmpty(v);
        }

        /// 등록하지 못한 키 중 알림으로 알릴 것: 설정에 있는 키만. 저절로 붙은 처음 키(화면 확대·그리기)가 다른 프로그램에
        /// 선점됐으면 켤 때마다 알리지 않고, 설정 화면의 그 줄 아래 경고로만 보여 준다.
        internal static List<KeyValuePair<string, string>> ToTell(IEnumerable<KeyValuePair<string, string>> failedNow)
        {
            return failedNow.Where(kv => Chosen(kv.Key)).ToList();
        }

        static HwndSource sink;
        static readonly Dictionary<int, string> registered = new Dictionary<int, string>();
        static readonly Dictionary<string, string> failed = new Dictionary<string, string>();
        static readonly HashSet<string> told = new HashSet<string>();
        static string applied;
        static int paused;

        /// 등록 결과가 바뀌었다(설정 화면이 다시 그린다)
        public static event Action Changed;

        // ── 시험용 ──

        /// 명령 줄·자동 시험에서는 전역 단축키를 걸지 않는다. 시험이 등록 자체를 볼 때만 켠다.
        internal static bool ForceForTest;
        /// 단축키가 눌렸을 때 캡처를 시작하는 대신 부른다(시험이 가로챈다)
        internal static Action<string> StartHookForTest;

        internal static IntPtr SinkForTest
        {
            get { return sink == null ? IntPtr.Zero : sink.Handle; }
        }

        internal static int RegisteredCountForTest
        {
            get { return registered.Count; }
        }

        /// 잠시 풀어 둔 횟수(0이어야 단축키가 걸린다)
        internal static int PausedForTest
        {
            get { return paused; }
        }

        /// 그 방식에 걸어 둔 단축키의 등록 번호(없으면 -1)
        internal static int IdForTest(string mode)
        {
            foreach (var kv in registered)
            {
                if (kv.Value == mode) return kv.Key;
            }
            return -1;
        }

        // ── 설정 ──

        /// 설정의 단축키(방식 → 바른 키 글). 끈 것·잘못된 것은 뺀다.
        public static Dictionary<string, string> Current()
        {
            var map = AppSettings.Current.CaptureKeys;
            var r = new Dictionary<string, string>();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (map != null)
            {
                foreach (var m in All)
                {
                    string v;
                    if (!map.TryGetValue(m, out v) || string.IsNullOrEmpty(v)) continue;
                    string norm = Normalize(v);
                    if (norm == null || !used.Add(norm)) continue;
                    r[m] = norm;
                }
            }
            // 정해 둔 키가 먼저다: 처음 키는 아직 아무 방식도 쓰지 않을 때만 붙인다
            foreach (var m in All)
            {
                string v;
                if (map != null && map.ContainsKey(m)) continue;
                string d = DefaultOf(m, map == null);
                if (d == null || r.TryGetValue(m, out v) || !used.Add(d)) continue;
                r[m] = d;
            }
            return r;
        }

        /// 그 방식의 단축키(없으면 "")
        public static string TextOf(string mode)
        {
            string v;
            return Current().TryGetValue(mode ?? "", out v) ? v : "";
        }

        /// 다른 프로그램이 이미 써서 등록하지 못한 키(없으면 null)
        public static string FailedOf(string mode)
        {
            string v;
            return failed.TryGetValue(mode ?? "", out v) ? v : null;
        }

        /// mode의 단축키를 text로 바꾼 새 표(저장은 부르는 쪽이 한다). text가 ""이면 끈다.
        /// 다른 방식이 같은 키를 쓰고 있었으면 그쪽은 끄고 moved에 그 방식 이름을 준다. 쓸 수 없는 키면 null.
        public static Dictionary<string, string> With(string mode, string text, out string moved)
        {
            moved = null;
            if (Array.IndexOf(All, mode) < 0) return null;
            string norm = string.IsNullOrEmpty(text) ? "" : Normalize(text);
            if (norm == null) return null;
            var map = new Dictionary<string, string>();
            foreach (var kv in Current()) map[kv.Key] = kv.Value;
            // 끈 방식도 빈 글로 남겨 둔다(처음 값으로 돌아가지 않게)
            foreach (var m in All)
            {
                if (!map.ContainsKey(m)) map[m] = "";
            }
            if (norm.Length > 0)
            {
                foreach (var m in All)
                {
                    if (m != mode && string.Equals(map[m], norm, StringComparison.OrdinalIgnoreCase))
                    {
                        map[m] = "";
                        moved = m;
                    }
                }
            }
            map[mode] = norm;
            return map;
        }

        /// 표를 한 줄 글로(설정 창이 열 때 값과 견줄 때)
        public static string Signature(Dictionary<string, string> map)
        {
            if (map == null) return "(기본)";
            return string.Join("|", All.Select(m =>
            {
                string v;
                return m + "=" + (map.TryGetValue(m, out v) ? v ?? "" : "");
            }).ToArray());
        }

        // ── 등록 ──

        /// 설정대로 단축키를 다시 건다. notify: 등록하지 못한 키를 알림으로도 알린다(켤 때).
        public static void Apply(bool notify)
        {
            if (Application.Current == null) return;
            // 명령 줄·자동 시험: 진짜 단축키를 걸면 시험 도중 누른 키가 캡처를 띄운다
            if (Cli.Active && !ForceForTest) return;
            var want = Current();
            string sig = string.Join("|", want.Select(kv => kv.Key + "=" + kv.Value).ToArray());
            if (paused > 0) return;
            if (sig == applied && sink != null && failed.Count == 0)
            {
                return;
            }
            try
            {
                EnsureSink();
            }
            catch (Exception ex)
            {
                Log.Write("캡처 단축키 창 만들기 실패: " + ex.GetType().Name);
                return;
            }
            UnregisterAll();
            failed.Clear();
            foreach (var kv in want)
            {
                uint mods, vk;
                if (!TryParse(kv.Value, out mods, out vk)) continue;
                int id = BaseId + Array.IndexOf(All, kv.Key);
                if (RegisterHotKey(sink.Handle, id, mods | MOD_NOREPEAT, vk)) registered[id] = kv.Key;
                else
                {
                    failed[kv.Key] = kv.Value;
                    Log.Write("캡처 단축키 등록 못 함: " + kv.Value + " (" + Marshal.GetLastWin32Error() + ")");
                }
            }
            applied = sig;
            if (notify) Tell();
            var h = Changed;
            if (h != null) h();
        }

        /// 등록하지 못한 키를 한 번씩 알린다
        static void Tell()
        {
            var fresh = ToTell(failed).Where(kv => told.Add(kv.Key + "=" + kv.Value)).ToList();
            if (fresh.Count == 0) return;
            string keys = string.Join(", ", fresh.Select(kv => kv.Value).ToArray());
            // 대신 말하기 키만 못 걸었으면 그 쪽으로 안내한다
            bool sayOnly = fresh.All(kv => kv.Key == "say");
            Toast.ShowOffer(sayOnly ? "대신 말하기 단축키를 쓸 수 없어요" : "캡처 단축키를 쓸 수 없어요", keys + "를 다른 프로그램이 쓰고 있어요. 설정에서 다른 키로 바꿔 주세요.", "설정 열기", delegate { App.OpenSettings(sayOnly ? "say" : "capture"); });
        }

        /// 키를 고르는 동안: 걸어 둔 단축키를 잠시 푼다
        public static void Pause()
        {
            paused++;
            if (paused == 1)
            {
                UnregisterAll();
                applied = null;
            }
        }

        public static void Resume()
        {
            if (paused == 0) return;
            paused--;
            if (paused == 0) Apply(false);
        }

        /// 프로그램을 끝낼 때
        public static void Stop()
        {
            UnregisterAll();
            applied = null;
            if (sink != null)
            {
                try { sink.Dispose(); }
                catch { }
                sink = null;
            }
        }

        static void EnsureSink()
        {
            if (sink != null) return;
            // HWND_MESSAGE(-3): 화면에 없고 메시지만 받는 창
            var p = new HwndSourceParameters("BakkumCaptureKeys") { Width = 0, Height = 0, WindowStyle = 0, ParentWindow = new IntPtr(-3) };
            sink = new HwndSource(p);
            sink.AddHook(Hook);
        }

        static void UnregisterAll()
        {
            if (sink == null)
            {
                registered.Clear();
                return;
            }
            foreach (var id in registered.Keys.ToList())
            {
                try { UnregisterHotKey(sink.Handle, id); }
                catch { }
            }
            registered.Clear();
        }

        static IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg != WM_HOTKEY) return IntPtr.Zero;
            string mode;
            if (!registered.TryGetValue(wParam.ToInt32(), out mode)) return IntPtr.Zero;
            handled = true;
            if (paused > 0) return IntPtr.Zero;
            try
            {
                Fire(mode);
            }
            catch (Exception ex)
            {
                Log.Write("캡처 단축키 실행 실패: " + ex.GetType().Name);
            }
            return IntPtr.Zero;
        }

        /// 시험용: 앞에 있는 창 대신
        internal static Func<Window> ActiveForTest;

        static Window ActiveWindow()
        {
            var f = ActiveForTest;
            if (f != null) return f();
            if (Application.Current == null) return null;
            foreach (Window w in Application.Current.Windows)
            {
                if (w.IsActive) return w;
            }
            return null;
        }

        /// 단축키가 눌렸다(대신 말하기 키면 그 창을 여닫는다). 앞에 있는 바꿈 창이 그 조합을 자기 키로 쓰면(결과 창의 Ctrl+Shift+S 바로 저장·Ctrl+Shift+Z 다시 등)
        /// 그 창의 일을 하고 캡처는 켜지 않는다. 설정에서 키를 바꿔도 같은 원칙으로 돈다(창이 '이 조합은 내가 쓴다'고 답한다).
        internal static void Fire(string mode)
        {
            var taker = ActiveWindow() as IHotkeyTaker;
            ModifierKeys m;
            Key k;
            if (taker != null && TryParseKey(TextOf(mode), out m, out k) && taker.TakeKey(k, m)) return;
            var hook = StartHookForTest;
            if (hook != null) hook(mode);
            else if (mode == "say") SayWindow.Toggle();
            else CaptureUi.Start(mode);
        }

        // ── 키 글 ──

        static Dictionary<string, Key> byName;

        /// 단축키에 쓸 수 있는 키의 이름(못 쓰는 키는 null)
        internal static string KeyName(Key k)
        {
            if (k >= Key.A && k <= Key.Z) return k.ToString();
            if (k >= Key.D0 && k <= Key.D9) return ((char)('0' + (k - Key.D0))).ToString();
            if (k >= Key.NumPad0 && k <= Key.NumPad9) return "Num" + (k - Key.NumPad0);
            if (k >= Key.F1 && k <= Key.F24) return "F" + (k - Key.F1 + 1);
            switch (k)
            {
                case Key.PrintScreen: return "PrtSc";
                case Key.Pause: return "Pause";
                case Key.Scroll: return "ScrollLock";
                case Key.Insert: return "Insert";
                case Key.Delete: return "Delete";
                case Key.Home: return "Home";
                case Key.End: return "End";
                case Key.PageUp: return "PageUp";
                case Key.PageDown: return "PageDown";
                case Key.Space: return "Space";
                case Key.Left: return "Left";
                case Key.Right: return "Right";
                case Key.Up: return "Up";
                case Key.Down: return "Down";
                case Key.OemTilde: return "`";
                case Key.OemMinus: return "-";
                case Key.OemPlus: return "=";
                case Key.OemOpenBrackets: return "[";
                case Key.OemCloseBrackets: return "]";
                case Key.OemPipe: return "\\";
                case Key.OemSemicolon: return ";";
                case Key.OemQuotes: return "'";
                case Key.OemComma: return ",";
                case Key.OemPeriod: return ".";
                case Key.OemQuestion: return "/";
            }
            return null;
        }

        static Key KeyFromName(string name)
        {
            if (byName == null)
            {
                var d = new Dictionary<string, Key>(StringComparer.OrdinalIgnoreCase);
                foreach (Key k in Enum.GetValues(typeof(Key)))
                {
                    string n = KeyName(k);
                    if (n != null && !d.ContainsKey(n)) d[n] = k;
                }
                d["PrintScreen"] = Key.PrintScreen;
                d["PrtScn"] = Key.PrintScreen;
                d["Del"] = Key.Delete;
                d["PgUp"] = Key.PageUp;
                d["PgDn"] = Key.PageDown;
                byName = d;
            }
            Key key;
            return byName.TryGetValue(name ?? "", out key) ? key : Key.None;
        }

        /// 보기 좋게 띄운 글: "Ctrl + Shift + X"
        public static string Pretty(string text)
        {
            return string.IsNullOrEmpty(text) ? "" : text.Replace("+", " + ");
        }

        /// 누르고 있는 꾸밈 키만: "Ctrl + Shift + …"
        internal static string PrettyMods(ModifierKeys mods)
        {
            var parts = new List<string>();
            if ((mods & ModifierKeys.Control) != 0) parts.Add("Ctrl");
            if ((mods & ModifierKeys.Alt) != 0) parts.Add("Alt");
            if ((mods & ModifierKeys.Shift) != 0) parts.Add("Shift");
            if ((mods & ModifierKeys.Windows) != 0) parts.Add("Win");
            parts.Add("…");
            return string.Join(" + ", parts.ToArray());
        }

        /// "Ctrl+Shift+X" 꼴로(Ctrl · Alt · Shift · Win 차례)
        internal static string Format(ModifierKeys mods, Key key)
        {
            string name = KeyName(key);
            if (name == null) return null;
            var parts = new List<string>();
            if ((mods & ModifierKeys.Control) != 0) parts.Add("Ctrl");
            if ((mods & ModifierKeys.Alt) != 0) parts.Add("Alt");
            if ((mods & ModifierKeys.Shift) != 0) parts.Add("Shift");
            if ((mods & ModifierKeys.Windows) != 0) parts.Add("Win");
            parts.Add(name);
            return string.Join("+", parts.ToArray());
        }

        internal static bool TryParseKey(string text, out ModifierKeys mods, out Key key)
        {
            mods = ModifierKeys.None;
            key = Key.None;
            if (string.IsNullOrEmpty(text)) return false;
            var parts = text.Split('+');
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim();
                if (p.Length == 0) return false;
                if (i < parts.Length - 1)
                {
                    switch (p.ToLowerInvariant())
                    {
                        case "ctrl":
                        case "control":
                            mods |= ModifierKeys.Control;
                            break;
                        case "alt":
                            mods |= ModifierKeys.Alt;
                            break;
                        case "shift":
                            mods |= ModifierKeys.Shift;
                            break;
                        case "win":
                        case "windows":
                            mods |= ModifierKeys.Windows;
                            break;
                        default:
                            return false;
                    }
                }
                else key = KeyFromName(p);
            }
            return key != Key.None && Problem(mods, key) == null;
        }

        /// 바른 꼴로 고친 키 글(쓸 수 없는 키면 null)
        internal static string Normalize(string text)
        {
            ModifierKeys m;
            Key k;
            return TryParseKey(text, out m, out k) ? Format(m, k) : null;
        }

        internal static bool TryParse(string text, out uint mods, out uint vk)
        {
            mods = 0;
            vk = 0;
            ModifierKeys m;
            Key k;
            if (!TryParseKey(text, out m, out k)) return false;
            if ((m & ModifierKeys.Control) != 0) mods |= MOD_CONTROL;
            if ((m & ModifierKeys.Alt) != 0) mods |= MOD_ALT;
            if ((m & ModifierKeys.Shift) != 0) mods |= MOD_SHIFT;
            if ((m & ModifierKeys.Windows) != 0) mods |= MOD_WIN;
            vk = (uint)KeyInterop.VirtualKeyFromKey(k);
            return vk != 0;
        }

        static readonly Key[] Everyday = { Key.A, Key.C, Key.V, Key.X, Key.Z, Key.Y, Key.S, Key.P, Key.F, Key.N, Key.O, Key.W, Key.T };

        /// 이 키를 단축키로 쓸 수 없는 까닭(쓸 수 있으면 null)
        internal static string Problem(ModifierKeys mods, Key key)
        {
            if (IsModifier(key) || key == Key.None) return "Ctrl·Alt 같은 키와 함께 다른 키를 눌러 주세요.";
            if (KeyName(key) == null) return "이 키는 단축키로 쓸 수 없어요.";
            bool lone = key == Key.PrintScreen || key == Key.Pause || key == Key.Scroll || (key >= Key.F1 && key <= Key.F24);
            if ((mods & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) == 0 && !lone)
                return "글자를 칠 때 잘못 찍히지 않게 Ctrl이나 Alt와 함께 눌러 주세요.";
            if (mods == ModifierKeys.Control && Array.IndexOf(Everyday, key) >= 0)
                return "Ctrl+" + KeyName(key) + "처럼 늘 쓰는 키는 고를 수 없어요.";
            if (mods == ModifierKeys.Alt && key == Key.F4) return "Alt+F4는 창 닫기 키라 고를 수 없어요.";
            return null;
        }

        internal static bool IsModifier(Key k)
        {
            return k == Key.LeftCtrl || k == Key.RightCtrl || k == Key.LeftAlt || k == Key.RightAlt || k == Key.LeftShift || k == Key.RightShift
                || k == Key.LWin || k == Key.RWin || k == Key.System || k == Key.ImeProcessed || k == Key.HangulMode || k == Key.HanjaMode
                || k == Key.KanaMode || k == Key.ImeConvert || k == Key.ImeNonConvert || k == Key.DeadCharProcessed;
        }

        /// 키 누름에서 실제 키(Alt와 함께면 SystemKey, 한글 입력 중이면 ImeProcessedKey)
        internal static Key RealKey(KeyEventArgs e)
        {
            Key k = e.Key;
            if (k == Key.System) k = e.SystemKey;
            if (k == Key.ImeProcessed) k = e.ImeProcessedKey;
            if (k == Key.DeadCharProcessed) k = e.DeadCharProcessedKey;
            return k;
        }
    }
}
