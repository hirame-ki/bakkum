// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// say 묶음: 대신 말하기. 설정 읽고 쓰기(예전 파일 포함)·문장 목록 규칙·소리 캐시 자리·단축키 표, 그리고 화면 밖에 띄운 창의
// 번호 키·글 칸·[+]·지우기·Esc. 진짜 소리는 내지 않는다(만들기·내기·멈추기를 가짜로 바꿔 끼운다).
// 윈도우 한국어 목소리가 있으면 소리를 내지 않고 WAV 파일이 만들어지는지만 본다. 창 그림은 시험 폴더에 say_*.png로 남긴다.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using Box = System.Drawing.Rectangle;

namespace Bakkum
{
    static partial class ToolTest
    {
        static void SayTests()
        {
            Cli.Print("[대신 말하기]");
            var st = AppSettings.Current;
            try
            {
                SaySettingChecks();
                SayListChecks();
                SayKeyChecks();
                SayCacheChecks();
                SayWindowChecks();
                SayPlaceChecks();
                SayOrderChecks();
                SayNaturalChecks();
                SaySettingsWindowChecks();
                SayRealVoiceCheck();
                SayPictures();
            }
            finally
            {
                SaySound.SynthForTest = null;
                SaySound.PlayForTest = null;
                SaySound.StopForTest = null;
                SaySound.ResetNatural();
                SayWindow.ScreenForTest = null;
                SayWindow.ActiveForTest = null;
                SayWindow.FailForTest = false;
                CaptureKeys.StartHookForTest = null;
                CaptureKeys.ActiveForTest = null;
                SettingsWindow.Demo = false;
                st.CaptureKeys = null;
                st.SayPhrases = null;
                st.SayVoice = "";
                foreach (var f in Directory.GetFiles(dir, "say_fake_*.wav"))
                {
                    try { File.Delete(f); }
                    catch { }
                }
            }
        }

        static void SaySettingChecks()
        {
            var js = new System.Web.Script.Serialization.JavaScriptSerializer();
            var fresh = new AppSettings();
            Check("설정: 처음에는 문장 다섯 개 · 윈도우 목소리", fresh.SayPhrases == null && SayList.Get(fresh).SequenceEqual(SayList.Defaults) && SayList.Defaults.Length == 5 && SayList.Defaults[0] == "조용히 하세요." && (fresh.SayVoice ?? "") == "", null);

            var st = AppSettings.Current;
            var old = js.Deserialize<AppSettings>("{\"CaptureKeys\":{\"smart\":\"Ctrl+Shift+X\"},\"CaptureAfter\":\"copy\"}");
            st.CaptureKeys = old.CaptureKeys;
            Check("설정: 예전 설정 파일(이 항목이 없음)에도 처음 키 Ctrl+Alt+M과 처음 문장이 붙는다", old.SayPhrases == null && SayList.Get(old).Count == 5 && CaptureKeys.TextOf("say") == "Ctrl+Alt+M" && CaptureKeys.TextOf("smart") == "Ctrl+Shift+X",
                CaptureKeys.TextOf("say"));
            st.CaptureKeys = js.Deserialize<AppSettings>("{\"CaptureKeys\":{\"smart\":\"Ctrl+Shift+X\",\"say\":\"\"}}").CaptureKeys;
            Check("설정: 끈 대신 말하기 키는 꺼진 채로 남는다", CaptureKeys.TextOf("say") == "" && !CaptureKeys.Current().ContainsKey("say"), CaptureKeys.TextOf("say"));
            st.CaptureKeys = new Dictionary<string, string> { { "area", "Ctrl+Alt+M" } };
            Check("설정: 다른 줄에 Ctrl+Alt+M을 정해 두었으면 그 키가 먼저(대신 말하기에는 붙지 않는다)", CaptureKeys.TextOf("area") == "Ctrl+Alt+M" && CaptureKeys.TextOf("say") == "", null);
            st.CaptureKeys = null;
            Check("설정: 단축키 표가 아예 없어도 Ctrl+Alt+M", CaptureKeys.TextOf("say") == "Ctrl+Alt+M", null);

            var empty = js.Deserialize<AppSettings>(js.Serialize(new AppSettings { SayPhrases = new List<string>(), SayVoice = "st:M2" }));
            var never = js.Deserialize<AppSettings>(js.Serialize(new AppSettings()));
            Check("설정: 다 지운 빈 목록은 빈 채로, 한 번도 저장 안 한 것은 처음 문장으로 읽는다", empty.SayPhrases != null && SayList.Get(empty).Count == 0 && empty.SayVoice == "st:M2" && never.SayPhrases == null && SayList.Get(never).Count == 5,
                (empty.SayPhrases == null ? "null" : empty.SayPhrases.Count.ToString()) + " / " + (never.SayPhrases == null ? "null" : "목록"));
        }

