// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 설정 창의 '대신 말하기' 쪽: 단축키 · 목소리 · 문장 목록.
// 단축키 줄은 화면 캡처 쪽과 같은 줄(CaptureKeyRow)을 쓰고, 문장 목록은 대신 말하기 창의 [+]·지우기와 같은 규칙(SayList)을 쓴다.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Bakkum
{
    public partial class SettingsWindow
    {
        StackPanel sayRows, sayStyles;
        TextBlock sayNote, sayCount;
        TextBox sayNew;
        RadioButton sayNatural;
        /// 고른 자연스러운 목소리(윈도우 목소리로 바꿨다가 돌아올 때 그대로)
        string sayStylePick = NaturalVoices.DefaultVoice;
        Action<object> sayListChanged;

        FrameworkElement[] SayCards()
        {
            sayListChanged = delegate (object from)
            {
                // 대신 말하기 창에서 더하거나 지웠다. 이 쪽에서 글을 고치는 중이면 다시 그리지 않는다(쓰던 글이 사라지지 않게).
                if (from == this || sayRows == null || sayRows.IsKeyboardFocusWithin) return;
                RebuildSayRows();
            };
            SayList.Changed += sayListChanged;
            Closed += delegate { SayList.Changed -= sayListChanged; };
            return new[]
            {
                TitledCard("단축키", SayKeySection()),
                TitledCard("목소리", SayVoiceSection()),
                TitledCard("문장", SayPhraseSection())
            };
        }

        UIElement SayKeySection()
        {
            var stack = new StackPanel();
            var lead = Theme.MetaLabel("바꿈이 켜져 있으면 어느 프로그램에서든 이 키로 '대신 말하기' 창을 열고 닫아요. 알림 영역 아이콘의 메뉴에서도 열 수 있어요.");
            lead.FontSize = 13.5;
            lead.Margin = new Thickness(0, 0, 0, 14);
            stack.Children.Add(lead);
            stack.Children.Add(CaptureKeyRow("say", "문장 단추가 있는 작은 창을 띄워요. 번호 키나 단추를 누르면 스피커로 말해요."));
            RefreshCaptureKeys();
            return stack;
        }

        // ── 목소리 ──

        UIElement SayVoiceSection()
        {
            var stack = new StackPanel();
            bool ready = NaturalVoices.Ready();
            bool natural = ready && NaturalVoices.IsNatural(s.SayVoice);
            var kinds = new StackPanel { Orientation = Orientation.Horizontal };
            var win = new RadioButton { Style = Theme.GetStyle("Chip"), GroupName = "sayVoiceKind", Content = "윈도우 목소리", Tag = Theme.Teal, MinWidth = 140, Margin = new Thickness(0, 0, 8, 0), IsChecked = !natural };
            var nat = new RadioButton { Style = Theme.GetStyle("Chip"), GroupName = "sayVoiceKind", Content = "자연스러운 목소리 (AI)", Tag = Theme.Teal, MinWidth = 140, IsChecked = natural, IsEnabled = ready };
            kinds.Children.Add(win);
            kinds.Children.Add(nat);
            sayNatural = nat;
            stack.Children.Add(kinds);

            if (!ready)
            {
                var how = Theme.MetaLabel("자연스러운 목소리는 받아 둔 PC에서만 고를 수 있어요. 영상 편집의 '자막을 음성으로'에서 받을 수 있어요.");
                how.Margin = new Thickness(2, 10, 0, 0);
                stack.Children.Add(how);
            }
            else
            {
                sayStyles = new StackPanel { Margin = new Thickness(0, 14, 0, 0), Visibility = natural ? Visibility.Visible : Visibility.Collapsed };
                if (natural) sayStylePick = s.SayVoice;
                string chosen = sayStylePick;
                foreach (var row in new[] { new[] { "F", "여자" }, new[] { "M", "남자" } })
                {
                    var line = new WrapPanel();
                    var name = Theme.Text(row[1], 13, FontWeights.Bold, Theme.Ink2);
                    name.Width = 40;
                    name.VerticalAlignment = VerticalAlignment.Center;
                    name.Margin = new Thickness(0, 0, 2, 6);
                    line.Children.Add(name);
                    for (int n = 1; n <= 5; n++)
                    {
                        string id = NaturalVoices.Prefix + row[0] + n;
                        var r = new RadioButton { Style = Theme.GetStyle("Chip"), GroupName = "sayVoiceStyle", Tag = Theme.Teal, Content = n.ToString(), MinHeight = 38, MinWidth = 44, Margin = new Thickness(0, 0, 6, 6), IsChecked = id == chosen };
                        System.Windows.Automation.AutomationProperties.SetName(r, NaturalVoices.NameOf(id));
                        r.Checked += delegate
                        {
                            sayStylePick = id;
                            if (loading || nat.IsChecked != true) return;
                            s.SayVoice = id;
                            Save();
                        };
                        line.Children.Add(r);
                    }
                    sayStyles.Children.Add(line);
                }
                stack.Children.Add(sayStyles);
                var mark = Theme.MetaLabel("AI 목소리예요. 수업에서 들려줄 때 AI 목소리라고 알려 주세요. 처음 말할 때 몇 초 걸려요.");
                mark.Margin = new Thickness(2, 4, 0, 0);
                sayStyles.Children.Add(mark);
            }
            win.Checked += delegate
            {
                if (loading) return;
                s.SayVoice = "";
                if (sayStyles != null) sayStyles.Visibility = Visibility.Collapsed;
                Save();
            };
            nat.Checked += delegate
            {
                if (loading) return;
                s.SayVoice = sayStylePick;
                if (sayStyles != null) sayStyles.Visibility = Visibility.Visible;
                Save();
            };

            // 윈도우 한국어 목소리가 없으면 미리 알린다(그림 확인 때는 이 PC 상태를 보지 않는다)
            if (!Demo && !SaySound.HasKoreanVoice())
            {
                var warn = Theme.Warning(SaySound.NoKorean);
                warn.Margin = new Thickness(0, 14, 0, 0);
                stack.Children.Add(warn);
            }
            var speed = Theme.MetaLabel("말 빠르기는 보통이에요. 만든 소리는 이 PC에 두고 다시 써서, 두 번째부터는 바로 나와요.");
            speed.Margin = new Thickness(2, 12, 0, 0);
            stack.Children.Add(speed);
            return stack;
        }

        // ── 문장 ──

        UIElement SayPhraseSection()
        {
            var stack = new StackPanel();
            var lead = Theme.MetaLabel("앞 아홉 문장에는 1~9 번호가 붙어요. 문장은 " + SayList.Max + "개까지, 한 문장은 " + SayList.MaxLength + "자까지 넣을 수 있어요. 글을 고치면 칸을 나올 때 남아요.");
            lead.FontSize = 13.5;
            lead.Margin = new Thickness(0, 0, 0, 14);
            stack.Children.Add(lead);
            sayRows = new StackPanel();
            stack.Children.Add(sayRows);

            var addRow = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
            var add = Theme.MakeButton("더하기", "Line");
            add.Margin = new Thickness(8, 0, 0, 0);
            add.Click += delegate { AddSayPhrase(); };
            DockPanel.SetDock(add, Dock.Right);
            addRow.Children.Add(add);
            sayNew = new TextBox { Style = Theme.GetStyle("TextField"), Height = 44, MaxLength = SayList.MaxLength, Tag = "새 문장 쓰기" };
            System.Windows.Automation.AutomationProperties.SetName(sayNew, "새 문장");
            SayOnEnter(sayNew, AddSayPhrase);
            addRow.Children.Add(sayNew);
            stack.Children.Add(addRow);

            var foot = new DockPanel { Margin = new Thickness(2, 10, 0, 0) };
            sayCount = Theme.MetaLabel("");
            sayCount.Margin = new Thickness(12, 0, 0, 0);
            DockPanel.SetDock(sayCount, Dock.Right);
            foot.Children.Add(sayCount);
            sayNote = Theme.Text("", 13, FontWeights.Bold, Theme.Coral.DeepBrush);
            foot.Children.Add(sayNote);
            stack.Children.Add(foot);
            RebuildSayRows();
            return stack;
        }

        void RebuildSayRows()
        {
            var list = SayList.Get(s);
            sayRows.Children.Clear();
            if (list.Count == 0)
            {
                sayRows.Children.Add(Theme.Note("문장이 없어요. 아래 칸에 쓰고 [더하기]를 눌러 주세요.", Theme.Teal));
            }
            for (int i = 0; i < list.Count; i++)
            {
                // 줄 번호 대신 줄의 글로 찾는다(그새 목록이 바뀌어도 다른 문장을 덮어쓰거나 지우지 않게). 고치면 새 글로 바뀐다.
                string orig = list[i];
                var row = new DockPanel { Margin = new Thickness(0, i == 0 ? 0 : 8, 0, 0) };
                var num = Theme.Text(i < 9 ? (i + 1).ToString() : "", 14, FontWeights.Bold, Theme.Ink3);
                num.Width = 24;
                num.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(num, Dock.Left);
                row.Children.Add(num);
                var del = new Button { Style = Theme.GetStyle("Quiet"), Width = 38, Height = 42, Padding = new Thickness(0), Margin = new Thickness(4, 0, 0, 0), ToolTip = "이 문장 지우기", Content = Theme.Glyph("close", 16, Theme.Ink3, 2) };
                System.Windows.Automation.AutomationProperties.SetName(del, list[i] + " 지우기");
                del.Click += delegate
                {
                    var now = SayList.Get(s);
                    if (!now.Remove(orig)) return;
                    SaySavePhrases(now, null);
                };
                DockPanel.SetDock(del, Dock.Right);
                row.Children.Add(del);
                var box = new TextBox { Style = Theme.GetStyle("TextField"), Height = 42, MaxLength = SayList.MaxLength, Text = list[i] };
                System.Windows.Automation.AutomationProperties.SetName(box, (i + 1) + "번 문장");
                Action commit = delegate
                {
                    var now = SayList.Get(s);
                    int at = now.IndexOf(orig);
                    if (at < 0) return;
                    string text = SayList.Clean(box.Text);
                    if (text == orig) return;
                    string why = SayList.Problem(now, text, at);
                    if (why != null)
                    {
                        // 고칠 수 없는 글이면 원래 글로 돌려놓고 까닭을 알린다
                        box.Text = orig;
                        SayNote(why);
                        return;
                    }
                    now[at] = text;
                    orig = text;
                    box.Text = text;
                    // 줄을 다시 그리지 않는다(칸을 나오며 누른 [X]·다른 칸이 그대로 눌리게)
                    SayList.Save(now, this);
                    SayNote(null);
                };
                box.LostKeyboardFocus += delegate { commit(); };
                SayOnEnter(box, commit);
                row.Children.Add(box);
                sayRows.Children.Add(row);
            }
            if (sayCount != null) sayCount.Text = list.Count + " / " + SayList.Max + "개";
        }

        /// Enter로 action. 한글을 조합하던 중의 Enter는 IME가 마지막 글자를 칸에 넣게 두고, 넣은 뒤에 한 번만 부른다(대신 말하기 창과 같다).
        void SayOnEnter(TextBox box, Action action)
        {
            bool queued = false;
            box.PreviewKeyDown += delegate (object sender, KeyEventArgs e)
            {
                if (CaptureKeys.RealKey(e) != Key.Enter || Keyboard.Modifiers != ModifierKeys.None) return;
                if (e.Key == Key.Enter) e.Handled = true;
                if (queued) return;
                queued = true;
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(delegate
                {
                    queued = false;
                    action();
                }));
            };
        }

        void AddSayPhrase()
        {
            var now = SayList.Get(s);
            string text = SayList.Clean(sayNew.Text);
            string why = SayList.Problem(now, text, -1);
            if (why != null)
            {
                SayNote(why);
                return;
            }
            now.Add(text);
            sayNew.Clear();
            SaySavePhrases(now, "목록에 더했어요.");
        }

        /// 문장 목록은 누르는 즉시 남긴다(즐겨찾기처럼 X로 닫아도 되돌리지 않는다)
        void SaySavePhrases(List<string> list, string done)
        {
            SayList.Save(list, this);
            RebuildSayRows();
            SayNote(null);
            if (done != null)
            {
                sayNote.Foreground = Theme.Ink3;
                sayNote.Text = Theme.Keep(done);
            }
        }

        void SayNote(string text)
        {
            sayNote.Foreground = Theme.Coral.DeepBrush;
            sayNote.Text = Theme.Keep(text ?? "");
        }

        // ── 시험용 ──

        internal int SayRowCountForTest
        {
            get { return sayRows.Children.OfType<DockPanel>().Count(); }
        }

        internal TextBox SayRowBoxForTest(int i)
        {
            return sayRows.Children.OfType<DockPanel>().ElementAt(i).Children.OfType<TextBox>().First();
        }

        internal Button SayRowDeleteForTest(int i)
        {
            return sayRows.Children.OfType<DockPanel>().ElementAt(i).Children.OfType<Button>().First();
        }

        internal void SayAddForTest(string text)
        {
            sayNew.Text = text;
            AddSayPhrase();
        }

        internal bool SayNaturalEnabledForTest
        {
            get { return sayNatural.IsEnabled; }
        }

        internal string SayNoteForTest
        {
            get { return sayNote.Text.Replace(((char)0x2060).ToString(), ""); }
        }
    }
}
