// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 화면 캡처: 찍을 곳을 고르는 화면. 모니터마다 얼린 그림을 덮는 창을 하나씩 띄우고, 고르기 계산(CaptureSelect)은 하나로 나눠 쓴다.
// 마우스 아래 창·칸을 저절로 찾아 테두리를 보여 주고, 누르면 그 자리, 끌면 그린 자리를 고른다.
// 고른 뒤에는 손잡이·방향키·+/−로 다듬고 Enter로 찍는다. 확대경으로 픽셀과 색을 본다.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Box = System.Drawing.Rectangle;
using ShapePath = System.Windows.Shapes.Path;

namespace Bakkum
{
    /// 찍은 것 하나
    sealed class CaptureResult
    {
        public BitmapSource Image;
        public Box Region;
        /// 찍은 곳에 있던 창 이름(캡처 목록에 보인다)
        public string Title = "";
        public DateTime Time = DateTime.Now;
        /// "" = 설정대로 · copy(복사만) · save(파일로만) · edit(결과 창만)
        public string How = "";
        public string Mode = "";
        /// 찍은 모니터의 배율(1.5 = 150%). 결과 창의 표시 굵기·글자 크기를 이만큼 키운다.
        public double Scale = 1;
        /// 그림 위에 얹은 표시(고정한 그림을 결과 창으로 보낼 때). 없으면 null.
        public CapState Marks;
    }

    /// 찍을 곳 고르기 한 번: 모니터마다 덮는 창 + 고르기 계산 하나 + 막대·확대경
    sealed class CaptureSession
    {
        /// 손잡이를 잡는 거리, 끌기로 보는 거리, 가장자리에 붙는 거리, 막대와 영역·화면 끝 사이(화면 점)
        const double GripDip = 10, SlopDip = 3, SnapDip = 8, Gap = 12;
        /// 확대경: 보이는 픽셀 수(홀수)와 한 픽셀의 크기(화면 점)
        const int MagN = 15, MagZ = 8;
        static readonly AreaGrip[] GripOrder = { AreaGrip.TopLeft, AreaGrip.Top, AreaGrip.TopRight, AreaGrip.Right, AreaGrip.BottomRight, AreaGrip.Bottom, AreaGrip.BottomLeft, AreaGrip.Left };
        public static readonly string[] ModeIds = { "smart", "area", "window", "unit", "fixed", "scroll" };
        public static readonly string[] ModeLabels = { "새 캡처", "직접 지정", "창", "단위 영역", "크기 지정", "스크롤" };
        static readonly int[][] FixedPresets = { new[] { 640, 480 }, new[] { 800, 600 }, new[] { 1280, 720 }, new[] { 1920, 1080 } };

        readonly CaptureDesk desk;
        readonly CaptureSelect sel;
        readonly AppSettings settings;
        readonly List<CaptureOverlay> overlays = new List<CaptureOverlay>();
        readonly CaptureFinder finder;
        readonly DispatcherTimer askTimer, noteTimer;
        readonly int myPid;
        readonly Hue hue = Theme.HueOf("record");
        readonly bool preview;

        // 고르기 전 막대: 방식 칩 + 전체 화면·지난 영역 + 도움말(+ 크기 지정이면 크기 칸)
        FrameworkElement modeBar;
        WrapPanel modeChips;
        TextBlock modeHelp;
        FrameworkElement fixedRow;
        TextBox fixedW, fixedH;
        // 고른 뒤 막대: 크기 칸 + 맞추기 + 복사·저장·취소·캡처
        FrameworkElement adjustBar;
        TextBox sizeW, sizeH;
        // 확대경
        FrameworkElement magnifier;
        Canvas magView;
        Image magImage;
        TextBlock magPos, magHex;
        Border magSwatch;

        List<Box> uiBoxes = new List<Box>();
        Box uiClip;
        int ticket;
        Point mouse;
        bool finished, magOn, modeBarLow, syncing;
        string note = "";
        /// 스크롤 캡처로 넘길 곳(넘길 때만)
        Box? scrollTo;
        Box? recordTo;
        Box recordScreen;
        readonly string defaultHow;

        public Action<CaptureResult> Done;
        /// 스크롤 캡처로 넘어간다(고른 곳, 실제 픽셀). 이때 Done은 부르지 않는다.
        public Action<Box> Scroll;
        /// 고른 곳을 그대로 녹화하러 간다(고른 곳, 그 곳이 놓인 모니터). 둘 다 실제 픽셀.
        public Action<Box, Box> Record;

        public CaptureSession(CaptureDesk desk, string mode, bool preview) : this(desk, mode, preview, "")
        {
        }

        /// defaultHow: 그냥 찍었을 때(Enter·[캡처]·두 번 누르기) 할 일. ""이면 설정대로, "pin"이면 화면에 고정.
        public CaptureSession(CaptureDesk desk, string mode, bool preview, string defaultHow)
        {
            this.desk = desk;
            this.preview = preview;
            this.defaultHow = defaultHow ?? "";
            settings = AppSettings.Current;
            myPid = Process.GetCurrentProcess().Id;
            sel = new CaptureSelect(desk.Bounds, mode);
            sel.SetFixed(settings.CaptureFixedW > 0 ? settings.CaptureFixedW : 800, settings.CaptureFixedH > 0 ? settings.CaptureFixedH : 600);
            magOn = settings.CaptureMagnifier;
            mouse = desk.Cursor;
            BuildModeBar();
            BuildAdjustBar();
            BuildMagnifier();
            foreach (var s in desk.Screens) overlays.Add(new CaptureOverlay(this, s, hue, preview));
            askTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(45) };
            askTimer.Tick += delegate { AskNow(); };
            noteTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
            noteTimer.Tick += delegate
            {
                noteTimer.Stop();
                note = "";
                UpdateMagnifier();
            };
            if (!preview) finder = new CaptureFinder(OnFound);
        }

        internal CaptureSelect Select
        {
            get { return sel; }
        }

        internal IList<CaptureOverlay> Overlays
        {
            get { return overlays; }
        }

        internal Point Mouse
        {
            get { return mouse; }
        }

        public void Show()
        {
            foreach (var o in overlays) o.Open();
            var main = OverlayAt(mouse);
            main.Activate();
            main.Focus();
            if (sel.Mode == "fixed") sel.Place(mouse);
            UpdateParts();
            AskSoon();
            UpdateCursor();
            Redraw();
        }

        /// 시험용: 포커스를 빼앗지 않고 진짜 화면에 띄운다(얼린 그림이 화면에 픽셀 그대로 겹치는지 볼 때)
        internal void ShowQuietlyForTest()
        {
            foreach (var o in overlays)
            {
                o.ShowActivated = false;
                o.Open();
            }
            SyncSize();
            Redraw();
        }

        /// 그림 확인용: 마우스를 p에 두고 state(pick · adjust · fixed)로 그린다
        internal void PreviewAt(Point p, string state, Rect? chosen)
        {
            mouse = p;
            if (sel.Mode == "fixed") sel.Place(p);
            UpdateParts();
            if (state == "adjust" && chosen != null) sel.Choose(chosen.Value, false);
            SyncSize();
            Redraw();
        }