        static void SayListChecks()
        {
            var list = SayList.Defaults.ToList();
            Check("문장: 줄바꿈·겹친 띄어쓰기는 한 칸으로", SayList.Clean("  물  마시고\r\n올게요. ") == "물 마시고 올게요." && SayList.Clean(null) == "", SayList.Clean("  물  마시고\r\n올게요. "));
            Check("문장: 빈 글·200자 넘는 글·이미 있는 글은 넣지 않는다", SayList.Problem(list, "", -1) != null && SayList.Problem(list, new string('가', 201), -1).Contains("200자")
                && SayList.Problem(list, new string('가', 200), -1) == null && SayList.Problem(list, "참 잘했어요.", -1).Contains("이미") && SayList.Problem(list, "참 잘했어요.", 4) == null, null);
            var full = Enumerable.Range(1, 20).Select(i => "문장 " + i).ToList();
            Check("문장: 20개까지(고치기는 된다)", SayList.Problem(full, "하나 더", -1).Contains("20개") && SayList.Problem(full, "고친 문장", 3) == null, SayList.Problem(full, "하나 더", -1));
            var messy = new AppSettings { SayPhrases = new List<string> { " 안녕 ", "안녕", "", new string('나', 201) } };
            messy.SayPhrases.AddRange(Enumerable.Range(1, 30).Select(i => "줄 " + i));
            var got = SayList.Get(messy);
            Check("문장: 설정 파일의 겹친 글·빈 글·너무 긴 글은 빼고 20개까지만 읽는다", got.Count == 20 && got[0] == "안녕" && got[1] == "줄 1", got.Count + "개");
        }

        static void SayKeyChecks()
        {
            var st = AppSettings.Current;
            Check("단축키: 대신 말하기는 캡처 방식과 같은 표에 있고, 캡처 시작 방식 차례는 그대로", CaptureKeys.All.Contains("say") && !CaptureKeys.Modes.Contains("say") && CaptureKeys.Modes.SequenceEqual(CaptureUi.StartIds) && CaptureKeys.DefaultOf("say", false) == "Ctrl+Alt+M" && CaptureUi.LabelOf("say") == "대신 말하기", null);
            st.CaptureKeys = null;
            string moved;
            var map = CaptureKeys.With("say", "Ctrl+Alt+S", out moved);
            Check("단축키: 새 캡처가 쓰던 키를 고르면 그쪽은 끄고 알려 준다", map != null && map["say"] == "Ctrl+Alt+S" && map["smart"] == "" && moved == "smart", moved);
            var back = CaptureKeys.With("smart", "Ctrl+Alt+M", out moved);
            Check("단축키: 캡처 줄에서 Ctrl+Alt+M을 고르면 대신 말하기 키를 옮겨 온다", back != null && back["smart"] == "Ctrl+Alt+M" && back["say"] == "" && moved == "say", moved);
            var off = CaptureKeys.With("say", "", out moved);
            st.CaptureKeys = off;
            Check("단축키: 끄면 꺼진 채로(처음 키가 되살아나지 않는다)", CaptureKeys.TextOf("say") == "" && off.ContainsKey("say") && CaptureKeys.TextOf("smart") == "Ctrl+Alt+S", null);
            st.CaptureKeys = null;

            // 단축키가 눌리면 대신 말하기 창으로(앞에 결과 창이 있어도 그 창은 Ctrl+Alt+M을 쓰지 않는다)
            var fired = new List<string>();
            CaptureKeys.StartHookForTest = delegate (string mode) { fired.Add(mode); };
            var ed = CaptureEditor.ForTest(new CaptureResult { Image = PinPattern(300, 200), Region = new Box(0, 0, 300, 200), Title = "시험", Time = new DateTime(2026, 12, 2, 10, 0, 0), Mode = "smart", Scale = 1 });
            try
            {
                bool edTakes = ((IHotkeyTaker)ed).TakeKey(Key.M, ModifierKeys.Control | ModifierKeys.Alt);
                CaptureKeys.ActiveForTest = delegate { return ed; };
                CaptureKeys.Fire("say");
                Check("단축키: 캡처 결과 창이 앞에 있어도 Ctrl+Alt+M은 대신 말하기로(결과 창은 Ctrl+M만 쓴다)", !edTakes && fired.Count == 1 && fired[0] == "say", string.Join(",", fired));
            }
            finally
            {
                CaptureKeys.ActiveForTest = null;
                CaptureKeys.StartHookForTest = null;
                ed.Close();
            }

            // 단축키로 열고, 앞에 있을 때 한 번 더 누르면 닫는다(화면 밖, 포커스를 가져가지 않음)
            SayWindow.ScreenForTest = new Rect(-21000, -21000, 1600, 900);
            SaySound.SynthForTest = SayFakeSynth(new List<string>(), null, null);
            try
            {
                CaptureKeys.Fire("say");
                PumpUi(150);
                var opened = SayWindow.CurrentForTest;
                bool shown = opened != null && opened.IsVisible && opened.Left < -15000;
                SayWindow.ActiveForTest = delegate { return true; };
                CaptureKeys.Fire("say");
                PumpUi(80);
                Check("단축키: 누르면 창이 뜨고, 창이 앞에 있을 때 한 번 더 누르면 닫힌다", shown && SayWindow.CurrentForTest == null && opened.ClosedForTest, opened == null ? "안 뜸" : opened.Left + "," + opened.Top);

                // 뒤에 있으면 닫지 않고 앞으로(번호 키가 먹게). 알림 영역 메뉴('대신 말하기 닫기')는 늘 닫는다.
                SayWindow.ActiveForTest = delegate { return false; };
                CaptureKeys.Fire("say");
                PumpUi(80);
                var again = SayWindow.CurrentForTest;
                CaptureKeys.Fire("say");
                PumpUi(80);
                bool kept = again != null && SayWindow.CurrentForTest == again && !again.ClosedForTest;
                SayWindow.Toggle(true);
                PumpUi(80);
                Check("단축키: 창이 뒤에 있으면 닫지 않고 그대로 두고(앞으로), 알림 영역 메뉴는 닫는다", kept && SayWindow.CurrentForTest == null && again.ClosedForTest, kept.ToString());

                // 여는 도중에 예외가 나도 프로그램이 꺼지지 않는다
                SayWindow.FailForTest = true;
                bool threw = false;
                try { SayWindow.Toggle(); }
                catch { threw = true; }
                SayWindow.FailForTest = false;
                Check("꺼짐 방지: 창을 여는 도중에 예외가 나도 기록과 알림으로 끝난다", !threw && SayWindow.CurrentForTest == null, null);
            }
            finally
            {
                SayWindow.ActiveForTest = null;
                SayWindow.FailForTest = false;
                if (SayWindow.CurrentForTest != null) SayWindow.CurrentForTest.Close();
            }
        }

