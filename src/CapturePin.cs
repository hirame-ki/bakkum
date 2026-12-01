// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 화면에 고정: 찍은 그림을 화면 맨 위에 띄워 둔다. 끌어서 옮기고, 휠로 키우고 줄이고, 다른 창으로 바꿔도 그대로 떠 있다.
// 수업 중에 앞 화면의 내용을 띄워 둔 채 다음 화면으로 넘어가거나, 두 자료를 나란히 놓고 볼 때 쓴다.
// 창 하나가 그림 하나이고, 프로그램을 끄면 함께 닫힌다(다시 켜도 되살리지 않는다).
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
    sealed class CapturePin : Window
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
        readonly double baseW, baseH;
        readonly Image picture;
        readonly Button closeButton;
        readonly Border tag;
        readonly TextBlock tagText;
        readonly DispatcherTimer tagTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };
        double zoom = 1;
        bool preview;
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

        /// 그림 확인용(화면에 띄우지 않는다). state: plain · hover(닫기 단추가 보임) · hint(쓰는 법 꼬리표)
        public static Window Preview(string state)
        {
            var desk = CaptureUi.DemoDesk();
            var box = new Box(174, 204, 720, 300);
            var pin = new CapturePin(desk.Crop(box), new DateTime(2026, 12, 1, 14, 5, 32), "가정통신문 초안 - 메모장", new Rect(0, 0, box.Width / 1.5, box.Height / 1.5), 1.5, true);
            if (state == "hover") pin.closeButton.Visibility = Visibility.Visible;
            if (state == "hint") pin.Say("끌어서 옮기기 · 휠로 크게·작게 · 오른쪽 클릭으로 메뉴");
            return pin;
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
            var frame = new Border
            {
                Margin = new Thickness(Pad - Edge),
                BorderBrush = hue.VividBrush,
                BorderThickness = new Thickness(Edge),
                Background = Theme.Sheet,
                Child = picture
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
            var root = new Grid();
            root.Children.Add(shadow);
            root.Children.Add(frame);
            root.Children.Add(closeButton);
            root.Children.Add(tag);
            Content = root;
            if (preview) return;

            lock (pins) pins.Add(this);
            closeButton.Click += delegate { Close(); };
            tagTimer.Tick += delegate
            {
                tagTimer.Stop();
                tag.Visibility = Visibility.Collapsed;
            };
            MouseEnter += delegate { closeButton.Visibility = Visibility.Visible; };
            MouseLeave += delegate { closeButton.Visibility = Visibility.Collapsed; };
            MouseLeftButtonDown += OnPress;
            MouseDown += delegate (object s, MouseButtonEventArgs e)
            {
                if (e.ChangedButton == MouseButton.Middle) Close();
            };
            MouseRightButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                ShowMenu();
                e.Handled = true;
            };
            MouseWheel += delegate (object s, MouseWheelEventArgs e)
            {
                HandleWheel(e.Delta, (Keyboard.Modifiers & ModifierKeys.Control) != 0, e.GetPosition(this));
                e.Handled = true;
            };
            PreviewKeyDown += delegate (object s, KeyEventArgs e)
            {
                Key k = e.Key == Key.System ? e.SystemKey : e.Key;
                if (HandleKey(k, Keyboard.Modifiers)) e.Handled = true;
            };
            SourceInitialized += delegate
            {
                // Alt+Tab 목록에 나오지 않게(창이 여럿 떠도 목록을 어지럽히지 않는다)
                IntPtr h = new WindowInteropHelper(this).Handle;
                SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x00000080);
                lock (pins) handle = h;
            };
            Loaded += delegate
            {
                if (hinted) return;
                hinted = true;
                Say("끌어서 옮기기 · 휠로 크게·작게 · 오른쪽 클릭으로 메뉴", 3.2);
            };
            Closed += delegate
            {
                tagTimer.Stop();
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

        static Rect WholeScreen()
        {
            Rect? t = ScreenForTest;
            if (t != null) return t.Value;
            return new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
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
            if (e.ClickCount >= 2)
            {
                // 두 번 누르기: 원래 크기·불투명으로
                Reset();
                return;
            }
            try { DragMove(); }
            catch (InvalidOperationException) { }
        }

        /// 휠: 마우스 아래 자리를 그대로 두고 키우거나 줄인다. Ctrl+휠: 비쳐 보이게.
        internal void HandleWheel(int delta, bool ctrl, Point at)
        {
            if (ctrl)
            {
                SetOpacity(Opacity + (delta > 0 ? 0.1 : -0.1));
                return;
            }
            SetZoom(delta > 0 ? zoom * ZoomStep : zoom / ZoomStep, at);
        }

        /// 키 하나를 처리한다(자동 시험도 이 길로 누른다). 처리했으면 true.
        internal bool HandleKey(Key k, ModifierKeys m)
        {
            bool ctrl = (m & ModifierKeys.Control) != 0, shift = (m & ModifierKeys.Shift) != 0;
            // 방향키 한 번 = 화면 한 픽셀(Shift는 열 픽셀)
            double step = (shift ? 10 : 1) / scale;
            switch (k)
            {
                case Key.Escape:
                case Key.Delete:
                    Close();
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
            if (was && !Reachable()) PullIn();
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
            bool ok = hook != null ? hook(image) : CaptureUi.Copy(image);
            Say(ok ? "복사했어요" : "복사하지 못했어요", 1.6);
        }

        void SaveNow()
        {
            try
            {
                string path = CaptureUi.SaveToFolder(image, time);
                Say("캡처 폴더에 저장했어요", 1.8);
                LastSavedForTest = path;
            }
            catch (Exception ex)
            {
                Log.Write("고정한 캡처 저장 실패: " + ex.GetType().Name);
                App.Notify("화면 캡처", ex is UserFacingException ? ex.Message : "파일로 저장하지 못했어요. 저장 폴더를 확인해 주세요.", true);
            }
        }

        void OpenEditor()
        {
            var r = new CaptureResult
            {
                Image = image,
                Region = new Box((int)Math.Round((Left + Pad) * scale), (int)Math.Round((Top + Pad) * scale), image.PixelWidth, image.PixelHeight),
                Title = title,
                Time = time,
                Mode = "pin",
                Scale = scale
            };
            CaptureEditor.Open(r, null, false);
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
            items.Add(new CapMenuItem { Text = "닫기", Glyph = "close", Key = "Esc", Run = Close });
            if (pins.Count > 1) items.Add(new CapMenuItem { Text = "고정한 것 모두 닫기 (" + pins.Count + "개)", Glyph = "trash", Run = CloseAll });
            return items;
        }

        void ShowMenu()
        {
            CapMenu.Show(this, MenuItems(), true);
        }

        // ── 시험용 ──

        /// 띄우지 않고 만든다(place: 그림이 놓일 곳, 창 좌표). 시험이 화면 밖에 띄워 마우스·키를 넣어 본다.
        internal static CapturePin ForTest(BitmapSource img, DateTime time, string title, Rect place, double scale)
        {
            return new CapturePin(img, time, title, place, scale, false);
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
    }
}
