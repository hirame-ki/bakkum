// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 처음 켰을 때 한 번 보여 주는 사용법. 알림 영역 메뉴와 설정에서 다시 볼 수 있다.
// 끝 단추는 처음 켤 때 [시작하기], 다시 열 때 [닫기]. [사용법 영상 보기]는 누를 때만 브라우저로 사이트의 영상 칸을 연다.
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Bakkum
{
    public class GuideWindow : Window
    {
        /// 바꿈 사이트의 '사용법 영상' 칸(차례를 눌러 골라 볼 수 있다)
        internal const string VideoUrl = "https://hirame-ki.github.io/bakkum/#guide";

        static GuideWindow shown;
        readonly Button endButton, videoButton;

        /// 처음 켰을 때(App.Start): 끝 단추가 [시작하기]
        public static void OpenFirst()
        {
            Open(true);
        }

        /// 설정의 [사용법 다시 보기]·알림 영역의 '사용법': 끝 단추가 [닫기]
        public static void Open()
        {
            Open(false);
        }

        static void Open(bool first)
        {
            if (shown != null)
            {
                shown.Activate();
                return;
            }
            shown = new GuideWindow(first);
            shown.Closed += delegate { shown = null; };
            shown.Show();
            shown.Activate();
            var s = AppSettings.Current;
            if (!s.GuideShown)
            {
                s.GuideShown = true;
                s.SaveQuietly();
            }
        }

        public static Window ForPreview(bool first)
        {
            return new GuideWindow(first);
        }

        internal Button EndButtonForTest
        {
            get { return endButton; }
        }

        internal Button VideoButtonForTest
        {
            get { return videoButton; }
        }

        GuideWindow(bool first)
        {
            var s = AppSettings.Current;
            string key = s.TriggerKey == "Off" ? "Shift" : s.TriggerKey;
            Title = "사용법 · " + AppInfo.Name;
            Width = 800;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Theme.Polish(this);
            try { Icon = App.WindowIcon; } catch { }

            var body = new StackPanel();
            var head = Theme.Head("이렇게 써요", "파일을 끌다가 키만 누르면 메뉴가 떠요.");
            head.Margin = new Thickness(0, 0, 0, 22);
            body.Children.Add(head);

            var columns = new Grid();
            columns.ColumnDefinitions.Add(new ColumnDefinition());
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
            var steps = new StackPanel { Margin = new Thickness(0, 0, 24, 0) };
            steps.Children.Add(Step(Theme.Purple, "shape", "파일을 끌다가 " + key, "탐색기에서 파일을 잡고 끄는 동안 " + key + " 키를 누르면 메뉴가 떠요."));
            steps.Children.Add(Step(Theme.Orange, "check", "메뉴에 놓고 고르기", "칸 위에 파일을 놓고 할 일을 고르면 끝이에요. 숫자 키로 골라도 돼요."));
            steps.Children.Add(Step(Theme.Blue, "link", "오른쪽 클릭도 돼요", "파일을 오른쪽 클릭 → 보내기 → " + AppInfo.Name + "을 눌러도 같은 메뉴가 떠요."));
            // 캡처 단축키를 껐으면 시계 옆 메뉴만 알린다
            string shot = CaptureKeys.TextOf("smart");
            steps.Children.Add(Step(Theme.Indigo, "capture", string.IsNullOrEmpty(shot) ? "화면 캡처·녹화는 시계 옆에서" : "화면 캡처는 " + shot,
                (string.IsNullOrEmpty(shot) ? "" : "어디서든 " + shot + "를 누르면 바로 찍어서 복사해요. ") + "시계 옆 " + AppInfo.Name + " 아이콘을 오른쪽 클릭 → 화면 캡처·녹화에서 녹화도 해요."));
            steps.Children.Add(Step(Theme.Green, "shield", "원본은 그대로예요", "결과는 원본 옆에 새 파일로 만들어요."));
            steps.Children.Add(Step(Theme.Sky, "ai", "AI는 고를 때만 써요", "요약·번역·문제 만들기는 설정에서 AI를 연결하면 쓸 수 있고, 보내기 전에 꼭 물어봐요."));
            columns.Children.Add(steps);

            var frame = new Border { Background = Theme.Desk, CornerRadius = new CornerRadius(16), Padding = new Thickness(14), VerticalAlignment = VerticalAlignment.Top };
            var img = new Image { Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            try { img.Source = MenuWindow.Preview(s.MenuShape, 1, new List<string>(), null, 1); }
            catch (Exception ex) { Log.Write("사용법 그림 실패: " + ex.GetType().Name); }
            frame.Child = img;
            Grid.SetColumn(frame, 1);
            columns.Children.Add(frame);
            body.Children.Add(columns);

            // 다시 볼 때는 [시작하기]보다 [닫기]가 어울린다(2026-11-13 관리자 의견)
            endButton = Theme.MakeButton(first ? "시작하기" : "닫기", "Primary");
            endButton.IsDefault = true;
            endButton.Click += delegate { Close(); };
            var row = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 20, 0, 0) };
            // 영상으로 창을 바꾸지 않는다: 이 창은 고른 키·메뉴 모양을 그대로 보여 주고 인터넷 없이 뜬다
            videoButton = Theme.MakeButton("사용법 영상 보기", "Line");
            videoButton.ToolTip = "브라우저로 바꿈 사이트의 사용법 영상을 열어요.";
            videoButton.Click += delegate
            {
                if (!Web.OpenBrowser(VideoUrl))
                    Dialog.Ask(this, Theme.Coral, "close", "브라우저를 열지 못했어요", "이 주소를 브라우저에 넣어 주세요: " + VideoUrl, null, "확인");
            };
            DockPanel.SetDock(videoButton, Dock.Left);
            row.Children.Add(videoButton);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(buttons, Dock.Right);
            if (!Ai.Configured)
            {
                var ai = Theme.MakeButton("AI 연결하기", "Line");
                ai.Margin = new Thickness(0, 0, 10, 0);
                ai.Click += delegate
                {
                    Close();
                    App.OpenSettings();
                };
                buttons.Children.Add(ai);
            }
            buttons.Children.Add(endButton);
            row.Children.Add(buttons);
            body.Children.Add(row);

            var card = Theme.Card(body, 28);
            card.Margin = new Thickness(20);
            Content = card;
        }

        static FrameworkElement Step(Hue hue, string glyph, string title, string text)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 15) };
            var chip = Theme.GlyphChip(glyph, hue, 36);
            chip.VerticalAlignment = VerticalAlignment.Top;
            chip.Margin = new Thickness(0, 1, 14, 0);
            DockPanel.SetDock(chip, Dock.Left);
            row.Children.Add(chip);
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(Theme.Text(title, 14.5, FontWeights.Bold, Theme.Ink));
            var t = Theme.MetaLabel(text);
            t.FontSize = 13.5;
            t.LineHeight = 20;
            t.Margin = new Thickness(0, 2, 0, 0);
            words.Children.Add(t);
            row.Children.Add(words);
            return row;
        }
    }
}