        static void SayCacheChecks()
        {
            string a = SaySound.PathOf("조용히 하세요.", null, true);
            string a2 = SaySound.PathOf("조용히 하세요.", null, true);
            string b = SaySound.PathOf("조용히 하세요.", "st:F1", true);
            string c = SaySound.PathOf("자리에 앉으세요.", null, true);
            string once = SaySound.PathOf("조용히 하세요.", null, false);
            Check("소리 캐시: 글·목소리가 같으면 같은 파일, 다르면 다른 파일", a == a2 && a != b && a != c && a.EndsWith(".wav") && a.StartsWith(AppInfo.CacheDir), Path.GetFileName(a));
            // 영상 편집의 자막 음성(cache\voice)과 같은 글·목소리·빠르기라도 다른 폴더라, 문장을 지울 때 그쪽 파일을 지우지 않는다
            string video = VTts.CachePath("조용히 하세요.", null, SaySound.Rate);
            Check("소리 캐시: 목록 문장은 영상 편집 캐시와 나뉜 자리, 글 칸에 쓴 글은 잠깐 두는 자리", Path.GetDirectoryName(a) != Path.GetDirectoryName(video) && Path.GetDirectoryName(once) == SaySound.OnceDir && Path.GetDirectoryName(a) != SaySound.OnceDir && Path.GetFileName(a) == Path.GetFileName(video),
                Path.GetDirectoryName(a));

            // 반쯤 쓴 WAV: 쓰다가 실패하면 소리 파일도 .tmp도 남지 않는다
            SaySound.SynthForTest = delegate (string text, string voice, string path)
            {
                File.WriteAllBytes(path, new byte[100]);
                throw new IOException("쓰다가 끊김");
            };
            bool failed = false;
            try
            {
                string note;
                SaySound.Make("쓰다가 끊긴 문장", null, true, out note);
            }
            catch (IOException) { failed = true; }
            string half = SaySound.PathOf("쓰다가 끊긴 문장", null, true);
            Check("반쯤 쓴 WAV: 임시 이름(.tmp)에 다 쓴 뒤 옮겨서, 도중에 실패하면 아무 파일도 남지 않는다", failed && !File.Exists(half) && !File.Exists(half + ".tmp") && !SaySound.Ready("쓰다가 끊긴 문장", null, true), null);
            SaySound.SynthForTest = SayFakeSynth(new List<string>(), null, null);
            string made;
            {
                string note;
                made = SaySound.Make("다 쓴 문장", null, true, out note);
            }
            Check("반쯤 쓴 WAV: 다 쓴 소리는 제 이름으로 옮기고 .tmp는 남지 않는다", made == SaySound.PathOf("다 쓴 문장", null, true) && File.Exists(made) && !File.Exists(made + ".tmp"), null);
            File.Delete(made);
            SaySound.SynthForTest = null;
            Check("소리 길이: 48kHz 두 줄 WAV의 바이트로 어림한다", Math.Abs(SaySound.Length(SayFakeWav("길이", 1.5)).TotalSeconds - 1.5) < 0.01 && SaySound.Length(P("없는 파일.wav")) == TimeSpan.Zero, null);
        }

        /// 시험용 WAV(머리 44바이트 + seconds초 만큼의 빈 소리). 소리를 내지 않으므로 내용은 비워 둔다.
        static string SayFakeWav(string name, double seconds)
        {
            string path = P("say_fake_" + name + ".wav");
            if (!File.Exists(path) || new FileInfo(path).Length != 44 + (long)(seconds * 48000 * 4))
            {
                using (var f = File.Create(path)) f.SetLength(44 + (long)(seconds * 48000 * 4));
            }
            return path;
        }

        /// 가짜 소리 만들기: 부른 글을 적고, block 글이면 hold가 풀릴 때까지 기다린 뒤 2초짜리 빈 WAV를 쓴다
        static Action<string, string, string> SayFakeSynth(List<string> calls, string block, ManualResetEvent hold)
        {
            return delegate (string text, string voice, string path)
            {
                lock (calls) calls.Add(text);
                if (block != null && text == block && hold != null) hold.WaitOne(5000);
                if (text == "만들기 실패") throw new UserFacingException(SaySound.NoKorean);
                if (text == "☆☆") throw new UserFacingException("읽을 글이 없어요.");
                using (var f = File.Create(path)) f.SetLength(44 + 2 * 48000 * 4);
            };
        }

