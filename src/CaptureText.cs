// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 뽑은 글자 창: 캡처에서 읽은 글자를 보여 주고, 틀린 글자를 고친 뒤 복사한다.
// 창을 열 때 이미 복사해 두므로 바로 붙여 넣을 수 있다. 글자는 이 PC 밖으로 나가지 않는다.
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Bakkum
{
    sealed class CaptureTextWindow : Window
    {
        static readonly Hue H = Theme.Indigo;
        static CaptureTextWindow current;

        readonly TextBox box;
        readonly TextBlock note;
        readonly string original;

        CaptureTextWindow(Window owner, string text, bool copied)
        {
            original = text ?? "";
            Title = "뽑은 글자 · " + AppInfo.Name;
            Theme.Polish(this);
            try { Icon = App.WindowIcon; } catch { }
            Rect wa = SystemParameters.WorkArea;
            Width = Math.Min(620, wa.Width);
            Height = Math.Min(520, wa.Height);
            MinWidth = Math.Min(420, wa.Width);
            MinHeight = Math.Min(320, wa.Height);
            if (owner != null && owner.IsLoaded && owner.IsVisible)
            {
                Owner = owner;
                WindowStartupLocation = WindowStartupLocation.CenterOwner;
                ShowInTaskbar = false;
            }
            else WindowStartupLocation = WindowStartupLocation.CenterScreen;

            var dock = new DockPanel();
            var head = Theme.DialogHead("뽑은 글자", "틀린 글자가 있을 수 있어요. 여기서 고친 뒤 복사하세요.", H, "letter");
            DockPanel.SetDock(head, Dock.Top);
            dock.Children.Add(head);

            var foot = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            var join = Theme.MakeButton("줄 잇기", "Quiet");
            join.ToolTip = "화면 너비 때문에 꺾인 줄을 한 문단으로 이어요. 빈 줄로 나뉜 문단은 그대로 둬요.";
            join.Click += delegate { Join(); };
            var reset = Theme.MakeButton("처음대로", "Quiet");
            reset.ToolTip = "고치기 전, 읽은 그대로 돌려요";
            reset.Margin = new Thickness(8, 0, 0, 0);
            reset.Click += delegate
            {
                box.Text = original;
                Say("읽은 그대로 돌렸어요.");
            };
            var close = Theme.MakeButton("닫기", "Quiet");
            close.IsCancel = true;
            close.Margin = new Thickness(8, 0, 0, 0);
            close.Click += delegate { Close(); };
            var copy = Theme.MakeButton("복사", "Primary");
            copy.ToolTip = "지금 보이는 글을 클립보드로 (Ctrl+Enter)";
            copy.Margin = new Thickness(8, 0, 0, 0);
            copy.Click += delegate { CopyNow(); };
            buttons.Children.Add(join);
            buttons.Children.Add(reset);
            buttons.Children.Add(close);
            buttons.Children.Add(copy);
            DockPanel.SetDock(buttons, Dock.Right);
            foot.Children.Add(buttons);
            note = Theme.MetaLabel("");
            note.VerticalAlignment = VerticalAlignment.Center;
            note.TextWrapping = TextWrapping.NoWrap;
            note.TextTrimming = TextTrimming.CharacterEllipsis;
            foot.Children.Add(note);
            DockPanel.SetDock(foot, Dock.Bottom);
            dock.Children.Add(foot);

            box = new TextBox
            {
                Text = original,
                AcceptsReturn = true,
                AcceptsTab = false,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontSize = 15,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(14, 12, 8, 12),
                Background = Brushes.Transparent,
                Foreground = Theme.Ink
            };
            dock.Children.Add(new Border { CornerRadius = new CornerRadius(14), Background = Theme.Sheet2, Padding = new Thickness(2, 4, 2, 4), Margin = new Thickness(0, 16, 0, 0), Child = box });
            var card = Theme.Card(dock, 22);
            card.Margin = new Thickness(16);
            Content = card;

            Say(copied ? Counted(original) + " 복사했어요." : Counted(original) + " 읽었어요.");
            PreviewKeyDown += delegate (object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
                {
                    CopyNow();
                    e.Handled = true;
                }
            };
            Loaded += delegate { box.Focus(); };
            Closed += delegate
            {
                if (current == this) current = null;
            };
        }

        static string Counted(string text)
        {
            return CaptureRead.LineCount(text) + "줄 · " + text.Replace("\r", "").Replace("\n", "").Length + "자를";
        }

        /// 읽은 글자를 보여 준다. 열려 있던 창은 닫고 새로 연다(앞서 읽은 글과 섞이지 않게).
        public static CaptureTextWindow Open(Window owner, string text, bool copied)
        {
            if (current != null) current.Close();
            current = new CaptureTextWindow(owner, text, copied);
            current.Show();
            current.Activate();
            return current;
        }

        /// 보기용(그림 확인)·시험용: 띄우지 않은 창
        internal static CaptureTextWindow Build(string text, bool copied)
        {
            return new CaptureTextWindow(null, text, copied);
        }

        internal static void CloseAll()
        {
            if (current != null) current.Close();
        }

        internal string TextForTest
        {
            get { return box.Text; }
            set { box.Text = value; }
        }

        internal string NoteForTest
        {
            get { return note.Text; }
        }

        internal void JoinForTest()
        {
            Join();
        }

        void Say(string text)
        {
            note.Text = Theme.Keep(text);
        }

        void Join()
        {
            string joined = CaptureRead.JoinLines(box.Text);
            if (joined == box.Text)
            {
                Say("이을 줄이 없어요.");
                return;
            }
            box.Text = joined;
            Say("꺾인 줄을 이었어요 · 복사하려면 [복사]를 누르세요.");
        }

        void CopyNow()
        {
            string text = box.Text ?? "";
            if (text.Trim().Length == 0)
            {
                Say("복사할 글자가 없어요.");
                return;
            }
            Say(CaptureUi.CopyText(text) ? Counted(text) + " 복사했어요." : "다른 프로그램이 클립보드를 쓰고 있어서 복사하지 못했어요. 잠시 뒤 다시 눌러 주세요.");
        }
    }
}
