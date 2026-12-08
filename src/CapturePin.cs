// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 화면에 고정: 찍은 그림을 화면 맨 위에 띄워 둔다. 끌어서 옮기고, 휠로 키우고 줄이고, 다른 창으로 바꿔도 그대로 떠 있다.
// 수업 중에 앞 화면의 내용을 띄워 둔 채 다음 화면으로 넘어가거나, 두 자료를 나란히 놓고 볼 때 쓴다.
// 창 하나가 그림 하나이고, 프로그램을 끄면 함께 닫힌다(다시 켜도 되살리지 않는다).
// 마우스를 올리면 그림 위쪽에 표시 도구 막대(네모·번호·화살표·펜·글자, 색, 크기, 되돌리기, 모두 지우기)가 뜬다.
// 오른쪽 아래 모서리를 끌면 비율을 지킨 채 크기를 바꾼다(왼쪽 위는 제자리).
// 도구를 고르면 끌기가 그리기가 되고, 도구를 끄면(다시 누르기·Esc) 지금처럼 끌어서 창을 옮긴다. 표시는 CapInk가 맡는다.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Box = System.Drawing.Rectangle;

namespace Bakkum
{
    sealed class CapturePin : Window, IHotkeyTaker
    {
        /// 그림 둘레의 그림자 자리와 테두리 굵기(창 좌표).
        /// 16은 배율 100·125·150·175·200%에서 모두 정수 픽셀이라, 창 안의 그림이 화면 픽셀에 딱 맞게 놓인다(14였다면 125%에서 반 픽셀 밀린다).
        const double Pad = 16, Edge = 2;
        const double MinZoom = 0.1, MaxZoom = 6, ZoomStep = 1.1;
        /// 화면에 맞추느라 줄여 띄울 때의 가장 작은 배율(이어 붙인 아주 긴 그림)
        const double LeastFit = 0.02;
        /// 키웠을 때 그림이 차지할 수 있는 화면 픽셀 수(1,200만 = 4000 × 3000). 투명한 창은 창 크기만큼 메모리를 쓰고
        /// 그래픽 카드 없이 그려서, 큰 그림을 여러 배로 키우면 낮은 사양 PC에서 버벅이거나 멈춘다.
        const double MostPixels = 12000000;
        /// 방향키·크기 바꾸기로 화면 밖으로 다 나가 버리지 않게 화면 안에 남기는 길이(창 좌표)
        const double KeepIn = 32;
        /// 띄운 창들. 바꾸는 것은 UI 스레드뿐이고, 고르기 화면이 창을 찾을 때(PictureOf)는 다른 스레드일 수 있어 잠그고 읽는다.
        static readonly List<CapturePin> pins = new List<CapturePin>();
        /// 쓰는 법은 프로그램을 켠 뒤 처음 고정할 때 한 번만 알려 준다
        static bool hinted;

        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);