        static void SayWindowChecks()
        {
            var st = AppSettings.Current;
            st.SayPhrases = null;
            st.SayVoice = "";
            SayWindow.ScreenForTest = new Rect(-21000, -21000, 1600, 900);
            var calls = new List<string>();
            var hold = new ManualResetEvent(false);
            const string slow = "물 마시고 올게요.";
            SaySound.SynthForTest = SayFakeSynth(calls, slow, hold);
            var plays = new List<string>();
            string playFail = null;
            SaySound.PlayForTest = delegate (string wav)
            {
                plays.Add(wav);
                return playFail;
            };
            int stops = 0;
            SaySound.StopForTest = delegate { stops++; };

            var p = SayWindow.Place(new Rect(-1920, 0, 1280, 693.33), new Size(460, 500));
            var big = SayWindow.Place(new Rect(0, 0, 1280, 680), new Size(460, 900));
            Check("자리: 마우스가 있는 모니터(음수 좌표·150%)의 가운데, 넘치면 화면 안쪽 끝에", Math.Abs(p.X - (-1920 + 410)) < 1 && Math.Abs(p.Y - 97) < 1 && big.Y == 8, p + " / " + big);

            var w = SayWindow.ForTest();
            w.ShowActivated = false;
            w.Show();
            try
            {
                // 열자마자 목록 소리를 미리 만든다
                Pump(delegate { return SayList.Defaults.All(x => SaySound.Ready(x, null, true)); }, 3000);
                Check("창: 처음 문장 다섯 개가 큰 단추로, 화면 안에 놓이고 미리 만들어 둔다", w.PhrasesForTest.Count == 5 && w.ButtonForTest(0).ActualHeight >= 56 && w.Left < -15000 && w.Top < -15000 && SayList.Defaults.All(x => SaySound.Ready(x, null, true)),
                    w.ButtonForTest(0).ActualHeight + " · " + w.Left + "," + w.Top);
                Check("창: 긴 문장은 한 줄에 줄임표로", w.PhraseTextForTest(0).TextTrimming == TextTrimming.CharacterEllipsis && w.PhraseTextForTest(0).TextWrapping == TextWrapping.NoWrap && w.ListMaxHeightForTest <= 900 - 200, null);

                // 번호 키: 글 칸 밖에서만 말한다
                calls.Clear();
                bool inBox = w.HandleKey(Key.D1, ModifierKeys.None, true);
                PumpUi(80);
                bool none = plays.Count == 0;
                bool took = w.HandleKey(Key.D2, ModifierKeys.None, false);
                Pump(delegate { return plays.Count > 0; }, 2000);
                Check("번호 키: 글 칸에 포커스가 있으면 글자로 두고, 밖에서는 그 번호 문장을 말한다", !inBox && none && took && plays.Count == 1 && w.SpeakingForTest == "자리에 앉으세요." && w.BadgeForTest(1) == "말하는 중" && SaySound.Speaking,
                    plays.Count + "번 · " + w.SpeakingForTest);
                bool numpad = w.HandleKey(Key.NumPad5, ModifierKeys.None, false);
                Pump(delegate { return plays.Count > 1; }, 2000);
                bool ctrl = w.HandleKey(Key.D3, ModifierKeys.Control, false);
                bool beyond = w.HandleKey(Key.D9, ModifierKeys.None, false);
                PumpUi(80);
                Check("번호 키: 숫자판도 되고, 새 문장은 하던 말을 끊고 말한다. Ctrl과 함께·없는 번호는 말하지 않는다", numpad && plays.Count == 2 && w.SpeakingForTest == "참 잘했어요." && stops > 0 && !ctrl && beyond && plays.Count == 2, plays.Count + "번");

                // Esc: 말하는 중이면 멈추기만, 한 번 더 누르면 닫기
                w.HandleKey(Key.Escape, ModifierKeys.None, false);
                bool stillOpen = !w.ClosedForTest && w.SpeakingForTest == null && !SaySound.Speaking && w.BadgeForTest(4) == "";
                Check("Esc: 말하는 중이면 말만 멈추고 창은 그대로", stillOpen, w.SpeakingForTest);

                // 글 칸 + Enter: 한글 조합 중 Enter처럼 마지막 글자가 늦게 들어와도 다 읽는다
                var box = w.BoxForTest;
                box.Text = "숙제는 내일까";
                box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(box), 0, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                box.Text = "숙제는 내일까지";
                Pump(delegate { return plays.Count > 2; }, 2000);
                Check("글 칸: Enter를 누르면 쓴 글을 말한다(마지막 글자까지)", plays.Count == 3 && w.SpeakingForTest == "숙제는 내일까지" && calls.Contains("숙제는 내일까지") && !calls.Contains("숙제는 내일까") && w.PhrasesForTest.Count == 5, w.SpeakingForTest);
                Check("글 칸: 목록에 없는 글의 소리는 오래 두는 캐시가 아니라 잠깐 두는 자리에", SaySound.Ready("숙제는 내일까지", null, false) && !SaySound.Ready("숙제는 내일까지", null, true), null);

                // [+]: 쓴 문장을 목록에 더한다(설정에 남는다). 만드는 데 오래 걸리면 '준비 중', 새로 누르면 앞의 것은 버린다.
                box.Text = slow;
                w.AddForTest();
                PumpUi(60);
                bool added = w.PhrasesForTest.Count == 6 && w.PhrasesForTest[5] == slow && st.SayPhrases != null && st.SayPhrases.Count == 6 && box.Text == "" && w.StatusForTest.Contains("6번");
                int before = plays.Count;
                w.HandleKey(Key.D6, ModifierKeys.None, false);
                PumpUi(100);
                bool ready = w.BadgeForTest(5) == "준비 중";
                w.HandleKey(Key.D1, ModifierKeys.None, false);
                PumpUi(60);
                hold.Set();
                Pump(delegate { return plays.Count > before; }, 3000);
                PumpUi(200);
                Check("[+]: 쓴 문장을 목록 끝에 더하고 설정에 남긴다", added, w.StatusForTest);
                Check("준비 중: 소리를 만드는 동안 단추에 보이고, 그새 다른 문장을 누르면 앞의 것은 말하지 않는다", ready && plays.Count == before + 1 && w.SpeakingForTest == "조용히 하세요." && w.BadgeForTest(5) == "",
                    "준비 " + ready + " · " + (plays.Count - before) + "번 · " + w.SpeakingForTest);

                box.Text = "  참 잘했어요. ";
                w.AddForTest();
                Check("[+]: 이미 있는 문장은 더하지 않고 알린다", w.PhrasesForTest.Count == 6 && w.StatusForTest.Contains("이미"), w.StatusForTest);
                box.Text = "";
                w.AddForTest();
                Check("[+]: 빈 칸이면 쓰라고 알린다", w.PhrasesForTest.Count == 6 && w.StatusForTest.Contains("써 주세요"), w.StatusForTest);

                // 지우기
                bool hadSound = SaySound.Ready("조용히 하세요.", null, true);
                w.RemoveForTest(0);
                Check("지우기: 그 문장만 빠지고 번호가 당겨지며 설정에 남는다", w.PhrasesForTest.Count == 5 && w.PhrasesForTest[0] == "자리에 앉으세요." && st.SayPhrases.Count == 5 && st.SayPhrases[0] == "자리에 앉으세요.", string.Join("/", w.PhrasesForTest));
                Check("지우기: 지운 문장의 소리 파일도 지운다", hadSound && !SaySound.Ready("조용히 하세요.", null, true) && SaySound.Ready("자리에 앉으세요.", null, true), null);

                // 소리를 못 낼 때·만들지 못할 때: 꺼지지 않고 창에 한 줄로
                playFail = SaySound.NoDevice;
                w.HandleKey(Key.D1, ModifierKeys.None, false);
                Pump(delegate { return w.StatusForTest.Length > 0; }, 2000);
                Check("소리 장치가 없으면 창에 한 줄로 알리고 그대로 열려 있다", w.StatusForTest == SaySound.NoDevice && !w.ClosedForTest && w.SpeakingForTest == null, w.StatusForTest);
                playFail = null;
                box.Text = "만들기 실패";
                box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(box), 0, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                Pump(delegate { return w.StatusForTest.Contains("한국어"); }, 2000);
                Check("한국어 윈도우 목소리가 없으면 쉬운 말로 알린다", w.StatusForTest == SaySound.NoKorean && !w.ClosedForTest, w.StatusForTest);

                // 다 지우면 빈 목록 그대로(처음 문장이 되살아나지 않는다)
                while (w.PhrasesForTest.Count > 0) w.RemoveForTest(0);
                int playsNow = plays.Count;
                bool k1 = w.HandleKey(Key.D1, ModifierKeys.None, false);
                PumpUi(80);
                Check("다 지우면 빈 목록이 남고, 번호 키는 아무것도 말하지 않는다", st.SayPhrases != null && st.SayPhrases.Count == 0 && SayList.Get(st).Count == 0 && k1 && plays.Count == playsNow, null);

                // 말하는 중이 아니면 Esc로 닫는다
                bool onceThere = Directory.Exists(SaySound.OnceDir) && Directory.GetFiles(SaySound.OnceDir).Length > 0;
                w.HandleKey(Key.Escape, ModifierKeys.None, false);
                Check("Esc: 말하는 중이 아니면 창을 닫는다", w.ClosedForTest, null);
                Check("창을 닫으면 글 칸에 쓴 글의 소리를 지운다", onceThere && !Directory.Exists(SaySound.OnceDir), onceThere.ToString());
            }
            finally
            {
                if (!w.ClosedForTest) w.Close();
                hold.Set();
                SaySound.Stop();
            }

            // 다시 열면 빈 목록 그대로, 20개를 채우면 더 넣지 않는다
            st.SayPhrases = Enumerable.Range(1, 20).Select(i => "문장 " + i).ToList();
            var w2 = SayWindow.ForTest();
            w2.ShowActivated = false;
            w2.Show();
            try
            {
                PumpUi(100);
                w2.BoxForTest.Text = "스물한 번째";
                w2.AddForTest();
                Check("20개가 차면 더하지 않고 까닭을 알린다(열 번째부터는 번호 없이 스크롤)", w2.PhrasesForTest.Count == 20 && w2.StatusForTest.Contains("20개"), w2.StatusForTest);
            }
            finally
            {
                w2.Close();
            }
            st.SayPhrases = null;
        }

