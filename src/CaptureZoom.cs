// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 화면 확대 · 화면에 그리기: 단축키를 누른 순간의 화면을 얼려 마우스가 있는 모니터를 덮고, 크게 보거나 그 위에 그린다.
// 수업 중에 작은 글씨를 크게 보여 주거나, 화면 위에 바로 동그라미·화살표를 그려 짚어 줄 때 쓴다.
// 계산(ZoomMath)과 키 → 도구(DrawKeys)는 창과 떼어 창 없이 시험한다. 그리기는 고정한 그림과 같은 CapInk를 쓴다.
// 얼린 그림만 보여 주므로 진짜 화면은 바뀌지 않고, 끝내면(Esc·오른쪽 클릭) 그대로 돌아간다.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Bakkum
{
    /// 화면 확대 계산(창 없이 시험한다). 자리는 모니터의 실제 픽셀.
    static class ZoomMath
    {
        /// 설정에서 고르는 처음 배율
        public static readonly double[] Starts = { 1.25, 1.5, 1.75, 2, 3, 4 };
        public const double Least = 1, Most = 16, Step = 1.25;
        /// 부드럽게 움직일 때 걸리는 시간(ms)
        public const double Glide = 180;

        /// 설정 값을 고를 수 있는 배율로(모르는 값이면 2배)
        public static double StartOf(double setting)
        {
            foreach (var s in Starts)
            {
                if (Math.Abs(s - setting) < 0.001) return s;
            }
            return 2;
        }

        public static double Clamp(double z)
        {
            if (double.IsNaN(z) || double.IsInfinity(z)) return Least;
            return Math.Max(Least, Math.Min(Most, z));
        }

        /// 휠 한 칸(notches만큼) 키우거나 줄인 배율
        public static double Wheel(double z, int notches)
        {
            double n = Clamp(z * Math.Pow(Step, notches));
            return Math.Abs(n - 1) < 0.02 ? 1 : n;
        }

        /// 보는 곳: 마우스 아래 픽셀이 마우스 아래에 그대로 남는 네모. 모니터 가장자리로 가면 가장자리까지 보이고, 모니터 밖으로는 나가지 않는다.
        public static Rect View(double w, double h, Point mouse, double z)
        {
            z = Clamp(z);
            double mx = Math.Max(0, Math.Min(w, mouse.X)), my = Math.Max(0, Math.Min(h, mouse.Y));
            return new Rect(mx * (1 - 1 / z), my * (1 - 1 / z), w / z, h / z);
        }

        /// 창의 한 점(창 좌표) → 그림 픽셀. winW: 창 너비(창 좌표).
        public static Point ToImage(Rect view, double winW, Point p)
        {
            double k = winW / view.Width;
            return new Point(view.X + p.X / k, view.Y + p.Y / k);
        }

        /// 0~1 사이를 처음과 끝이 느린 곡선으로
        public static double Ease(double t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return t * t * (3 - 2 * t);
        }
    }

    /// 화면에 그리기의 키(창 없이 시험한다)
    static class DrawKeys
    {
        /// 끌기를 시작할 때 누르고 있던 키 → 도구. ""이면 지금 펜(펜·형광펜·흐리게).
        public static string ToolFor(bool ctrl, bool shift, bool tab)
        {
            if (ctrl && shift) return "arrow";
            if (ctrl) return "rect";
            if (tab) return "oval";
            if (shift) return "line";
            return "";
        }

        /// 색 키: 빨강 R · 초록 G · 파랑 B · 주황 O · 노랑 Y · 분홍 P · 흰색 W · 검정 K (분홍 말고는 결과 창의 색과 같다)
        public static readonly Key[] Keys = { Key.R, Key.G, Key.B, Key.O, Key.Y, Key.P, Key.W, Key.K };
        public static readonly uint[] Colors = { 0xF03E3E, 0x40C057, 0x228BE6, 0xFD7E14, 0xFAB005, 0xE64980, 0xFFFFFF, 0x212529 };
        public static readonly string[] Names = { "빨강", "초록", "파랑", "주황", "노랑", "분홍", "흰색", "검정" };

        public static int ColorIndex(Key k)
        {
            return Array.IndexOf(Keys, k);
        }

        /// 펜 굵기(화면 점). Ctrl+휠·Ctrl+↑↓로 한 칸씩.
        public static readonly double[] Widths = { 2, 3, 4, 6, 8, 12, 16, 24 };
        public const int StartWidth = 2;

        /// 글자 크기(화면 점): 굵기 단계와 같은 여덟 단계(T로 쓰는 글자)
        public static readonly double[] TextSizes = { 14, 18, 22, 28, 36, 48, 64, 84 };

        public static int Widen(int i, int d)
        {
            return Math.Max(0, Math.Min(Widths.Length - 1, i + d));
        }
    }

    sealed class CaptureZoom : Window
    {
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);

        static CaptureZoom current;

        /// 시험용: 클립보드에 넣는 대신 부른다
        internal static Func<BitmapSource, bool> CopyHookForTest;
        /// 시험용: 진짜 마우스를 옮기는 대신 부른다(실제 픽셀)
        internal static Action<Point> MoveCursorHookForTest;

        readonly CaptureScreen screen;
        readonly int W, H;
        readonly double winW, winH;
        readonly bool preview;
        readonly Stage stage;
        /// 창 내용의 뿌리. 창 안 좌표(마우스 자리·그리는 자리)는 모두 이 뿌리 기준이고, 크기는 winW × winH다.
        readonly Grid root;
        /// 모니터별 배율 창으로 떴는지(배율이 주 화면과 다른 모니터)
        bool sharp;
        /// 시험용: 포커스를 가져오지 않고 띄운다
        bool quietForTest;
        CapInk ink;
        /// 쓰는 중인 글자 칸(T)과 그 칸을 얹는 판(그림 픽셀 좌표를 보이는 배율로)
        TextBox textBox;
        readonly Canvas textLayer;
        readonly Border hint;
        readonly Border hintDot;
        readonly TextBlock hintTitle, hintLines;
        readonly Border tag;
        readonly TextBlock tagText;
        readonly DispatcherTimer tagTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.4) };
        readonly DispatcherTimer fadeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        readonly Dictionary<string, ImageSource> blurred = new Dictionary<string, ImageSource>();

        /// zoom(크게 보기) · draw(그리기) · pick(복사·저장할 곳 고르기)
        string mode;
        bool fromZoom;
        double z = 1, animFrom = 1, animTo = 1;
        DateTime animAt;
        bool animating;
        Rect view;
        /// 마우스 자리(창 좌표)
        Point mouse;

        /// pen · marker(형광펜) · blur · blur2(세게 흐리게)
        string penMode = "pen";
        uint rgb = DrawKeys.Colors[0];
        int width = DrawKeys.StartWidth;
        string pickWhat, pickBack;
        Point pickA;
        Rect? pickRect;
        bool pickDragging;
        bool hintHidden, finished;
        readonly bool smooth, soft;

        public static bool Active
        {
            get { return current != null; }
        }

        // ── 시작 ──

        /// 단축키·메뉴에서: zoom(화면 확대) · draw(화면에 그리기). 이미 떠 있으면 같은 키는 끝내고, 확대 중의 그리기 키는 그리기로 넘어간다.
        public static void Start(string mode)
        {
            if (current != null)
            {
                current.FromHotkey(mode);
                return;
            }
            CaptureDesk desk;
            try
            {
                desk = CaptureDesk.Grab(false, null);
            }
            catch (Exception ex)
            {
                Log.Write("화면 확대 얼리기 실패: " + ex.GetType().Name + " " + ex.Message);
                App.Notify(mode == "draw" ? "화면에 그리기" : "화면 확대", ex is UserFacingException ? ex.Message : "화면을 읽지 못했어요. 잠시 뒤에 다시 해 주세요.", true);
                return;
            }
            var s = AppSettings.Current;
            var sc = desk.ScreenAt(desk.Cursor);
            CaptureZoom z = null;
            try
            {
                z = new CaptureZoom(sc, sc.ToDip(desk.Cursor), mode, s.CaptureZoomStart, s.CaptureZoomSmooth, s.CaptureZoomSoft, false);
                current = z;
                z.Open();
                z.Activate();
                z.Focus();
            }
            catch (Exception ex)
            {
                // 띄우다 실패해도 '떠 있음'이 남지 않게(다음 단축키가 없는 창으로 가지 않게)
                current = null;
                Log.Write("화면 확대 창 띄우기 실패: " + ex.GetType().Name + " " + ex.Message);
                if (z != null)
                {
                    try { z.Close(); }
                    catch (Exception) { }
                }
                App.Notify(mode == "draw" ? "화면에 그리기" : "화면 확대", "화면을 덮지 못했어요. 다시 해 주세요.", true);
            }
        }

        /// 띄운 뒤 키를 받을 수 있는지(포커스). 못 얻었으면 한 번 더 앞으로 가져오고, 그래도 안 되면 한 번 눌러 달라고 알린다.
        internal void CheckFocus(bool active, bool retried)
        {
            if (active || finished || quietForTest) return;
            if (!retried && !preview)
            {
                Activate();
                return;
            }
            Say("화면을 한 번 눌러 주세요 · 그래야 키가 이 화면으로 와요", 4);
        }

        /// 다른 단축키가 눌렸다(전역 단축키는 이 창보다 먼저 받는다)
        /// 떠 있는 동안 단축키가 왔다. 이 창이 맡았으면 true, 아니면 false(그러면 그 캡처를 평소대로 한다:
        /// 확대한 채 새 캡처 키를 누르면 확대한 화면이 얼려져 그 위에서 골라 찍는다).
        internal static bool TakeHotkey(string m)
        {
            return current != null && current.FromHotkey(m);
        }

        internal bool FromHotkey(string m)
        {
            if (m == "draw" && mode == "zoom")
            {
                EnterDraw(true);
                return true;
            }
            // 지금 화면을 연 키(확대 중 확대 키, 그리기 중 그리기 키)는 끝내기. 그 밖의 단축키는 이 창도 같은 조합을 쓰면
            // 이 창의 일이 먼저다(사용자가 Ctrl+Shift+Z로 바꿔 둔 확대 키는 그리기 중 '다시', Ctrl+Shift+S로 바꿔 둔 새 캡처 키는 '골라서 저장').
            bool mine = m == "draw" || (m == "zoom" && mode == "zoom");
            ModifierKeys mods;
            Key k;
            if (!mine && CaptureKeys.TryParseKey(CaptureKeys.TextOf(m), out mods, out k) && HandleKey(k, mods)) return true;
            if (m == "zoom" || m == "draw")
            {
                AskFinish();
                return true;
            }
            return false;
        }

        DateTime finishAskedAt = DateTime.MinValue;

        /// 단축키로 끝내기: 그린 것이 있으면 한 번은 알리기만 하고, 3초 안에 한 번 더 누르면 끝낸다(그린 것이 말없이 사라지지 않게)
        void AskFinish()
        {
            EndText(true);
            if (ink.HasMarks && (DateTime.Now - finishAskedAt).TotalSeconds > 3)
            {
                finishAskedAt = DateTime.Now;
                Say("그린 것이 있어요 · 한 번 더 누르면 끝나요", 3);
                return;
            }
            Finish();
        }

        public static void StopForQuit()
        {
            if (current != null) current.Finish();
        }

        /// 그림 확인용: zoom(2배로 크게 본 모습) · draw(표시를 얹은 모습) · text(그 위에 글자를 쓰는 중). 화면에 띄우지 않는다.
        internal static Window Preview(string state)
        {
            var desk = CaptureUi.DemoDesk();
            var sc = desk.Screens[0];
            bool draw = state == "draw" || state == "text";
            var w = new CaptureZoom(sc, new Point(430, 250), draw ? "draw" : "zoom", 2, false, true, true);
            if (draw) w.DemoMarks();
            if (state == "text")
            {
                w.mouse = new Point(160, 330);
                w.HandleKey(Key.B, ModifierKeys.None);
                w.HandleKey(Key.T, ModifierKeys.None);
                w.textBox.Text = "여기 먼저";
                w.textBox.CaretIndex = w.textBox.Text.Length;
            }
            return w;
        }

        /// 시험용: 띄우지 않고 만든다(smooth: 부드럽게 움직이기)
        internal static CaptureZoom ForTest(CaptureScreen sc, Point mouseDip, string mode, double start, bool smooth)
        {
            return new CaptureZoom(sc, mouseDip, mode, start, smooth, true, false);
        }

        /// 시험용: soft(확대한 그림을 부드럽게)까지 정해서 만든다
        internal static CaptureZoom ForTest(CaptureScreen sc, Point mouseDip, string mode, double start, bool smooth, bool soft)
        {
            return new CaptureZoom(sc, mouseDip, mode, start, smooth, soft, false);
        }

        CaptureZoom(CaptureScreen sc, Point mouseDip, string startMode, double start, bool smoothOn, bool softOn, bool forPreview)
        {
            screen = sc;
            W = sc.Real.Width;
            H = sc.Real.Height;
            winW = sc.Dip.Width;
            winH = sc.Dip.Height;
            preview = forPreview;
            smooth = smoothOn;
            soft = softOn;
            mouse = mouseDip;
            mode = startMode == "draw" ? "draw" : "zoom";
            ink = NewInk();
            view = new Rect(0, 0, W, H);

            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            Background = Brushes.Black;
            // 한글 입력 상태에서 T(ㅅ)·색 키의 조합이 새 글자 칸에 딸려 들어가지 않게, 입력기는 글자 칸에서만 켠다
            InputMethod.SetIsInputMethodEnabled(this, false);
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = sc.Dip.X;
            Top = sc.Dip.Y;
            Width = winW;
            Height = winH;
            Title = (mode == "draw" ? "화면에 그리기 · " : "화면 확대 · ") + AppInfo.Name;
            FontFamily = Theme.Font;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            Cursor = mode == "draw" ? Cursors.Cross : Cursors.Arrow;

            stage = new Stage { Owner = this, Width = winW, Height = winH };
            RenderOptions.SetBitmapScalingMode(stage, soft ? BitmapScalingMode.HighQuality : BitmapScalingMode.NearestNeighbor);
            var hue = Theme.HueOf("record");

            // 키 안내: 왼쪽 아래 작은 카드. 4초 뒤 옅어지고, 마우스가 다가오면 반대쪽으로 비킨다. F1로 숨기기.
            hintDot = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), BorderBrush = Theme.Line2, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            hintTitle = Theme.Text("", 14, FontWeights.Bold, Theme.Ink);
            hintTitle.TextWrapping = TextWrapping.NoWrap;
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            head.Children.Add(hintDot);
            head.Children.Add(hintTitle);
            hintLines = Theme.Text("", 12.5, FontWeights.Normal, Theme.Ink2);
            hintLines.LineHeight = 19;
            hintLines.TextWrapping = TextWrapping.NoWrap;
            var hintStack = new StackPanel();
            hintStack.Children.Add(head);
            hintStack.Children.Add(hintLines);
            hint = new Border
            {
                Background = Theme.Sheet,
                BorderBrush = Theme.Line2,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(14, 10, 16, 11),
                Margin = new Thickness(18),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
                IsHitTestVisible = false,
                Effect = Theme.Shadow(Theme.InkColor, 16, 3, 0.2),
                Child = hintStack
            };
            tagText = Theme.Text("", 13.5, FontWeights.Bold, Theme.Ink);
            tagText.TextWrapping = TextWrapping.NoWrap;
            tag = new Border
            {
                Background = hue.VividBrush,
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 5, 12, 5),
                Margin = new Thickness(0, 18, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed,
                Child = tagText
            };
            textLayer = new Canvas { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            root = new Grid();
            root.Children.Add(stage);
            root.Children.Add(textLayer);
            root.Children.Add(hint);
            root.Children.Add(tag);
            Content = root;
            UpdateHint();
            if (mode == "zoom") ZoomTo(ZoomMath.StartOf(start));
            if (preview) return;

            tagTimer.Tick += delegate
            {
                tagTimer.Stop();
                tag.Visibility = Visibility.Collapsed;
            };
            fadeTimer.Tick += delegate
            {
                fadeTimer.Stop();
                hint.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, TimeSpan.FromMilliseconds(400)));
            };
            SourceInitialized += delegate
            {
                // Alt+Tab 목록에 나오지 않게
                IntPtr h = new WindowInteropHelper(this).Handle;
                SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x00000080);
            };
            Loaded += delegate { fadeTimer.Start(); };
            ContentRendered += delegate
            {
                CheckFocus(IsActive, false);
                var again = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                again.Tick += delegate
                {
                    again.Stop();
                    CheckFocus(IsActive, true);
                };
                again.Start();
            };
            // 마우스 자리는 창이 아니라 뿌리 기준으로 읽는다: 모니터별 배율 창에서는 뿌리에 배율 맞춤이 걸려 창 기준 값과 다르다
            MouseMove += delegate (object s, MouseEventArgs e)
            {
                MovedTo(e.GetPosition(root), e.LeftButton == MouseButtonState.Pressed);
                KeepHintAway();
            };
            MouseLeftButtonDown += delegate (object s, MouseButtonEventArgs e)
            {
                if (InText(e.OriginalSource)) return;
                // Tab은 누르는 순간의 실제 키 상태로 본다(뗀 것을 놓쳐도 계속 동그라미가 되지 않게)
                PressAt(e.GetPosition(root), Keyboard.Modifiers, Keyboard.IsKeyDown(Key.Tab));
                if (ink.Busy || pickDragging) CaptureMouse();
                e.Handled = true;
            };
            MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                ReleaseAt(e.GetPosition(root));
                if (IsMouseCaptured) ReleaseMouseCapture();
                e.Handled = true;
            };
            MouseRightButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                // 글자 칸 안의 오른쪽 클릭은 칸의 메뉴(붙여넣기 등)
                if (InText(e.OriginalSource)) return;
                RightClick();
                e.Handled = true;
            };
            // 글자 칸이 먹은 휠도 받는다(칸 위에서 Ctrl+휠로 글자 크기)
            AddHandler(MouseWheelEvent, new MouseWheelEventHandler(delegate (object s, MouseWheelEventArgs e)
            {
                Wheel(e.Delta, Keyboard.Modifiers);
                e.Handled = true;
            }), true);
            LostMouseCapture += delegate
            {
                if (ink.Busy) ink.Cancel();
                pickDragging = false;
                stage.InvalidateVisual();
            };
            PreviewKeyDown += delegate (object s, KeyEventArgs e)
            {
                Key k = CaptureKeys.RealKey(e);
                if (k == Key.Tab)
                {
                    // Tab은 '동그라미로 그리기'에 쓴다(포커스를 옮기지 않는다)
                    e.Handled = true;
                    return;
                }
                if (HandleKey(k, Keyboard.Modifiers)) e.Handled = true;
            };
            PreviewKeyUp += delegate (object s, KeyEventArgs e)
            {
                if (CaptureKeys.RealKey(e) == Key.Tab)
                {
                    e.Handled = true;
                }
            };
            // 다른 창으로 넘어가면 끝낸다(얼린 화면이 진짜 화면을 가린 채 남지 않게)
            Deactivated += delegate { Finish(); };
            Closed += delegate
            {
                finished = true;
                tagTimer.Stop();
                fadeTimer.Stop();
                StopGlide();
                if (current == this) current = null;
            };
        }

        /// 창을 띄운다. 배율이 주 화면과 다른 모니터에서는 모니터별 배율 창으로 만들어, 얼린 그림이 흐려지지 않고 1배일 때 픽셀 그대로 보이게 한다.
        /// 그때 창의 Width·Height는 주 화면 배율 기준 값으로 바뀌므로, 창 안 셈에는 늘 winW·winH를 쓴다.
        internal void Open()
        {
            sharp = SharpWindow.Fill(this, root, screen);
            if (sharp) HookMenus();
            Show();
        }

        static bool menusHooked;

        /// 글자 칸의 오른쪽 클릭 메뉴(잘라내기·복사·붙여넣기)는 WPF가 속에서 만들어 따로 뜨는 창으로 연다.
        /// 모니터별 배율 창에서는 그런 창의 자리 셈이 어긋나므로, 메뉴가 열리는 순간 자리를 직접 정해 준다.
        /// '열렸다'는 일은 창까지 올라오지 않아 메뉴 종류에 건다(한 번만 걸고, 모니터별 배율로 뜬 화면 확대 창의 메뉴만 손댄다).
        static void HookMenus()
        {
            if (menusHooked) return;
            menusHooked = true;
            EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler(MenuOpened));
        }

        static void MenuOpened(object s, RoutedEventArgs e)
        {
            var cm = s as ContextMenu;
            var target = cm == null ? null : cm.PlacementTarget;
            var z = target == null ? null : Window.GetWindow(target) as CaptureZoom;
            if (z == null || !z.sharp) return;
            bool? forced = z.MenuByKeyForTest;
            bool byKey = forced != null ? forced.Value : InputManager.Current.MostRecentInputDevice is KeyboardDevice;
            z.PlaceMenu(cm, byKey);
        }

        /// 메뉴 자리: 마우스로 열었으면 마우스 자리, 키(Shift+F10·메뉴 키)로 열었으면 글자 칸의 깜박이는 자리 바로 아래
        void PlaceMenu(ContextMenu cm, bool byKey)
        {
            Point at = screen.ToDip(CaptureDesk.CursorNow());
            var tb = textBox;
            if (byKey && tb != null)
            {
                Rect c = tb.GetRectFromCharacterIndex(tb.CaretIndex);
                at = tb.TranslatePoint(c.IsEmpty ? new Point(0, tb.ActualHeight) : c.BottomLeft, root);
            }
            cm.Placement = System.Windows.Controls.Primitives.PlacementMode.Absolute;
            cm.HorizontalOffset = screen.Dip.X + at.X;
            cm.VerticalOffset = screen.Dip.Y + at.Y;
        }

        CapInk NewInk()
        {
            return new CapInk(W, H) { Editable = false };
        }

        // ── 보는 곳 ──

        /// 창 좌표 한 점이 그림 몇 픽셀인지의 역수(그림 한 픽셀 = 창 몇 점)
        double K
        {
            get { return winW / view.Width; }
        }

        Point ImgAt(Point p)
        {
            return ZoomMath.ToImage(view, winW, p);
        }

        void UpdateView()
        {
            if (mode != "zoom") return;
            view = ZoomMath.View(W, H, new Point(mouse.X * W / winW, mouse.Y * H / winH), z);
            stage.InvalidateVisual();
        }

        void ZoomTo(double target)
        {
            target = ZoomMath.Clamp(target);
            animTo = target;
            if (!smooth || preview)
            {
                StopGlide();
                z = target;
                UpdateView();
                UpdateHint();
                return;
            }
            animFrom = z;
            animAt = DateTime.Now;
            if (!animating)
            {
                animating = true;
                CompositionTarget.Rendering += Glide;
            }
        }

        void Glide(object sender, EventArgs e)
        {
            double t = (DateTime.Now - animAt).TotalMilliseconds / ZoomMath.Glide;
            z = animFrom + (animTo - animFrom) * ZoomMath.Ease(t);
            if (t >= 1)
            {
                z = animTo;
                StopGlide();
            }
            UpdateView();
            UpdateHint();
        }

        void StopGlide()
        {
            if (!animating) return;
            animating = false;
            CompositionTarget.Rendering -= Glide;
        }

        // ── 마우스(창 좌표. 자동 시험도 이 길로 누른다) ──

        internal void MovedTo(Point p, bool pressed)
        {
            mouse = p;
            if (mode == "zoom")
            {
                UpdateView();
                return;
            }
            if (mode == "pick")
            {
                if (pickDragging)
                {
                    pickRect = new Rect(pickA, InWindow(p));
                    stage.InvalidateVisual();
                }
                return;
            }
            if (!ink.Busy) return;
            if (!pressed)
            {
                ReleaseAt(p);
                return;
            }
            ink.DragTo(ImgAt(p), false);
            stage.InvalidateVisual();
        }

        Point InWindow(Point p)
        {
            return new Point(Math.Max(0, Math.Min(winW, p.X)), Math.Max(0, Math.Min(winH, p.Y)));
        }

        /// 왼쪽 단추를 눌렀다. 확대 중이면 그 모습 그대로 그리기로 넘어가 바로 그리기 시작한다.
        internal void PressAt(Point p, ModifierKeys mods, bool tab)
        {
            mouse = p;
            if (textBox != null)
            {
                // 글을 쓰는 중에 다른 곳을 누르면 쓴 글을 남기고 마치기만 한다(그 누름으로 그리지 않는다)
                EndText(true);
                return;
            }
            if (mode == "pick")
            {
                pickDragging = true;
                pickA = InWindow(p);
                pickRect = new Rect(pickA, pickA);
                return;
            }
            if (mode == "zoom") EnterDraw(true);
            if (ink.Busy) return;
            string t = DrawKeys.ToolFor((mods & ModifierKeys.Control) != 0, (mods & ModifierKeys.Shift) != 0, tab);
            if (t == "") t = penMode == "marker" ? "marker" : penMode == "pen" ? "pen" : "blur";
            ink.Tool = t;
            ink.BlurStyle = penMode == "blur2" ? "blur2" : "blur";
            ink.Rgb = rgb;
            ink.Size = SizeNow(t);
            ink.Press(ImgAt(p), 8 / K);
            stage.InvalidateVisual();
        }

        internal void ReleaseAt(Point p)
        {
            mouse = p;
            if (mode == "pick")
            {
                if (!pickDragging) return;
                pickDragging = false;
                Rect r = new Rect(pickA, InWindow(p));
                pickRect = r;
                if (r.Width >= 4 && r.Height >= 4) Output(pickWhat, r);
                EndPick();
                return;
            }
            if (!ink.Busy) return;
            ink.Release(ImgAt(p));
            stage.InvalidateVisual();
        }

        /// 오른쪽 단추: 고르기 → 그만두기, 확대에서 넘어온 그리기 → 확대로(그린 것은 지운다), 그 밖에는 끝
        internal void RightClick()
        {
            if (textBox != null)
            {
                // 쓰는 중이면 쓴 글을 남기고 마치기만
                EndText(true);
                return;
            }
            if (mode == "pick")
            {
                EndPick();
                return;
            }
            if (mode == "draw" && fromZoom)
            {
                if (ink.Busy) ink.Cancel();
                ink = NewInk();
                mode = "zoom";
                fromZoom = false;
                Cursor = Cursors.Arrow;
                UpdateView();
                UpdateHint();
                stage.InvalidateVisual();
                return;
            }
            Finish();
        }

        internal void Wheel(int delta, ModifierKeys mods)
        {
            int n = delta > 0 ? 1 : -1;
            if (mode == "draw" && (mods & ModifierKeys.Control) != 0)
            {
                Widen(n);
                return;
            }
            if (mode == "zoom") ZoomTo(ZoomMath.Wheel(animTo, n));
        }

        void EnterDraw(bool fromZ)
        {
            // 움직이던 확대는 멈춘 자리에서 그대로 굳힌다
            if (animating)
            {
                StopGlide();
                animTo = z;
            }
            mode = "draw";
            fromZoom = fromZ;
            ink = NewInk();
            Cursor = Cursors.Cross;
            UpdateHint();
            stage.InvalidateVisual();
        }

        /// 지금 도구의 굵기(그림 픽셀): 화면에서 늘 같은 굵기로 보이게 확대 배율로 나눈다
        double SizeNow(string t)
        {
            double w = DrawKeys.Widths[width];
            if (t == "marker") w = Math.Max(w * 3, 12);
            else if (t == "blur") w = Math.Max(w * 4, 20);
            else if (t == "step") w = Math.Max(26, w * 6);
            return w / K;
        }

        void Widen(int d)
        {
            width = DrawKeys.Widen(width, d);
            if (textBox != null)
            {
                // 쓰는 중인 글자 크기를 바로 바꾼다
                ink.Writing.Size = TextSizeNow();
                CapInk.StyleText(textBox, ink.Writing, K);
                Say("글자 크기 " + (width + 1) + " / " + DrawKeys.TextSizes.Length);
            }
            else Say("굵기 " + (width + 1) + " / " + DrawKeys.Widths.Length);
            UpdateHint();
        }

        /// 지금 굵기 단계의 글자 크기(그림 픽셀): 화면에서 늘 같은 크기로 보이게 확대 배율로 나눈다
        double TextSizeNow()
        {
            return DrawKeys.TextSizes[width] / K;
        }

        // ── 글자(T) ──

        /// 마우스 자리에서 새 글을 쓰기 시작한다
        void BeginText()
        {
            if (textBox != null || ink.Busy) return;
            ink.Rgb = rgb;
            var m = ink.NewText(ImgAt(mouse), TextSizeNow());
            ink.BeginWrite(m, true);
            double k = K;
            textLayer.RenderTransform = new MatrixTransform(k, 0, 0, k, -view.X * k, -view.Y * k);
            var tb = CapInk.TextBoxFor(m, k, TextDone);
            Canvas.SetLeft(tb, m.X1);
            Canvas.SetTop(tb, m.Y1);
            textBox = tb;
            textLayer.Children.Add(tb);
            Cursor = Cursors.IBeam;
            UpdateHint();
        }

        void TextDone(TextBox tb, bool keep)
        {
            if (tb != textBox) return;
            EndText(keep);
        }

        /// 쓰던 글을 마친다(keep: 남길지). 쓰는 중이 아니면 아무것도 하지 않는다.
        void EndText(bool keep)
        {
            var tb = textBox;
            if (tb == null) return;
            textBox = null;
            textLayer.Children.Remove(tb);
            ink.EndWrite(tb.Text, keep);
            if (mode == "draw") Cursor = Cursors.Cross;
            UpdateHint();
            stage.InvalidateVisual();
            // 마친 뒤(Esc는 쓰던 글만 버리고 그리기는 계속) 키가 다시 이 창으로 오게
            if (!preview && !finished && IsActive) Focus();
        }

        bool InText(object source)
        {
            var d = source as DependencyObject;
            return textBox != null && d != null && (d == textBox || textBox.IsAncestorOf(d));
        }

        // ── 키 ──

        /// 키 하나(자동 시험도 이 길로 누른다). 처리했으면 true.
        internal bool HandleKey(Key k, ModifierKeys m)
        {
            bool ctrl = (m & ModifierKeys.Control) != 0, shift = (m & ModifierKeys.Shift) != 0;
            // Alt가 섞인 조합(Ctrl+Alt+Z 같은 전역 단축키)은 이 창의 키가 아니다
            if ((m & ModifierKeys.Alt) != 0) return false;
            if (textBox != null)
            {
                // 글을 쓰는 동안 키는 모두 글자 칸으로(색 키·E·N·X·Space·Esc가 기능으로 먹지 않게).
                // Ctrl+↑↓은 글자 크기, 복사·저장은 쓴 글을 마치고 한다.
                if (ctrl && !shift && (k == Key.Up || k == Key.Down))
                {
                    Widen(k == Key.Up ? 1 : -1);
                    return true;
                }
                // 칸에 고른 글자가 있으면 Ctrl+C는 그 글자 복사(칸의 일). Ctrl+X·V·A도 늘 칸의 일.
                if (!(ctrl && (k == Key.C || k == Key.S))) return false;
                if (k == Key.C && !shift && textBox.SelectionLength > 0) return false;
                EndText(true);
            }
            if (k == Key.F1)
            {
                hintHidden = !hintHidden;
                hint.BeginAnimation(OpacityProperty, null);
                hint.Opacity = 1;
                hint.Visibility = hintHidden ? Visibility.Collapsed : Visibility.Visible;
                return true;
            }
            if (k == Key.Escape)
            {
                if (mode == "pick") EndPick();
                else if (ink.Busy)
                {
                    if (IsMouseCaptured) ReleaseMouseCapture();
                    ink.Cancel();
                    stage.InvalidateVisual();
                }
                else Finish();
                return true;
            }
            if (ctrl && (k == Key.C || k == Key.S))
            {
                string what = k == Key.C ? "copy" : "save";
                if (shift) StartPick(what);
                else if (mode != "pick") Output(what, null);
                return true;
            }
            if (mode == "pick") return false;
            if (mode == "zoom")
            {
                if (k == Key.Up || k == Key.Add || k == Key.OemPlus)
                {
                    ZoomTo(ZoomMath.Wheel(animTo, 1));
                    return true;
                }
                if (k == Key.Down || k == Key.Subtract || k == Key.OemMinus)
                {
                    ZoomTo(ZoomMath.Wheel(animTo, -1));
                    return true;
                }
                return false;
            }
            // 그리기
            if (ctrl && k == Key.Z && !shift)
            {
                if (ink.Undo()) Say("되돌렸어요");
                stage.InvalidateVisual();
                return true;
            }
            if (ctrl && (k == Key.Y || (k == Key.Z && shift)))
            {
                if (ink.Redo()) Say("다시 했어요");
                stage.InvalidateVisual();
                return true;
            }
            if (ctrl && (k == Key.Up || k == Key.Down))
            {
                Widen(k == Key.Up ? 1 : -1);
                return true;
            }
            if (ctrl) return false;
            if (ink.Busy) return false;
            if (k == Key.E)
            {
                if (ink.Clear()) Say("모두 지웠어요 · Ctrl+Z로 되돌려요");
                stage.InvalidateVisual();
                return true;
            }
            if (k == Key.Space)
            {
                CenterCursor();
                return true;
            }
            if (k == Key.T && !shift)
            {
                // 글자: 마우스 자리에서 바로 쓴다
                BeginText();
                return true;
            }
            if (k == Key.N)
            {
                // 번호: 마우스 자리에 1·2·3…
                ink.Tool = "step";
                ink.Rgb = rgb;
                ink.Size = SizeNow("step");
                Point at = ImgAt(mouse);
                ink.Press(at, 8 / K);
                ink.Release(at);
                stage.InvalidateVisual();
                return true;
            }
            if (k == Key.X)
            {
                penMode = shift ? "blur2" : "blur";
                Say(shift ? "세게 흐리게 칠하는 펜" : "흐리게 칠하는 펜");
                UpdateHint();
                return true;
            }
            int ci = DrawKeys.ColorIndex(k);
            if (ci >= 0)
            {
                rgb = DrawKeys.Colors[ci];
                penMode = shift ? "marker" : "pen";
                Say((shift ? "형광펜 · " : "펜 · ") + DrawKeys.Names[ci]);
                UpdateHint();
                return true;
            }
            return false;
        }

        /// 마우스를 이 모니터 가운데로(Space)
        void CenterCursor()
        {
            var real = new Point(screen.Real.X + W / 2.0, screen.Real.Y + H / 2.0);
            mouse = new Point(winW / 2, winH / 2);
            var hook = MoveCursorHookForTest;
            if (hook != null) hook(real);
            else CaptureDesk.MoveCursor(real);
        }

        void StartPick(string what)
        {
            if (ink.Busy) ink.Cancel();
            if (mode != "pick")
            {
                if (animating)
                {
                    StopGlide();
                    animTo = z;
                }
                pickBack = mode;
            }
            mode = "pick";
            pickWhat = what;
            pickRect = null;
            pickDragging = false;
            Cursor = Cursors.Cross;
            Say(what == "copy" ? "복사할 곳을 끌어서 고르세요 · Esc 그만두기" : "저장할 곳을 끌어서 고르세요 · Esc 그만두기", 3);
            UpdateHint();
            stage.InvalidateVisual();
        }

        void EndPick()
        {
            mode = pickBack ?? "zoom";
            pickRect = null;
            pickDragging = false;
            Cursor = mode == "draw" ? Cursors.Cross : Cursors.Arrow;
            UpdateView();
            UpdateHint();
            stage.InvalidateVisual();
        }

        void Finish()
        {
            if (finished) return;
            EndText(true);
            finished = true;
            StopGlide();
            if (preview) return;
            Close();
        }

        // ── 복사·저장 ──

        /// 시험용: 그림 만들기·흐리게 계산·화면 그리기에서 일부러 실패하게
        internal static bool FailForTest;
        bool paintFailed;

        /// 지금 보이는 화면 그대로(모니터 픽셀 크기, 그린 것 포함). 안내 카드·꼬리표는 들어가지 않는다.
        BitmapSource Snapshot()
        {
            if (FailForTest) throw new OutOfMemoryException("시험");
            double k = W / view.Width;
            var dv = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(dv, soft ? BitmapScalingMode.HighQuality : BitmapScalingMode.NearestNeighbor);
            using (var dc = dv.RenderOpen())
            {
                dc.PushTransform(new MatrixTransform(k, 0, 0, k, -view.X * k, -view.Y * k));
                dc.DrawImage(screen.Image, new Rect(0, 0, W, H));
                ink.Paint(dc, 1 / k, Blurred);
                dc.Pop();
            }
            var rtb = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }

        /// region: 고른 곳(창 좌표). 없으면 화면 전체.
        void Output(string what, Rect? region)
        {
            EndText(true);
            try
            {
                OutputNow(what, region);
            }
            catch (Exception ex)
            {
                // 큰 모니터에서 메모리가 모자라는 등: 바꿈 전체가 꺼지지 않게 알리기만 한다
                Log.Write("화면 확대 " + what + " 실패: " + ex.GetType().Name);
                Say(what == "copy" ? "복사하지 못했어요 · 다시 해 주세요" : "저장하지 못했어요 · 다시 해 주세요", 3);
            }
        }

        void OutputNow(string what, Rect? region)
        {
            BitmapSource img = Snapshot();
            if (region != null)
            {
                Rect r = region.Value;
                double f = W / winW;
                int x = Math.Max(0, (int)Math.Round(r.X * f)), y = Math.Max(0, (int)Math.Round(r.Y * f));
                int w = Math.Min(W - x, (int)Math.Round(r.Width * f)), h = Math.Min(H - y, (int)Math.Round(r.Height * f));
                if (w < 1 || h < 1) return;
                var c = new CroppedBitmap(img, new Int32Rect(x, y, w, h));
                c.Freeze();
                img = c;
            }
            LastOutputForTest = img;
            if (what == "copy")
            {
                var hook = CopyHookForTest;
                bool ok = hook != null ? hook(img) : CaptureUi.Copy(img);
                Say(ok ? "복사했어요 · " + img.PixelWidth + " × " + img.PixelHeight : "다른 프로그램이 클립보드를 쓰고 있어서 복사하지 못했어요", 1.8);
                return;
            }
            try
            {
                LastSavedForTest = CaptureUi.SaveToFolder(img, DateTime.Now);
                Say("캡처 폴더에 저장했어요 · " + img.PixelWidth + " × " + img.PixelHeight, 1.8);
            }
            catch (Exception ex)
            {
                Log.Write("화면 확대 저장 실패: " + ex.GetType().Name);
                Say(ex is UserFacingException ? ex.Message : "저장하지 못했어요. 설정에서 캡처 폴더를 확인해 주세요.", 3);
            }
        }

        /// 흐리게 칠하는 펜이 보여 줄 흐린 화면(처음 쓸 때 한 번 만든다)
        ImageSource Blurred(string style)
        {
            ImageSource s;
            if (blurred.TryGetValue(style ?? "", out s)) return s;
            try
            {
                if (FailForTest) throw new OutOfMemoryException("시험");
                var b = Bgra.From(screen.Image);
                int radius = style == "blur2" ? Math.Max(16, W / 60) : Math.Max(6, W / 200);
                PhotoRender.BlurRegion(b, 0, 0, W, H, radius, false);
                var bmp = b.ToBitmap();
                bmp.Freeze();
                s = bmp;
            }
            catch (Exception ex)
            {
                // 흐린 화면을 못 만들면 그 자국은 회색으로 칠한다(그래도 원래 내용은 가린다)
                Log.Write("화면에 그리기 흐리게 실패: " + ex.GetType().Name);
                Say("흐리게 칠하지 못해서 회색으로 가렸어요", 3);
                s = null;
            }
            blurred[style ?? ""] = s;
            return s;
        }

        // ── 안내 ──

        void Say(string text)
        {
            Say(text, 1.4);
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

        /// 안내 카드의 첫 줄(지금 하는 일)과 키 목록
        internal string HintTitle()
        {
            if (mode == "pick") return pickWhat == "copy" ? "복사할 곳 고르기" : "저장할 곳 고르기";
            if (mode == "zoom") return "화면 확대 · " + Math.Round(animTo, 2) + "배";
            int ci = Array.IndexOf(DrawKeys.Colors, rgb);
            string color = ci >= 0 ? DrawKeys.Names[ci] : "";
            if (textBox != null) return "글자 쓰기 · " + color + " · 크기 " + (width + 1);
            string pen = penMode == "marker" ? "형광펜 · " + color : penMode == "blur" ? "흐리게 칠하기" : penMode == "blur2" ? "세게 흐리게 칠하기" : "펜 · " + color;
            return "화면에 그리기 · " + pen + " · 굵기 " + (width + 1);
        }

        internal string HintText()
        {
            if (mode == "pick") return "끌어서 고르면 바로 " + (pickWhat == "copy" ? "복사해요" : "저장해요") + "\nEsc·오른쪽 클릭 그만두기";
            if (mode == "zoom")
                return "휠·↑↓ 크게·작게 · 누르면 그 자리에서 그리기\nCtrl+C 복사 · Ctrl+S 저장 · Ctrl+Shift+C·S 골라서\nEsc·오른쪽 클릭 끝내기 · F1 안내 숨기기";
            if (textBox != null) return "Enter 마침 · Shift+Enter 줄 바꿈 · Esc 취소\nCtrl+휠·↑↓ 글자 크기 · 다른 곳을 누르면 마침";
            return "끌기 펜 · Shift 곧은 선 · Ctrl 네모 · Tab 동그라미 · Ctrl+Shift 화살표\n"
                + "R G B O Y P W K 색 · Shift+색 형광펜 · X 흐리게(Shift+X 세게)\n"
                + "N 번호 · T 글자 · Ctrl+휠·↑↓ 굵기 · Ctrl+Z 되돌리기 · E 모두 지우기\n"
                + "Space 가운데로 · Ctrl+C 복사 · Ctrl+S 저장 · 오른쪽 클릭 " + (fromZoom ? "확대로" : "끝내기") + " · Esc 끝내기 · F1 숨기기";
        }

        void UpdateHint()
        {
            hintTitle.Text = HintTitle();
            hintLines.Text = HintText();
            bool pen = mode == "draw" && (penMode == "pen" || penMode == "marker");
            hintDot.Visibility = pen ? Visibility.Visible : Visibility.Collapsed;
            hintDot.Background = CapPaint.BrushOf(CapPaint.ColorOf(rgb));
        }

        /// 마우스가 안내 카드 가까이 오면 반대쪽 아래 구석으로 옮긴다(가리지 않게)
        void KeepHintAway()
        {
            if (hint.Visibility != Visibility.Visible || hint.ActualWidth <= 0) return;
            bool left = hint.HorizontalAlignment == HorizontalAlignment.Left;
            double x0 = left ? 18 : winW - 18 - hint.ActualWidth, y0 = winH - 18 - hint.ActualHeight;
            var near = new Rect(x0 - 40, y0 - 40, hint.ActualWidth + 80, hint.ActualHeight + 80);
            if (near.Contains(mouse)) hint.HorizontalAlignment = left ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        }

        // ── 그리기 판 ──

        void PaintStage(DrawingContext dc)
        {
            if (paintFailed) return;
            try
            {
                PaintStageNow(dc);
            }
            catch (Exception ex)
            {
                // 그리기에서 난 예외가 바꿈 전체를 끄지 않게: 한 번 알리고, 이 창은 닫는다(얼린 화면이 멈춘 채 남지 않게)
                paintFailed = true;
                Log.Write("화면 확대 그리기 실패: " + ex.GetType().Name + " " + ex.Message);
                if (!preview) Dispatcher.BeginInvoke(new Action(delegate
                {
                    Finish();
                    App.Notify("화면 확대", "화면을 그리지 못해서 끝냈어요. 다시 해 주세요.", true);
                }));
            }
        }

        void PaintStageNow(DrawingContext dc)
        {
            if (FailForTest) throw new OutOfMemoryException("시험");
            double k = K;
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, winW, winH)));
            dc.PushTransform(new MatrixTransform(k, 0, 0, k, -view.X * k, -view.Y * k));
            dc.DrawImage(screen.Image, new Rect(0, 0, W, H));
            ink.Paint(dc, 1 / k, Blurred);
            dc.Pop();
            if (mode == "pick" && pickRect != null)
            {
                Rect r = pickRect.Value;
                var dim = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, winW, winH)), new RectangleGeometry(r));
                dim.Freeze();
                dc.DrawGeometry(Theme.Frozen(Color.FromArgb(110, 0x22, 0x25, 0x2F)), null, dim);
                var edge = new Pen(Theme.HueOf("record").VividBrush, 2);
                edge.Freeze();
                dc.DrawRectangle(null, edge, r);
            }
            dc.Pop();
        }

        sealed class Stage : FrameworkElement
        {
            public CaptureZoom Owner;

            protected override void OnRender(DrawingContext dc)
            {
                Owner.PaintStage(dc);
            }
        }

        /// 그림 확인용 표시: 네모 · 화살표 · 펜 · 형광펜 · 번호 · 흐리게
        void DemoMarks()
        {
            Action<Point[], ModifierKeys, bool> stroke = delegate (Point[] pts, ModifierKeys mods, bool tab)
            {
                PressAt(pts[0], mods, tab);
                for (int i = 1; i < pts.Length; i++) MovedTo(pts[i], true);
                ReleaseAt(pts[pts.Length - 1]);
            };
            stroke(new[] { new Point(112, 96), new Point(560, 150) }, ModifierKeys.Control, false);
            HandleKey(Key.B, ModifierKeys.None);
            stroke(new[] { new Point(820, 160), new Point(700, 300) }, ModifierKeys.Control | ModifierKeys.Shift, false);
            HandleKey(Key.Y, ModifierKeys.Shift);
            stroke(new[] { new Point(130, 230), new Point(300, 231), new Point(560, 232) }, ModifierKeys.None, false);
            HandleKey(Key.R, ModifierKeys.None);
            var wave = new List<Point>();
            for (int i = 0; i <= 24; i++) wave.Add(new Point(140 + i * 14, 400 + Math.Sin(i * 0.7) * 14));
            stroke(wave.ToArray(), ModifierKeys.None, false);
            stroke(new[] { new Point(870, 330), new Point(1080, 430) }, ModifierKeys.None, true);
            mouse = new Point(620, 120);
            HandleKey(Key.N, ModifierKeys.None);
            mouse = new Point(1110, 300);
            HandleKey(Key.N, ModifierKeys.None);
            HandleKey(Key.X, ModifierKeys.None);
            stroke(new[] { new Point(700, 520), new Point(820, 524), new Point(940, 520) }, ModifierKeys.None, false);
            HandleKey(Key.R, ModifierKeys.None);
            mouse = new Point(590, 330);
            HandleKey(Key.T, ModifierKeys.None);
            textBox.Text = "중요해요";
            EndText(true);
        }

        // ── 시험용 ──

        /// 모니터별 배율 창으로 떴는지
        internal bool SharpForTest
        {
            get { return sharp; }
        }

        /// 글자 칸의 메뉴를 키로 연 것(true)·마우스로 연 것(false)으로 친다(정하지 않으면 마지막에 쓴 입력 장치로 안다)
        internal bool? MenuByKeyForTest;

        /// 포커스를 빼앗지 않고 진짜 화면에 띄운다(얼린 그림이 화면에 픽셀 그대로 깔리는지 볼 때)
        internal void OpenQuietlyForTest()
        {
            quietForTest = true;
            ShowActivated = false;
            Open();
        }

        /// 창의 실제 픽셀 한 점(창 왼쪽 위에서 잰 값)이 뿌리 기준으로 어디인지. 마우스 일이 자리를 읽는 것과 같은 셈이다.
        internal Point RootPointForTest(Point clientPixel)
        {
            var src = PresentationSource.FromVisual(this);
            Point p = src.CompositionTarget.TransformFromDevice.Transform(clientPixel);
            return TranslatePoint(p, root);
        }

        internal string ModeForTest
        {
            get { return mode; }
        }

        internal double ZoomForTest
        {
            get { return z; }
        }

        internal Rect ViewForTest
        {
            get { return view; }
        }

        internal CapInk InkForTest
        {
            get { return ink; }
        }

        internal bool FinishedForTest
        {
            get { return finished; }
        }

        internal string TagForTest
        {
            get { return tag.Visibility == Visibility.Visible ? tagText.Text.Replace(((char)0x2060).ToString(), "") : ""; }
        }

        internal uint ColorForTest
        {
            get { return rgb; }
        }

        internal string PenForTest
        {
            get { return penMode; }
        }

        internal int WidthForTest
        {
            get { return width; }
        }

        internal bool HintShownForTest
        {
            get { return hint.Visibility == Visibility.Visible; }
        }

        /// 움직이던 확대를 끝까지(부드럽게 움직이기를 시험할 때)
        internal void GlideForTest(double ms)
        {
            if (!animating) return;
            animAt = DateTime.Now - TimeSpan.FromMilliseconds(ms);
            Glide(null, EventArgs.Empty);
        }

        internal BitmapSource SnapshotForTest()
        {
            return Snapshot();
        }

        /// 화면 그리기를 창 없이 한 번(OnRender와 같은 길)
        internal void PaintForTest()
        {
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen()) PaintStage(dc);
        }

        internal bool PaintFailedForTest
        {
            get { return paintFailed; }
        }

        internal ImageSource BlurredForTest(string style)
        {
            return Blurred(style);
        }

        internal void OutputForTest(string what)
        {
            Output(what, null);
        }

        /// 쓰는 중인 글자 칸(없으면 null)
        internal TextBox TextBoxForTest
        {
            get { return textBox; }
        }

        /// 글자 칸의 Enter(true)·Esc(false)를 누른 것처럼(창을 띄우지 않는 시험에서)
        internal void TextDoneForTest(bool keep)
        {
            if (textBox != null) TextDone(textBox, keep);
        }

        internal BitmapSource LastOutputForTest;
        internal string LastSavedForTest;
    }
}
