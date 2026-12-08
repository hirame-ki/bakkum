// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 스크롤 캡처의 화면 쪽: 고른 곳을 내려 가며 찍는 동안 테두리와 작은 막대를 띄우고,
// 진짜 화면 읽기·휠 굴리기를 계산(ScrollRun)에 이어 준다.
// 다른 프로그램을 띄우거나 그 프로그램 안에 끼어들지 않는다. 마우스 휠을 굴린 것과 같은 입력을 윈도우에 보낼 뿐이다(SendInput).
// 근거: Microsoft Learn의 SendInput·MOUSEINPUT(MOUSEEVENTF_WHEEL, 한 칸 = 120), SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE).
using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Box = System.Drawing.Rectangle;

namespace Bakkum
{
    static class CaptureScrollUi
    {
        [StructLayout(LayoutKind.Sequential)]
        struct MouseInput
        {
            public int Dx, Dy, Data, Flags, Time;
            public IntPtr Extra;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Input
        {
            public int Type;
            public MouseInput Mouse;
        }

        [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint count, Input[] inputs, int size);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);

        /// 스크롤 캡처를 할 수 있는 가장 작은 곳(실제 픽셀)
        public const int MinW = 60, MinH = 120;
        /// 고르기 화면이 사라지고 찍을 창이 다시 그려질 때까지 기다리는 시간, 화면을 읽는 간격(ms)
        const int WarmUpMs = 280, TickMs = 30;

        static ScrollRun run;
        static CaptureScrollBar bar;
        static CaptureScrollFrame frame;
        static DispatcherTimer timer;
        static Stopwatch clock;
        static CaptureDesk desk;
        static Box region, around;
        static Action<CaptureResult> done;
        static Point cursorBefore;
        static bool cursorMoved, started, finishing, escWasDown;
        static double scale = 1;

        public static bool Active
        {
            get { return timer != null; }
        }

        /// 그 크기의 곳에서 스크롤 캡처를 할 수 있는지
        public static bool BigEnough(Box r)
        {
            return r.Width >= MinW && r.Height >= MinH;
        }

        /// 얼린 화면에서 고른 곳 r을 내려 가며 찍기 시작한다. 끝나면 whenDone(그림, 그만뒀으면 null)을 부른다.
        public static void Start(CaptureDesk frozen, Box r, Action<CaptureResult> whenDone)
        {
            if (Active)
            {
                whenDone(null);
                return;
            }
            desk = frozen;
            region = r;
            done = whenDone;
            run = null;
            started = false;
            finishing = false;
            cursorMoved = false;
            escWasDown = true;
            var center = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
            var screen = desk.ScreenAt(center);
            scale = screen.Scale;
            cursorBefore = CaptureDesk.CursorNow();
            // 찍을 창을 앞으로: 다른 창에 가려진 곳이 같이 찍히지 않고, 휠이 그 창으로 간다
            around = Box.Empty;
            var top = desk.TopAt(center);
            if (top != null && !top.Desktop && top.Pid != Process.GetCurrentProcess().Id)
            {
                try { SetForegroundWindow(top.Hwnd); }
                catch (Exception ex) { Log.Write("스크롤 캡처: 창을 앞으로 못 가져옴 " + ex.GetType().Name); }
                // 찍는 곳보다 창이 넓으면 창 전체(스크롤 막대가 든 곳)를 '빈 곳을 지나는지' 보는 데 쓴다
                var whole = Box.Intersect(top.Real, screen.Real);
                if (whole.Contains(r) && (long)whole.Width * whole.Height > (long)r.Width * r.Height) around = whole;
            }
            bool auto = AppSettings.Current.CaptureScrollAuto;
            Rect local = screen.ToDip(new Rect(r.X, r.Y, r.Width, r.Height));
            var dip = new Rect(screen.Dip.X + local.X, screen.Dip.Y + local.Y, local.Width, local.Height);
            frame = new CaptureScrollFrame(dip);
            bar = new CaptureScrollBar(false);
            bar.Stop = StopNow;
            bar.Cancel = Cancel;
            bar.ToggleMode = ToggleMode;
            bar.Show(dip, screen.Dip, screen.Scale);
            Dpi.Put(frame, screen.Scale);
            frame.Show();
            bar.Set(auto ? "내려 가며 찍을게요" : "직접 내리며 찍을게요", "", "", auto, false);
            if (auto) AimCursor();
            clock = Stopwatch.StartNew();
            timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(TickMs) };
            timer.Tick += delegate { Tick(); };
            timer.Start();
        }