        /// 창 자리: 처음 한 번만 가운데. 그 뒤로 높이가 바뀌어도 옮겨 둔 자리를 지키고, 아래로 넘칠 때만 위로 민다.
        static void SayPlaceChecks()
        {
            var st = AppSettings.Current;
            st.SayPhrases = null;
            var area = new Rect(-21000, -21000, 1600, 900);
            SayWindow.ScreenForTest = area;
            SaySound.SynthForTest = SayFakeSynth(new List<string>(), null, null);
            var k = SayWindow.Keep(area, new Point(-20970, -20960), new Size(460, 500));
            var low = SayWindow.Keep(area, new Point(-20970, -20300), new Size(460, 500));
            Check("자리: 높이가 바뀌면 옮겨 둔 자리 그대로, 아래로 넘칠 때만 위로", k.X == -20970 && k.Y == -20960 && low.X == -20970 && low.Y == -21000 + 900 - 500 - 8, k + " / " + low);
            var w = SayWindow.ForTest();
            w.ShowActivated = false;
            w.Show();
            try
            {
                PumpUi(150);
                w.Left = -20970;
                w.Top = -20960;
                double h = w.ActualHeight;
                w.BoxForTest.Text = "구석에서 더한 문장";
                w.AddForTest();
                PumpUi(150);
                // 화면 배율 125%·150%에서는 창 자리가 장치 픽셀로 맞춰져 1 미만 어긋난다
                bool stay = w.ActualHeight > h && Math.Abs(w.Left + 20970) < 1 && Math.Abs(w.Top + 20960) < 1;
                w.Top = -21000 + 900 - w.ActualHeight - 10;
                w.BoxForTest.Text = "아래에서 더한 문장";
                w.AddForTest();
                PumpUi(150);
                Check("자리: 구석으로 옮긴 창은 문장을 더해도 가운데로 돌아가지 않고, 아래로 넘치면 위로만 민다", stay && Math.Abs(w.Left + 20970) < 1 && w.Top + w.ActualHeight <= area.Bottom - 7.5,
                    w.Left + "," + w.Top + " · " + w.ActualHeight);
            }
            finally
            {
                w.Close();
                st.SayPhrases = null;
            }
        }