        CaptureOverlay OverlayAt(Point p)
        {
            var s = desk.ScreenAt(p);
            foreach (var o in overlays)
            {
                if (o.Screen == s) return o;
            }
            return overlays[0];
        }

        double ScaleAt(Point p)
        {
            return desk.ScreenAt(p).Scale;
        }

        static bool Has(Box b, Point p)
        {
            return p.X >= b.Left && p.X < b.Right && p.Y >= b.Top && p.Y < b.Bottom;
        }

        static Rect ToRect(Box b)
        {
            return new Rect(b.X, b.Y, b.Width, b.Height);
        }

        // ── 막대·확대경 만들기 ──

        static Button BarButton(string text, string style, string tip)
        {
            var b = Theme.MakeButton(text, style);
            b.Height = 36;
            b.FontSize = 13.5;
            b.Padding = new Thickness(14, 0, 14, 0);
            b.Margin = new Thickness(6, 0, 0, 6);
            b.Focusable = false;
            if (!string.IsNullOrEmpty(tip))
            {
                b.ToolTip = tip;
                b.ToolTipOpening += CaptureOverlay.TipOpening;
            }
            return b;
        }

        /// 그림 + 글(그림 색은 단추 글자색을 따른다)
        static FrameworkElement BarGlyphText(string glyph, string text)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var icon = Theme.Glyph(glyph, 16, Theme.Ink2, 2);
            icon.Margin = new Thickness(0, 0, 6, 0);
            icon.VerticalAlignment = VerticalAlignment.Center;
            var bind = new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) };
            System.Windows.Data.BindingOperations.SetBinding(icon, System.Windows.Shapes.Shape.StrokeProperty, bind);
            row.Children.Add(icon);
            row.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            return row;
        }

        static TextBox SizeBox()
        {
            var t = new TextBox { Style = Theme.GetStyle("TextField"), Width = 74, Height = 34, FontSize = 13.5, MaxLength = 5, TextAlignment = TextAlignment.Center };
            t.PreviewTextInput += delegate (object s, TextCompositionEventArgs e)
            {
                foreach (char c in e.Text)
                {
                    if (c < '0' || c > '9') e.Handled = true;
                }
            };
            DataObject.AddPastingHandler(t, delegate (object s, DataObjectPastingEventArgs e)
            {
                string text = e.DataObject.GetData(typeof(string)) as string;
                int v;
                if (text == null || !int.TryParse(text.Trim(), out v)) e.CancelCommand();
            });
            return t;
        }

        /// 크기 칸 두 개를 '가로 × 세로'로
        static StackPanel SizePair(TextBox w, TextBox h)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 6, 6), VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(w);
            var x = Theme.Text("×", 14, FontWeights.Bold, Theme.Ink3);
            x.VerticalAlignment = VerticalAlignment.Center;
            x.Margin = new Thickness(6, 0, 6, 0);
            row.Children.Add(x);
            row.Children.Add(h);
            return row;
        }

        FrameworkElement Wrap(UIElement child)
        {
            var card = Theme.Card(child, 14);
            card.Cursor = Cursors.Arrow;
            // 막대를 눌러도 고르기가 시작되거나 취소되지 않는다
            card.MouseLeftButtonDown += delegate (object s, MouseButtonEventArgs e) { e.Handled = true; };
            card.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e) { e.Handled = true; };
            card.MouseRightButtonDown += delegate (object s, MouseButtonEventArgs e) { e.Handled = true; };
            card.MouseWheel += delegate (object s, MouseWheelEventArgs e) { e.Handled = true; };
            card.MouseMove += delegate (object s, MouseEventArgs e) { e.Handled = true; };
            Panel.SetZIndex(card, 20);
            return card;
        }

        void BuildModeBar()
        {
            var stack = new StackPanel();
            var row = new WrapPanel();
            modeChips = Prompts.Chips(hue, ModeIds, ModeLabels, sel.Mode, delegate (string id) { SetMode(id); });
            foreach (UIElement c in modeChips.Children) c.Focusable = false;
            modeChips.Margin = new Thickness(0, 0, 4, 0);
            row.Children.Add(modeChips);
            // 방식 칩(테두리 알약)과 헷갈리지 않게, 바로 하는 일은 조용한 단추로
            var full = BarButton("전체 화면", "Quiet", "마우스가 있는 화면을 바로 찍어요 (Ctrl+A 다음 Enter)");
            full.Click += delegate
            {
                ChooseScreen();
                Finish("");
            };
            row.Children.Add(full);
            var last = BarButton("지난 영역", "Quiet", "지난번에 찍은 곳을 다시 골라요 (L)");
            last.Click += delegate { ChooseLast(); };
            row.Children.Add(last);
            var close = BarButton("취소", "Quiet", "Esc");
            close.Click += delegate { Cancel(); };
            row.Children.Add(close);
            stack.Children.Add(row);

            fixedW = SizeBox();
            fixedH = SizeBox();
            var fr = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
            var cap = Theme.Text("크기", 13.5, FontWeights.Bold, Theme.Ink2);
            cap.VerticalAlignment = VerticalAlignment.Center;
            cap.Margin = new Thickness(0, 0, 10, 6);
            fr.Children.Add(cap);
            fr.Children.Add(SizePair(fixedW, fixedH));
            foreach (var p in FixedPresets)
            {
                int pw = p[0], ph = p[1];
                var b = BarButton(pw + "×" + ph, "Quiet", null);
                b.Padding = new Thickness(10, 0, 10, 0);
                b.Click += delegate
                {
                    sel.SetFixed(pw, ph);
                    if (sel.Phase == CapturePhase.Pick) sel.Place(mouse);
                    SyncSize();
                    Redraw();
                };
                fr.Children.Add(b);
            }
            fixedRow = fr;
            HookSize(fixedW, fixedH, true);
            stack.Children.Add(fixedRow);

            modeHelp = Theme.MetaLabel("");
            modeHelp.Margin = new Thickness(2, 2, 0, 0);
            stack.Children.Add(modeHelp);
            modeBar = Wrap(stack);
            modeBar.MaxWidth = 840;
        }

        void BuildAdjustBar()
        {
            var stack = new StackPanel();
            var row = new WrapPanel();
            sizeW = SizeBox();
            sizeH = SizeBox();
            row.Children.Add(SizePair(sizeW, sizeH));
            HookSize(sizeW, sizeH, false);
            // 지금 할 일([캡처])만 주 단추, 나머지는 조용한 단추(DESIGN.md)
            var fit = BarButton("내용에 맞추기", "Quiet", "둘레의 빈 바탕을 걷어 내요 (F)");
            fit.Margin = new Thickness(0, 0, 0, 6);
            fit.Click += delegate { Fit(); };
            row.Children.Add(fit);
            var scroll = BarButton("스크롤", "Quiet", "이 곳을 내려 가며 길게 찍어요 (S)");
            scroll.Content = BarGlyphText("scroll", "스크롤");
            scroll.Click += delegate { BeginScroll(); };
            row.Children.Add(scroll);
            var pin = BarButton("고정", "Quiet", "찍어서 화면 맨 위에 띄워 둬요. 끌어서 옮길 수 있어요 (P)");
            pin.Content = BarGlyphText("pin", "고정");
            pin.Click += delegate { Finish("pin"); };
            row.Children.Add(pin);
            var read = BarButton("글자", "Quiet", "이 곳의 글자를 읽어 복사해요. 그림은 복사하지 않아요 (T)");
            read.Content = BarGlyphText("letter", "글자");
            read.Click += delegate { Finish("text"); };
            row.Children.Add(read);
            var record = BarButton("녹화", "Quiet", "이 곳을 그대로 영상으로 녹화해요. 소리는 다음 창에서 골라요 (R)");
            record.Content = BarGlyphText("record", "녹화");
            record.Click += delegate { BeginRecord(); };
            row.Children.Add(record);
            var copy = BarButton("복사", "Quiet", "복사만 하고 닫아요 (Ctrl+C)");
            copy.Content = BarGlyphText("copy", "복사");
            copy.Click += delegate { Finish("copy"); };
            row.Children.Add(copy);
            var save = BarButton("저장", "Quiet", "파일로 저장해요 (Ctrl+S)");
            save.Content = BarGlyphText("save", "저장");
            save.Click += delegate { Finish("save"); };
            row.Children.Add(save);
            var cancel = BarButton("취소", "Quiet", "Esc · 오른쪽 클릭은 다시 고르기");
            cancel.Click += delegate { Cancel(); };
            row.Children.Add(cancel);
            string after = defaultHow == "pin" || settings.CaptureAfter == "pin" ? "복사하고 화면에 고정해요" : settings.CaptureAfter == "copy" ? "복사해요" : settings.CaptureAfter == "editor" ? "결과 창을 열어요" : "복사하고 결과 창을 열어요";
            var go = BarButton("캡처", "Primary", after + " (Enter · 두 번 누르기)");
            go.Click += delegate { Finish(""); };
            row.Children.Add(go);
            stack.Children.Add(row);
            var help = Theme.MetaLabel("방향키 옮기기 · Ctrl+방향키 오른쪽·아래 변 · Alt+방향키 왼쪽·위 변 · +/− 네 변 함께 · Shift는 10칸씩 · 휠 넓게·좁게");
            help.Margin = new Thickness(2, 2, 0, 0);
            stack.Children.Add(help);
            adjustBar = Wrap(stack);
            adjustBar.MaxWidth = 1020;
        }

        /// 크기 칸: Enter나 다른 곳을 누르면 그 크기로, Esc면 되돌린다
        void HookSize(TextBox w, TextBox h, bool forFixed)
        {
            KeyEventHandler keys = delegate (object s, KeyEventArgs e)
            {
                if (e.Key == System.Windows.Input.Key.Enter)
                {
                    ApplySize(w, h, forFixed);
                    FocusBack();
                    e.Handled = true;
                }
                else if (e.Key == System.Windows.Input.Key.Escape)
                {
                    SyncSize();
                    FocusBack();
                    e.Handled = true;
                }
                else if (e.Key == System.Windows.Input.Key.Tab)
                {
                    // 가로 ↔ 세로
                    var other = s == w ? h : w;
                    other.Focus();
                    other.SelectAll();
                    e.Handled = true;
                }
            };
            w.PreviewKeyDown += keys;
            h.PreviewKeyDown += keys;
            w.LostKeyboardFocus += delegate { if (!syncing) ApplySize(w, h, forFixed); };
            h.LostKeyboardFocus += delegate { if (!syncing) ApplySize(w, h, forFixed); };
            w.GotKeyboardFocus += delegate { w.SelectAll(); };
            h.GotKeyboardFocus += delegate { h.SelectAll(); };
        }

        void ApplySize(TextBox w, TextBox h, bool forFixed)
        {
            int a, b;
            if (!int.TryParse(w.Text, out a) || !int.TryParse(h.Text, out b) || a < 1 || b < 1)
            {
                SyncSize();
                return;
            }
            if (forFixed)
            {
                sel.SetFixed(a, b);
                if (sel.Phase == CapturePhase.Pick) sel.Place(mouse);
            }
            else sel.Resize(a, b);
            SyncSize();
            Redraw();
        }

        void FocusBack()
        {
            var o = OverlayAt(mouse);
            Keyboard.Focus(o);
        }

        /// 크기 칸을 지금 크기로 채운다
        void SyncSize()
        {
            syncing = true;
            try
            {
                fixedW.Text = sel.FixedW.ToString(CultureInfo.InvariantCulture);
                fixedH.Text = sel.FixedH.ToString(CultureInfo.InvariantCulture);
                if (sel.Chosen != null)
                {
                    sizeW.Text = ((int)sel.Chosen.Value.Width).ToString(CultureInfo.InvariantCulture);
                    sizeH.Text = ((int)sel.Chosen.Value.Height).ToString(CultureInfo.InvariantCulture);
                }
            }
            finally
            {
                syncing = false;
            }
        }

        void BuildMagnifier()
        {
            int side = MagN * MagZ;
            magView = new Canvas { Width = side, Height = side, ClipToBounds = true, Background = Theme.Frozen(Theme.Hex(0x22252F)) };
            magImage = new Image { Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(magImage, BitmapScalingMode.NearestNeighbor);
            magView.Children.Add(magImage);
            // 가운데 픽셀 테두리와 십자선: 흰 바탕에서도 검은 바탕에서도 보이게 어두운 선과 흰 선을 나란히 둔다
            var faint = Theme.Frozen(Color.FromArgb(120, 255, 255, 255));
            var shade = Theme.Frozen(Color.FromArgb(70, 0x22, 0x25, 0x2F));
            double mid = (MagN / 2) * MagZ;
            magView.Children.Add(new Border { Width = side, Height = 1, Background = faint, IsHitTestVisible = false, Margin = new Thickness(0, mid + MagZ / 2.0, 0, 0) });
            magView.Children.Add(new Border { Width = side, Height = 1, Background = shade, IsHitTestVisible = false, Margin = new Thickness(0, mid + MagZ / 2.0 - 1, 0, 0) });
            magView.Children.Add(new Border { Width = 1, Height = side, Background = faint, IsHitTestVisible = false, Margin = new Thickness(mid + MagZ / 2.0, 0, 0, 0) });
            magView.Children.Add(new Border { Width = 1, Height = side, Background = shade, IsHitTestVisible = false, Margin = new Thickness(mid + MagZ / 2.0 - 1, 0, 0, 0) });
            var center = new Border
            {
                Width = MagZ + 4,
                Height = MagZ + 4,
                BorderBrush = Theme.Frozen(Theme.Hex(0x22252F)),
                BorderThickness = new Thickness(1),
                IsHitTestVisible = false,
                Child = new Border { BorderBrush = Brushes.White, BorderThickness = new Thickness(1) }
            };
            Canvas.SetLeft(center, mid - 2);
            Canvas.SetTop(center, mid - 2);
            magView.Children.Add(center);
            var frame = new Border { CornerRadius = new CornerRadius(10), Child = magView, ClipToBounds = true };
            frame.Clip = new RectangleGeometry(new Rect(0, 0, side, side), 10, 10);

            var stack = new StackPanel();
            stack.Children.Add(frame);
            magPos = Theme.Text("", 12, FontWeights.Normal, Theme.Ink2);
            magPos.Margin = new Thickness(2, 8, 0, 0);
            stack.Children.Add(magPos);
            var colorRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 4, 0, 0) };
            magSwatch = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(4), BorderBrush = Theme.Line2, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
            colorRow.Children.Add(magSwatch);
            magHex = Theme.Text("", 12, FontWeights.Bold, Theme.Ink);
            magHex.Margin = new Thickness(6, 0, 0, 0);
            magHex.VerticalAlignment = VerticalAlignment.Center;
            magHex.TextWrapping = TextWrapping.NoWrap;
            colorRow.Children.Add(magHex);
            stack.Children.Add(colorRow);
            var card = Theme.Card(stack, 10);
            card.IsHitTestVisible = false;
            card.Width = side + 22;
            Panel.SetZIndex(card, 15);
            magnifier = card;
        }

        // ── 고르기 ──

        void SetMode(string id)
        {
            if (sel.Pressed) return;
            sel.SetMode(id);
            if (sel.Mode == "fixed") sel.Place(mouse);
            foreach (RadioButton r in modeChips.Children.OfType<RadioButton>())
            {
                int i = modeChips.Children.IndexOf(r);
                bool on = ModeIds[i] == sel.Mode;
                if ((r.IsChecked == true) != on) r.IsChecked = on;
            }
            UpdateParts();
            AskSoon();
            SyncSize();
            UpdateCursor();
            Redraw();
        }

        void NextMode(int dir)
        {
            int i = Array.IndexOf(ModeIds, sel.Mode);
            SetMode(ModeIds[(i + dir + ModeIds.Length) % ModeIds.Length]);
        }

        /// 마우스 아래 자리를 다시 모은다(고르기 전에만)
        void UpdateParts()
        {
            if (sel.Phase != CapturePhase.Pick || sel.Pressed) return;
            SetPartsHere();
        }

        void SetPartsHere()
        {
            var extra = new List<Box>();
            foreach (var b in uiBoxes)
            {
                if (Has(b, mouse)) extra.Add(b);
            }
            sel.SetParts(desk.PartsAt(mouse, sel.Mode, extra));
        }

        void AskSoon()
        {
            if (finder == null) return;
            if (sel.Mode == "area" || sel.Mode == "fixed" || sel.Mode == "window") return;
            askTimer.Stop();
            askTimer.Start();
        }

        void AskNow()
        {
            askTimer.Stop();
            if (finished || finder == null) return;
            var path = desk.PathAt(mouse);
            if (path.Count == 0) return;
            var deep = path[path.Count - 1];
            // 이 프로그램의 창은 UI 자동화로 묻지 않는다(같은 프로그램끼리 기다리다 멈추지 않게)
            if (deep.Pid == myPid) return;
            uiClip = deep.Real;
            finder.Ask(deep.Hwnd, deep.Raw, mouse, ++ticket);
        }

        void OnFound(int t, Point p, List<Box> found)
        {
            var d = overlays.Count > 0 ? overlays[0].Dispatcher : null;
            if (d == null) return;
            d.BeginInvoke(new Action(delegate
            {
                if (finished || t != ticket) return;
                var clipped = new List<Box>();
                foreach (var b in found)
                {
                    var c = Box.Intersect(b, uiClip);
                    if (c.Width > 0 && c.Height > 0) clipped.Add(c);
                }
                uiBoxes = clipped;
                if (sel.Phase == CapturePhase.Pick && !sel.Pressed)
                {
                    UpdateParts();
                    Redraw();
                }
            }));
        }

        Func<Point, Point> Snapper()
        {
            if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0) return null;
            double tol = SnapDip * ScaleAt(mouse);
            var boxes = desk.SnapBoxesNear(mouse);
            boxes.AddRange(uiBoxes);
            return delegate (Point p) { return CaptureSnap.Apply(p, boxes, tol); };
        }

        /// 고르기 전 인식한 자리를 고른 곳으로 삼는다(키로 크기를 바꾸기 전에)
        void EnsureChosen()
        {
            if (sel.Chosen != null) return;
            var h = sel.Hover;
            if (h != null) sel.Choose(ToRect(h.Value.Real), true);
        }

        void Changed(bool changed)
        {
            if (!changed) return;
            SyncSize();
            UpdateCursor();
            Redraw();
        }

        void Fit()
        {
            EnsureChosen();
            if (sel.Chosen == null) return;
            Box r = CaptureSelect.ToBox(sel.Chosen.Value);
            Box t = desk.Trim(r, 10);
            if (t == r)
            {
                ShowNote("걷어 낼 빈 바탕이 없어요");
                return;
            }
            sel.Choose(ToRect(t), false);
            Changed(true);
        }

        void ChooseScreen()
        {
            sel.Choose(ToRect(desk.ScreenAt(mouse).Real), false);
            Changed(true);
        }

        void ChooseLast()
        {
            Box b;
            if (!CaptureUi.TryParseBox(settings.CaptureLast, out b) || Box.Intersect(b, desk.Bounds).IsEmpty)
            {
                ShowNote("지난번에 찍은 곳이 없어요");
                return;
            }
            sel.Choose(ToRect(Box.Intersect(b, desk.Bounds)), false);
            Changed(true);
        }

        void CopyColor()
        {
            Color c = desk.ColorAt(mouse);
            string hex = string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
            try { Clipboard.SetText(hex); }
            catch { }
            ShowNote("색을 복사했어요");
        }

        void ShowNote(string text)
        {
            note = text;
            noteTimer.Stop();
            noteTimer.Start();
            if (!magOn || sel.Phase == CapturePhase.Adjust)
            {
                // 확대경이 없으면 크기 글자 자리에 잠깐 보인다
                Redraw();
            }
            UpdateMagnifier();
        }

        void ToggleMagnifier()
        {
            magOn = !magOn;
            UpdateMagnifier();
        }

        // ── 창에서 오는 일 ──

        internal void Moved()
        {
            MoveTo(CaptureDesk.CursorNow());
        }

        /// 마우스가 p(실제 픽셀)로 왔다. 자동 시험은 가짜 화면에서 이 함수들을 그대로 부른다.
        internal void MoveTo(Point p)
        {
            if (finished) return;
            mouse = p;
            if (sel.Pressed)
            {
                if (sel.Move(mouse, SlopDip * ScaleAt(mouse), Snapper())) Redraw();
                else UpdateMagnifier();
                return;
            }
            if (sel.Phase == CapturePhase.Pick)
            {
                if (sel.Mode == "fixed") sel.Place(mouse);
                else
                {
                    UpdateParts();
                    AskSoon();
                }
            }
            UpdateCursor();
            Redraw();
        }

        internal void Pressed(CaptureOverlay from, int clicks)
        {
            if (finished) return;
            PressAt(CaptureDesk.CursorNow(), clicks);
            if (!finished && sel.Pressed) from.CaptureMouse();
        }

        internal void PressAt(Point p, int clicks)
        {
            if (finished) return;
            mouse = p;
            if (clicks >= 2 && sel.Chosen != null && sel.Chosen.Value.Contains(mouse))
            {
                Finish("");
                return;
            }
            sel.Press(mouse, GripDip * ScaleAt(mouse));
            // 고른 곳 밖을 눌렀다: 그대로 떼면 '지금 누른 자리'의 창·칸을 고르게 그 자리를 새로 모은다
            // (안 그러면 앞서 고를 때의 자리가 남아 같은 칸이 다시 잡힌다)
            if (sel.PressedOutside) SetPartsHere();
            Redraw();
        }

        internal void Released(CaptureOverlay from)
        {
            if (finished || !sel.Pressed) return;
            ReleaseAt(CaptureDesk.CursorNow(), from);
        }

        /// from: 마우스를 잡고 있던 창(자동 시험에서는 null)
        internal void ReleaseAt(Point p, CaptureOverlay from)
        {
            if (finished || !sel.Pressed) return;
            mouse = p;
            var r = sel.Release(mouse);
            if (from != null && from.IsMouseCaptured) from.ReleaseMouseCapture();
            bool instant = sel.Mode == "window" || sel.Mode == "unit" || sel.Mode == "fixed" || sel.Mode == "scroll" || settings.CaptureQuick;
            if (instant && (r == CaptureRelease.Clicked || r == CaptureRelease.Drawn))
            {
                // 스크롤 방식에서는 Finish가 스크롤 캡처로 넘긴다. 너무 작아서 못 넘어갔으면 고른 채로 남는다.
                Finish("");
                if (finished) return;
            }
            if (sel.Phase == CapturePhase.Pick)
            {
                UpdateParts();
                AskSoon();
            }
            SyncSize();
            UpdateCursor();
            Redraw();
        }

        internal void LostCapture()
        {
            if (finished || !sel.Pressed) return;
            sel.Abort();
            Redraw();
        }

        internal void RightPressed()
        {
            if (finished) return;
            if (sel.Pressed)
            {
                sel.Abort();
                Redraw();
                return;
            }
            if (sel.Phase == CapturePhase.Adjust && sel.Mode != "fixed")
            {
                // 고른 곳을 버리고 다시 고르기
                sel.Reset();
                UpdateParts();
                UpdateCursor();
                Redraw();
                return;
            }
            Cancel();
        }

        internal void Wheeled(int delta)
        {
            if (finished || sel.Pressed) return;
            if (sel.Wheel(delta > 0 ? 1 : -1)) Changed(true);
        }

        internal void KeyPressed(KeyEventArgs e)
        {
            if (finished) return;
            // 크기 칸에 적는 중이면 그 칸이 받는다
            if (Keyboard.FocusedElement is TextBox) return;
            Key k = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
            if (HandleKey(k, Keyboard.Modifiers)) e.Handled = true;
        }

        /// 키 하나를 처리한다(자동 시험도 이 길로 누른다). 처리했으면 true.
        internal bool HandleKey(Key k, ModifierKeys m)
        {
            if (finished) return false;
            bool ctrl = (m & ModifierKeys.Control) != 0, alt = (m & ModifierKeys.Alt) != 0, shift = (m & ModifierKeys.Shift) != 0;
            int step = shift ? 10 : 1;
            bool handled = true;
            switch (k)
            {
                case System.Windows.Input.Key.Escape:
                    if (sel.Pressed)
                    {
                        sel.Abort();
                        Redraw();
                    }
                    else Cancel();
                    break;
                case System.Windows.Input.Key.Enter:
                    Finish("");
                    break;
                case System.Windows.Input.Key.Left: Arrow(-1, 0, ctrl, alt, step); break;
                case System.Windows.Input.Key.Right: Arrow(1, 0, ctrl, alt, step); break;
                case System.Windows.Input.Key.Up: Arrow(0, -1, ctrl, alt, step); break;
                case System.Windows.Input.Key.Down: Arrow(0, 1, ctrl, alt, step); break;
                case System.Windows.Input.Key.OemPlus:
                case System.Windows.Input.Key.Add:
                    EnsureChosen();
                    Changed(sel.Grow(step, step, step, step));
                    break;
                case System.Windows.Input.Key.OemMinus:
                case System.Windows.Input.Key.Subtract:
                    EnsureChosen();
                    Changed(sel.Grow(-step, -step, -step, -step));
                    break;
                case System.Windows.Input.Key.PageUp: Wheeled(1); break;
                case System.Windows.Input.Key.PageDown: Wheeled(-1); break;
                case System.Windows.Input.Key.F:
                    if (ctrl) handled = false;
                    else Fit();
                    break;
                case System.Windows.Input.Key.C:
                    if (ctrl) Finish("copy");
                    else CopyColor();
                    break;
                case System.Windows.Input.Key.S:
                    if (ctrl) Finish("save");
                    else BeginScroll();
                    break;
                case System.Windows.Input.Key.A:
                    if (ctrl) ChooseScreen();
                    else handled = false;
                    break;
                case System.Windows.Input.Key.M: ToggleMagnifier(); break;
                case System.Windows.Input.Key.P:
                    if (ctrl) handled = false;
                    else Finish("pin");
                    break;
                case System.Windows.Input.Key.T:
                    if (ctrl) handled = false;
                    else Finish("text");
                    break;
                case System.Windows.Input.Key.R:
                    if (ctrl) handled = false;
                    else BeginRecord();
                    break;
                case System.Windows.Input.Key.L: ChooseLast(); break;
                case System.Windows.Input.Key.Tab: NextMode(shift ? -1 : 1); break;
                default: handled = false; break;
            }
            return handled;
        }

        void Arrow(int dx, int dy, bool ctrl, bool alt, int step)
        {
            if (sel.Pressed) return;
            if (ctrl || alt)
            {
                EnsureChosen();
                // Ctrl: 오른쪽·아래 변을 움직인다(→ 넓게, ↓ 길게). Alt: 왼쪽·위 변을 움직인다(← 넓게, ↑ 길게).
                if (ctrl && !alt) Changed(sel.Grow(0, 0, dx * step, dy * step));
                else if (alt && !ctrl) Changed(sel.Grow(-dx * step, -dy * step, 0, 0));
                return;
            }
            if (sel.Chosen != null && (sel.Phase != CapturePhase.Pick || sel.Mode == "fixed"))
            {
                Changed(sel.Nudge(dx * step, dy * step));
                return;
            }
            // 고르기 전: 마우스를 한 픽셀씩 옮긴다
            var to = new Point(mouse.X + dx * step, mouse.Y + dy * step);
            if (preview)
            {
                // 그림 확인·자동 시험: 진짜 마우스는 건드리지 않는다
                MoveTo(new Point(Math.Max(desk.Bounds.Left, Math.Min(desk.Bounds.Right - 1, to.X)), Math.Max(desk.Bounds.Top, Math.Min(desk.Bounds.Bottom - 1, to.Y))));
                return;
            }
            CaptureDesk.MoveCursor(to);
            Moved();
        }

        void UpdateCursor()
        {
            Cursor c = Cursors.Cross;
            if (sel.Phase == CapturePhase.Adjust && sel.Mode != "fixed") c = CursorFor(sel.Hit(mouse, GripDip * ScaleAt(mouse)));
            else if (sel.Phase == CapturePhase.Hold) c = CursorFor(sel.Held);
            foreach (var o in overlays) o.Cursor = c;
        }

        static Cursor CursorFor(AreaGrip g)
        {
            switch (g)
            {
                case AreaGrip.TopLeft:
                case AreaGrip.BottomRight:
                    return Cursors.SizeNWSE;
                case AreaGrip.TopRight:
                case AreaGrip.BottomLeft:
                    return Cursors.SizeNESW;
                case AreaGrip.Left:
                case AreaGrip.Right:
                    return Cursors.SizeWE;
                case AreaGrip.Top:
                case AreaGrip.Bottom:
                    return Cursors.SizeNS;
                case AreaGrip.Inside:
                    return Cursors.SizeAll;
                default:
                    return Cursors.Cross;
            }
        }

        // ── 그리기 ──

        static string KindName(string kind)
        {
            switch (kind)
            {
                case "window": return "창";
                case "screen": return "화면";
                default: return "칸";
            }
        }

        void Redraw()
        {
            if (finished) return;
            Rect? shown = sel.Shown;
            bool pick = sel.Phase == CapturePhase.Pick;
            bool grips = sel.Phase == CapturePhase.Adjust && sel.Mode != "fixed";
            string label = null;
            if (shown != null)
            {
                Rect s = shown.Value;
                label = (int)s.Width + " × " + (int)s.Height;
                var h = sel.Hover;
                if (pick && h != null) label = KindName(h.Value.Kind) + " · " + label;
                if (!pick && sel.Parts.Count > 1 && sel.FromParts) label += " · 휠로 넓게·좁게";
            }
            if (note.Length > 0 && (!magOn || !pick)) label = note;
            CaptureOverlay main = shown != null ? OverlayAt(new Point(shown.Value.X + shown.Value.Width / 2, shown.Value.Y + shown.Value.Height / 2)) : OverlayAt(mouse);
            bool cross = pick && (sel.Mode == "area");
            foreach (var o in overlays)
            {
                Rect? local = shown == null ? (Rect?)null : o.Screen.ToDip(shown.Value);
                o.Draw(local, !pick, grips, o == main ? label : null, cross ? (Point?)o.Screen.ToDip(mouse) : null);
            }
            PlaceBars();
            UpdateMagnifier();
        }

        static void Host(FrameworkElement el, CaptureOverlay o)
        {
            var p = el.Parent as Panel;
            if (p == o.Layer) return;
            if (p != null) p.Children.Remove(el);
            o.Layer.Children.Add(el);
        }

        static Size Measure(FrameworkElement el)
        {
            el.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return el.DesiredSize;
        }

        void PlaceBars()
        {
            bool pick = sel.Phase == CapturePhase.Pick && !sel.Pressed;
            modeHelp.Text = Theme.Keep(HelpFor(sel.Mode));
            fixedRow.Visibility = sel.Mode == "fixed" ? Visibility.Visible : Visibility.Collapsed;
            if (pick)
            {
                var o = OverlayAt(mouse);
                Host(modeBar, o);
                modeBar.Visibility = Visibility.Visible;
                Size bs = Measure(modeBar);
                double w = o.Screen.Dip.Width, h = o.Screen.Dip.Height;
                double x = Math.Max(Gap, (w - bs.Width) / 2);
                Point m = o.Screen.ToDip(mouse);
                // 마우스가 막대 쪽으로 오면 반대쪽(위 ↔ 아래)으로 비킨다
                var topArea = new Rect(x - 30, 0, bs.Width + 60, 24 + bs.Height + 30);
                var lowArea = new Rect(x - 30, h - 24 - bs.Height - 30, bs.Width + 60, bs.Height + 54);
                if (!modeBarLow && topArea.Contains(m)) modeBarLow = true;
                else if (modeBarLow && lowArea.Contains(m)) modeBarLow = false;
                Canvas.SetLeft(modeBar, x);
                Canvas.SetTop(modeBar, modeBarLow ? Math.Max(Gap, h - 24 - bs.Height) : 24);
            }
            else modeBar.Visibility = Visibility.Collapsed;

            if (sel.Phase == CapturePhase.Adjust && !sel.Pressed && sel.Chosen != null)
            {
                Rect r = sel.Chosen.Value;
                var o = OverlayAt(new Point(r.X + r.Width / 2, r.Y + r.Height / 2));
                Host(adjustBar, o);
                adjustBar.Visibility = Visibility.Visible;
                Size bs = Measure(adjustBar);
                double w = o.Screen.Dip.Width, h = o.Screen.Dip.Height;
                Rect d = o.Screen.ToDip(r);
                double x = Math.Max(Gap, Math.Min(w - Gap - bs.Width, d.X + (d.Width - bs.Width) / 2));
                double y;
                if (d.Bottom + Gap + bs.Height <= h - Gap) y = d.Bottom + Gap;
                else if (d.Top - Gap - bs.Height >= Gap) y = d.Top - Gap - bs.Height;
                else y = Math.Max(Gap, Math.Min(h - Gap - bs.Height, d.Bottom - Gap - bs.Height));
                Canvas.SetLeft(adjustBar, x);
                Canvas.SetTop(adjustBar, y);
            }
            else adjustBar.Visibility = Visibility.Collapsed;
        }

        static string HelpFor(string mode)
        {
            switch (mode)
            {
                case "area": return "끌어서 찍을 곳을 그려요 · Esc 취소";
                case "window": return "찍을 창을 누르세요 · Esc 취소";
                case "unit": return "찍을 칸을 누르세요 · 휠로 넓게·좁게 · Esc 취소";
                case "fixed": return "찍을 곳을 누르세요 · 방향키로 한 칸씩 · Esc 취소";
                case "scroll": return "길게 찍을 창이나 칸을 누르세요 · 끌어서 그려도 돼요 · 휠로 넓게·좁게 · Esc 취소";
                default: return "끌어서 그리거나, 눌러서 창·칸을 골라요 · 휠로 넓게·좁게 · Tab 방식 바꾸기 · Esc 취소";
            }
        }

        void UpdateMagnifier()
        {
            if (finished) return;
            bool show = magOn && (sel.Phase == CapturePhase.Pick || sel.Phase == CapturePhase.Draw || sel.Phase == CapturePhase.Hold);
            if (!show)
            {
                magnifier.Visibility = Visibility.Collapsed;
                return;
            }
            var o = OverlayAt(mouse);
            Host(magnifier, o);
            magnifier.Visibility = Visibility.Visible;
            var sc = o.Screen;
            int px = (int)Math.Floor(mouse.X) - sc.Real.X, py = (int)Math.Floor(mouse.Y) - sc.Real.Y;
            int half = MagN / 2;
            int x0 = Math.Max(0, px - half), y0 = Math.Max(0, py - half);
            int x1 = Math.Min(sc.Real.Width, px - half + MagN), y1 = Math.Min(sc.Real.Height, py - half + MagN);
            if (x1 > x0 && y1 > y0)
            {
                magImage.Source = new CroppedBitmap(sc.Image, new Int32Rect(x0, y0, x1 - x0, y1 - y0));
                magImage.Width = (x1 - x0) * MagZ;
                magImage.Height = (y1 - y0) * MagZ;
                Canvas.SetLeft(magImage, (x0 - (px - half)) * MagZ);
                Canvas.SetTop(magImage, (y0 - (py - half)) * MagZ);
                magImage.Visibility = Visibility.Visible;
            }
            else magImage.Visibility = Visibility.Collapsed;
            Color c = desk.ColorAt(mouse);
            magSwatch.Background = new SolidColorBrush(c);
            magHex.Text = note.Length > 0 ? note : string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2} · C로 복사", c.R, c.G, c.B);
            Rect? ch = sel.Phase == CapturePhase.Pick ? (Rect?)null : sel.Chosen;
            magPos.Text = ch != null ? (int)ch.Value.Width + " × " + (int)ch.Value.Height : "X " + (int)Math.Floor(mouse.X) + " · Y " + (int)Math.Floor(mouse.Y);
            // 마우스 오른쪽 아래에 두되, 화면 끝이면 반대쪽으로
            Size ms = Measure(magnifier);
            Point m = sc.ToDip(mouse);
            double gx = m.X + 22, gy = m.Y + 22;
            if (gx + ms.Width > sc.Dip.Width - 4) gx = m.X - 22 - ms.Width;
            if (gy + ms.Height > sc.Dip.Height - 4) gy = m.Y - 22 - ms.Height;
            Canvas.SetLeft(magnifier, gx);
            Canvas.SetTop(magnifier, gy);
        }

        // ── 끝내기 ──

        /// 고른 곳(없으면 마우스 아래 인식한 자리)을 내려 가며 길게 찍으러 간다
        void BeginScroll()
        {
            if (finished || sel.Pressed) return;
            Rect? c = sel.Chosen;
            if (c == null)
            {
                var h = sel.Hover;
                if (h != null) c = ToRect(h.Value.Real);
            }
            if (c == null) return;
            Box r = Box.Intersect(CaptureSelect.ToBox(c.Value), desk.Bounds);
            // 내려 가며 읽는 곳은 모니터 하나 안이어야 한다
            r = Box.Intersect(r, desk.ScreenAt(new Point(r.X + r.Width / 2, r.Y + r.Height / 2)).Real);
            if (!CaptureScrollUi.BigEnough(r))
            {
                ShowNote("스크롤 캡처를 하기에는 너무 작아요");
                return;
            }
            // 그림 확인·자동 시험처럼 받는 쪽이 없으면 아무 일도 하지 않는다
            if (Scroll == null) return;
            scrollTo = r;
            End(null);
        }

        /// 녹화할 수 있는 가장 작은 변(실제 픽셀). 이보다 작으면 영상으로 만들기 어렵다.
        internal const int RecordSmallest = 64;

        /// 고른 곳(없으면 마우스 아래 인식한 자리)을 그대로 화면 녹화로 넘긴다
        void BeginRecord()
        {
            if (finished || sel.Pressed) return;
            Rect? c = sel.Chosen;
            if (c == null)
            {
                var h = sel.Hover;
                if (h != null) c = ToRect(h.Value.Real);
            }
            if (c == null) return;
            Box r = Box.Intersect(CaptureSelect.ToBox(c.Value), desk.Bounds);
            // 녹화는 모니터 하나 안에서 한다
            Box screen = desk.ScreenAt(new Point(r.X + r.Width / 2, r.Y + r.Height / 2)).Real;
            r = Box.Intersect(r, screen);
            if (r.Width < RecordSmallest || r.Height < RecordSmallest)
            {
                ShowNote("녹화하기에는 너무 작아요");
                return;
            }
            if (RecordUi.Active)
            {
                ShowNote("이미 녹화하고 있어요");
                return;
            }
            // 그림 확인·자동 시험처럼 받는 쪽이 없으면 아무 일도 하지 않는다
            if (Record == null) return;
            recordTo = r;
            recordScreen = screen;
            End(null);
        }

        void Finish(string how)
        {
            if (finished || sel.Pressed) return;
            if (sel.Mode == "scroll" && how == "")
            {
                BeginScroll();
                return;
            }
            if (how == "") how = defaultHow;
            Rect? c = sel.Chosen;
            if (c == null)
            {
                var h = sel.Hover;
                if (h != null) c = ToRect(h.Value.Real);
                else if (sel.Mode == "fixed")
                {
                    sel.Place(mouse);
                    c = sel.Chosen;
                }
            }
            if (c == null) return;
            Box r = Box.Intersect(CaptureSelect.ToBox(c.Value), desk.Bounds);
            if (r.Width < 1 || r.Height < 1) return;
            var result = new CaptureResult
            {
                Image = desk.Crop(r),
                Region = r,
                Title = desk.TitleAt(new Point(r.X + r.Width / 2, r.Y + r.Height / 2)),
                Time = desk.Time,
                How = how,
                Mode = sel.Mode,
                Scale = desk.ScreenAt(new Point(r.X + r.Width / 2, r.Y + r.Height / 2)).Scale
            };
            End(result);
        }

        public void Cancel()
        {
            End(null);
        }

        void End(CaptureResult result)
        {
            if (finished) return;
            finished = true;
            askTimer.Stop();
            noteTimer.Stop();
            if (finder != null) finder.Dispose();
            if (!preview)
            {
                bool dirty = settings.CaptureMagnifier != magOn || settings.CaptureFixedW != sel.FixedW || settings.CaptureFixedH != sel.FixedH;
                settings.CaptureMagnifier = magOn;
                settings.CaptureFixedW = sel.FixedW;
                settings.CaptureFixedH = sel.FixedH;
                if (dirty) settings.SaveQuietly();
            }
            foreach (var o in overlays) o.CloseQuietly();
            if (scrollTo != null)
            {
                var go = Scroll;
                if (go != null) go(scrollTo.Value);
                return;
            }
            if (recordTo != null)
            {
                var go = Record;
                if (go != null) go(recordTo.Value, recordScreen);
                return;
            }
            var h = Done;
            if (h != null) h(result);
        }

        internal void OverlayClosed()
        {
            // Alt+F4 등으로 창 하나가 닫히면 모두 그만둔다
            if (!finished) Cancel();
        }
    }

    /// 모니터 하나를 덮는 창: 얼린 그림 + 어둡게 덮기 + 테두리·손잡이·크기 글자
    sealed class CaptureOverlay : Window
    {
        static readonly AreaGrip[] GripOrder = { AreaGrip.TopLeft, AreaGrip.Top, AreaGrip.TopRight, AreaGrip.Right, AreaGrip.BottomRight, AreaGrip.Bottom, AreaGrip.BottomLeft, AreaGrip.Left };

        public readonly CaptureScreen Screen;
        public readonly Canvas Layer = new Canvas();
        readonly CaptureSession session;
        readonly RectangleGeometry hole = new RectangleGeometry();
        readonly ShapePath dim;
        readonly Border edge;
        readonly FrameworkElement[] grips = new FrameworkElement[8];
        readonly Border sizeTag;
        readonly TextBlock sizeText;
        readonly Border crossH, crossV;
        readonly Brush dimLight = Theme.Frozen(Color.FromArgb(96, 0x22, 0x25, 0x2F));
        readonly Brush dimStrong = Theme.Frozen(Color.FromArgb(128, 0x22, 0x25, 0x2F));
        bool quiet, sharp;

        public CaptureOverlay(CaptureSession session, CaptureScreen screen, Hue hue, bool preview)
        {
            this.session = session;
            Screen = screen;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            Background = Brushes.Black;
            Left = screen.Dip.X;
            Top = screen.Dip.Y;
            Width = screen.Dip.Width;
            Height = screen.Dip.Height;
            Title = "캡처할 곳 고르기 · " + AppInfo.Name;
            FontFamily = Theme.Font;
            Cursor = Cursors.Cross;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            var img = new Image { Source = screen.Image, Width = screen.Dip.Width, Height = screen.Dip.Height, Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.NearestNeighbor);
            Layer.Children.Add(img);

            var whole = new GeometryGroup { FillRule = FillRule.EvenOdd };
            whole.Children.Add(new RectangleGeometry(new Rect(0, 0, screen.Dip.Width, screen.Dip.Height)));
            whole.Children.Add(hole);
            dim = new ShapePath { Data = whole, Fill = dimLight, IsHitTestVisible = false };
            Layer.Children.Add(dim);

            var line = Theme.Frozen(Color.FromArgb(150, 255, 255, 255));
            crossH = new Border { Height = 1, Width = screen.Dip.Width, Background = line, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            crossV = new Border { Width = 1, Height = screen.Dip.Height, Background = line, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            Layer.Children.Add(crossH);
            Layer.Children.Add(crossV);

            edge = new Border { BorderBrush = hue.VividBrush, BorderThickness = new Thickness(2), Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            Layer.Children.Add(edge);
            for (int i = 0; i < grips.Length; i++)
            {
                AreaGrip g = GripOrder[i];
                FrameworkElement shape;
                if (AreaMath.IsCorner(g)) shape = new System.Windows.Shapes.Ellipse { Width = 13, Height = 13, Fill = Theme.Sheet, Stroke = hue.DeepBrush, StrokeThickness = 2 };
                else
                {
                    bool across = g == AreaGrip.Top || g == AreaGrip.Bottom;
                    shape = new Border { Width = across ? 24 : 8, Height = across ? 8 : 24, CornerRadius = new CornerRadius(4), Background = Theme.Sheet, BorderBrush = hue.DeepBrush, BorderThickness = new Thickness(2) };
                }
                shape.IsHitTestVisible = false;
                shape.Visibility = Visibility.Collapsed;
                grips[i] = shape;
                Layer.Children.Add(shape);
            }
            sizeText = Theme.Text("", 13, FontWeights.Bold, Theme.Ink);
            sizeText.TextWrapping = TextWrapping.NoWrap;
            sizeTag = new Border { Background = hue.VividBrush, CornerRadius = new CornerRadius(8), Padding = new Thickness(9, 3, 9, 3), Child = sizeText, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            Panel.SetZIndex(sizeTag, 10);
            Layer.Children.Add(sizeTag);
            Content = Layer;
            if (preview) return;

            SourceInitialized += delegate
            {
                // Alt+Tab 목록에 나오지 않게
                IntPtr h = new WindowInteropHelper(this).Handle;
                SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x00000080);
            };
            MouseMove += delegate { session.Moved(); };
            MouseLeftButtonDown += delegate (object s, MouseButtonEventArgs e) { session.Pressed(this, e.ClickCount); };
            MouseLeftButtonUp += delegate { session.Released(this); };
            MouseRightButtonDown += delegate { session.RightPressed(); };
            MouseWheel += delegate (object s, MouseWheelEventArgs e) { session.Wheeled(e.Delta); };
            LostMouseCapture += delegate { session.LostCapture(); };
            PreviewKeyDown += delegate (object s, KeyEventArgs e) { session.KeyPressed(e); };
            Closed += delegate { if (!quiet) session.OverlayClosed(); };
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);

        /// 창을 띄운다. 배율이 주 화면과 다른 모니터에서는 모니터별 배율 창으로 만들어, 얼린 그림이 흐려지지 않고 픽셀 그대로 보이게 한다.
        public void Open()
        {
            sharp = SharpWindow.Fill(this, Layer, Screen);
            Show();
        }

        /// 시험용: 모니터별 배율 창으로 떴는지
        internal bool SharpForTest
        {
            get { return sharp; }
        }

        /// 막대 단추의 설명 풍선이 뜨기 직전(이 일은 단추에만 오고 창까지 올라오지 않으므로 단추마다 건다).
        /// 모니터별 배율 창에서는 설명 풍선(따로 뜨는 창)의 자리 셈이 어긋나므로, 마우스 바로 아래로 자리를 직접 정해 준다.
        /// 막대는 모니터를 옮겨 다니므로, 보통 창으로 돌아오면 정해 둔 자리를 지운다.
        internal static void TipOpening(object s, ToolTipEventArgs e)
        {
            var el = s as FrameworkElement;
            if (el == null) return;
            var o = Window.GetWindow(el) as CaptureOverlay;
            if (o == null || !o.sharp)
            {
                el.ClearValue(ToolTipService.PlacementProperty);
                el.ClearValue(ToolTipService.HorizontalOffsetProperty);
                el.ClearValue(ToolTipService.VerticalOffsetProperty);
                return;
            }
            Point m = o.Screen.ToDip(CaptureDesk.CursorNow());
            ToolTipService.SetPlacement(el, System.Windows.Controls.Primitives.PlacementMode.Absolute);
            ToolTipService.SetHorizontalOffset(el, o.Screen.Dip.X + m.X);
            ToolTipService.SetVerticalOffset(el, o.Screen.Dip.Y + m.Y + 22);
        }

        public void CloseQuietly()
        {
            quiet = true;
            Close();
        }

        /// local: 보일 곳(이 창 좌표). strong: 고른 뒤(더 어둡게). label: 크기 글자(이 창에서만).
        public void Draw(Rect? local, bool strong, bool showGrips, string label, Point? cross)
        {
            dim.Fill = strong ? dimStrong : dimLight;
            bool any = local != null;
            Rect d = any ? local.Value : Rect.Empty;
            hole.Rect = any ? d : Rect.Empty;
            edge.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            if (any)
            {
                Canvas.SetLeft(edge, d.X - 2);
                Canvas.SetTop(edge, d.Y - 2);
                edge.Width = d.Width + 4;
                edge.Height = d.Height + 4;
            }
            for (int i = 0; i < grips.Length; i++)
            {
                bool show = any && showGrips;
                grips[i].Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                if (!show) continue;
                Point c = AreaMath.GripPoint(d, GripOrder[i]);
                Canvas.SetLeft(grips[i], c.X - grips[i].Width / 2);
                Canvas.SetTop(grips[i], c.Y - grips[i].Height / 2);
            }
            if (label != null && any)
            {
                sizeText.Text = label;
                sizeTag.Visibility = Visibility.Visible;
                sizeTag.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double tx = Math.Max(4, Math.Min(Screen.Dip.Width - sizeTag.DesiredSize.Width - 4, d.X));
                double ty = d.Y >= 34 ? d.Y - 32 : d.Y + 8;
                Canvas.SetLeft(sizeTag, tx);
                Canvas.SetTop(sizeTag, Math.Max(4, Math.Min(Screen.Dip.Height - 30, ty)));
            }
            else sizeTag.Visibility = Visibility.Collapsed;
            if (cross != null)
            {
                crossH.Visibility = Visibility.Visible;
                crossV.Visibility = Visibility.Visible;
                Canvas.SetTop(crossH, Math.Floor(cross.Value.Y));
                Canvas.SetLeft(crossV, Math.Floor(cross.Value.X));
            }
            else
            {
                crossH.Visibility = Visibility.Collapsed;
                crossV.Visibility = Visibility.Collapsed;
            }
        }
    }
}