        /// 마우스를 찍는 곳 안으로(가로 가운데, 위에서 40%): 휠은 마우스 아래 창으로 간다
        static void AimCursor()
        {
            CaptureDesk.MoveCursor(new Point(region.X + region.Width / 2, region.Y + region.Height * 2 / 5));
            cursorMoved = true;
        }

        static bool CursorInside()
        {
            Point c = CaptureDesk.CursorNow();
            return c.X >= region.Left && c.X < region.Right && c.Y >= region.Top && c.Y < region.Bottom;
        }

        static ScrollFrame Grab()
        {
            ScrollFrame f;
            try
            {
                f = CaptureDesk.GrabFrame(region);
            }
            catch (Exception ex)
            {
                Log.Write("스크롤 캡처: 화면 읽기 실패 " + ex.GetType().Name);
                return null;
            }
            // 마우스가 있는 줄 둘레는 올리면 색이 바뀌거나 풍선 도움말이 뜬다: 그 줄들은 다른 장에서 본 것을 쓰게 알려 둔다
            Point c = CaptureDesk.CursorNow();
            if (c.X >= region.Left && c.X < region.Right && c.Y >= region.Top && c.Y < region.Bottom)
            {
                int y = (int)c.Y - region.Top, half = (int)Math.Round(36 * scale);
                f.Hover0 = Math.Max(0, y - half);
                f.Hover1 = Math.Min(region.Height, y + half);
            }
            return f;
        }

        static ScrollFrame GrabAround()
        {
            try { return CaptureDesk.GrabFrame(around); }
            catch (Exception) { return null; }
        }

        /// 휠을 n칸 아래로 굴린다(음수면 위로). 보내는 구조체가 윈도우가 바라는 크기와 맞는지는 돌려주는 값으로 안다.
        internal static bool Wheel(int notches)
        {
            var input = new Input[1];
            input[0].Type = 0;
            input[0].Mouse.Flags = 0x0800;
            input[0].Mouse.Data = -120 * notches;
            uint sent = SendInput(1, input, Marshal.SizeOf(typeof(Input)));
            if (sent == 1) return true;
            Log.Write("스크롤 캡처: 휠 보내기 실패 " + Marshal.GetLastWin32Error());
            return false;
        }

        static void Tick()
        {
            if (timer == null || finishing) return;
            long now = clock.ElapsedMilliseconds;
            if (!started)
            {
                if (now < WarmUpMs) return;
                started = true;
                run = new ScrollRun(Grab, delegate (int n) { Wheel(n); }, AppSettings.Current.CaptureScrollAuto);
                run.CanWheel = CursorInside;
                if (!around.IsEmpty) run.Around = GrabAround;
                // 너비가 넓을수록 덜 길게: 그림 한 장이 3천만 픽셀을 넘지 않게(느린 PC에서도 붙여 넣고 고칠 수 있는 크기)
                run.MaxRows = 20000;
                run.MaxPixels = 30L * 1000 * 1000;
                run.Start(now);
                if (run.Done)
                {
                    Finish();
                    return;
                }
            }
            // Esc: 여기까지 찍고 끝낸다(누르고 있던 것은 치지 않는다)
            bool esc = (GetAsyncKeyState(0x1B) & 0x8000) != 0;
            if (esc && !escWasDown) run.Stop();
            escWasDown = esc;
            if (!run.Done) run.Tick(now);
            if (run.Done)
            {
                Finish();
                return;
            }
            Show();
        }

        static void Show()
        {
            if (bar == null || run == null || run.Stitch == null) return;
            string size = region.Width.ToString("N0", CultureInfo.InvariantCulture) + " × " + run.Stitch.Height.ToString("N0", CultureInfo.InvariantCulture);
            if (run.Auto)
            {
                if (run.Paused) bar.Set("잠깐 쉬는 중", size, "마우스를 찍는 곳 안에 두면 이어서 내려요.", true, false);
                else bar.Set("내려 가며 찍는 중", size, "Esc나 [끝내기]를 누르면 여기까지 찍어요.", true, false);
                return;
            }
            string hint = run.Note.Length > 0 ? run.Note : "휠이나 스크롤 막대로 천천히 내려 주세요. 다 내렸으면 [끝내기].";
            bar.Set("직접 내리며 찍는 중", size, hint, false, false);
        }