        /// 미리 만들기 중에 누르면: 하던 한 문장만 마치고 누른 문장을 먼저, 연달아 누르면 마지막 것만. 말이 시작되면 남은 미리 만들기를 잇는다.
        /// 한 문장이 안 되면(읽을 글 없음) 그 문장만 건너뛴다.
        static void SayOrderChecks()
        {
            var st = AppSettings.Current;
            st.SayPhrases = new List<string> { "가 문장", "나 문장", "☆☆", "라 문장", "마 문장" };
            SayWindow.ScreenForTest = new Rect(-21000, -21000, 1600, 900);
            var calls = new List<string>();
            var hold = new ManualResetEvent(false);
            SaySound.SynthForTest = SayFakeSynth(calls, "가 문장", hold);
            var plays = new List<string>();
            SaySound.PlayForTest = delegate (string wav)
            {
                plays.Add(wav);
                return null;
            };
            SaySound.StopForTest = delegate { };
            var w = SayWindow.ForTest();
            w.ShowActivated = false;
            w.Show();
            try
            {
                Pump(delegate { lock (calls) return calls.Contains("가 문장"); }, 2000);
                w.HandleKey(Key.D4, ModifierKeys.None, false);
                w.HandleKey(Key.D5, ModifierKeys.None, false);
                PumpUi(80);
                hold.Set();
                Pump(delegate { return plays.Count > 0; }, 3000);
                Pump(delegate { return SaySound.Ready("라 문장", null, true) && SaySound.Ready("나 문장", null, true); }, 3000);
                PumpUi(80);
                List<string> got;
                lock (calls) got = calls.ToList();
                Check("차례: 미리 만들기 중에 누르면 하던 한 문장 뒤에 누른 문장을 먼저, 연달아 누르면 마지막 것만 만들어 말한다", got.Count >= 2 && got[0] == "가 문장" && got[1] == "마 문장" && got.IndexOf("라 문장") > 1 && plays.Count == 1 && w.SpeakingForTest == "마 문장",
                    string.Join(",", got) + " · " + plays.Count + "번");
                Check("미리 만들기: 읽을 글이 없는 문장 하나는 건너뛰고 나머지는 만든다(창을 열 때 알리지 않는다)", got.Contains("☆☆") && SaySound.Ready("나 문장", null, true) && SaySound.Ready("라 문장", null, true) && !SaySound.Ready("☆☆", null, true) && w.StatusForTest == "",
                    w.StatusForTest);
                w.HandleKey(Key.D3, ModifierKeys.None, false);
                Pump(delegate { return w.StatusForTest.Length > 0; }, 2000);
                Check("미리 만들기: 건너뛴 문장은 누를 때 까닭을 알린다", w.StatusForTest.Contains("읽을 글"), w.StatusForTest);
            }
            finally
            {
                hold.Set();
                w.Close();
                SaySound.PlayForTest = null;
                SaySound.StopForTest = null;
                st.SayPhrases = null;
            }
        }