        readonly BitmapSource image;
        readonly DateTime time;
        readonly string title;
        /// 그림 한 픽셀이 창 좌표로 얼마인지의 역수(1.25 = 배율 125%)
        readonly double scale;
        /// 화면에 한 번 그려졌다(그 뒤로는 모니터를 옮겨도 그리는 배율을 바꾸지 않는다)
        bool settled;
        readonly double baseW, baseH;
        readonly Image picture;
        readonly Button closeButton;
        readonly Border tag;
        readonly TextBlock tagText;
        readonly DispatcherTimer tagTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };
        double zoom = 1;
        bool preview;
        // ── 표시 ──
        /// 도구: 이름 · 보이는 이름 · 그림 · 키
        internal static readonly string[][] Tools =
        {
            new[] { "rect", "네모", "square", "R" },
            new[] { "step", "번호", "step", "N" },
            new[] { "arrow", "화살표", "arrow", "A" },
            new[] { "pen", "펜", "pencil", "P" },
            new[] { "text", "글자", "letter", "T" }
        };
        /// 쓰는 중인 글자 칸과 그 칸을 그림 배율로 얹는 판(그림 픽셀 좌표)
        TextBox textBox;
        readonly Canvas textLayer;
        // ── 오른쪽 아래 모서리로 크기 바꾸기 ──
        /// 모서리 손잡이 네모의 한 변(화면 점)
        internal const double Grip = 18;
        readonly FrameworkElement gripMark;
        bool gripping;
        double gripZoom, gripLeft, gripTop;
        bool gripReach;
        /// 누른 곳에서 그림 오른쪽 아래 끝까지(창 좌표). 끌 때 이만큼 더해 모서리가 튀지 않게.
        Vector gripOffset;
        readonly CapInk ink;
        readonly CapInkLayer layer;
        /// 굵기·번호 크기 다섯 단계 중 지금 것(0~4, 결과 창의 표와 같다)
        int level = 2;
        readonly FrameworkElement barCard;
        readonly Dictionary<string, Button> toolButtons = new Dictionary<string, Button>();
        readonly List<Border> colorDots = new List<Border>();
        Button sizeButton, undoButton, clearButton;
        Border sizeDot;
        Window bar;
        bool hovered, barHovered;
        readonly DispatcherTimer barTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        /// 창 손잡이와 창 크기(창 좌표). PictureOf가 다른 스레드에서 읽을 수 있게 따로 적어 둔다.
        IntPtr handle = IntPtr.Zero;
        double winW, winH;

        /// 시험용: 클립보드에 넣는 대신 부른다
        internal static Func<BitmapSource, bool> CopyHookForTest;
        /// 시험용: 모든 모니터를 아우른 네모(창 좌표) 대신 쓴다
        internal static Rect? ScreenForTest;

        public static int Count
        {
            get { return pins.Count; }
        }

        internal static IList<CapturePin> AllForTest
        {
            get { return pins; }
        }

        /// 찍은 그 자리에 그대로 띄운다
        public static CapturePin Show(CaptureResult r)
        {
            double scale;
            Rect screen;
            Rect at = CaptureDesk.DipOf(r.Region, out scale, out screen);
            // 이어 붙인 긴 그림처럼 찍은 자리보다 큰 그림은 그 자리 위쪽에 맞추고, 화면보다 크면 줄여서 띄운다
            double w = r.Image.PixelWidth / scale, h = r.Image.PixelHeight / scale;
            var pin = new CapturePin(r.Image, r.Time, r.Title, new Rect(at.X, at.Y, w, h), scale, false);
            pin.FitInto(screen);
            Dpi.Put(pin, scale);
            pin.Show();
            return pin;
        }

        /// 그림을 화면에 띄운다(결과 창·캡처 목록에서). 마우스가 있는 모니터의 가운데에, 그 모니터에서 그림 한 픽셀이 화면 한 픽셀이 되게 둔다.
        public static CapturePin Show(BitmapSource img, DateTime time, string title)
        {
            Point c = CaptureDesk.CursorNow();
            double scale;
            Rect screen;
            CaptureDesk.DipOf(new Box((int)c.X, (int)c.Y, 1, 1), out scale, out screen);
            double w = img.PixelWidth / scale, h = img.PixelHeight / scale;
            var pin = new CapturePin(img, time, title, new Rect(screen.X + (screen.Width - w) / 2, screen.Y + (screen.Height - h) / 2, w, h), scale, false);
            pin.FitInto(screen);
            Dpi.Put(pin, scale);
            pin.Show();
            return pin;
        }

        public static void CloseAll()
        {
            foreach (var p in pins.ToArray()) p.Close();
        }

        /// 고르기 화면이 창을 찾을 때 쓴다: 고정한 그림의 창이면 그림자 자리를 뺀 그림만의 자리(실제 픽셀)를 주고, 아니면 null.
        /// 그래서 고정한 그림에 마우스를 올리면 그림만 잡히고, 다시 찍으면 그 그림 그대로다.
        /// window는 그 창의 자리(실제 픽셀). 창 크기에 대한 비율로 셈해서 배율이 다른 모니터로 옮긴 뒤에도 맞는다.
        internal static Box? PictureOf(IntPtr hwnd, Box window)
        {
            double w = 0, h = 0;
            lock (pins)
            {
                foreach (var p in pins)
                {
                    if (p.handle != hwnd) continue;
                    w = p.winW;
                    h = p.winH;
                    break;
                }
            }
            if (w <= Pad * 2 || h <= Pad * 2) return null;
            int dx = (int)Math.Round(window.Width * Pad / w), dy = (int)Math.Round(window.Height * Pad / h);
            var inner = new Box(window.X + dx, window.Y + dy, window.Width - dx * 2, window.Height - dy * 2);
            if (inner.Width <= 0 || inner.Height <= 0) return null;
            return inner;
        }

        /// 그림 확인용(화면에 띄우지 않는다). state: plain · hover(닫기 단추가 보임) · hint(쓰는 법 꼬리표) · tools(도구 막대 + 표시)
        public static Window Preview(string state)
        {
            var desk = CaptureUi.DemoDesk();
            var box = new Box(174, 204, 720, 300);
            var pin = new CapturePin(desk.Crop(box), new DateTime(2026, 12, 1, 14, 5, 32), "가정통신문 초안 - 메모장", new Rect(0, 0, box.Width / 1.5, box.Height / 1.5), 1.5, true);
            if (state == "hover") pin.closeButton.Visibility = Visibility.Visible;
            if (state == "hint") pin.Say("끌어서 옮기기 · 휠로 크게·작게 · 오른쪽 클릭으로 메뉴");
            if (state == "tools" || state == "text") return pin.ToolsPreview(state == "text");
            return pin;
        }

        /// 도구 막대가 뜬 모습: 네모 도구를 켜고 네모 · 번호 1·2 · 화살표 · 다 쓴 글자를 얹은 뒤 네모를 고른 상태.
        /// writing: 글자 도구로 새 글을 쓰는 중인 모습
        Window ToolsPreview(bool writing)
        {
            closeButton.Visibility = Visibility.Visible;
            gripMark.Visibility = Visibility.Visible;
            SetTool("rect");
            ink.Tool = "rect";
            ink.Press(new Point(24, 70), Tol);
            ink.DragTo(new Point(330, 196), false);
            ink.Release(new Point(330, 196));
            var keep = ink.Selected;
            ink.Tool = "step";
            ink.Size = SizeFor(CapKind.Step);
            ink.Press(new Point(372, 96), Tol);
            ink.Release(new Point(372, 96));
            ink.Press(new Point(600, 150), Tol);
            ink.Release(new Point(600, 150));
            ink.Tool = "arrow";
            ink.Size = SizeFor(CapKind.Arrow);
            ink.Rgb = CaptureEditor.Palette[4];
            ink.Press(new Point(660, 270), Tol);
            ink.DragTo(new Point(450, 200), false);
            ink.Release(new Point(450, 200));
            var done = ink.NewText(new Point(380, 40), SizeFor(CapKind.Text));
            ink.BeginWrite(done, true);
            ink.EndWrite("여기부터 읽어요", true);
            ink.Tool = "rect";
            ink.Rgb = CaptureEditor.Palette[0];
            ink.Size = SizeFor(CapKind.Rect);
            ink.Selected = keep;
            if (writing)
            {
                SetTool("text");
                ink.Rgb = CaptureEditor.Palette[4];
                BeginText(ink.NewText(new Point(60, 250), SizeFor(CapKind.Text)), true);
                textBox.Text = "다음 시간 준비물";
                textBox.CaretIndex = textBox.Text.Length;
            }
            InkChanged();
            var root = (FrameworkElement)Content;
            Content = null;
            // 창에서 떼어 내면 창 크기가 없어지므로 고정 창 크기 그대로 둔다
            root.Width = Width;
            root.Height = Height;
            root.HorizontalAlignment = HorizontalAlignment.Left;
            // 막대 카드의 아래 끝이 그림 테두리 위 6점에 오게(그림자 자리만큼 겹쳐 놓는다)
            var top = new Border { Child = barCard, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(Pad - Edge - BarShade, 0, 0, -(BarShade + Pad - Edge - 6)) };
            var host = new StackPanel { Margin = new Thickness(14) };
            host.Children.Add(top);
            host.Children.Add(root);
            return new Window
            {
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                SizeToContent = SizeToContent.WidthAndHeight,
                Background = Theme.Desk,
                FontFamily = Theme.Font,
                Title = "고정한 캡처 · " + AppInfo.Name,
                Content = host
            };
        }

        CapturePin(BitmapSource img, DateTime when, string name, Rect place, double dpi, bool forPreview)
        {
            image = img;
            time = when;
            title = name ?? "";
            scale = dpi;
            preview = forPreview;
            baseW = place.Width;
            baseH = place.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = place.X - Pad;
            Top = place.Y - Pad;
            Width = place.Width + Pad * 2;
            Height = place.Height + Pad * 2;
            winW = Width;
            winH = Height;
            Title = "고정한 캡처 · " + AppInfo.Name;
            FontFamily = Theme.Font;
            Cursor = Cursors.SizeAll;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            // 한글 입력 상태에서 도구 키(T = ㅅ)의 조합이 새 글자 칸에 딸려 들어가지 않게, 입력기는 글자 칸에서만 켠다
            InputMethod.SetIsInputMethodEnabled(this, false);
            var hue = Theme.HueOf("record");

            // 그림자는 그림 뒤의 다른 조각에 건다. 그림이 든 조각에 그림자 효과를 걸면 그림까지 한 번 더 그려져서
            // 흐려지고 한 픽셀 밀린다(2026-12-01 시험에서 한 픽셀 무늬가 화면과 2%만 맞았다).
            var shadow = new Border
            {
                Margin = new Thickness(Pad - Edge),
                Background = Theme.Sheet,
                Effect = Theme.Shadow(Theme.InkColor, 16, 4, 0.28),
                IsHitTestVisible = false
            };
            // 테두리는 그림 바깥에 두른다(그림의 가장자리 픽셀을 가리지 않는다)
            picture = new Image { Source = img, Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.NearestNeighbor);
            ink = new CapInk(img.PixelWidth, img.PixelHeight);
            ink.Size = SizeFor(CapKind.Rect);
            layer = new CapInkLayer { Ink = ink, IsHitTestVisible = false };
            textLayer = new Canvas { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, RenderTransform = new ScaleTransform(1 / dpi, 1 / dpi) };
            var stage = new Grid();
            stage.Children.Add(picture);
            stage.Children.Add(layer);
            stage.Children.Add(textLayer);
            var frame = new Border
            {
                Margin = new Thickness(Pad - Edge),
                BorderBrush = hue.VividBrush,
                BorderThickness = new Thickness(Edge),
                Background = Theme.Sheet,
                Child = stage
            };
            closeButton = new Button
            {
                Style = Theme.GetStyle("Quiet"),
                Width = 30,
                Height = 30,
                Padding = new Thickness(0),
                Margin = new Thickness(0, Pad + 6, Pad + 6, 0),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Background = Theme.Sheet,
                Focusable = false,
                Cursor = Cursors.Arrow,
                ToolTip = "닫기 (Esc)",
                Visibility = Visibility.Collapsed,
                Content = Theme.Glyph("close", 16, Theme.Ink, 2.2)
            };
            System.Windows.Automation.AutomationProperties.SetName(closeButton, "고정한 캡처 닫기");
            tagText = Theme.Text("", 12.5, FontWeights.Bold, Theme.Ink);
            tagText.TextWrapping = TextWrapping.NoWrap;
            tag = new Border
            {
                Background = hue.VividBrush,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(9, 3, 9, 3),
                Margin = new Thickness(Pad + 8, 0, 0, Pad + 8),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed,
                Child = tagText
            };
            // 모서리 손잡이 무늬: 빗금 세 줄(어떤 그림 위에서도 보이게 흰 테두리를 깔고)
            var lines = Geometry.Parse("M 11.5,2.5 L 2.5,11.5 M 11.5,6 L 6,11.5 M 11.5,9.5 L 9.5,11.5");
            lines.Freeze();
            var gripUnder = new System.Windows.Shapes.Path { Data = lines, Stroke = Theme.Frozen(Color.FromArgb(0xE6, 255, 255, 255)), StrokeThickness = 3.4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            var gripOver = new System.Windows.Shapes.Path { Data = lines, Stroke = Theme.Frozen(Color.FromRgb(0x49, 0x50, 0x57)), StrokeThickness = 1.4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            gripMark = new Grid
            {
                Width = 14,
                Height = 14,
                Margin = new Thickness(0, 0, Pad + 2, Pad + 2),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed,
                Children = { gripUnder, gripOver }
            };
            var root = new Grid();
            root.Children.Add(shadow);
            root.Children.Add(frame);
            root.Children.Add(gripMark);
            root.Children.Add(closeButton);
            root.Children.Add(tag);
            Content = root;
            barCard = BuildBar();
            RefreshBar();
            if (preview) return;

            lock (pins) pins.Add(this);
            barTimer.Tick += delegate
            {
                barTimer.Stop();
                if (!hovered && !barHovered && ink.Tool == "") HideBar();
            };
            closeButton.Click += delegate { Close(); };
            tagTimer.Tick += delegate
            {
                tagTimer.Stop();
                tag.Visibility = Visibility.Collapsed;
            };
            MouseEnter += delegate
            {
                closeButton.Visibility = Visibility.Visible;
                gripMark.Visibility = Visibility.Visible;
                hovered = true;
                ShowBar();
            };
            MouseLeave += delegate
            {
                closeButton.Visibility = Visibility.Collapsed;
                if (!gripping) gripMark.Visibility = Visibility.Collapsed;
                hovered = false;
                barTimer.Stop();
                barTimer.Start();
            };
            MouseLeftButtonDown += OnPress;
            MouseMove += delegate (object s, MouseEventArgs e)
            {
                if (gripping)
                {
                    if (e.LeftButton != MouseButtonState.Pressed) GripEnd(false);
                    else GripTo(e.GetPosition(this));
                    return;
                }
                Point at = ImageAt(e);
                if (ink.Busy)
                {
                    if (e.LeftButton != MouseButtonState.Pressed) ReleaseAt(at);
                    else DragAt(at, (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
                    return;
                }
                UpdateCursor(at, e.GetPosition(this));
            };
            MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                if (gripping)
                {
                    GripEnd(false);
                    e.Handled = true;
                    return;
                }
                if (!ink.Busy) return;
                ReleaseAt(ImageAt(e));
                if (IsMouseCaptured) ReleaseMouseCapture();
                e.Handled = true;
            };
            LostMouseCapture += delegate
            {
                // 모서리를 끌다 마우스를 놓치면 그 크기로 끝낸다
                if (gripping) GripEnd(false);
                if (!ink.Busy) return;
                ink.Cancel();
                InkChanged();
            };
            // 다른 창으로 넘어가면 쓰던 글은 남기고 마친다
            Deactivated += delegate { EndText(true); };
            LocationChanged += delegate { PlaceBar(); };
            SizeChanged += delegate { PlaceBar(); };
            MouseDown += delegate (object s, MouseButtonEventArgs e)
            {
                if (e.ChangedButton == MouseButton.Middle) AskClose();
            };
            MouseRightButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                // 글자 칸 안의 오른쪽 클릭은 칸의 메뉴(붙여넣기 등)
                if (InText(e.OriginalSource)) return;
                ShowMenu();
                e.Handled = true;
            };
            // 글자 칸이 먹은 휠도 받는다(칸 위에서 굴려도 글을 마치고 키우기)
            AddHandler(MouseWheelEvent, new MouseWheelEventHandler(delegate (object s, MouseWheelEventArgs e)
            {
                HandleWheel(e.Delta, (Keyboard.Modifiers & ModifierKeys.Control) != 0, e.GetPosition(this));
                e.Handled = true;
            }), true);
            PreviewKeyDown += delegate (object s, KeyEventArgs e)
            {
                // 한글 입력 상태에서도 R·N·A·P·E가 먹게(ImeProcessed 대신 실제 키)
                if (HandleKey(CaptureKeys.RealKey(e), Keyboard.Modifiers)) e.Handled = true;
            };
            SourceInitialized += delegate
            {
                // Alt+Tab 목록에 나오지 않게(창이 여럿 떠도 목록을 어지럽히지 않는다)
                IntPtr h = new WindowInteropHelper(this).Handle;
                SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x00000080);
                lock (pins) handle = h;
                // 고정한 그림의 약속은 '그림 1픽셀 = 화면 1픽셀'이다. 배율이 다른 모니터로 끌어 옮기면 WPF는 창을 새 배율만큼 다시 잡아
                // 그림이 0.8배·1.25배로 그려진다(글자가 깨진다). 자리 잡은 뒤의 배율 바뀜은 받지 않아, 창과 그림을 픽셀 그대로 둔다.
                // (자리 잡기 전의 바뀜은 받는다: 창을 띄울 모니터로 옮기는 중에 그 모니터의 배율을 받는 것이다. Dpi.Put)
                var source = HwndSource.FromHwnd(h);
                if (source != null) source.DpiChanged += delegate (object s, HwndDpiChangedEventArgs e) { if (settled) e.Handled = true; };
            };
            ContentRendered += delegate { settled = true; };
            Loaded += delegate
            {
                if (hinted) return;
                hinted = true;
                Say("끌어서 옮기기 · 휠로 크게·작게 · 위 막대로 그리기 · 오른쪽 클릭으로 메뉴", 3.6);
            };
            Closing += delegate { EndText(true); };
            Closed += delegate
            {
                tagTimer.Stop();
                barTimer.Stop();
                if (bar != null) bar.Close();
                lock (pins) pins.Remove(this);
            };
        }

        /// 화면보다 크면 화면의 90% 안에 들어오게 줄이고(아주 긴 그림도 다 보이게), 화면 밖으로 나가면 안으로 민다
        void FitInto(Rect screen)
        {
            double fit = Math.Min(Home(), Math.Min(screen.Width * 0.9 / baseW, screen.Height * 0.9 / baseH));
            if (fit < 1) ApplyZoom(Math.Max(LeastFit, fit));
            double w = baseW * zoom, h = baseH * zoom;
            double x = Math.Max(screen.X, Math.Min(screen.Right - w, Left + Pad)), y = Math.Max(screen.Y, Math.Min(screen.Bottom - h, Top + Pad));
            Left = x - Pad;
            Top = y - Pad;
        }

        /// 가장 크게 키울 수 있는 배율: 6배까지, 그리고 그림이 화면 픽셀 MostPixels개를 넘지 않는 데까지
        double Most()
        {
            double pixels = baseW * scale * baseH * scale;
            return Math.Min(MaxZoom, Math.Sqrt(MostPixels / Math.Max(1, pixels)));
        }

        /// '원래 크기'로 돌아갈 때의 배율: 1(그림 한 픽셀 = 화면 한 픽셀). 그림이 MostPixels보다 크면 띄울 수 있는 가장 큰 배율.
        double Home()
        {
            return Math.Min(1, Most());
        }

        /// 모든 모니터를 아우른 네모(이 창의 좌표: 창이 있는 모니터의 배율로 나눈 픽셀)
        Rect WholeScreen()
        {
            Rect? t = ScreenForTest;
            if (t != null) return t.Value;
            return Dpi.VirtualScreen(Dpi.Of(this));
        }

        /// 그림이 화면(모든 모니터를 아우른 네모)에 KeepIn만큼은 걸쳐 있는지
        bool Reachable()
        {
            double w = baseW * zoom, h = baseH * zoom, keep = Math.Min(KeepIn, Math.Min(w, h));
            double x = Left + Pad, y = Top + Pad;
            Rect v = WholeScreen();
            return x + w >= v.X + keep - 0.001 && x <= v.Right - keep + 0.001 && y + h >= v.Y + keep - 0.001 && y <= v.Bottom - keep + 0.001;
        }

        /// 방향키로 옮긴다. 화면에 걸쳐 있던 그림이 화면 밖으로 다 나가게 되는 걸음은 딛지 않는다(마우스로 다시 잡을 수 없게 된다).
        void Nudge(double dx, double dy)
        {
            double left = Left, top = Top;
            bool was = Reachable();
            Left = left + dx;
            Top = top + dy;
            if (was && !Reachable())
            {
                Left = left;
                Top = top;
            }
        }

        /// 화면 밖으로 나갔으면 KeepIn만큼 걸치게 안으로 민다
        void PullIn()
        {
            double w = baseW * zoom, h = baseH * zoom, keep = Math.Min(KeepIn, Math.Min(w, h));
            Rect v = WholeScreen();
            double x = Math.Max(v.X + keep - w, Math.Min(v.Right - keep, Left + Pad)), y = Math.Max(v.Y + keep - h, Math.Min(v.Bottom - keep, Top + Pad));
            Left = x - Pad;
            Top = y - Pad;
        }

        // ── 마우스·키 ──

        void OnPress(object sender, MouseButtonEventArgs e)
        {
            // 글자 칸 안을 누른 것은 칸이 받는다(글자 자리 옮기기·고르기)
            if (InText(e.OriginalSource)) return;
            string did = PressWindow(e.GetPosition(this), e.ClickCount);
            if (did == "move")
            {
                try { DragMove(); }
                catch (InvalidOperationException) { }
                return;
            }
            if (did == "grip" || ink.Busy) CaptureMouse();
            else if (IsMouseCaptured) ReleaseMouseCapture();
            if (did != "reset") e.Handled = true;
        }

        /// 창 좌표 win을 눌렀다(clicks: 누른 횟수. 자동 시험도 이 길로 누른다).
        /// 한 일: text(글 마침·고치기) · grip(모서리 끌기 시작) · ink(도구로 그리기·고르기) · reset(원래 크기로) · move(창 옮기기)
        internal string PressWindow(Point win, int clicks)
        {
            if (textBox != null)
            {
                // 글자 칸 밖을 누르면 쓴 글을 남기고 마친다(그 누름으로 다른 일은 하지 않는다)
                EndText(true);
                return "text";
            }
            Point at = new Point((win.X - Pad) * scale / zoom, (win.Y - Pad) * scale / zoom);
            // 고른 표시의 손잡이가 먼저, 그다음 모서리(도구가 켜져 있어도 모서리는 크기 바꾸기)
            if (!(ink.Tool != "" && ink.HandleAt(at, Tol) >= 0) && GripStart(win)) return "grip";
            // 글자 표시를 두 번 누르면 도구와 상관없이 그 글을 고친다
            if (clicks >= 2 && EditTextAt(at)) return "text";
            if (ink.Tool != "")
            {
                // 도구가 켜져 있으면 끌기 = 그리기(두 번 누르기도 그리기로 받는다)
                PressAt(at);
                return "ink";
            }
            if (clicks >= 2)
            {
                // 두 번 누르기: 원래 크기·불투명으로
                Reset();
                return "reset";
            }
            return "move";
        }

        /// 휠: 마우스 아래 자리를 그대로 두고 키우거나 줄인다. Ctrl+휠: 비쳐 보이게.
        internal void HandleWheel(int delta, bool ctrl, Point at)
        {
            if (ctrl)
            {
                SetOpacity(Opacity + (delta > 0 ? 0.1 : -0.1));
                return;
            }
            // 크기가 바뀌기 전에 쓰던 글을 마친다
            EndText(true);
            SetZoom(delta > 0 ? zoom * ZoomStep : zoom / ZoomStep, at);
        }

        /// 전역 단축키가 이 창의 키와 겹칠 때(Ctrl+Shift+S 저장, Ctrl+Shift+Z 다시 등)
        bool IHotkeyTaker.TakeKey(Key key, ModifierKeys mods)
        {
            return HandleKey(key, mods);
        }

        /// 키 하나를 처리한다(자동 시험도 이 길로 누른다). 처리했으면 true.
        internal bool HandleKey(Key k, ModifierKeys m)
        {
            bool ctrl = (m & ModifierKeys.Control) != 0, shift = (m & ModifierKeys.Shift) != 0;
            // 방향키 한 번 = 화면 한 픽셀(Shift는 열 픽셀)
            double step = (shift ? 10 : 1) / scale;
            if (textBox != null)
            {
                // 글을 쓰는 동안 키는 모두 글자 칸으로(도구 키·Delete·방향키·Esc 닫기가 먹지 않게). 복사·저장만 쓴 글을 마치고 한다.
                // 칸에 고른 글자가 있으면 Ctrl+C는 그 글자 복사(칸의 일). Ctrl+X·V·A도 늘 칸의 일.
                if (!(ctrl && (k == Key.C || k == Key.S))) return false;
                if (k == Key.C && !shift && textBox.SelectionLength > 0) return false;
                EndText(true);
            }
            if (gripping)
            {
                // 모서리를 끄는 중: Esc는 끌기 전 크기로, 다른 키는 끄는 동안 받지 않는다(창이 옮겨져 셈이 어긋나지 않게)
                if (k == Key.Escape) GripEnd(true);
                return true;
            }
            if (!ctrl)
            {
                foreach (var t in Tools)
                {
                    if (k.ToString() != t[3]) continue;
                    SetTool(t[0]);
                    return true;
                }
            }
            switch (k)
            {
                case Key.Escape:
                    // 끄는 중이면 끌기만, 도구가 켜져 있으면 도구만 끈다. 아무것도 없을 때 닫는다.
                    if (ink.Busy)
                    {
                        if (IsMouseCaptured) ReleaseMouseCapture();
                        ink.Cancel();
                        InkChanged();
                        return true;
                    }
                    if (ink.Tool != "")
                    {
                        SetTool("");
                        return true;
                    }
                    AskClose();
                    return true;
                case Key.Delete:
                    // 고른 표시가 있으면 그 표시만 지운다
                    if (ink.DeleteSelected())
                    {
                        InkChanged();
                        return true;
                    }
                    AskClose();
                    return true;
                case Key.Z:
                    if (!ctrl) return false;
                    if (shift) RedoMarks();
                    else UndoMarks();
                    return true;
                case Key.Y:
                    if (!ctrl) return false;
                    RedoMarks();
                    return true;
                case Key.C:
                    if (!ctrl) return false;
                    CopyNow();
                    return true;
                case Key.S:
                    if (!ctrl) return false;
                    SaveNow();
                    return true;
                case Key.E:
                    OpenEditor();
                    return true;
                case Key.Left: Nudge(-step, 0); return true;
                case Key.Right: Nudge(step, 0); return true;
                case Key.Up: Nudge(0, -step); return true;
                case Key.Down: Nudge(0, step); return true;
                case Key.OemPlus:
                case Key.Add:
                    SetZoom(zoom * ZoomStep, null);
                    return true;
                case Key.OemMinus:
                case Key.Subtract:
                    SetZoom(zoom / ZoomStep, null);
                    return true;
                case Key.D1:
                case Key.NumPad1:
                    Reset();
                    return true;
            }
            return false;
        }

        void Reset()
        {
            SetOpacity(1);
            SetZoom(Home(), null);
        }

        /// anchor(창 안의 점, 없으면 그림 가운데) 아래의 그림 자리가 그대로 남게 크기를 바꾼다
        void SetZoom(double z, Point? anchor)
        {
            double most = Most();
            // 그림의 짧은 변이 24(창 좌표)보다 작아지지 않게. 화면에 맞추느라 이미 그보다 작게 띄운 긴 그림은 지금보다 작아지지만 않게 한다.
            double least = Math.Min(Math.Min(Math.Max(MinZoom, 24 / Math.Min(baseW, baseH)), 1), Math.Min(zoom, most));
            z = Math.Max(least, Math.Min(most, z));
            if (Math.Abs(z - 1) < 0.04 && least <= 1 && most >= 1) z = 1;
            bool was = Reachable();
            double oldW = baseW * zoom, oldH = baseH * zoom;
            Point a = anchor ?? new Point(Pad + oldW / 2, Pad + oldH / 2);
            double fx = Math.Max(0, Math.Min(1, (a.X - Pad) / oldW)), fy = Math.Max(0, Math.Min(1, (a.Y - Pad) / oldH));
            double keepX = Left + Pad + fx * oldW, keepY = Top + Pad + fy * oldH;
            ApplyZoom(z);
            Left = keepX - Pad - fx * baseW * zoom;
            Top = keepY - Pad - fy * baseH * zoom;
            // 화면 가장자리에 걸쳐 있던 그림을 줄이면 화면 밖으로 다 나갈 수 있다
            // 모서리를 끄는 중에는 밀지 않는다(창이 옮겨지면 창 기준 마우스 자리가 바뀌어 또 줄어드는 되풀이가 생긴다). 놓을 때 한 번.
            if (was && !Reachable() && !gripping) PullIn();
            Say(Math.Round(zoom * 100).ToString(CultureInfo.InvariantCulture) + "%");
        }

        void ApplyZoom(double z)
        {
            zoom = z;
            Width = baseW * zoom + Pad * 2;
            Height = baseH * zoom + Pad * 2;
            winW = Width;
            winH = Height;
            // 원래 크기에서는 픽셀 그대로, 키우거나 줄였을 때는 부드럽게
            RenderOptions.SetBitmapScalingMode(picture, zoom == 1 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
            textLayer.RenderTransform = new ScaleTransform(K, K);
        }

        /// 그림 한 픽셀이 창 좌표 몇 점인지(글자 칸을 그림 위 글자와 같은 크기로 얹을 때)
        double K
        {
            get { return zoom / scale; }
        }

        void SetOpacity(double o)
        {
            o = Math.Max(0.2, Math.Min(1, Math.Round(o * 10) / 10));
            if (Math.Abs(o - Opacity) < 0.001) return;
            Opacity = o;
            Say(o >= 0.999 ? "불투명" : "비침 " + Math.Round((1 - o) * 100).ToString(CultureInfo.InvariantCulture) + "%");
        }

        void Say(string text)
        {
            Say(text, 1.2);
        }

        void Say(string text, double seconds)
        {
            tagText.Text = Theme.Keep(text);
            tag.Visibility = Visibility.Visible;
            if (preview) return;
            tagTimer.Stop();
            tagTimer.Interval = TimeSpan.FromSeconds(seconds);
            tagTimer.Start();
        }

        // ── 하는 일 ──

        void CopyNow()
        {
            var hook = CopyHookForTest;
            var img = Output();
            bool ok = hook != null ? hook(img) : CaptureUi.Copy(img);
            Say(ok ? "복사했어요" : "복사하지 못했어요", 1.6);
        }

        void SaveNow()
        {
            try
            {
                string path = CaptureUi.SaveToFolder(Output(), time);
                Say("캡처 폴더에 저장했어요", 1.8);
                LastSavedForTest = path;
            }
            catch (Exception ex)
            {
                Log.Write("고정한 캡처 저장 실패: " + ex.GetType().Name);
                App.Notify("화면 캡처", ex is UserFacingException ? ex.Message : "파일로 저장하지 못했어요. 저장 폴더를 확인해 주세요.", true);
            }
        }

        /// 복사·저장할 그림: 표시가 있으면 얹어서(결과 창과 같은 그리기), 없으면 찍은 그대로
        BitmapSource Output()
        {
            EndText(true);
            return ink.HasMarks ? CapPaint.Render(image, ink.State, null) : image;
        }

        /// 결과 창으로 보낼 것: 찍은 그림 + 고칠 수 있는 표시 그대로
        internal CaptureResult ForEditor()
        {
            EndText(true);
            return new CaptureResult
            {
                Image = image,
                Region = new Box((int)Math.Round((Left + Pad) * Dpi.Of(this)), (int)Math.Round((Top + Pad) * Dpi.Of(this)), image.PixelWidth, image.PixelHeight),
                Title = title,
                Time = time,
                Mode = "pin",
                Scale = scale,
                Marks = ink.HasMarks ? ink.State.Copy() : null
            };
        }

        void OpenEditor()
        {
            CaptureEditor.Open(ForEditor(), null, false);
        }

        List<CapMenuItem> MenuItems()
        {
            var items = new List<CapMenuItem>
            {
                new CapMenuItem { Text = "복사", Glyph = "copy", Key = "Ctrl+C", Run = CopyNow },
                new CapMenuItem { Text = "캡처 폴더에 저장", Glyph = "save", Key = "Ctrl+S", Run = SaveNow },
                new CapMenuItem { Text = "결과 창에서 손질", Glyph = "capture", Key = "E", Run = OpenEditor },
                null,
                new CapMenuItem { Text = "원래 크기·불투명으로", Glyph = "reset", Key = "1", Enabled = Math.Abs(zoom - Home()) > 0.0005 || Opacity < 0.999, Run = Reset }
            };
            foreach (int p in new[] { 100, 70, 40 })
            {
                int pc = p;
                items.Add(new CapMenuItem { Text = p == 100 ? "불투명" : "비쳐 보이게 " + (100 - p) + "%", Check = Math.Abs(Opacity * 100 - p) < 0.5, Run = delegate { SetOpacity(pc / 100.0); } });
            }
            items.Add(null);
            // 표시가 있을 때만
            if (ink.HasMarks) items.Add(new CapMenuItem { Text = "표시 모두 지우기", Glyph = "trash", Run = ClearMarks });
            items.Add(new CapMenuItem { Text = "닫기", Glyph = "close", Key = "Esc", Run = Close });
            if (pins.Count > 1) items.Add(new CapMenuItem { Text = "고정한 것 모두 닫기 (" + pins.Count + "개)", Glyph = "trash", Run = CloseAll });
            return items;
        }

        void ShowMenu()
        {
            EndText(true);
            CapMenu.Show(this, MenuItems(), true);
        }

        // ── 표시 ──

        /// 그 종류의 지금 굵기·번호 지름(그림 픽셀). 결과 창처럼 찍은 화면의 배율만큼 키운다.
        double SizeFor(CapKind k)
        {
            var table = k == CapKind.Step ? CaptureEditor.StepSizes : k == CapKind.Text ? CapInk.TextSizes : CaptureEditor.LineSizes;
            double mark = Math.Max(1, Math.Min(3, scale));
            return Math.Round(table[Math.Max(0, Math.Min(table.Length - 1, level))] * mark * 2) / 2;
        }

        /// 마우스 자리 → 그림 픽셀
        Point ImageAt(MouseEventArgs e)
        {
            Point q = e.GetPosition(picture);
            return new Point(q.X * scale / zoom, q.Y * scale / zoom);
        }

        /// 화면 8점이 그림 몇 픽셀인지(손잡이·표시를 잡는 너비)
        double Tol
        {
            get { return 8 * scale / zoom; }
        }

        /// 그림 위 p(그림 픽셀)를 눌렀다(자동 시험도 이 길로 누른다)
        internal void PressAt(Point p)
        {
            // 쓰는 중에 그림의 다른 곳을 누르면 쓴 글을 남기고 마치기만 한다
            if (textBox != null)
            {
                EndText(true);
                return;
            }
            // 도구가 꺼져 있으면 누르기는 창 옮기기다(그림에는 아무것도 하지 않는다)
            if (ink.Tool == "") return;
            if (ink.Tool == "text" && ink.HandleAt(p, Tol) < 0)
            {
                // 글자 도구: 있던 글자를 누르면 그 글을 고치고, 다른 곳이면 그 자리에 새 글
                var m = ink.MarkAt(p, Tol);
                if (m != null && m.Kind == CapKind.Text) BeginText(m, false);
                else BeginText(ink.NewText(p, SizeFor(CapKind.Text)), true);
                return;
            }
            ink.Press(p, Tol);
            InkChanged();
        }

        internal void DragAt(Point p, bool shift)
        {
            ink.DragTo(p, shift);
            layer.InvalidateVisual();
        }

        internal void ReleaseAt(Point p)
        {
            ink.Release(p);
            InkChanged();
        }

        /// at: 그림 픽셀, win: 창 좌표
        void UpdateCursor(Point at, Point win)
        {
            int h = ink.Tool == "" ? -1 : ink.HandleAt(at, Tol);
            if (h >= 0)
            {
                Cursor = ink.Selected.TwoPoint ? Cursors.SizeAll : (h == 0 || h == 4 ? Cursors.SizeNWSE : h == 2 || h == 6 ? Cursors.SizeNESW : h == 1 || h == 5 ? Cursors.SizeNS : Cursors.SizeWE);
                return;
            }
            if (InGrip(new Size(baseW * zoom, baseH * zoom), new Point(win.X - Pad, win.Y - Pad)))
            {
                Cursor = Cursors.SizeNWSE;
                return;
            }
            if (ink.Tool == "") Cursor = Cursors.SizeAll;
            else if (ink.Tool == "text") Cursor = Cursors.IBeam;
            else Cursor = ink.MarkAt(at, Tol) != null ? Cursors.SizeAll : Cursors.Cross;
        }

        /// 도구를 켠다. 켜 있는 도구를 다시 고르거나 ""이면 끈다(끌기가 다시 창 옮기기가 된다).
        internal void SetTool(string t)
        {
            EndText(true);
            if (ink.Busy) ink.Cancel();
            if (t == ink.Tool) t = "";
            ink.Tool = t ?? "";
            ink.Size = SizeFor(CapInk.KindOf(ink.Tool));
            if (ink.Tool == "") ink.Selected = null;
            Cursor = ink.Tool == "" ? Cursors.SizeAll : ink.Tool == "text" ? Cursors.IBeam : Cursors.Cross;
            InkChanged();
            if (ink.Tool != "") ShowBar();
            else if (!hovered && !barHovered) HideBar();
        }

        void SetColor(uint rgb)
        {
            ink.Rgb = rgb;
            if (textBox != null)
            {
                // 쓰는 중인 글의 색(마칠 때 한 걸음으로 남는다)
                ink.Writing.Rgb = rgb;
                CapInk.StyleText(textBox, ink.Writing, K);
            }
            else ink.ChangeSelected(delegate (CapMark m) { m.Rgb = rgb; });
            InkChanged();
        }

        /// 크기 단추: 누를 때마다 한 단계 크게(다섯째 다음은 첫째)
        void NextSize()
        {
            level = (level + 1) % CaptureEditor.LineSizes.Length;
            ink.Size = SizeFor(CapInk.KindOf(ink.Tool));
            if (textBox != null)
            {
                ink.Writing.Size = SizeFor(CapKind.Text);
                CapInk.StyleText(textBox, ink.Writing, K);
            }
            else ink.ChangeSelected(delegate (CapMark m) { m.Size = SizeFor(m.Kind); });
            InkChanged();
            Say("크기 " + (level + 1) + " / " + CaptureEditor.LineSizes.Length);
        }

        void UndoMarks()
        {
            EndText(true);
            if (ink.Undo()) Say("되돌렸어요");
            InkChanged();
        }

        void RedoMarks()
        {
            EndText(true);
            if (ink.Redo()) Say("다시 했어요");
            InkChanged();
        }

        DateTime closeAskedAt = DateTime.MinValue;

        /// Esc·Delete·휠 단추로 닫기: 그린 표시가 있으면 한 번은 알리기만 하고, 3초 안에 한 번 더 누르면 닫는다
        internal void AskClose()
        {
            EndText(true);
            if (ink.HasMarks && (DateTime.Now - closeAskedAt).TotalSeconds > 3)
            {
                closeAskedAt = DateTime.Now;
                Say("그린 표시가 있어요 · 한 번 더 누르면 닫아요", 3);
                return;
            }
            Close();
        }

        void ClearMarks()
        {
            EndText(true);
            if (ink.Clear()) Say("표시를 모두 지웠어요 · Ctrl+Z로 되돌려요", 1.8);
            InkChanged();
        }

        void InkChanged()
        {
            layer.InvalidateVisual();
            RefreshBar();
        }

        // ── 글자 ──

        /// 그림 위에 글자 칸을 얹어 쓰기 시작한다(isNew: 새 글, 아니면 있던 글자 표시 고치기)
        void BeginText(CapMark m, bool isNew)
        {
            EndText(true);
            ink.BeginWrite(m, isNew);
            var tb = CapInk.TextBoxFor(m, K, TextDone);
            Canvas.SetLeft(tb, m.X1);
            Canvas.SetTop(tb, m.Y1);
            textBox = tb;
            textLayer.Children.Add(tb);
            // 키가 글자 칸으로 오게(막대에서 글자 도구를 고른 뒤 바로 눌렀을 때도)
            if (!preview && !CapInk.NoFocusForTest && !IsActive) Activate();
            InkChanged();
        }

        /// p(그림 픽셀)에 글자 표시가 있으면 그 글을 고친다(두 번 누르기. 자동 시험도 이 길로 누른다)
        internal bool EditTextAt(Point p)
        {
            var hit = ink.MarkAt(p, Tol);
            if (hit == null || hit.Kind != CapKind.Text) return false;
            BeginText(hit, false);
            return true;
        }

        void TextDone(TextBox tb, bool keep)
        {
            if (tb != textBox) return;
            EndText(keep);
        }

        /// 쓰던 글을 마친다. keep: 쓴 글을 남길지(Esc는 버림). 쓰는 중이 아니면 아무것도 하지 않는다.
        void EndText(bool keep)
        {
            var tb = textBox;
            if (tb == null) return;
            textBox = null;
            textLayer.Children.Remove(tb);
            ink.EndWrite(tb.Text, keep);
            InkChanged();
            // 마친 뒤에도 키(도구 키·Esc)가 이 그림으로 오게
            if (!preview && IsActive) Focus();
        }

        bool InText(object source)
        {
            var d = source as DependencyObject;
            return textBox != null && d != null && (d == textBox || textBox.IsAncestorOf(d));
        }

        // ── 모서리로 크기 바꾸기 ──

        /// at(그림 왼쪽 위 기준 창 좌표)이 그림 오른쪽 아래 모서리 손잡이 안인지. 그림이 아주 작으면 손잡이도 줄인다.
        internal static bool InGrip(Size pic, Point at)
        {
            double g = Math.Min(Grip, Math.Min(pic.Width, pic.Height) / 2);
            return at.X >= pic.Width - g && at.X <= pic.Width && at.Y >= pic.Height - g && at.Y <= pic.Height;
        }

        /// 오른쪽 아래 끝을 corner(그림 왼쪽 위 기준 창 좌표)에 두려면 몇 배인지: 비율을 지키므로 가로·세로 중 더 크게 나오는 쪽
        internal static double ZoomForCorner(double baseW, double baseH, Point corner)
        {
            return Math.Max(corner.X / Math.Max(1, baseW), corner.Y / Math.Max(1, baseH));
        }

        /// win(창 좌표)이 모서리 손잡이면 끌기를 시작한다
        internal bool GripStart(Point win)
        {
            double w = baseW * zoom, h = baseH * zoom;
            if (!InGrip(new Size(w, h), new Point(win.X - Pad, win.Y - Pad))) return false;
            EndText(true);
            if (ink.Busy) ink.Cancel();
            gripping = true;
            gripZoom = zoom;
            gripLeft = Left;
            gripTop = Top;
            gripReach = Reachable();
            gripOffset = new Vector(Pad + w - win.X, Pad + h - win.Y);
            gripMark.Visibility = Visibility.Visible;
            return true;
        }

        /// 끄는 중: 그림 왼쪽 위는 그대로, 오른쪽 아래 끝이 마우스를 따라오게(배율 한계는 휠과 같다)
        internal void GripTo(Point win)
        {
            if (!gripping) return;
            Point corner = new Point(win.X + gripOffset.X - Pad, win.Y + gripOffset.Y - Pad);
            SetZoom(ZoomForCorner(baseW, baseH, corner), new Point(Pad, Pad));
        }

        /// 끌기를 끝낸다. back: 끌기 전 크기·자리로(Esc)
        internal void GripEnd(bool back)
        {
            if (!gripping) return;
            gripping = false;
            if (back)
            {
                ApplyZoom(gripZoom);
                Left = gripLeft;
                Top = gripTop;
                Say(Math.Round(zoom * 100).ToString(CultureInfo.InvariantCulture) + "%");
            }
            else if (gripReach && !Reachable()) PullIn();
            if (IsMouseCaptured) ReleaseMouseCapture();
            if (!hovered) gripMark.Visibility = Visibility.Collapsed;
        }

        // ── 도구 막대 ──

        Button BarButton(string glyph, string tip, Action run)
        {
            var b = new Button
            {
                Style = Theme.GetStyle("Quiet"),
                Width = 34,
                Height = 34,
                Padding = new Thickness(0),
                Margin = new Thickness(1, 0, 1, 0),
                Focusable = false,
                Cursor = Cursors.Arrow,
                ToolTip = tip,
                Content = Theme.Glyph(glyph, 18, Theme.Ink, 2)
            };
            System.Windows.Automation.AutomationProperties.SetName(b, tip);
            b.Click += delegate
            {
                run();
                // 막대를 누른 뒤에도 Esc·Ctrl+Z가 이 그림으로 가게
                if (!preview && !IsActive) Activate();
            };
            return b;
        }

        static Border Divider()
        {
            return new Border { Width = 1, Height = 22, Margin = new Thickness(6, 0, 6, 0), Background = Theme.Line2, VerticalAlignment = VerticalAlignment.Center };
        }

        /// 그림 위쪽에 뜨는 막대: 도구 넷 | 색 여덟 | 크기 | 되돌리기 · 모두 지우기
        FrameworkElement BuildBar()
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var t in Tools)
            {
                string id = t[0];
                var b = BarButton(t[2], t[1] + " (" + t[3] + ")", delegate { SetTool(id); });
                toolButtons[id] = b;
                row.Children.Add(b);
            }
            row.Children.Add(Divider());
            foreach (uint c in CaptureEditor.Palette)
            {
                uint rgb = c;
                var dot = new Border
                {
                    Width = 22,
                    Height = 22,
                    CornerRadius = new CornerRadius(11),
                    Margin = new Thickness(2, 0, 2, 0),
                    BorderThickness = new Thickness(2),
                    Cursor = Cursors.Hand,
                    VerticalAlignment = VerticalAlignment.Center,
                    Tag = rgb,
                    Child = new Border { Margin = new Thickness(2), CornerRadius = new CornerRadius(7), Background = CapPaint.BrushOf(CapPaint.ColorOf(rgb)), BorderBrush = Theme.Line2, BorderThickness = new Thickness(rgb == 0xFFFFFF ? 1 : 0) }
                };
                dot.MouseLeftButtonDown += delegate (object s, MouseButtonEventArgs e)
                {
                    SetColor(rgb);
                    if (!preview && !IsActive) Activate();
                    e.Handled = true;
                };
                colorDots.Add(dot);
                row.Children.Add(dot);
            }
            row.Children.Add(Divider());
            sizeDot = new Border { Background = Theme.Ink, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            sizeButton = new Button
            {
                Style = Theme.GetStyle("Quiet"),
                Width = 34,
                Height = 34,
                Padding = new Thickness(0),
                Margin = new Thickness(1, 0, 1, 0),
                Focusable = false,
                Cursor = Cursors.Arrow,
                ToolTip = "굵기·크기 (누를 때마다 한 단계씩)",
                Content = new Grid { Width = 20, Height = 20, Children = { sizeDot } }
            };
            System.Windows.Automation.AutomationProperties.SetName(sizeButton, "굵기·크기");
            sizeButton.Click += delegate
            {
                NextSize();
                if (!preview && !IsActive) Activate();
            };
            row.Children.Add(sizeButton);
            row.Children.Add(Divider());
            undoButton = BarButton("undo", "되돌리기 (Ctrl+Z)", UndoMarks);
            clearButton = BarButton("trash", "표시 모두 지우기", ClearMarks);
            row.Children.Add(undoButton);
            row.Children.Add(clearButton);
            var card = new Border
            {
                Background = Theme.Sheet,
                BorderBrush = Theme.Line2,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(6, 5, 6, 5),
                Margin = new Thickness(BarShade),
                Effect = Theme.Shadow(Theme.InkColor, 14, 3, 0.18),
                Child = row
            };
            TextOptions.SetTextFormattingMode(card, TextFormattingMode.Display);
            return card;
        }

        /// 막대 둘레의 그림자 자리(창 좌표)
        const double BarShade = 10;

        void RefreshBar()
        {
            if (barCard == null) return;
            var hue = Theme.HueOf("record");
            foreach (var kv in toolButtons)
            {
                bool on = kv.Key == ink.Tool;
                kv.Value.Background = on ? hue.VividBrush : Brushes.Transparent;
            }
            uint cur = ink.Selected != null ? ink.Selected.Rgb : ink.Rgb;
            foreach (var d in colorDots) d.BorderBrush = (uint)d.Tag == cur ? Theme.Ink : Brushes.Transparent;
            double s = Math.Min(18, 5 + level * 3);
            sizeDot.Width = sizeDot.Height = s;
            sizeDot.CornerRadius = new CornerRadius(s / 2);
            undoButton.IsEnabled = ink.UndoCount > 0;
            clearButton.IsEnabled = ink.HasMarks;
            undoButton.Opacity = undoButton.IsEnabled ? 1 : 0.4;
            clearButton.Opacity = clearButton.IsEnabled ? 1 : 0.4;
        }

        void ShowBar()
        {
            barTimer.Stop();
            if (preview) return;
            if (bar == null)
            {
                bar = new Window
                {
                    WindowStyle = WindowStyle.None,
                    AllowsTransparency = true,
                    Background = Brushes.Transparent,
                    ResizeMode = ResizeMode.NoResize,
                    ShowInTaskbar = false,
                    ShowActivated = false,
                    Topmost = true,
                    SizeToContent = SizeToContent.WidthAndHeight,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Title = "고정한 캡처 도구 · " + AppInfo.Name,
                    FontFamily = Theme.Font,
                    Content = barCard,
                    Owner = this
                };
                // Alt+Tab 목록에 나오지 않고, 눌러도 다른 창의 포커스를 빼앗지 않고, 새 캡처·녹화에 찍히지 않게(화면 녹화 막대와 같은 방식)
                // 막대는 키를 받지 않는 창이지만, 입력기도 꺼 둔다(고정 창과 같게)
                InputMethod.SetIsInputMethodEnabled(bar, false);
                bar.SourceInitialized += delegate { ScreenArea.Float(bar, false); };
                bar.MouseEnter += delegate
                {
                    barHovered = true;
                    barTimer.Stop();
                };
                bar.MouseLeave += delegate
                {
                    barHovered = false;
                    barTimer.Stop();
                    barTimer.Start();
                };
            }
            PlaceBar();
            if (!bar.IsVisible)
            {
                // 막대의 자리는 이 창의 좌표로 셈했다. 모니터가 여럿이면 픽셀로 놓아 엉뚱한 모니터에 만들어지지 않게 한다.
                Dpi.Put(bar, Dpi.Of(this));
                bar.Show();
            }
            PlaceBar();
        }

        void HideBar()
        {
            barTimer.Stop();
            if (bar != null && bar.IsVisible) bar.Hide();
        }

        void PlaceBar()
        {
            if (bar == null || preview) return;
            barCard.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Size want = barCard.DesiredSize;
            Rect pic = ImageRectForTest;
            // 모니터들을 이 창의 좌표(이 창 배율로 나눈 픽셀)로 본다. 모니터마다 제 배율로 나눈 값(sc.Dip)은 서로 겹칠 수 있어 견줄 수 없다.
            double k = Dpi.Of(this);
            var screens = new List<Rect>();
            try
            {
                if (ScreenForTest != null) screens.Add(ScreenForTest.Value);
                else if (!DpiMode.PerMonitor) foreach (var sc in CaptureDesk.Layout()) screens.Add(sc.Dip);
                else foreach (var sc in CaptureDesk.Layout()) screens.Add(Dpi.ToDip(sc.Real, k));
            }
            catch (Exception ex)
            {
                Log.Write("고정한 캡처 막대 자리 읽기 실패: " + ex.GetType().Name);
            }
            if (screens.Count == 0) screens.Add(WholeScreen());
            // 막대 창은 제가 뜬 모니터의 배율로 그려진다. 고정한 그림이 다른 배율의 모니터로 옮겨 와 제 배율을 지키고 있으면
            // 둘의 배율이 다르므로, 막대의 크기를 이 창의 좌표로 바꿔 셈한다(같으면 1).
            double kb = BarScale(k);
            want = new Size(want.Width * kb, want.Height * kb);
            Rect at = BarPlace(new Rect(pic.X - Edge, pic.Y - Edge, pic.Width + Edge * 2, pic.Height + Edge * 2), want, ScreenFor(pic, screens), BarShade * kb);
            Dpi.SetPlace(bar, at.X, at.Y, k);
        }

        /// 막대 창의 한 점이 이 창(배율 k)의 몇 점인지. 막대를 아직 만들지 않았거나 배율이 같으면 1.
        double BarScale(double k)
        {
            if (bar == null || k <= 0 || !DpiMode.PerMonitor || PresentationSource.FromVisual(bar) == null) return 1;
            double r = Dpi.Of(bar) / k;
            return Math.Abs(r - 1) < 0.001 ? 1 : r;
        }

        /// 그림 가운데가 있는 모니터(없으면 가장 가까운 모니터). 모니터 여럿·음수 좌표도 그대로 견준다.
        internal static Rect ScreenFor(Rect pic, IList<Rect> screens)
        {
            double cx = pic.X + pic.Width / 2, cy = pic.Y + pic.Height / 2;
            Rect best = screens[0];
            double bestD = double.MaxValue;
            foreach (var s in screens)
            {
                double dx = Math.Max(Math.Max(s.Left - cx, 0), cx - s.Right), dy = Math.Max(Math.Max(s.Top - cy, 0), cy - s.Bottom);
                double d = dx * dx + dy * dy;
                if (d < bestD)
                {
                    bestD = d;
                    best = s;
                }
            }
            return best;
        }

        /// 막대 창의 자리(창 좌표, 그림자 자리 shade 포함). 그림 바로 위 → 화면 위에 닿으면 바로 아래 → 그것도 안 되면 그림 안 위쪽.
        /// 가로는 그림 왼쪽에 맞추되 화면 밖으로 나가지 않게 민다(그림이 막대보다 좁아도, 화면 가장자리에 걸쳐 있어도).
        internal static Rect BarPlace(Rect pic, Size bar, Rect screen, double shade)
        {
            const double gap = 6;
            double cardH = bar.Height - shade * 2, cardW = bar.Width - shade * 2;
            double y = pic.Top - gap - cardH;
            if (y < screen.Top + 2)
            {
                y = pic.Bottom + gap;
                if (y + cardH > screen.Bottom - 2) y = Math.Max(screen.Top, pic.Top) + gap;
            }
            double x = Math.Max(screen.Left + 2, Math.Min(screen.Right - 2 - cardW, pic.Left));
            return new Rect(x - shade, y - shade, bar.Width, bar.Height);
        }

        // ── 시험용 ──

        /// 띄우지 않고 만든다(place: 그림이 놓일 곳, 창 좌표). 시험이 화면 밖에 띄워 마우스·키를 넣어 본다.
        internal static CapturePin ForTest(BitmapSource img, DateTime time, string title, Rect place, double scale)
        {
            return new CapturePin(img, time, title, place, scale, false);
        }

        /// 화면에 그려진 뒤의 상태로 만든다(띄우지 않는 시험에서)
        internal void SettleForTest()
        {
            settled = true;
        }

        internal void FitForTest(Rect screen)
        {
            FitInto(screen);
        }

        internal double ZoomForTest
        {
            get { return zoom; }
        }

        /// 그림이 차지하는 곳(창 좌표)
        internal Rect ImageRectForTest
        {
            get { return new Rect(Left + Pad, Top + Pad, baseW * zoom, baseH * zoom); }
        }

        internal string TagForTest
        {
            get { return tag.Visibility == Visibility.Visible ? tagText.Text.Replace(((char)0x2060).ToString(), "") : ""; }
        }

        internal string LastSavedForTest;

        internal string[] MenuForTest()
        {
            var list = new List<string>();
            foreach (var it in MenuItems()) list.Add(it == null ? "-" : it.Text);
            return list.ToArray();
        }

        internal bool CloseShownForTest
        {
            get { return closeButton.Visibility == Visibility.Visible; }
        }

        internal CapInk InkForTest
        {
            get { return ink; }
        }

        internal bool BarShownForTest
        {
            get { return bar != null && bar.IsVisible; }
        }

        internal IntPtr BarHandleForTest
        {
            get { return bar == null ? IntPtr.Zero : new WindowInteropHelper(bar).Handle; }
        }

        internal Rect BarRectForTest
        {
            get { return bar == null ? Rect.Empty : new Rect(bar.Left, bar.Top, bar.ActualWidth, bar.ActualHeight); }
        }

        internal BitmapSource OutputForTest()
        {
            return Output();
        }

        /// 막대의 색 동그라미·크기 단추·되돌리기·모두 지우기를 누른 것처럼
        internal void PickColorForTest(uint rgb)
        {
            SetColor(rgb);
        }

        internal void NextSizeForTest()
        {
            NextSize();
        }

        internal void ClearForTest()
        {
            ClearMarks();
        }

        internal bool UndoEnabledForTest
        {
            get { return undoButton.IsEnabled; }
        }

        /// 쓰는 중인 글자 칸(없으면 null)
        internal TextBox TextBoxForTest
        {
            get { return textBox; }
        }

        internal bool GripShownForTest
        {
            get { return gripMark.Visibility == Visibility.Visible; }
        }

        internal string ToolOnForTest
        {
            get
            {
                foreach (var kv in toolButtons)
                {
                    if (kv.Value.Background != Brushes.Transparent) return kv.Key;
                }
                return "";
            }
        }
    }
}
