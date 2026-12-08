// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 대신 말하기: 목이 아플 때 미리 넣어 둔 문장을 스피커로 말해 준다. 단축키(처음 값 Ctrl+Alt+M)·알림 영역에서 작은 창을 연다.
// 소리는 이 PC 안에서만 만든다(윈도우 한국어 목소리, 또는 받아 둔 자연스러운 목소리). 인터넷으로 보내는 것은 없다.
// 목록 문장의 소리는 캐시 폴더의 say에 두고 글·목소리가 같으면 다시 쓴다. 글 칸에 쓴 글의 소리는 창을 닫을 때 지운다.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace Bakkum
{
    /// 문장 목록 규칙: 20개까지, 한 문장 200자까지. 설정에 목록이 없으면(한 번도 저장하지 않음) 처음 문장 다섯 개.
    /// 다 지운 빈 목록은 빈 채로 둔다(처음 문장이 되살아나지 않게).
    static class SayList
    {
        public const int Max = 20;
        public const int MaxLength = 200;
        public static readonly string[] Defaults = { "조용히 하세요.", "자리에 앉으세요.", "선생님을 보세요.", "교과서를 펴세요.", "참 잘했어요." };

        /// 목록이 바뀌었다. 바꾼 쪽(창)을 넘겨서 자기가 바꾼 것은 다시 그리지 않게 한다.
        public static event Action<object> Changed;

        public static List<string> Get(AppSettings s)
        {
            if (s.SayPhrases == null) return Defaults.ToList();
            var r = new List<string>();
            foreach (var p in s.SayPhrases)
            {
                string c = Clean(p);
                if (c.Length == 0 || c.Length > MaxLength || r.Contains(c)) continue;
                r.Add(c);
                if (r.Count == Max) break;
            }
            return r;
        }

        /// 줄바꿈·겹친 띄어쓰기를 한 칸으로
        public static string Clean(string text)
        {
            if (text == null) return "";
            return string.Join(" ", text.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
        }

        /// list에 text(Clean한 글)를 넣을 수 없는 까닭(넣을 수 있으면 null). replacing: 고치는 줄 번호(더할 때는 -1).
        public static string Problem(List<string> list, string text, int replacing)
        {
            if (string.IsNullOrEmpty(text)) return "문장을 써 주세요.";
            if (text.Length > MaxLength) return "한 문장은 " + MaxLength + "자까지 넣을 수 있어요.";
            for (int i = 0; i < list.Count; i++)
            {
                if (i != replacing && list[i] == text) return "이미 목록에 있는 문장이에요.";
            }
            if (replacing < 0 && list.Count >= Max) return "문장은 " + Max + "개까지 넣을 수 있어요. 안 쓰는 문장을 지운 뒤 더해 주세요.";
            return null;
        }

        /// 목록을 설정에 남긴다(그림 확인 때는 남기지 않는다)
        public static void Save(List<string> list, object from)
        {
            var s = AppSettings.Current;
            var old = Get(s);
            s.SayPhrases = new List<string>(list);
            if (!SettingsWindow.Demo)
            {
                s.Save();
                // 지우거나 고쳐서 목록에서 빠진 문장의 소리도 지운다
                foreach (var gone in old.Except(list)) SaySound.Forget(gone);
            }
            var h = Changed;
            if (h != null) h(from);
        }
    }

    /// 소리 만들기와 내기. 자동 시험은 만들기·내기·멈추기를 가짜로 바꿔 끼워 진짜 소리를 내지 않는다.
    static class SaySound
    {
        /// 말 빠르기(자막 음성의 처음 값과 같다)
        public const double Rate = 1;

        public const string NoKorean = "이 PC에 한국어 윈도우 목소리가 없어요. 윈도우 설정 › 시간 및 언어 › 음성에서 한국어 목소리를 더해 주세요.";
        public const string NoDevice = "소리 장치가 없어요. 스피커나 이어폰을 연결한 뒤 다시 눌러 주세요.";
        public const string PlayFailed = "소리를 내지 못했어요. 스피커나 이어폰이 연결돼 있는지 확인해 주세요.";

        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        static extern bool PlaySound(string file, IntPtr module, uint flags);

        [DllImport("winmm.dll")]
        static extern uint waveOutGetNumDevs();

        const uint SND_ASYNC = 0x1, SND_NODEFAULT = 0x2, SND_FILENAME = 0x20000;

        /// 시험용: (글, 목소리, 쓸 자리)에 WAV를 쓴다. 진짜 목소리를 부르지 않는다.
        internal static Action<string, string, string> SynthForTest;
        /// 시험용: 소리를 내는 대신(못 냈으면 까닭, 냈으면 null)
        internal static Func<string, string> PlayForTest;
        /// 시험용: 멈추는 대신
        internal static Action StopForTest;

        /// 한 번에 하나씩 만든다(미리 만들기와 누른 문장이 같은 파일을 동시에 쓰지 않게). 창은 이것을 잡은 채 차례를 확인한다.
        internal static readonly object Gate = new object();
        static DateTime until = DateTime.MinValue;
        /// 자연스러운 목소리가 한 번 안 되면 창을 닫거나 목소리를 바꿀 때까지 윈도우 목소리로(영상 편집 VTts.Batch와 같다)
        static volatile bool naturalBroken;

        /// 설정의 목소리. 자연스러운 목소리를 고르고도 지금 이 PC에 없거나 안 되면 윈도우 목소리(null).
        public static string Voice()
        {
            string v = AppSettings.Current.SayVoice;
            return NaturalVoices.IsNatural(v) && NaturalVoices.Ready() && !naturalBroken ? v : null;
        }

        internal static bool NaturalBroken
        {
            get { return naturalBroken; }
        }

        /// 자연스러운 목소리를 다시 써 본다(창을 닫을 때·목소리를 바꿀 때)
        internal static void ResetNatural()
        {
            naturalBroken = false;
        }

        /// 보여 줄 목소리 이름
        public static string VoiceName(string voice)
        {
            return NaturalVoices.IsNatural(voice) ? "자연스러운 목소리 · " + NaturalVoices.NameOf(voice) : "윈도우 목소리";
        }

        /// 목록 문장의 소리를 두는 곳. 영상 편집의 캐시(voice)와 나눠서, 문장을 지울 때 영상 편집이 쓰는 파일을 건드리지 않는다.
        static string KeepDir
        {
            get { return Path.Combine(AppInfo.CacheDir, "say"); }
        }

        /// 글 칸에 쓰고 말한 글(목록에 없는 글)의 소리. 학생 이름이 든 글이 남지 않게 창을 닫을 때·프로그램을 켜고 끌 때 지운다.
        internal static string OnceDir
        {
            get { return Path.Combine(AppInfo.CacheDir, "say-once"); }
        }

        /// 그 글·목소리의 소리 파일 자리. keep: 목록 문장(오래 둠), 아니면 잠깐 두는 자리.
        internal static string PathOf(string text, string voice, bool keep)
        {
            return Path.Combine(keep ? KeepDir : OnceDir, Path.GetFileName(VTts.CachePath(text, voice, Rate)));
        }

        /// 이미 만들어 둔 소리가 있는지(없으면 누를 때 만든다)
        public static bool Ready(string text, string voice, bool keep)
        {
            try { return File.Exists(PathOf(text, voice, keep)); }
            catch { return false; }
        }

        /// 목록에서 지운 문장의 소리 파일을 지운다(어느 목소리로 만들었든)
        internal static void Forget(string text)
        {
            var voices = new List<string> { null };
            voices.AddRange(NaturalVoices.Styles.Select(x => NaturalVoices.Prefix + x));
            foreach (var v in voices)
            {
                try { File.Delete(PathOf(text, v, true)); }
                catch (Exception ex) { Log.Write("대신 말하기: 지운 문장의 소리 파일을 못 지움 " + ex.GetType().Name); }
            }
        }

        /// 잠깐 둔 소리(글 칸에 쓴 글)를 모두 지운다
        internal static void ClearOnce()
        {
            Util.TryDeleteDir(OnceDir);
        }

        /// text를 읽은 WAV(없으면 만든다). 오래 걸릴 수 있어 UI 스레드 밖에서 부른다.
        /// 자연스러운 목소리를 쓰지 못하면 윈도우 목소리로 만들고, 처음 한 번만 note에 알린다.
        public static string Make(string text, string voice, bool keep, out string note)
        {
            note = null;
            lock (Gate)
            {
                if (naturalBroken) voice = null;
                string path = PathOf(text, voice, keep);
                if (File.Exists(path)) return path;
                if (NaturalVoices.IsNatural(voice))
                {
                    try
                    {
                        Write(text, voice, path);
                        return path;
                    }
                    catch (NaturalVoiceException ex)
                    {
                        Log.Write("대신 말하기: 자연스러운 목소리가 안 돼 윈도우 목소리로(" + ex.Because + ")");
                        naturalBroken = true;
                        note = "자연스러운 목소리를 쓰지 못해서 윈도우 목소리로 말해요.";
                        path = PathOf(text, null, keep);
                        if (File.Exists(path)) return path;
                    }
                }
                if (SynthForTest == null && !HasKoreanVoice()) throw new UserFacingException(NoKorean);
                Write(text, null, path);
                return path;
            }
        }

        /// 같은 폴더의 임시 이름(.tmp)에 다 쓴 뒤 옮긴다(도중에 꺼져도 반쯤 쓴 WAV가 소리 파일로 남지 않게)
        static void Write(string text, string voice, string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + ".tmp";
            try
            {
                var fake = SynthForTest;
                if (fake != null) fake(text, voice, tmp);
                else VTts.SpeakTo(text, voice, Rate, tmp);
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); }
                catch { }
            }
        }

        /// 윈도우 한국어 목소리가 있는지(없으면 영어 목소리가 한글을 엉뚱하게 읽는다)
        internal static bool HasKoreanVoice()
        {
            try
            {
                return VTts.Voices().Any(v => v.Korean && !v.Natural);
            }
            catch (Exception ex)
            {
                Log.Write("대신 말하기: 목소리 목록 실패 " + ex.GetType().Name);
                return false;
            }
        }

        /// 말하는 중인지(소리 길이로 어림한다)
        public static bool Speaking
        {
            get { return DateTime.UtcNow < until; }
        }

        /// 소리를 낸다(하던 말은 끊는다). 못 냈으면 까닭, 냈으면 null.
        public static string Play(string wav)
        {
            Stop();
            string why;
            var fake = PlayForTest;
            if (fake != null) why = fake(wav);
            else
            {
                try
                {
                    if (waveOutGetNumDevs() == 0) why = NoDevice;
                    else why = PlaySound(wav, IntPtr.Zero, SND_ASYNC | SND_FILENAME | SND_NODEFAULT) ? null : PlayFailed;
                }
                catch (Exception ex)
                {
                    Log.Write("대신 말하기: 소리 내기 실패 " + ex.GetType().Name);
                    why = PlayFailed;
                }
            }
            if (why == null) until = DateTime.UtcNow + Length(wav);
            else Log.Write("대신 말하기: 소리를 내지 못함");
            return why;
        }

        public static void Stop()
        {
            bool was = Speaking;
            until = DateTime.MinValue;
            var fake = StopForTest;
            if (fake != null)
            {
                fake();
                return;
            }
            if (!was) return;
            try { PlaySound(null, IntPtr.Zero, 0); }
            catch (Exception ex) { Log.Write("대신 말하기: 멈추기 실패 " + ex.GetType().Name); }
        }

        /// 만든 WAV(48kHz 두 줄 16비트)의 길이
        internal static TimeSpan Length(string wav)
        {
            try
            {
                long bytes = new FileInfo(wav).Length - 44;
                return TimeSpan.FromSeconds(Math.Max(0, bytes) / (AudioTrack.Rate * 4.0));
            }
            catch
            {
                return TimeSpan.Zero;
            }
        }
    }

    /// 대신 말하기 창: 문장 단추(앞 아홉 개는 1~9) + 아무 문장이나 쓰는 칸.
    /// 말하는 동안에도 열려 있어 이어서 누를 수 있고, 새 문장을 누르면 하던 말을 끊는다.
    sealed class SayWindow : Window
    {
        public const string Label = "대신 말하기";

        static SayWindow current;

        /// 시험용: 마우스가 있는 모니터의 작업 영역(화면 점) 대신
        internal static Rect? ScreenForTest;

        readonly bool preview;
        readonly StackPanel rows = new StackPanel();
        readonly ScrollViewer scroll;
        readonly TextBox box;
        readonly TextBlock status;
        readonly Border voiceTag;
        readonly DispatcherTimer tick;
        readonly List<Button> buttons = new List<Button>();
        readonly List<TextBlock> badges = new List<TextBlock>();
        readonly HashSet<string> busy = new HashSet<string>();
        readonly Action<object> listChanged;
        readonly Action settingsChanged;
        List<string> phrases;
        Rect work;
        /// work가 있는 모니터의 배율(창 좌표 한 점이 몇 픽셀인지)
        double workScale;
        /// 누른 차례. 새로 누르면 앞에서 만들던 소리는 버린다. 미리 만들기도 차례가 바뀌면 멈춘다.
        int ticket, prepareTicket;
        /// 지금 말하는(또는 소리를 만드는) 문장
        string speaking;
        /// 설정에서 본 목소리(바뀌면 자연스러운 목소리를 다시 써 본다)
        string lastVoice;
        volatile bool closed;
        bool waiting, boxQueued, placed;
        int hot = -1;

        public static bool IsOpen
        {
            get { return current != null; }
        }

        /// 시험용: 창이 앞에 있는지(IsActive) 대신
        internal static Func<bool> ActiveForTest;
        /// 시험용: 창을 여는 도중에 실패하게
        internal static bool FailForTest;

        /// 단축키: 닫혀 있으면 열고, 앞에 있으면 닫고, 열려 있지만 뒤에 있으면 앞으로 가져온다(번호 키가 먹게)
        public static void Toggle()
        {
            Toggle(false);
        }

        /// fromMenu: 알림 영역 메뉴. 열려 있으면 메뉴 글('대신 말하기 닫기')대로 늘 닫는다.
        /// 예외가 나도 프로그램이 꺼지지 않게 기록과 알림 한 줄로 끝낸다.
        public static void Toggle(bool fromMenu)
        {
            try
            {
                if (FailForTest) throw new InvalidOperationException("시험");
                if (current != null)
                {
                    bool active = ActiveForTest != null ? ActiveForTest() : current.IsActive;
                    if (fromMenu || active) current.Close();
                    else if (!Cli.Active) current.Activate();
                    return;
                }
                var w = new SayWindow(false);
                current = w;
                // 자동 시험에서는 화면 밖에 띄우고 포커스를 가져가지 않는다
                w.ShowActivated = !Cli.Active;
                Dpi.Put(w, w.workScale);
                w.Show();
                if (!Cli.Active) w.Activate();
            }
            catch (Exception ex)
            {
                Log.Write("대신 말하기: 창을 열고 닫지 못함 " + ex.GetType().Name);
                if (current != null && !current.IsVisible) current = null;
                App.Notify(Label, "창을 열지 못했어요. 다시 눌러 보고, 계속 안 되면 바꿈을 다시 켜 주세요.", true);
            }
        }

        /// 시험용: 지금 열린 창
        internal static SayWindow CurrentForTest
        {
            get { return current; }
        }

        /// 그림 확인용 창. state: ""(처음) · speaking(말하는 중 + 준비 중) · empty(빈 목록) · error(소리 장치 없음)
        public static SayWindow Preview(string state)
        {
            var w = new SayWindow(true);
            if (state == "empty")
            {
                w.phrases = new List<string>();
                w.Rebuild();
            }
            else if (state == "speaking" && w.phrases.Count > 3)
            {
                w.speaking = w.phrases[1];
                w.busy.Add(w.phrases[3]);
                w.box.Text = "물 마시고 올게요.";
                w.Paint();
            }
            else if (state == "error") w.ShowStatus(SaySound.NoDevice, true);
            return w;
        }

        SayWindow(bool preview)
        {
            this.preview = preview;
            Title = Label + " · " + AppInfo.Name;
            Width = 460;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Theme.Polish(this);
            try { Icon = App.WindowIcon; } catch { }

            work = WorkAt(MenuWindow.CursorPx(), out workScale);
            phrases = SayList.Get(AppSettings.Current);

            var stack = new StackPanel();
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
            var chip = Theme.GlyphChip("wave", Theme.Teal, 38);
            chip.Margin = new Thickness(0, 0, 12, 0);
            DockPanel.SetDock(chip, Dock.Left);
            head.Children.Add(chip);
            voiceTag = Theme.Tag(SaySound.VoiceName(preview ? null : SaySound.Voice()), Theme.Teal);
            voiceTag.Margin = new Thickness(10, 0, 0, 0);
            DockPanel.SetDock(voiceTag, Dock.Right);
            head.Children.Add(voiceTag);
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(Theme.Text(Label, 19, FontWeights.Bold, Theme.Ink));
            var sub = Theme.MetaLabel("번호나 문장을 누르면 말해요.");
            sub.Margin = new Thickness(0, 1, 0, 0);
            words.Children.Add(sub);
            head.Children.Add(words);
            stack.Children.Add(head);

            // 문장이 많으면 목록만 스크롤된다(창은 화면 안에)
            scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = rows, Focusable = false, Padding = new Thickness(0, 4, 0, 4) };
            scroll.MaxHeight = Math.Max(180, work.Height - 300);
            stack.Children.Add(scroll);

            status = Theme.Text("", 13.5, FontWeights.Bold, Theme.Coral.DeepBrush);
            status.Margin = new Thickness(2, 10, 0, 0);
            status.Visibility = Visibility.Collapsed;
            stack.Children.Add(status);

            var input = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
            var add = new Button
            {
                Style = Theme.GetStyle("Line"),
                Width = 50,
                Height = 50,
                Padding = new Thickness(0),
                Margin = new Thickness(8, 0, 0, 0),
                ToolTip = "쓴 문장을 목록에 더하기",
                Content = Theme.Glyph("plus", 20, Theme.Ink, 2.2)
            };
            System.Windows.Automation.AutomationProperties.SetName(add, "쓴 문장을 목록에 더하기");
            add.Click += delegate { AddFromBox(); };
            DockPanel.SetDock(add, Dock.Right);
            input.Children.Add(add);
            box = new TextBox
            {
                Style = Theme.GetStyle("TextField"),
                Height = 50,
                FontSize = 18,
                MaxLength = SayList.MaxLength,
                Tag = "아무 말이나 쓰고 Enter"
            };
            System.Windows.Automation.AutomationProperties.SetName(box, "말할 문장 쓰기");
            box.PreviewKeyDown += delegate (object sender, KeyEventArgs e)
            {
                if (CaptureKeys.RealKey(e) != Key.Enter || Keyboard.Modifiers != ModifierKeys.None) return;
                // 한글을 조합하던 중의 Enter는 IME가 마지막 글자를 칸에 넣게 두고(Handled로 막지 않는다), 넣은 뒤에 읽는다
                if (e.Key == Key.Enter) e.Handled = true;
                QueueBoxSpeak();
            };
            input.Children.Add(box);
            stack.Children.Add(input);

            var hint = Theme.MetaLabel("1~9 말하기 · Enter 쓴 글 말하기 · Esc 멈추기·닫기");
            hint.Margin = new Thickness(2, 10, 0, 0);
            stack.Children.Add(hint);

            var card = Theme.Card(stack, 18);
            card.Margin = new Thickness(12);
            Content = card;

            Rebuild();

            // 처음 자리는 어림으로 두고, 크기가 처음 정해지면 마우스가 있는 모니터 가운데로.
            // 그 뒤로 높이가 바뀌면(문장을 더하거나 지움) 사용자가 옮겨 둔 자리를 지키고, 화면 아래로 넘칠 때만 위로 민다.
            Left = work.Left + (work.Width - Width) / 2;
            Top = work.Top + work.Height * 0.25;
            SizeChanged += delegate
            {
                // 그림 확인 때는 찍는 쪽이 화면 밖에 둔다
                if (preview) return;
                var size = new Size(ActualWidth, ActualHeight);
                var at = placed ? Keep(WorkHere(), new Point(Left, Top), size) : Place(work, size);
                placed = true;
                Left = at.X;
                Top = at.Y;
            };

            tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            tick.Tick += delegate
            {
                if (waiting || SaySound.Speaking) return;
                tick.Stop();
                if (speaking == null) return;
                speaking = null;
                Paint();
            };

            if (preview) return;
            listChanged = delegate (object from)
            {
                if (from == this) return;
                phrases = SayList.Get(AppSettings.Current);
                Rebuild();
                Prepare();
            };
            SayList.Changed += listChanged;
            lastVoice = AppSettings.Current.SayVoice ?? "";
            settingsChanged = delegate
            {
                string v = AppSettings.Current.SayVoice ?? "";
                if (v != lastVoice)
                {
                    lastVoice = v;
                    SaySound.ResetNatural();
                }
                var t = voiceTag.Child as TextBlock;
                if (t != null) t.Text = Theme.Keep(SaySound.VoiceName(SaySound.Voice()));
                Prepare();
            };
            AppSettings.Changed += settingsChanged;
            Loaded += delegate
            {
                // 번호 키가 바로 듣게 첫 문장 단추에 포커스(글 칸에 두면 번호가 글자로 들어간다). 자동 시험은 포커스를 건드리지 않는다.
                if (!Cli.Active)
                {
                    if (buttons.Count > 0) buttons[0].Focus();
                    else box.Focus();
                }
                Prepare();
            };
            Closed += delegate
            {
                closed = true;
                tick.Stop();
                SayList.Changed -= listChanged;
                AppSettings.Changed -= settingsChanged;
                if (current == this) current = null;
                SaySound.ResetNatural();
                // 글 칸에 쓴 글의 소리는 남기지 않는다(만드는 중이던 것은 다음에 켤 때 지운다)
                SaySound.ClearOnce();
                // 자연스러운 목소리 엔진이 쥔 메모리(약 1GB)를 돌려준다. 영상 편집이 쓰는 중이면 그대로 둔다.
                if (NaturalVoiceEngine.Loaded && !Application.Current.Windows.OfType<VideoEditor>().Any()) NaturalVoiceEngine.Release();
            };
        }

        /// 창을 작업 영역 안, 가운데에 둔다(넘치면 왼쪽 위 끝에 맞춘다)
        internal static Point Place(Rect area, Size size)
        {
            double x = area.Left + (area.Width - size.Width) / 2;
            double y = area.Top + (area.Height - size.Height) / 2;
            x = Math.Max(area.Left + 8, Math.Min(x, area.Right - size.Width - 8));
            y = Math.Max(area.Top + 8, Math.Min(y, area.Bottom - size.Height - 8));
            return new Point(Math.Round(x), Math.Round(y));
        }

        /// 옮겨 둔 자리를 지키고, 화면 아래로 넘칠 때만 위로 민다
        internal static Point Keep(Rect area, Point at, Size size)
        {
            double y = at.Y;
            if (y + size.Height > area.Bottom - 8) y = Math.Max(area.Top + 8, area.Bottom - size.Height - 8);
            return new Point(at.X, Math.Round(y));
        }

        /// 창 왼쪽 위가 있는 모니터의 작업 영역(이 창의 좌표: 창이 있는 모니터의 배율로 나눈 픽셀)
        Rect WorkHere()
        {
            double s = Dpi.Of(this), there;
            return WorkAt(new System.Drawing.Point((int)((Left + 20) * s), (int)((Top + 20) * s)), out there);
        }

        /// 실제 픽셀 한 점이 있는 모니터의 작업 영역(그 모니터의 창 좌표)과 그 모니터의 배율
        static Rect WorkAt(System.Drawing.Point px, out double scale)
        {
            if (ScreenForTest != null)
            {
                scale = Dpi.At(px);
                return ScreenForTest.Value;
            }
            return Dpi.WorkAreaAt(px, out scale);
        }

        // ── 문장 단추 ──

        static ControlTemplate phraseTemplate;

        /// 문장 단추 모양: 둥근 색종이 한 장. 안의 줄(번호 · 문장 · 상태)이 가로로 꽉 차게 둔다.
        static ControlTemplate PhraseTemplate()
        {
            if (phraseTemplate != null) return phraseTemplate;
            var f = Theme.FocusColor;
            string ring = "#" + f.R.ToString("x2") + f.G.ToString("x2") + f.B.ToString("x2");
            phraseTemplate = (ControlTemplate)XamlReader.Parse(
                "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>"
                + "<Grid x:Name='Root' RenderTransformOrigin='0.5,0.5'>"
                + "<Border x:Name='Ring' BorderBrush='" + ring + "' BorderThickness='2' CornerRadius='" + Look.R(18).ToString(System.Globalization.CultureInfo.InvariantCulture) + "' Margin='-4' Visibility='Collapsed'/>"
                + "<Border Background='{TemplateBinding Background}' CornerRadius='" + Look.R(14).ToString(System.Globalization.CultureInfo.InvariantCulture) + "' Padding='{TemplateBinding Padding}'>"
                + "<ContentPresenter HorizontalAlignment='Stretch' VerticalAlignment='Center' RecognizesAccessKey='False'/>"
                + "</Border></Grid>"
                + "<ControlTemplate.Triggers>"
                + "<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Ring' Property='Visibility' Value='Visible'/></Trigger>"
                + "<Trigger Property='IsPressed' Value='True'><Setter TargetName='Root' Property='RenderTransform'><Setter.Value><ScaleTransform ScaleX='0.98' ScaleY='0.98'/></Setter.Value></Setter></Trigger>"
                + "</ControlTemplate.Triggers></ControlTemplate>");
            return phraseTemplate;
        }

        void Rebuild()
        {
            rows.Children.Clear();
            buttons.Clear();
            badges.Clear();
            hot = -1;
            if (phrases.Count == 0)
            {
                var empty = Theme.Note("문장이 없어요. 아래 칸에 쓰고 [+]를 누르면 목록에 더해져요. 설정 › 대신 말하기에서도 넣을 수 있어요.", Theme.Teal);
                rows.Children.Add(empty);
                return;
            }
            for (int i = 0; i < phrases.Count; i++) rows.Children.Add(Row(i, phrases[i]));
            Paint();
        }

        FrameworkElement Row(int i, string text)
        {
            var g = new Grid { Margin = new Thickness(0, i == 0 ? 0 : 8, 0, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var inner = new DockPanel();
            // 앞 아홉 개에만 번호. 열 번째부터는 같은 자리를 비워 글 머리를 맞춘다.
            var num = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            if (i < 9)
            {
                num.Background = Theme.Sheet;
                var n = Theme.Text((i + 1).ToString(), 15, FontWeights.Bold, Theme.Ink);
                n.HorizontalAlignment = HorizontalAlignment.Center;
                n.VerticalAlignment = VerticalAlignment.Center;
                num.Child = n;
            }
            DockPanel.SetDock(num, Dock.Left);
            inner.Children.Add(num);
            var badge = Theme.Text("", 12.5, FontWeights.Bold, Theme.Teal.DeepBrush);
            badge.TextWrapping = TextWrapping.NoWrap;
            badge.VerticalAlignment = VerticalAlignment.Center;
            badge.Margin = new Thickness(10, 0, 0, 0);
            badge.Visibility = Visibility.Collapsed;
            DockPanel.SetDock(badge, Dock.Right);
            inner.Children.Add(badge);
            badges.Add(badge);
            var t = new TextBlock
            {
                Text = text,
                FontSize = 19,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Ink,
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            inner.Children.Add(t);

            var b = new Button
            {
                Template = PhraseTemplate(),
                Background = Theme.Teal.TintBrush,
                Content = inner,
                MinHeight = 58,
                Padding = new Thickness(12, 8, 14, 8),
                Cursor = Cursors.Hand,
                FocusVisualStyle = null,
                ToolTip = text
            };
            System.Windows.Automation.AutomationProperties.SetName(b, (i < 9 ? (i + 1) + "번, " : "") + text);
            int at = i;
            b.Click += delegate { SpeakAt(at); };
            b.MouseEnter += delegate
            {
                hot = at;
                Paint();
            };
            b.MouseLeave += delegate
            {
                if (hot == at) hot = -1;
                Paint();
            };
            buttons.Add(b);
            g.Children.Add(b);

            var del = new Button
            {
                Style = Theme.GetStyle("Quiet"),
                Width = 40,
                Height = 40,
                Padding = new Thickness(0),
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "이 문장 지우기",
                Content = Theme.Glyph("close", 15, Theme.Ink3, 2)
            };
            System.Windows.Automation.AutomationProperties.SetName(del, text + " 지우기");
            del.Click += delegate { Remove(at); };
            Grid.SetColumn(del, 1);
            g.Children.Add(del);
            return g;
        }

        /// 단추 칠(마우스·말하는 중은 진한 칠)과 상태 글(준비 중 · 말하는 중)
        void Paint()
        {
            for (int i = 0; i < buttons.Count && i < phrases.Count; i++)
            {
                bool now = speaking == phrases[i];
                buttons[i].Background = hot == i || now ? Theme.Teal.VividBrush : Theme.Teal.TintBrush;
                string word = busy.Contains(phrases[i]) ? "준비 중" : now && !waiting ? "말하는 중" : "";
                badges[i].Text = Theme.Keep(word);
                // 진한 칠 위 글자는 잉크색(DESIGN.md)
                badges[i].Foreground = now ? Theme.Ink : Theme.Teal.DeepBrush;
                badges[i].Visibility = word.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        void ShowStatus(string text, bool warn)
        {
            status.Text = Theme.Keep(text ?? "");
            status.Foreground = warn ? Theme.Coral.DeepBrush : Theme.Ink3;
            status.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        // ── 키 ──

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);
            if (e.Handled) return;
            if (HandleKey(e.Key, Keyboard.Modifiers, Keyboard.FocusedElement == box)) e.Handled = true;
        }

        /// 키 하나(자동 시험도 이 길로 누른다). inBox: 글 칸에 포커스가 있다(번호 키는 글자로 들어간다).
        internal bool HandleKey(Key k, ModifierKeys mods, bool inBox)
        {
            if (k == Key.Escape && mods == ModifierKeys.None)
            {
                // 말하는 중이면 멈추기만, 아니면 닫기
                if (waiting || (speaking != null && SaySound.Speaking)) StopSpeaking();
                else Close();
                return true;
            }
            if (inBox || mods != ModifierKeys.None) return false;
            int n = -1;
            if (k >= Key.D1 && k <= Key.D9) n = k - Key.D1;
            else if (k >= Key.NumPad1 && k <= Key.NumPad9) n = k - Key.NumPad1;
            if (n < 0) return false;
            if (n < phrases.Count) SpeakAt(n);
            return true;
        }

        void QueueBoxSpeak()
        {
            if (boxQueued) return;
            boxQueued = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
            {
                boxQueued = false;
                if (closed) return;
                string text = SayList.Clean(box.Text);
                if (text.Length == 0)
                {
                    ShowStatus("말할 문장을 먼저 써 주세요.", false);
                    return;
                }
                Speak(text);
                box.SelectAll();
            }));
        }

        // ── 말하기 ──

        void SpeakAt(int n)
        {
            if (n >= 0 && n < phrases.Count) Speak(phrases[n]);
        }

        void Speak(string text)
        {
            SaySound.Stop();
            int my = ++ticket;
            // 미리 만들기를 멈추고 누른 문장을 먼저 만든다(말이 시작되면 남은 것을 다시 잇는다)
            prepareTicket++;
            string voice = SaySound.Voice();
            // 목록 문장만 오래 두고, 글 칸에 쓴 글은 창을 닫을 때 지우는 자리에
            bool keep = phrases.Contains(text);
            speaking = text;
            waiting = true;
            ShowStatus(null, false);
            if (!SaySound.Ready(text, voice, keep)) busy.Add(text);
            Paint();
            ThreadPool.QueueUserWorkItem(delegate
            {
                string wav = null, note = null, error = null;
                lock (SaySound.Gate)
                {
                    // 만드는 차례를 기다리는 사이 다른 문장을 눌렀으면 이것은 건너뛴다(연달아 누르면 마지막 것만)
                    if (my == Volatile.Read(ref ticket))
                    {
                        try
                        {
                            wav = SaySound.Make(text, voice, keep, out note);
                        }
                        catch (UserFacingException ex)
                        {
                            error = ex.Message;
                        }
                        catch (Exception ex)
                        {
                            Log.Write("대신 말하기: 소리 만들기 실패 " + ex.GetType().Name);
                            error = "소리를 만들지 못했어요. 다시 눌러 주세요.";
                        }
                    }
                }
                Dispatcher.BeginInvoke(new Action(delegate { Made(my, text, wav, note, error); }));
            });
        }

        void Made(int my, string text, string wav, string note, string error)
        {
            busy.Remove(text);
            // 그새 다른 문장을 눌렀거나 멈췄거나 창을 닫았으면 버린다
            if (my != ticket || closed)
            {
                if (!closed) Paint();
                return;
            }
            waiting = false;
            string why = error ?? SaySound.Play(wav);
            if (why != null)
            {
                speaking = null;
                ShowStatus(why, true);
            }
            else ShowStatus(note, false);
            Paint();
            if (speaking != null)
            {
                tick.Start();
                Prepare();
            }
        }

        void StopSpeaking()
        {
            ticket++;
            waiting = false;
            SaySound.Stop();
            if (speaking != null) busy.Remove(speaking);
            speaking = null;
            Paint();
            Prepare();
        }

        /// 목록의 문장 소리를 미리 만든다(누르면 바로 나오게). 자연스러운 목소리는 오래 걸려서 '준비 중'을 보인다.
        /// 한국어 목소리가 없을 때만 다 멈추고 알린다. 다른 까닭으로 안 되는 문장은 건너뛰고, 그 문장을 누를 때 알린다.
        void Prepare()
        {
            if (preview || closed) return;
            string voice = SaySound.Voice();
            var todo = phrases.Where(p => !SaySound.Ready(p, voice, true)).ToList();
            if (todo.Count == 0) return;
            int my = ++prepareTicket;
            bool slow = NaturalVoices.IsNatural(voice);
            ThreadPool.QueueUserWorkItem(delegate
            {
                foreach (var p in todo)
                {
                    string text = p, error = null, note = null;
                    lock (SaySound.Gate)
                    {
                        // 문장을 눌렀으면(차례가 바뀜) 여기서 멈춘다. 누른 문장이 먼저 이 자리를 잡는다.
                        if (closed || my != Volatile.Read(ref prepareTicket)) return;
                        if (slow) Dispatcher.BeginInvoke(new Action(delegate
                        {
                            busy.Add(text);
                            Paint();
                        }));
                        try
                        {
                            SaySound.Make(text, voice, true, out note);
                        }
                        catch (UserFacingException ex)
                        {
                            if (ex.Message == SaySound.NoKorean) error = ex.Message;
                            else Log.Write("대신 말하기: 미리 만들지 못한 문장 하나를 건너뜀");
                        }
                        catch (Exception ex)
                        {
                            Log.Write("대신 말하기: 미리 만들기 실패 " + ex.GetType().Name);
                        }
                    }
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (closed) return;
                        if (slow && speaking != text) busy.Remove(text);
                        // 모든 문장이 안 될 일(한국어 목소리 없음)은 창을 열자마자 알린다
                        if (!waiting && (error ?? note) != null) ShowStatus(error ?? note, error != null);
                        Paint();
                    }));
                    if (error != null) return;
                }
            });
        }

        // ── 문장 더하기·지우기 ──

        void AddFromBox()
        {
            string text = SayList.Clean(box.Text);
            string why = SayList.Problem(phrases, text, -1);
            if (why != null)
            {
                ShowStatus(why, true);
                FocusSoft(box);
                return;
            }
            phrases.Add(text);
            SayList.Save(phrases, this);
            box.Clear();
            Rebuild();
            ShowStatus("목록에 더했어요" + (phrases.Count <= 9 ? " (" + phrases.Count + "번)." : "."), false);
            scroll.ScrollToEnd();
            FocusSoft(box);
            Prepare();
        }

        void Remove(int n)
        {
            if (n < 0 || n >= phrases.Count) return;
            phrases.RemoveAt(n);
            SayList.Save(phrases, this);
            Rebuild();
            ShowStatus(null, false);
            if (buttons.Count > 0) FocusSoft(buttons[Math.Min(n, buttons.Count - 1)]);
            else FocusSoft(box);
        }

        /// 앞에 있는 창일 때만 포커스를 옮긴다(뒤에 있는 창이 앞으로 튀어나오지 않게)
        void FocusSoft(UIElement e)
        {
            if (IsActive) e.Focus();
        }

        // ── 시험용 ──

        internal static SayWindow ForTest()
        {
            return new SayWindow(false);
        }

        internal List<string> PhrasesForTest
        {
            get { return phrases; }
        }

        internal TextBox BoxForTest
        {
            get { return box; }
        }

        internal string StatusForTest
        {
            get { return status.Visibility == Visibility.Visible ? status.Text.Replace(((char)0x2060).ToString(), "") : ""; }
        }

        /// i번째 단추 옆 상태 글(준비 중 · 말하는 중, 없으면 "")
        internal string BadgeForTest(int i)
        {
            return badges[i].Visibility == Visibility.Visible ? badges[i].Text.Replace(((char)0x2060).ToString(), "") : "";
        }

        internal Button ButtonForTest(int i)
        {
            return buttons[i];
        }

        internal TextBlock PhraseTextForTest(int i)
        {
            return (TextBlock)((DockPanel)buttons[i].Content).Children[2];
        }

        internal string SpeakingForTest
        {
            get { return speaking; }
        }

        internal bool ClosedForTest
        {
            get { return closed; }
        }

        internal double ListMaxHeightForTest
        {
            get { return scroll.MaxHeight; }
        }

        internal void AddForTest()
        {
            AddFromBox();
        }

        internal void RemoveForTest(int n)
        {
            Remove(n);
        }
    }
}