        /// 자연스러운 목소리가 한 번 안 되면 창을 닫거나 목소리를 바꿀 때까지 윈도우 목소리로, 알림은 처음 한 번만
        static void SayNaturalChecks()
        {
            var used = new List<string>();
            SaySound.SynthForTest = delegate (string text, string voice, string path)
            {
                used.Add(voice ?? "윈도우");
                if (NaturalVoices.IsNatural(voice)) throw new NaturalVoiceException("자연스러운 목소리를 열지 못했어요.", "시험이라서");
                using (var f = File.Create(path)) f.SetLength(44 + 4800);
            };
            SaySound.ResetNatural();
            string n1, n2, n3;
            SaySound.Make("첫 문장", "st:F1", false, out n1);
            SaySound.Make("둘째 문장", "st:F1", false, out n2);
            bool broken = SaySound.NaturalBroken;
            SaySound.ResetNatural();
            SaySound.Make("셋째 문장", "st:F1", false, out n3);
            Check("자연스러운 목소리: 한 번 안 되면 다음부터 바로 윈도우 목소리로, 알림은 한 번만. 다시 써 보면 또 해 본다", string.Join(",", used) == "st:F1,윈도우,윈도우,st:F1,윈도우" && n1 != null && n2 == null && n3 != null && broken,
                string.Join(",", used));
            SayWindow.ScreenForTest = new Rect(-21000, -21000, 1600, 900);
            var w = SayWindow.ForTest();
            w.ShowActivated = false;
            w.Show();
            PumpUi(60);
            bool stillBroken = SaySound.NaturalBroken;
            w.Close();
            Check("자연스러운 목소리: 창을 닫으면 다시 써 본다", stillBroken && !SaySound.NaturalBroken, null);
            SaySound.ClearOnce();
            SaySound.SynthForTest = null;
        }

        static void SaySettingsWindowChecks()
        {
            var st = AppSettings.Current;
            st.CaptureKeys = null;
            st.SayPhrases = null;
            st.SayVoice = "";
            SettingsWindow.Demo = true;
            SettingsWindow.DemoState = "";
            var w = new SettingsWindow("say");
            // 키 누름을 흉내 내려고 화면 밖에 띄운다(포커스를 가져가지 않음)
            w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Left = -21000;
            w.Top = -21000;
            w.ShowActivated = false;
            w.Show();
            try
            {
                Check("설정 창: '대신 말하기' 쪽에 단축키 Ctrl + Alt + M과 문장 다섯 줄", Array.IndexOf(SettingsWindow.PageIds, "say") >= 0 && w.CaptureKeyTextForTest("say") == "Ctrl + Alt + M" && w.SayRowCountForTest == 5 && w.SayRowBoxForTest(0).Text == "조용히 하세요.",
                    w.CaptureKeyTextForTest("say") + " · " + w.SayRowCountForTest);
                Check("설정 창: 자연스러운 목소리는 받아 둔 PC에서만 고를 수 있다", w.SayNaturalEnabledForTest == NaturalVoices.Ready(), NaturalVoices.Ready() ? "받아 둠" : "안 받음");
                w.SayAddForTest("참 잘했어요.");
                bool dup = w.SayNoteForTest.Contains("이미") && w.SayRowCountForTest == 5;
                w.SayAddForTest("손을 씻고 오세요.");
                Check("설정 창: 같은 규칙으로 더한다(겹친 문장은 알림)", dup && w.SayRowCountForTest == 6 && SayList.Get(st).Count == 6, w.SayNoteForTest);

                // 한글 조합 중 Enter: 마지막 글자가 늦게 들어와도 한 번에 고친다. 줄을 다시 그리지 않는다.
                var b0 = w.SayRowBoxForTest(0);
                b0.Text = "조용히 해 주세";
                b0.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(b0), 0, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                b0.Text = "조용히 해 주세요.";
                PumpUi(80);
                Check("설정 창: 문장 칸에서 한글 조합 중 Enter도 마지막 글자까지 한 번에 고친다", SayList.Get(st)[0] == "조용히 해 주세요." && w.SayRowBoxForTest(0) == b0 && SayList.Get(st).Count == 6, SayList.Get(st)[0]);

                // 그새 목록이 바뀌어도(앞에 문장이 끼어듦) [X]는 줄 번호가 아니라 그 줄의 글을 지운다
                st.SayPhrases = new[] { "끼어든 문장" }.Concat(SayList.Get(st)).ToList();
                w.SayRowDeleteForTest(0).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                var left = SayList.Get(st);
                Check("설정 창: 지우기는 줄 번호가 아니라 그 줄의 글로 찾는다(다른 문장을 지우지 않는다)", left.Count == 6 && left[0] == "끼어든 문장" && !left.Contains("조용히 해 주세요."), string.Join("/", left));

                // 글을 고친 채 [X]를 누르면: 칸을 나오며 고친 글이 남고, 줄을 다시 그리지 않아 누른 [X]가 그대로 눌린다
                var b1 = w.SayRowBoxForTest(1);
                var x1 = w.SayRowDeleteForTest(1);
                b1.Text = "고친 뒤 지울 문장";
                b1.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, b1, x1) { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
                bool edited = SayList.Get(st).Contains("고친 뒤 지울 문장") && w.SayRowDeleteForTest(1) == x1 && x1.Parent != null;
                x1.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Check("설정 창: 글을 고친 채 [X]를 누르면 첫 클릭에 그 줄이 지워진다", edited && !SayList.Get(st).Contains("고친 뒤 지울 문장") && SayList.Get(st).Count == 5, string.Join("/", SayList.Get(st)));
                w.TakeKey("say", Key.Enter, ModifierKeys.None, false);
                w.TakeKey("say", Key.K, ModifierKeys.Control | ModifierKeys.Alt, false);
                w.TakeKey("say", Key.K, ModifierKeys.Control | ModifierKeys.Alt, true);
                Check("설정 창: 단축키 칸에서 다른 키로 바꾼다", CaptureKeys.TextOf("say") == "Ctrl+Alt+K" && w.CaptureKeyTextForTest("say") == "Ctrl + Alt + K" && CaptureKeys.PausedForTest == 0, CaptureKeys.TextOf("say"));
                // X로 닫으면 목소리·단축키는 열 때 값으로(문장은 누르는 즉시 남는다)
                st.SayVoice = "st:F2";
                SettingsWindow.Demo = false;
                w.Close();
                Check("설정 창: X로 닫으면 목소리·단축키는 열 때 값으로, 문장은 그대로", (st.SayVoice ?? "") == "" && CaptureKeys.TextOf("say") == "Ctrl+Alt+M" && SayList.Get(st).Count == 5, st.SayVoice + " · " + CaptureKeys.TextOf("say"));
            }
            finally
            {
                SettingsWindow.Demo = false;
                if (w.IsLoaded) w.Close();
                st.SayPhrases = null;
                st.CaptureKeys = null;
                st.SayVoice = "";
            }
        }