        /// 막대의 [직접 내리기]·[저절로 내리기]
        static void ToggleMode()
        {
            if (run == null || run.Done) return;
            run.Auto = !run.Auto;
            run.Note = "";
            AppSettings.Current.CaptureScrollAuto = run.Auto;
            AppSettings.Current.SaveQuietly();
            if (run.Auto) AimCursor();
            Show();
        }

        /// 지금까지 찍은 것으로 끝낸다(막대의 [끝내기], Esc, 캡처 단축키를 다시 눌렀을 때)
        public static void StopNow()
        {
            if (!Active || finishing) return;
            if (run == null)
            {
                Cancel();
                return;
            }
            run.Stop();
            Finish();
        }

        /// 그만둔다(아무것도 남기지 않는다)
        public static void Cancel()
        {
            if (!Active || finishing) return;
            var h = done;
            Close();
            if (h != null) h(null);
        }

        static void Close()
        {
            if (timer != null) timer.Stop();
            timer = null;
            if (frame != null) frame.Close();
            if (bar != null) bar.Close();
            frame = null;
            bar = null;
            run = null;
            done = null;
            desk = null;
            finishing = false;
            // 마우스를 옮겨 두었으면 처음 자리로 돌려놓는다
            if (cursorMoved) CaptureDesk.MoveCursor(cursorBefore);
            cursorMoved = false;
        }

        static void Finish()
        {
            if (finishing) return;
            finishing = true;
            timer.Stop();
            var r = run;
            var h = done;
            var frozen = desk;
            Box where = region;
            double s = scale;
            if (r == null || r.Stitch == null)
            {
                Close();
                App.Notify("화면 캡처", "화면을 읽지 못해서 스크롤 캡처를 그만뒀어요.", true);
                if (h != null) h(null);
                return;
            }
            // 테두리는 바로 걷고, 막대에는 이어 붙이는 중이라고 알린다(긴 그림은 몇 초 걸린다)
            if (frame != null) frame.Close();
            frame = null;
            if (cursorMoved) CaptureDesk.MoveCursor(cursorBefore);
            cursorMoved = false;
            string size = where.Width.ToString("N0", CultureInfo.InvariantCulture) + " × " + r.Stitch.Height.ToString("N0", CultureInfo.InvariantCulture);
            if (bar != null) bar.Set("이어 붙이는 중…", size, "", r.Auto, true);
            string why = r.Why;
            bool scrolled = r.MovedEver;
            var ui = Dispatcher.CurrentDispatcher;
            ThreadPool.QueueUserWorkItem(delegate
            {
                Bgra img = null;
                Exception failed = null;
                try { img = r.Stitch.Finish(); }
                catch (Exception ex) { failed = ex; }
                ui.BeginInvoke(new Action(delegate
                {
                    Close();
                    if (img == null)
                    {
                        Log.Write("스크롤 캡처: 이어 붙이기 실패 " + (failed == null ? "" : failed.GetType().Name));
                        App.Notify("화면 캡처", failed is OutOfMemoryException ? "그림이 너무 커서 메모리가 모자라요. 더 좁게 고르거나 더 짧게 찍어 주세요." : "찍은 장들을 이어 붙이지 못했어요. 다시 해 주세요.", true);
                        if (h != null) h(null);
                        return;
                    }
                    var center = new Point(where.X + where.Width / 2, where.Y + where.Height / 2);
                    var result = new CaptureResult
                    {
                        Image = img.ToBitmap(),
                        Region = where,
                        Title = frozen.TitleAt(center),
                        Time = DateTime.Now,
                        Mode = "scroll",
                        Scale = s
                    };
                    if (why == "long") App.Notify("화면 캡처", "아주 길어서 " + img.H.ToString("N0", CultureInfo.InvariantCulture) + "픽셀에서 멈췄어요. 나머지는 이어서 한 번 더 찍어 주세요.", false);
                    else if (why == "lost") App.Notify("화면 캡처", scrolled ? "화면이 크게 바뀌어서 더 이어 붙이지 못했어요. 여기까지 찍었어요." : "이어 붙일 만큼 겹쳐 보이지 않아서 처음 화면만 찍었어요. 더 높게 골라 보세요.", false);
                    if (h != null) h(result);
                }));
            });
        }

        /// 마우스가 찍는 곳 밖에 있어서 내리기를 쉬는 중인지(시험이 본다)
        internal static bool PausedForTest
        {
            get { return run != null && run.Paused; }
        }

        // ── 그림 확인 ──

        /// state: auto(저절로 내리는 중) · manual(직접 내리는 중) · busy(이어 붙이는 중)
        public static Window Preview(string state)
        {
            var b = new CaptureScrollBar(true);
            if (state == "manual") b.Set("직접 내리며 찍는 중", "1,240 × 3,860", "휠이나 스크롤 막대로 천천히 내려 주세요. 다 내렸으면 [끝내기].", false, false);
            else if (state == "busy") b.Set("이어 붙이는 중…", "1,240 × 8,420", "", true, true);
            else b.Set("내려 가며 찍는 중", "1,240 × 5,320", "Esc나 [끝내기]를 누르면 여기까지 찍어요.", true, false);
            return b;
        }
    }

    /// 스크롤 캡처 중 떠 있는 막대. 그림에는 찍히지 않고, 눌러도 찍는 창의 포커스를 빼앗지 않는다.
    sealed class CaptureScrollBar : Window
    {
        readonly TextBlock stateText, sizeText, hintText;
        readonly Border dot;
        readonly Button modeButton, cancelButton, stopButton;
        readonly bool preview;
        Rect part, screen;

        public Action Stop, Cancel, ToggleMode;

        public CaptureScrollBar(bool preview)
        {
            this.preview = preview;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            Focusable = false;
            SizeToContent = SizeToContent.WidthAndHeight;
            Title = "스크롤 캡처 · " + AppInfo.Name;
            FontFamily = Theme.Font;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            var hue = Theme.HueOf("record");

            dot = new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(6), Background = hue.VividBrush, VerticalAlignment = VerticalAlignment.Center };
            stateText = Theme.Text("", 14.5, FontWeights.Bold, Theme.Ink);
            stateText.VerticalAlignment = VerticalAlignment.Center;
            stateText.Margin = new Thickness(9, 0, 0, 0);
            stateText.TextWrapping = TextWrapping.NoWrap;
            sizeText = Theme.Text("", 13.5, FontWeights.Normal, Theme.Ink2);
            sizeText.FontFamily = Theme.MonoFont;
            sizeText.VerticalAlignment = VerticalAlignment.Center;
            sizeText.Margin = new Thickness(12, 0, 14, 0);
            sizeText.TextWrapping = TextWrapping.NoWrap;
            // 지금 할 일([끝내기])만 주 단추, 나머지는 조용한 단추(DESIGN.md)
            modeButton = Small("직접 내리기", "Quiet");
            cancelButton = Small("취소", "Quiet");
            stopButton = Small("끝내기", "Primary");
            stopButton.Margin = new Thickness(6, 0, 0, 0);

            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(dot);
            row.Children.Add(stateText);
            row.Children.Add(sizeText);
            row.Children.Add(modeButton);
            row.Children.Add(cancelButton);
            row.Children.Add(stopButton);
            hintText = Theme.MetaLabel("");
            hintText.Margin = new Thickness(21, 5, 6, 0);
            hintText.MaxWidth = 460;
            hintText.HorizontalAlignment = HorizontalAlignment.Left;
            var stack = new StackPanel();
            stack.Children.Add(row);
            stack.Children.Add(hintText);

            var g = new Grid { Margin = new Thickness(18, 14, 18, 24) };
            g.Children.Add(new Border { Background = Theme.Sheet, CornerRadius = new CornerRadius(20), Effect = Theme.Shadow(Theme.InkColor, 22, 6, 0.2) });
            g.Children.Add(new Border { Background = Theme.Sheet, BorderBrush = Theme.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20), Padding = new Thickness(16, 9, 9, 9), Child = stack, Cursor = Cursors.SizeAll });
            Content = g;
            if (preview) return;

            Left = -30000;
            Top = -30000;
            MouseLeftButtonDown += delegate
            {
                try { DragMove(); }
                catch (InvalidOperationException) { }
            };
            modeButton.Click += delegate { if (ToggleMode != null) ToggleMode(); };
            cancelButton.Click += delegate { if (Cancel != null) Cancel(); };
            stopButton.Click += delegate { if (Stop != null) Stop(); };
            SourceInitialized += delegate { ScreenArea.Float(this, false); };
            Loaded += delegate { Place(); };
        }

        static Button Small(string text, string style)
        {
            var b = Theme.MakeButton(text, style);
            b.Height = 36;
            b.FontSize = 14;
            b.Padding = new Thickness(13, 0, 13, 0);
            b.Focusable = false;
            return b;
        }

        /// 찍는 곳(part)과 그 모니터(screen)를 알려 주고 띄운다(둘 다 그 모니터의 창 좌표, scale은 그 모니터의 배율)
        public void Show(Rect partDip, Rect screenDip, double scale)
        {
            part = partDip;
            screen = screenDip;
            screenScale = scale;
            Show();
        }

        /// screen이 있는 모니터의 배율(창 좌표 한 점이 몇 픽셀인지)
        double screenScale;

        /// 찍는 곳을 가리지 않는 자리: 바로 아래 → 위 → 오른쪽 → 왼쪽. 어디에도 자리가 없으면(화면 전체를 찍을 때) 오른쪽 아래 안쪽.
        void Place()
        {
            double w = ActualWidth, h = ActualHeight, left, top;
            double x = Math.Max(screen.X, Math.Min(screen.Right - w, part.X + (part.Width - w) / 2));
            if (part.Bottom + h <= screen.Bottom - 40)
            {
                left = x;
                top = part.Bottom + 2;
            }
            else if (part.Top - h >= screen.Top)
            {
                left = x;
                top = part.Top - h - 2;
            }
            else if (part.Right + w <= screen.Right)
            {
                left = part.Right + 2;
                top = Math.Max(screen.Y, Math.Min(screen.Bottom - h, part.Bottom - h));
            }
            else if (part.X - w >= screen.X)
            {
                left = part.X - w - 2;
                top = Math.Max(screen.Y, Math.Min(screen.Bottom - h, part.Bottom - h));
            }
            else
            {
                left = Math.Max(screen.X, part.Right - w - 8);
                top = Math.Max(screen.Y, part.Bottom - h - 48);
            }
            // 막대는 화면 밖에서 만들어져 그곳의 배율을 갖고 있을 수 있다. 찍는 모니터의 배율로 셈한 자리를 픽셀로 놓는다.
            Dpi.SetPlace(this, left, top, screenScale);
        }

        /// state: 지금 하는 일 · size: "가로 × 세로" · hint: 아래 한 줄 · auto: 저절로 내리는 중인지 · busy: 이어 붙이는 중(단추를 쉰다)
        public void Set(string state, string size, string hint, bool auto, bool busy)
        {
            stateText.Text = Theme.Keep(state);
            sizeText.Text = size;
            sizeText.Visibility = size.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            hintText.Text = Theme.Keep(hint);
            hintText.Visibility = hint.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            modeButton.Content = auto ? "직접 내리기" : "저절로 내리기";
            modeButton.ToolTip = auto ? "휠을 보내지 않고, 내가 내리는 대로 따라 찍어요" : "바꿈이 휠을 굴려 끝까지 내려 가며 찍어요";
            modeButton.IsEnabled = cancelButton.IsEnabled = stopButton.IsEnabled = !busy;
            if (preview) return;
            if (busy) dot.BeginAnimation(OpacityProperty, null);
            else if (!dot.HasAnimatedProperties) dot.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0.3, TimeSpan.FromMilliseconds(800)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
        }

        // ── 시험용 ──

        /// 글자 사이에 넣어 둔 줄바꿈 막이(보이지 않는 글자)를 뺀 글
        static string Plain(string s)
        {
            return s.Replace(((char)0x2060).ToString(), "");
        }

        internal string StateForTest
        {
            get { return Plain(stateText.Text); }
        }

        internal string HintForTest
        {
            get { return hintText.Visibility == Visibility.Visible ? Plain(hintText.Text) : ""; }
        }

        internal Button[] ButtonsForTest
        {
            get { return new[] { modeButton, cancelButton, stopButton }; }
        }
    }

    /// 찍는 곳의 테두리. 클릭과 휠은 그대로 아래 창으로 가고, 그림에는 찍히지 않는다.
    sealed class CaptureScrollFrame : Window
    {
        /// 테두리는 찍는 곳 바깥에 그린다(찍히지 않게 하는 기능이 없는 옛 윈도우에서도 그림에 들어가지 않게)
        const double Gap = 4;

        public CaptureScrollFrame(Rect part)
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            Focusable = false;
            IsHitTestVisible = false;
            Left = part.X - Gap;
            Top = part.Y - Gap;
            Width = part.Width + Gap * 2;
            Height = part.Height + Gap * 2;
            Title = "스크롤 캡처 영역 · " + AppInfo.Name;
            Content = new Border { BorderBrush = Theme.HueOf("record").VividBrush, BorderThickness = new Thickness(2.5), CornerRadius = new CornerRadius(3) };
            SourceInitialized += delegate { ScreenArea.Float(this, true); };
        }
    }
}