        /// 소리를 내지 않고, 윈도우 한국어 목소리로 WAV가 만들어지는지(파일 길이)만 본다
        static void SayRealVoiceCheck()
        {
            SaySound.SynthForTest = null;
            if (!SaySound.HasKoreanVoice())
            {
                Cli.Print("       참고: 이 PC에 한국어 윈도우 목소리가 없어 진짜 소리 만들기는 건너뜀");
                return;
            }
            try
            {
                string note;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                string wav = SaySound.Make("시험으로 만든 문장이에요.", null, true, out note);
                long first = sw.ElapsedMilliseconds;
                sw.Restart();
                string again = SaySound.Make("시험으로 만든 문장이에요.", null, true, out note);
                long second = sw.ElapsedMilliseconds;
                double secs = SaySound.Length(wav).TotalSeconds;
                Check("윈도우 목소리: 소리 없이 WAV를 만들고(1~10초), 두 번째는 만든 파일을 다시 쓴다", File.Exists(wav) && secs > 1 && secs < 10 && again == wav && wav == SaySound.PathOf("시험으로 만든 문장이에요.", null, true) && !File.Exists(wav + ".tmp") && SaySound.Ready("시험으로 만든 문장이에요.", null, true),
                    Math.Round(secs, 2) + "초 · 처음 " + first + "ms · 다시 " + second + "ms");
                // 영상 편집이 쓰는 VTts.Speak(캐시 자리에 만들고 다시 씀)는 SpeakTo로 나눈 뒤에도 같게
                string vt = VTts.Speak("시험으로 만든 문장이에요.", null, SaySound.Rate);
                string vt2 = VTts.Speak("시험으로 만든 문장이에요.", null, SaySound.Rate);
                Check("자막 음성(영상 편집): 캐시 자리에 만들고 두 번째는 다시 쓴다(대신 말하기 파일과 따로)", vt == VTts.CachePath("시험으로 만든 문장이에요.", null, SaySound.Rate) && vt2 == vt && File.Exists(vt) && vt != wav && Math.Abs(SaySound.Length(vt).TotalSeconds - secs) < 0.05,
                    Path.GetFileName(vt));
            }
            catch (Exception ex)
            {
                Check("윈도우 목소리: 소리 없이 WAV를 만든다", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void SayPictures()
        {
            var st = AppSettings.Current;
            st.SayPhrases = null;
            st.CaptureKeys = null;
            SettingsWindow.Demo = true;
            try
            {
                SayWindow.ScreenForTest = new Rect(0, 0, 1600, 900);
                DrawPicture("say_window.png", delegate { return SayWindow.Preview(""); });
                DrawPicture("say_speaking.png", delegate { return SayWindow.Preview("speaking"); });
                DrawPicture("say_error.png", delegate { return SayWindow.Preview("error"); });
                DrawPicture("say_empty.png", delegate { return SayWindow.Preview("empty"); });
                st.SayPhrases = SayList.Defaults.Concat(new[] { "모둠별로 모여 앉으세요. 의자는 조용히 옮기고, 가방은 사물함에 넣어 두세요.", "물 마시고 올게요.", "쉬는 시간이에요.", "줄을 서세요.", "발표해 볼 사람?", "다 같이 박수!" }).ToList();
                DrawPicture("say_many.png", delegate { return SayWindow.Preview(""); });
                st.SayPhrases = null;
                string path = P("say_settings.png");
                if (File.Exists(path)) File.Delete(path);
                SettingsWindow.DemoState = "";
                var sw = new SettingsWindow("say");
                Cli.SnapDetached(sw, sw.DetachForPreview(), path, sw.Width - 16);
                Check("창 그림 say_settings.png", new FileInfo(path).Length > 4000, null);
            }
            catch (Exception ex)
            {
                Check("창 그림 say_*", false, ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                SettingsWindow.Demo = false;
                SayWindow.ScreenForTest = null;
                st.SayPhrases = null;
            }
        }
    }
}
