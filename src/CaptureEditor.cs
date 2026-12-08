// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 캡처 결과 창: 찍은 그림을 보고, 표시를 얹고, 잘라서 복사·저장·인쇄하거나 다른 프로그램으로 끌어 넣는다.
// 위 줄(새 캡처 · 이전·다시·처음으로 · 저장·복사) → 도구 칸(선택~자르기 · 더 보기)과 도구 설정 줄 → 그림 → 아래 줄(상태·크기·확대).
// 100%는 그림 한 픽셀이 화면 한 픽셀이다(화면 배율과 상관없이 또렷하게). 그림은 이 PC 밖으로 나가지 않는다.
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Shape = System.Windows.Shapes.Shape;
using Ellipse = System.Windows.Shapes.Ellipse;
using RectShape = System.Windows.Shapes.Rectangle;

namespace Bakkum
{
    sealed class CaptureEditor : Window, IHotkeyTaker
    {
        static readonly Hue H = Theme.Indigo;
        static readonly List<CaptureEditor> windows = new List<CaptureEditor>();
        /// 빨강 · 주황 · 노랑 · 초록 · 파랑 · 보라 · 검정 · 흰색
        internal static readonly uint[] Palette = { 0xF03E3E, 0xFD7E14, 0xFAB005, 0x40C057, 0x228BE6, 0x7950F2, 0x212529, 0xFFFFFF };
        /// 굵기 다섯 단계(100% 화면 기준 픽셀). 찍은 화면 배율만큼 키운다.
        internal static readonly double[] LineSizes = { 2, 3, 4, 6, 10 };
        internal static readonly double[] MarkerSizes = { 10, 14, 20, 28, 40 };
        static readonly double[] TextSizes = { 12, 16, 20, 28, 40 };
        internal static readonly double[] StepSizes = { 18, 22, 28, 36, 48 };
        static readonly double[] Zooms = { 0.1, 0.25, 0.33, 0.5, 0.67, 0.75, 1, 1.25, 1.5, 2, 3, 4, 6, 8 };
        const double StageMargin = 24;

        /// 도구: 이름 · 보이는 이름 · 그림 · 단축키
        internal static readonly string[][] Tools =
        {
            new[] { "select", "선택", "pointer", "V" },
            new[] { "rect", "네모", "square", "R" },
            new[] { "oval", "동그라미", "circle", "E" },
            new[] { "arrow", "화살표", "arrow", "A" },
            new[] { "line", "선", "line", "L" },
            new[] { "pen", "펜", "pencil", "P" },
            new[] { "marker", "형광펜", "marker", "H" },
            new[] { "text", "글자", "letter", "T" },
            new[] { "step", "번호", "step", "N" },
            new[] { "blur", "가리기", "blur", "B" },
            new[] { "spot", "강조", "spot", "S" },
            new[] { "crop", "자르기", "crop", "C" }
        };

        /// 도구마다 지난번에 쓴 색·굵기(켜 있는 동안 창끼리 같이 쓴다)
        sealed class Prefs
        {
            public uint Rgb;
            public int Level;
            public int Fill;
            public string Style = "";
            public bool Bold = true;
        }

        static Dictionary<string, Prefs> prefs;
        static string lastTool = "select";

        enum Drag { None, Draw, Move, Handle, Pan, CropNew, CropMove, CropHandle }

        // ── 담은 그림과 손질 ──
        CaptureResult shot;
        BitmapSource source;
        Bgra pixels;
        int imgW, imgH;
        double markScale = 1;
        CapState state = new CapState();
        readonly List<CapState> undo = new List<CapState>();
        readonly List<CapState> redo = new List<CapState>();
        int changes, savedAt;
        string lastSaved, saveDir;
        int stepNext = 1;

        // ── 도구와 끌기 ──
        string tool;
        string toolBeforeCrop = "select";
        CapMark selected, hover, drawing;
        Drag drag;
        int handle;
        Point dragStart, panStart;
        double panH, panV;
        CapMark dragOrig;
        CapState dragBefore;
        bool dragMoved, dragAdded, straight;
        Rect cropDraft, cropOrig;
        CapMark nudgeMark;
        DateTime nudgeAt;
        bool spaceDown;

        // ── 글자 고치기 ──
        TextBox textBox;
        CapMark textMark;
        bool textNew;

        // ── 확대 ──
        /// 이 창이 있는 모니터의 배율(창 좌표 한 점이 몇 픽셀인지). 그림 1픽셀을 화면 1픽셀로 보여 주는 데 쓴다.
        /// 처음에는 창을 띄울(마우스가 있는) 모니터의 값이고, 창이 배율이 다른 모니터로 옮겨 가면 바뀐다.
        double dpi;
        double zoom = 1;
        bool fitMode = true;

        // ── 화면 ──
        ScrollViewer scroll;
        ScaleTransform scaler;
        Border back;
        Canvas page;
        Image picture;
        CapLayer layer;
        TextBlock metaText, statusText, sizeText, zoomText;
        Button undoBtn, redoBtn, resetBtn, folderBtn;
        WrapPanel optionBar;
        readonly Dictionary<string, RadioButton> toolTabs = new Dictionary<string, RadioButton>();
        bool building, forceClose;

        // ── 글자 뽑기 · 개인정보 찾기 ──
        bool reading;
        int readRound;
        // AI 도구(배경 지우기·화질 개선)를 돌리는 중인지, 멈추라고 했는지(다른 스레드가 읽는다)
        bool aiBusy;
        volatile bool aiCancel;

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        CaptureEditor(CaptureResult r, bool copied)
        {
            dpi = Dpi.At(MenuWindow.CursorPx());
            tool = lastTool;
            EnsurePrefs();
            Title = "캡처 결과 · " + AppInfo.Name;
            Theme.Polish(this);
            try { Icon = App.WindowIcon; } catch { }
            Content = BuildRoot();
            PreviewKeyDown += OnKey;
            PreviewKeyUp += OnKeyUp;
            Closing += OnClosing;
            Closed += delegate
            {
                windows.Remove(this);
            };
            Activated += delegate
            {
                windows.Remove(this);
                windows.Add(this);
            };
            // 숨길 때 사라지는 움직임을 끈다([새 캡처]를 누르면 바로 화면에서 빠져야 찍히지 않는다)
            SourceInitialized += delegate
            {
                try
                {
                    int on = 1;
                    DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 3, ref on, 4);
                }
                catch { }
            };
            Loaded += delegate
            {
                // 창이 실제로 뜬 모니터의 배율로 맞춘다(띄울 때 어림한 값과 다를 수 있다)
                dpi = Dpi.Of(this);
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    Fit();
                    scroll.Focus();
                }), DispatcherPriority.Loaded);
            };
            windows.Add(this);
            Load(r, copied);
            Place();
            DpiChanged += delegate (object s, DpiChangedEventArgs e)
            {
                // 배율이 다른 모니터로 옮겨 갔다: 100%가 다시 '그림 1픽셀 = 화면 1픽셀'이 되게 맞춘다
                if (e.NewDpi.DpiScaleX <= 0 || Math.Abs(e.NewDpi.DpiScaleX - dpi) < 0.001) return;
                dpi = e.NewDpi.DpiScaleX;
                if (fitMode) zoom = FitZoom();
                ApplyZoom();
            };
        }

        /// 창을 띄운다(자리는 Place가 정해 둔, 마우스가 있는 모니터)
        void Open()
        {
            Dpi.Put(this, dpi);
            Show();
        }

        /// 찍은 그림을 결과 창에 담는다. 손대지 않은 결과 창이 있으면 그 창을 다시 쓴다(창이 쌓이지 않게).
        /// from: [새 캡처]를 누른 결과 창(손질한 것이 남아 있으면 그대로 두고 새 창을 연다).
        internal static CaptureEditor Open(CaptureResult r, CaptureEditor from, bool copied)
        {
            CaptureEditor target = null;
            if (from != null && windows.Contains(from) && !from.Dirty) target = from;
            if (target == null && from == null)
            {
                for (int i = windows.Count - 1; i >= 0; i--)
                {
                    if (!windows[i].Dirty && windows[i].IsVisible && windows[i].drag == Drag.None)
                    {
                        target = windows[i];
                        break;
                    }
                }
            }
            if (target != null)
            {
                target.Load(r, copied);
                target.Reveal();
                return target;
            }
            var w = new CaptureEditor(r, copied);
            w.Open();
            if (from != null && windows.Contains(from) && !from.IsVisible)
            {
                from.ShowActivated = false;
                from.Show();
                from.ShowActivated = true;
                w.Activate();
            }
            return w;
        }

        /// 보기용(그림 확인): 예시 화면을 담고 표시 몇 개를 얹은 창. state: marks · crop · plain
        internal static Window Preview(string state)
        {
            var desk = CaptureUi.DemoDesk();
            var box = new System.Drawing.Rectangle(150, 120, 1000, 700);
            var r = new CaptureResult { Image = desk.Crop(box), Region = box, Title = "가정통신문 초안 - 메모장", Time = new DateTime(2026, 11, 30, 14, 5, 32), Mode = "window", Scale = 1.5 };
            var w = new CaptureEditor(r, state != "plain");
            w.forceClose = true;
            if (state == "marks" || state == "crop")
            {
                w.state.Marks.Add(new CapMark { Kind = CapKind.Rect, X1 = 30, Y1 = 90, X2 = 520, Y2 = 140, Rgb = 0xF03E3E, Size = 6 });
                w.state.Marks.Add(new CapMark { Kind = CapKind.Arrow, X1 = 700, Y1 = 330, X2 = 560, Y2 = 150, Rgb = 0xF03E3E, Size = 6 });
                w.state.Marks.Add(new CapMark { Kind = CapKind.Text, X1 = 600, Y1 = 340, Text = "여기를 고쳐요", Rgb = 0xF03E3E, Size = 30, Style = "plain" });
                w.state.Marks.Add(new CapMark { Kind = CapKind.Step, X1 = 70, Y1 = 230, Number = 1, Rgb = 0x228BE6, Size = 42 });
                w.state.Marks.Add(new CapMark { Kind = CapKind.Step, X1 = 70, Y1 = 322, Number = 2, Rgb = 0x228BE6, Size = 42 });
                w.state.Marks.Add(new CapMark { Kind = CapKind.Marker, Points = new List<Point> { new Point(130, 238), new Point(700, 238) }, Rgb = 0xFAB005, Size = 30 });
                w.state.Marks.Add(new CapMark { Kind = CapKind.Blur, X1 = 120, Y1 = 400, X2 = 800, Y2 = 470, Style = "mosaic", Rgb = 0x22252F });
                w.changes = 1;
                w.RefreshShown(null);
                w.selected = w.state.Marks[1];
                w.tool = "arrow";
                w.SyncTabs();
                w.RebuildOptions();
            }
            if (state == "narrow")
            {
                // 가장 좁은 창에서 설정 줄이 가장 긴 글자 도구(고른 글자 표시)
                w.state.Marks.Add(new CapMark { Kind = CapKind.Rect, X1 = 30, Y1 = 90, X2 = 520, Y2 = 140, Rgb = 0xF03E3E, Size = 6 });
                var text = new CapMark { Kind = CapKind.Text, X1 = 600, Y1 = 340, Text = "여기를 고쳐요", Rgb = 0xF03E3E, Size = 30, Style = "plain" };
                w.state.Marks.Add(text);
                w.changes = 1;
                w.RefreshShown(null);
                w.selected = text;
                w.tool = "text";
                w.SyncTabs();
                w.RebuildOptions();
                w.Width = w.MinWidth;
                w.Height = Math.Max(w.MinHeight, 640);
            }
            if (state == "crop")
            {
                w.selected = null;
                w.SetTool("crop");
                w.cropDraft = new Rect(20, 70, 820, 430);
                w.UpdateCropReadout();
            }
            w.UpdateButtons();
            w.UpdateSize();
            return w;
        }

        /// 표시·자르기를 복사·저장하지 않은 채 남아 있는지
        public bool Dirty
        {
            get { return !state.IsPlain && changes != savedAt; }
        }

        // ── 시험용 ──

        /// 화면에 띄우지 않은 결과 창(닫을 때 묻지 않는다)
        internal static CaptureEditor ForTest(CaptureResult r)
        {
            var w = new CaptureEditor(r, false);
            w.forceClose = true;
            return w;
        }

        internal CapState StateForTest
        {
            get { return state; }
        }

        internal int UndoCountForTest
        {
            get { return undo.Count; }
        }

        internal int RedoCountForTest
        {
            get { return redo.Count; }
        }

        internal string ToolForTest
        {
            get { return tool; }
        }

        /// 도구 칸이 몇 줄로 놓였는지(창을 띄운 뒤). 좁은 창에서도 한 줄이어야 한다.
        internal int ToolRowsForTest()
        {
            return toolTabs.Values.Select(t => Math.Round(t.TranslatePoint(new Point(0, 0), this).Y)).Distinct().Count();
        }

        /// 가장 좁은 도구 칸의 너비와 그 칸의 글이 차지하는 너비(글이 잘리지 않는지 볼 때)
        internal bool ToolTabsFitForTest()
        {
            foreach (var t in toolTabs.Values)
            {
                var face = t.Content as FrameworkElement;
                if (face == null) continue;
                face.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                if (face.DesiredSize.Width + 8 > t.ActualWidth + 0.5) return false;
            }
            return true;
        }

        /// 도구 설정 줄에서 이름표가 자기 칩과 다른 줄에 놓인 묶음이 있는지(없어야 한다)
        internal bool OptionLabelsStayForTest()
        {
            foreach (var g in optionBar.Children.OfType<StackPanel>())
            {
                double y = double.NaN;
                foreach (FrameworkElement c in g.Children)
                {
                    double cy = Math.Round(c.TranslatePoint(new Point(0, c.ActualHeight / 2), optionBar).Y / 20);
                    if (double.IsNaN(y)) y = cy;
                    else if (Math.Abs(cy - y) > 0.5) return false;
                }
            }
            return true;
        }

        internal CapMark SelectedForTest
        {
            get { return selected; }
        }

        internal Rect CropDraftForTest
        {
            get { return cropDraft; }
        }

        internal string LastSavedForTest
        {
            get { return lastSaved; }
        }

        internal bool TypingForTest
        {
            get { return textBox != null; }
        }

        /// 글자 넣는 칸에 글을 적고 마친다(keep이 false면 Esc처럼 버린다)
        internal void TypeForTest(string text, bool keep)
        {
            if (textBox == null) return;
            textBox.Text = text;
            EndText(keep);
        }

        internal void TrimForTest()
        {
            TrimCrop();
        }

        /// [초기화] 단추
        internal void ResetForTest()
        {
            ResetAll();
        }

        internal BitmapSource OutputForTest()
        {
            return Output();
        }

        internal void Reveal()
        {
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            Topmost = true;
            Topmost = false;
        }

        /// 프로그램을 끝내기 전에: 손질하고 아직 복사·저장하지 않은 결과 창이 있으면 묻는다. 끝내도 되면 true.
        internal static bool AskQuit(Window owner)
        {
            var dirty = windows.Where(w => w.Dirty).ToList();
            if (dirty.Count == 0) return true;
            var last = dirty[dirty.Count - 1];
            last.Reveal();
            string where = dirty.Count > 1 ? "결과 창 " + dirty.Count + "개에서" : "결과 창에서";
            return Dialog.Ask(owner ?? last, H, "capture", "손질한 캡처를 두고 끝낼까요?",
                where + " 표시나 자르기를 아직 복사하거나 저장하지 않았어요.", null, "돌아가기", "그냥 끝내기") == 1;
        }

        /// 프로그램을 끝낼 때: 묻지 않고 모두 닫는다
        internal static void CloseAll()
        {
            foreach (var w in windows.ToArray())
            {
                w.forceClose = true;
                w.Close();
            }
        }

        static void EnsurePrefs()
        {
            if (prefs != null) return;
            var s = AppSettings.Current;
            int level = Math.Max(0, Math.Min(4, s.CaptureStroke - 1));
            prefs = new Dictionary<string, Prefs>();
            foreach (var t in Tools) prefs[t[0]] = new Prefs { Rgb = s.CaptureInk & 0xFFFFFF, Level = level };
            prefs["marker"].Rgb = 0xFAB005;
            prefs["marker"].Level = 2;
            prefs["text"].Level = 2;
            prefs["text"].Style = "plain";
            prefs["step"].Level = 2;
            prefs["blur"].Rgb = 0x22252F;
            prefs["blur"].Style = "mosaic";
            prefs["spot"].Style = "rect";
        }

        // ── 담기 ──

        void Load(CaptureResult r, bool copied)
        {
            EndText(false);
            if (drag != Drag.None) CancelDrag();
            // 읽던 것이 있으면 버린다(다른 그림에 얹히지 않게)
            readRound++;
            reading = false;
            aiCancel = true;
            shot = r;
            source = r.Image;
            pixels = null;
            imgW = source.PixelWidth;
            imgH = source.PixelHeight;
            markScale = Math.Max(1, Math.Min(3, r.Scale > 0 ? r.Scale : 1));
            // 고정한 그림에서 넘어온 표시는 고칠 수 있는 그대로 받는다
            state = r.Marks != null ? r.Marks.Copy() : new CapState();
            undo.Clear();
            redo.Clear();
            changes = savedAt = 0;
            selected = hover = drawing = null;
            nudgeMark = null;
            lastSaved = null;
            stepNext = CapPaint.NextNumber(state.Marks);
            if (tool == "crop") tool = toolBeforeCrop;
            picture.Source = source;
            metaText.Text = Theme.Keep(Meta(r));
            SyncTabs();
            UpdateView();
            fitMode = true;
            if (IsLoaded) Fit();
            SetStatus(copied ? "복사했어요 · 붙여 넣을 곳에서 Ctrl+V를 누르세요." : "", false);
            UpdateButtons();
            RebuildOptions();
        }

        static string Meta(CaptureResult r)
        {
            var ko = CultureInfo.GetCultureInfo("ko-KR");
            string when = r.Time.Date == DateTime.Today ? r.Time.ToString("tt h:mm", ko) : r.Time.ToString("M월 d일 tt h:mm", ko);
            string s = r.Image.PixelWidth + " × " + r.Image.PixelHeight + " · " + when;
            if (!string.IsNullOrEmpty(r.Title)) s += " · " + r.Title;
            return s;
        }

        /// 창 크기·자리: 그림이 100%로 다 보이게(작업 영역의 94%까지), 마우스가 있는 모니터 가운데
        void Place()
        {
            double there;
            Rect wa = WorkAreaAtCursor(out there);
            dpi = there;
            // 도구 열두 칸 + 더 보기가 한 줄에 들어가는 너비(2026-12-01: 820에서는 [자르기]만 둘째 줄로 내려갔다)
            MinWidth = Math.Min(860, wa.Width);
            MinHeight = Math.Min(560, wa.Height);
            double wantW = imgW / dpi + StageMargin * 2 + 60, wantH = imgH / dpi + StageMargin * 2 + 300;
            Width = Math.Max(MinWidth, Math.Min(wa.Width * 0.94, wantW));
            Height = Math.Max(MinHeight, Math.Min(wa.Height * 0.94, wantH));
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = wa.X + (wa.Width - Width) / 2;
            Top = wa.Y + (wa.Height - Height) / 2;
        }

        /// 마우스가 있는 모니터의 작업 영역(그 모니터의 창 좌표)과 그 모니터의 배율
        static Rect WorkAreaAtCursor(out double scale)
        {
            try
            {
                return Dpi.WorkAreaAt(MenuWindow.CursorPx(), out scale);
            }
            catch
            {
                scale = MenuWindow.DpiScale();
                return Dpi.PrimaryWorkArea;
            }
        }

        // ── 틀 만들기 ──

        FrameworkElement BuildRoot()
        {
            var root = new Grid { Margin = new Thickness(14, 10, 14, 10) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var head = BuildHead();
            Grid.SetRow(head, 0);
            root.Children.Add(head);
            var tools = BuildTools();
            Grid.SetRow(tools, 1);
            root.Children.Add(tools);
            var stage = BuildStage();
            Grid.SetRow(stage, 2);
            root.Children.Add(stage);
            var foot = BuildFoot();
            Grid.SetRow(foot, 3);
            root.Children.Add(foot);
            return root;
        }

        FrameworkElement BuildHead()
        {
            var dock = new DockPanel { Margin = new Thickness(2, 0, 2, 10) };
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var capture = new Button { Style = Theme.GetStyle("Quiet"), ToolTip = "새로 캡처해요 (Ctrl+N). 이 창은 찍는 동안 숨어요.", Content = GlyphText("capture", "새 캡처"), Padding = new Thickness(10, 0, 8, 0) };
            capture.Click += delegate { NewCapture("smart"); };
            var modes = new Button { Style = Theme.GetStyle("Quiet"), Width = 34, Padding = new Thickness(0), ToolTip = "캡처 방식 고르기", Content = Theme.Glyph("chevdown", 16, Theme.Ink2, 2) };
            modes.Click += delegate { ShowModes(modes); };
            right.Children.Add(capture);
            right.Children.Add(modes);
            right.Children.Add(new Border { Width = 1, Height = 24, Background = Theme.Line, Margin = new Thickness(8, 0, 6, 0) });
            undoBtn = IconButton("undo", "이전 (Ctrl+Z)", Undo);
            redoBtn = IconButton("redo", "다시 (Ctrl+Y)", Redo);
            resetBtn = IconButton("reset", "처음으로: 찍은 그대로 돌려요", ResetAll);
            right.Children.Add(undoBtn);
            right.Children.Add(redoBtn);
            right.Children.Add(resetBtn);
            // 한 구역에 테두리·주 단추는 하나만(DESIGN.md): 복사가 주 단추, 저장은 조용한 단추
            var save = Theme.MakeButton("저장", "Quiet");
            save.Content = GlyphText("save", "저장");
            save.ToolTip = "파일로 저장 (Ctrl+S) · 캡처 폴더에 바로 저장은 Ctrl+Shift+S";
            save.Margin = new Thickness(8, 0, 0, 0);
            save.Padding = new Thickness(12, 0, 12, 0);
            save.Click += delegate { SaveAs(); };
            var copy = Theme.MakeButton("복사", "Primary");
            copy.Content = GlyphText("copy", "복사");
            copy.ToolTip = "손질한 그림을 클립보드로 (Ctrl+C)";
            copy.Margin = new Thickness(8, 0, 0, 0);
            copy.Padding = new Thickness(16, 0, 18, 0);
            copy.Click += delegate { Copy(); };
            right.Children.Add(save);
            right.Children.Add(copy);
            DockPanel.SetDock(right, Dock.Right);
            dock.Children.Add(right);
            var chip = Theme.GlyphChip("capture", H, 40);
            chip.Margin = new Thickness(0, 0, 12, 0);
            DockPanel.SetDock(chip, Dock.Left);
            dock.Children.Add(chip);
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(Theme.Text("캡처 결과", 18, FontWeights.Bold, Theme.Ink));
            metaText = Theme.MetaLabel("");
            metaText.TextWrapping = TextWrapping.NoWrap;
            metaText.TextTrimming = TextTrimming.CharacterEllipsis;
            words.Children.Add(metaText);
            dock.Children.Add(words);
            return dock;
        }

        static FrameworkElement GlyphText(string glyph, string text)
        {
            return GlyphText(glyph, text, null);
        }

        /// 그림 + 글. stroke가 없으면 단추 글자색을 따른다.
        static FrameworkElement GlyphText(string glyph, string text, Brush stroke)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var icon = Theme.Glyph(glyph, 18, stroke ?? Theme.Ink2, 2);
            icon.Margin = new Thickness(0, 0, 7, 0);
            icon.VerticalAlignment = VerticalAlignment.Center;
            if (stroke == null)
            {
                var bind = new Binding("Foreground") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Button), 1) };
                BindingOperations.SetBinding(icon, Shape.StrokeProperty, bind);
            }
            row.Children.Add(icon);
            var t = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(t);
            return row;
        }

        static Button IconButton(string glyph, string tip, Action click)
        {
            var b = new Button
            {
                Style = Theme.GetStyle("Quiet"),
                Width = 40,
                Height = 40,
                Padding = new Thickness(0),
                ToolTip = tip,
                Content = Theme.Glyph(glyph, 20, Theme.Ink2, 2),
                Margin = new Thickness(2, 0, 0, 0)
            };
            b.Click += delegate { click(); };
            return b;
        }

        FrameworkElement BuildTools()
        {
            var stack = new StackPanel();
            var row = new DockPanel();
            var more = new Button
            {
                Style = Theme.GetStyle("Quiet"),
                Height = double.NaN,
                Padding = new Thickness(6, 7, 6, 6),
                MinWidth = 58,
                ToolTip = "더 보기: 글자 뽑기 · 개인정보 찾아 가리기 · 배경 지우기 · 화질 개선 · 화면에 고정 · 바로 저장 · 인쇄 · 바꿈 메뉴로 보내기 · 테두리 · 저장 크기 · 캡처 목록 · 설정",
                VerticalAlignment = VerticalAlignment.Top
            };
            more.Content = TabFace("more", "더 보기", more);
            more.Click += delegate { ShowMore(more); };
            DockPanel.SetDock(more, Dock.Right);
            row.Children.Add(more);
            // 칸을 똑같은 너비로 한 줄에 둔다. 창이 좁으면 칸이 함께 좁아지고(줄이 바뀌지 않는다), 넓으면 68까지만 넓어진다.
            var wrap = new UniformGrid { Rows = 1, Columns = Tools.Length, MaxWidth = Tools.Length * 68, HorizontalAlignment = HorizontalAlignment.Left };
            foreach (var t in Tools)
            {
                string id = t[0];
                var r = new RadioButton
                {
                    Style = Theme.GetStyle("ToolTab"),
                    Tag = H,
                    GroupName = "captool" + GetHashCode(),
                    Margin = new Thickness(0, 0, 2, 0),
                    ToolTip = t[1] + " (" + t[3] + ")",
                    IsChecked = id == tool
                };
                r.Content = TabFace(t[2], t[1], r);
                r.Checked += delegate
                {
                    if (!building) SetTool(id);
                };
                toolTabs[id] = r;
                wrap.Children.Add(r);
            }
            row.Children.Add(wrap);
            stack.Children.Add(row);
            stack.Children.Add(new Border { Height = 1, Background = Theme.Line, Margin = new Thickness(4, 6, 4, 6) });
            optionBar = new WrapPanel { MinHeight = 38, Margin = new Thickness(4, 0, 4, 0) };
            stack.Children.Add(optionBar);
            var card = Theme.Card(stack, 7);
            card.Margin = new Thickness(0, 0, 0, 10);
            return card;
        }

        /// 도구 칸 얼굴: 그림 위, 이름 아래. 그림 선은 칸 글자색을 따른다.
        static FrameworkElement TabFace(string glyph, string name, Control owner)
        {
            var icon = Theme.Glyph(glyph, 20, Theme.Ink2, 1.9);
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            var bind = new Binding("Foreground") { Source = owner };
            BindingOperations.SetBinding(icon, Shape.StrokeProperty, bind);
            var words = new TextBlock
            {
                Text = name,
                FontSize = 12.5,
                FontWeight = FontWeights.Bold,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 3, 0, 0)
            };
            var face = new StackPanel();
            face.Children.Add(icon);
            face.Children.Add(words);
            return face;
        }

        FrameworkElement BuildStage()
        {
            var outer = new Border
            {
                Background = Theme.Frozen(Theme.Hex(0xE9E4DB)),
                CornerRadius = new CornerRadius(20)
            };
            scroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = Brushes.Transparent,
                FocusVisualStyle = null,
                Focusable = true,
                Margin = new Thickness(4)
            };
            scaler = new ScaleTransform(1, 1);
            var holder = new Grid { LayoutTransform = scaler };
            back = new Border { Background = Brushes.White, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            page = new Canvas { ClipToBounds = true, Background = CheckerBrush() };
            picture = new Image { Stretch = Stretch.Fill, IsHitTestVisible = false };
            layer = new CapLayer { IsHitTestVisible = false };
            layer.Paint = PaintLayer;
            page.Children.Add(picture);
            page.Children.Add(layer);
            holder.Children.Add(back);
            holder.Children.Add(page);
            var center = new Grid { Margin = new Thickness(StageMargin), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            center.Children.Add(holder);
            scroll.Content = center;
            scroll.PreviewMouseLeftButtonDown += StageDown;
            scroll.PreviewMouseMove += StageMove;
            scroll.PreviewMouseLeftButtonUp += StageUp;
            scroll.PreviewMouseDown += delegate (object sender, MouseButtonEventArgs e)
            {
                if (e.ChangedButton != MouseButton.Middle || drag != Drag.None) return;
                BeginPan(e.GetPosition(scroll));
                e.Handled = true;
            };
            scroll.PreviewMouseUp += delegate (object sender, MouseButtonEventArgs e)
            {
                if (e.ChangedButton == MouseButton.Middle && drag == Drag.Pan)
                {
                    EndDrag(e.GetPosition(layer));
                    e.Handled = true;
                }
            };
            scroll.PreviewMouseWheel += OnWheel;
            scroll.LostMouseCapture += delegate
            {
                if (drag != Drag.None) EndDrag(Mouse.GetPosition(layer));
            };
            scroll.MouseLeave += delegate
            {
                if (hover != null)
                {
                    hover = null;
                    layer.InvalidateVisual();
                }
            };
            scroll.SizeChanged += delegate
            {
                if (fitMode && IsLoaded) Fit();
            };
            outer.Child = scroll;
            return outer;
        }

        static Brush CheckerBrush()
        {
            var g = new DrawingGroup();
            using (var dc = g.Open())
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 16, 16));
                var gray = Theme.Frozen(Theme.Hex(0xE6E6E6));
                dc.DrawRectangle(gray, null, new Rect(0, 0, 8, 8));
                dc.DrawRectangle(gray, null, new Rect(8, 8, 8, 8));
            }
            var b = new DrawingBrush(g) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 16, 16), ViewportUnits = BrushMappingMode.Absolute };
            b.Freeze();
            return b;
        }

        FrameworkElement BuildFoot()
        {
            var dock = new DockPanel { Margin = new Thickness(4, 8, 2, 0), LastChildFill = true };
            var zoomRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var minus = SmallIcon("zoomout", "작게 보기 (Ctrl+−)", delegate { StepZoom(-1, null); });
            zoomText = Theme.Text("100%", 13, FontWeights.Bold, Theme.Ink2);
            zoomText.Width = 50;
            zoomText.TextAlignment = TextAlignment.Center;
            zoomText.VerticalAlignment = VerticalAlignment.Center;
            var plus = SmallIcon("zoomin", "크게 보기 (Ctrl++)", delegate { StepZoom(1, null); });
            var actual = Theme.MakeButton("원본 크기", "Quiet");
            actual.Height = 34;
            actual.FontSize = 13;
            actual.Padding = new Thickness(10, 0, 10, 0);
            actual.ToolTip = "그림 한 픽셀을 화면 한 픽셀로 (Ctrl+1)";
            actual.Click += delegate { SetZoom(1, null); };
            var fit = Theme.MakeButton("창에 맞춤", "Quiet");
            fit.Height = 34;
            fit.FontSize = 13;
            fit.Padding = new Thickness(10, 0, 10, 0);
            fit.ToolTip = "그림 전체가 보이게 (Ctrl+0)";
            fit.Click += delegate { Fit(); };
            zoomRow.Children.Add(minus);
            zoomRow.Children.Add(zoomText);
            zoomRow.Children.Add(plus);
            zoomRow.Children.Add(actual);
            zoomRow.Children.Add(fit);
            DockPanel.SetDock(zoomRow, Dock.Right);
            dock.Children.Add(zoomRow);

            var grab = new Border
            {
                Background = H.TintBrush,
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 5, 12, 6),
                Margin = new Thickness(10, 0, 12, 0),
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "여기를 잡고 끌어서 한글·PPT·카톡·바탕 화면 같은 곳에 놓으면 그림 파일로 들어가요."
            };
            var grabRow = new StackPanel { Orientation = Orientation.Horizontal };
            var gi = Theme.Glyph("image", 16, H.DeepBrush, 2);
            gi.Margin = new Thickness(0, 0, 6, 0);
            grabRow.Children.Add(gi);
            grabRow.Children.Add(Theme.Text("끌어서 넣기", 13, FontWeights.Bold, H.DeepBrush));
            grab.Child = grabRow;
            Point grabStart = new Point();
            bool grabbing = false;
            grab.PreviewMouseLeftButtonDown += delegate (object sender, MouseButtonEventArgs e)
            {
                grabStart = e.GetPosition(grab);
                grabbing = true;
                e.Handled = true;
            };
            grab.PreviewMouseLeftButtonUp += delegate { grabbing = false; };
            grab.MouseMove += delegate (object sender, MouseEventArgs e)
            {
                if (!grabbing || e.LeftButton != MouseButtonState.Pressed) return;
                var p = e.GetPosition(grab);
                if (Math.Abs(p.X - grabStart.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(p.Y - grabStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                grabbing = false;
                DragOut(grab);
            };
            DockPanel.SetDock(grab, Dock.Right);
            dock.Children.Add(grab);
            sizeText = Theme.Text("", 13, FontWeights.Bold, Theme.Ink2);
            sizeText.VerticalAlignment = VerticalAlignment.Center;
            sizeText.TextWrapping = TextWrapping.NoWrap;
            DockPanel.SetDock(sizeText, Dock.Right);
            dock.Children.Add(sizeText);

            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            statusText = Theme.Text("", 13, FontWeights.Normal, Theme.Ink2);
            statusText.TextWrapping = TextWrapping.NoWrap;
            statusText.TextTrimming = TextTrimming.CharacterEllipsis;
            statusText.VerticalAlignment = VerticalAlignment.Center;
            folderBtn = Theme.MakeButton("폴더 열기", "Quiet");
            folderBtn.Height = 32;
            folderBtn.FontSize = 13;
            folderBtn.Padding = new Thickness(10, 0, 10, 0);
            folderBtn.Margin = new Thickness(6, 0, 0, 0);
            folderBtn.Visibility = Visibility.Collapsed;
            folderBtn.Click += delegate
            {
                if (lastSaved != null) Util.Reveal(lastSaved);
            };
            left.Children.Add(statusText);
            left.Children.Add(folderBtn);
            dock.Children.Add(left);
            return dock;
        }

        static Button SmallIcon(string glyph, string tip, Action click)
        {
            var b = new Button
            {
                Style = Theme.GetStyle("Quiet"),
                Width = 34,
                Height = 34,
                Padding = new Thickness(0),
                ToolTip = tip,
                Content = Theme.Glyph(glyph, 18, Theme.Ink2, 2)
            };
            b.Click += delegate { click(); };
            return b;
        }

        // ── 도구 ──

        void SetTool(string id)
        {
            if (Array.IndexOf(Tools.Select(t => t[0]).ToArray(), id) < 0) id = "select";
            EndText(true);
            if (drag != Drag.None) CancelDrag();
            if (id == tool)
            {
                SyncTabs();
                return;
            }
            string was = tool;
            if (id == "crop")
            {
                toolBeforeCrop = was;
                selected = null;
                cropDraft = state.HasCrop ? new Rect(state.Crop.X, state.Crop.Y, state.Crop.Width, state.Crop.Height) : new Rect(0, 0, imgW, imgH);
            }
            tool = id;
            if (id != "crop") lastTool = id;
            // 그리는 도구로 바꾸면 고른 표시는 그 도구와 같은 종류일 때만 남긴다
            if (selected != null && id != "select" && ToolOf(selected.Kind) != id) selected = null;
            hover = null;
            SyncTabs();
            if (was == "crop" || id == "crop")
            {
                UpdateView();
                if (fitMode) Fit();
            }
            RebuildOptions();
            UpdateSize();
            layer.InvalidateVisual();
        }

        void SyncTabs()
        {
            building = true;
            foreach (var kv in toolTabs) kv.Value.IsChecked = kv.Key == tool;
            building = false;
        }

        static string ToolOf(CapKind k)
        {
            switch (k)
            {
                case CapKind.Rect: return "rect";
                case CapKind.Oval: return "oval";
                case CapKind.Arrow: return "arrow";
                case CapKind.Line: return "line";
                case CapKind.Pen: return "pen";
                case CapKind.Marker: return "marker";
                case CapKind.Text: return "text";
                case CapKind.Step: return "step";
                case CapKind.Blur: return "blur";
                default: return "spot";
            }
        }

        static CapKind KindOf(string t)
        {
            switch (t)
            {
                case "oval": return CapKind.Oval;
                case "arrow": return CapKind.Arrow;
                case "line": return CapKind.Line;
                case "pen": return CapKind.Pen;
                case "marker": return CapKind.Marker;
                case "text": return CapKind.Text;
                case "step": return CapKind.Step;
                case "blur": return CapKind.Blur;
                case "spot": return CapKind.Spot;
                default: return CapKind.Rect;
            }
        }

        static double[] TableOf(string t)
        {
            return t == "marker" ? MarkerSizes : t == "text" ? TextSizes : t == "step" ? StepSizes : LineSizes;
        }

        double SizeFor(string t, int level)
        {
            var table = TableOf(t);
            level = Math.Max(0, Math.Min(table.Length - 1, level));
            return Math.Round(table[level] * markScale * 2) / 2;
        }

        int LevelOf(CapMark m)
        {
            var table = TableOf(ToolOf(m.Kind));
            int best = 0;
            double bestD = double.MaxValue;
            for (int i = 0; i < table.Length; i++)
            {
                double d = Math.Abs(table[i] * markScale - m.Size);
                if (d < bestD)
                {
                    bestD = d;
                    best = i;
                }
            }
            return best;
        }

        CapMark NewMark(string t, Point p)
        {
            var pr = prefs[t];
            var m = new CapMark
            {
                Kind = KindOf(t),
                X1 = p.X,
                Y1 = p.Y,
                X2 = p.X,
                Y2 = p.Y,
                Rgb = pr.Rgb,
                Size = SizeFor(t, pr.Level),
                Fill = pr.Fill,
                Style = pr.Style,
                Bold = pr.Bold
            };
            if (m.Kind == CapKind.Pen || m.Kind == CapKind.Marker) m.Points = new List<Point> { p };
            if (m.Kind == CapKind.Step) m.Number = stepNext;
            if (m.Kind == CapKind.Text)
            {
                // 누른 곳이 첫 줄 가운데 왼쪽이 되게
                double px, py;
                CapPaint.Pads(m, out px, out py);
                var box = CapPaint.TextBox(m);
                m.X1 = p.X - px;
                m.Y1 = p.Y - box.Height / 2;
            }
            return m;
        }

        /// 화면 점 하나가 그림 몇 픽셀인지의 반대(그림 1픽셀 = 화면 몇 점)
        double Scale
        {
            get { return zoom / dpi; }
        }

        /// 눌림 허용 거리(그림 픽셀)
        double Tol
        {
            get { return 6 / Scale; }
        }

        // ── 보기·확대 ──

        Int32Rect ViewRect()
        {
            if (tool == "crop" || !state.HasCrop) return new Int32Rect(0, 0, imgW, imgH);
            return CapPaint.CropIn(state, imgW, imgH);
        }

        void UpdateView()
        {
            var v = ViewRect();
            page.Width = v.Width;
            page.Height = v.Height;
            picture.Width = imgW;
            picture.Height = imgH;
            layer.Width = imgW;
            layer.Height = imgH;
            Canvas.SetLeft(picture, -v.X);
            Canvas.SetTop(picture, -v.Y);
            Canvas.SetLeft(layer, -v.X);
            Canvas.SetTop(layer, -v.Y);
            if (textBox != null && textMark != null)
            {
                Canvas.SetLeft(textBox, textMark.X1 - v.X);
                Canvas.SetTop(textBox, textMark.Y1 - v.Y);
            }
            UpdateFrame();
            ApplyZoom();
            UpdateSize();
            layer.InvalidateVisual();
        }

        /// 테두리 미리 보기(저장 그림과 같은 모양을 대강)
        void UpdateFrame()
        {
            string f = tool == "crop" ? "none" : state.Frame;
            if (f == "line")
            {
                back.Visibility = Visibility.Visible;
                back.Margin = new Thickness(-1);
                back.BorderBrush = Theme.Frozen(Theme.Hex(0xC9CDD4));
                back.BorderThickness = new Thickness(1);
                back.Effect = null;
            }
            else if (f == "shadow")
            {
                back.Visibility = Visibility.Visible;
                back.Margin = new Thickness(0);
                back.BorderThickness = new Thickness(0);
                back.Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 22, ShadowDepth = 5, Direction = 270, Opacity = 0.34 };
            }
            else
            {
                back.Visibility = Visibility.Collapsed;
                back.Effect = null;
            }
        }

        void ApplyZoom()
        {
            scaler.ScaleX = scaler.ScaleY = Scale;
            RenderOptions.SetBitmapScalingMode(picture, zoom >= 0.999 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
            zoomText.Text = Math.Round(zoom * 100).ToString(CultureInfo.InvariantCulture) + "%";
            layer.InvalidateVisual();
        }

        /// 지금 확대 비율과, 세로·가로로 넘겨 볼 것이 있는지(시험이 본다)
        internal double ZoomForTest
        {
            get { return zoom; }
        }

        internal bool CanScrollDownForTest
        {
            get { return scroll.ScrollableHeight > 1; }
        }

        internal bool CanScrollAcrossForTest
        {
            get { return scroll.ScrollableWidth > 1; }
        }

        double FitZoom()
        {
            var v = ViewRect();
            double aw = Math.Max(60, (scroll.ActualWidth > 0 ? scroll.ActualWidth : Width - 60) - StageMargin * 2 - 8);
            double ah = Math.Max(60, (scroll.ActualHeight > 0 ? scroll.ActualHeight : Height - 300) - StageMargin * 2 - 8);
            double all = Math.Min(aw / v.Width, ah / v.Height) * dpi;
            // 아주 긴 그림(스크롤 캡처): 한눈에 다 넣으면 글자를 읽을 수 없다. 가로를 맞추고 세로로 넘겨 본다(세로 스크롤 막대 자리는 비워 둔다).
            double wide = Math.Max(60, aw - SystemParameters.VerticalScrollBarWidth) / v.Width * dpi;
            double f = all < wide * 0.5 ? wide : all;
            return Math.Max(0.02, Math.Min(1, f));
        }

        void Fit()
        {
            zoom = FitZoom();
            fitMode = true;
            ApplyZoom();
        }

        /// 확대: anchor(창 안 화면 점) 아래의 그림 자리가 그대로 남게
        void SetZoom(double z, Point? anchor)
        {
            z = Math.Max(0.02, Math.Min(8, z));
            Point a = anchor ?? new Point(scroll.ViewportWidth / 2, scroll.ViewportHeight / 2);
            Point img;
            try { img = scroll.TranslatePoint(a, layer); }
            catch (InvalidOperationException) { img = new Point(imgW / 2.0, imgH / 2.0); }
            zoom = z;
            fitMode = false;
            ApplyZoom();
            scroll.UpdateLayout();
            try
            {
                Point now = layer.TranslatePoint(img, scroll);
                scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset + now.X - a.X);
                scroll.ScrollToVerticalOffset(scroll.VerticalOffset + now.Y - a.Y);
            }
            catch (InvalidOperationException) { }
        }

        void StepZoom(int dir, Point? anchor)
        {
            if (dir > 0)
            {
                foreach (double s in Zooms)
                {
                    if (s > zoom + 1e-3)
                    {
                        SetZoom(s, anchor);
                        return;
                    }
                }
                SetZoom(Zooms[Zooms.Length - 1], anchor);
                return;
            }
            for (int i = Zooms.Length - 1; i >= 0; i--)
            {
                if (Zooms[i] < zoom - 1e-3)
                {
                    SetZoom(Zooms[i], anchor);
                    return;
                }
            }
            SetZoom(Zooms[0], anchor);
        }

        void OnWheel(object sender, MouseWheelEventArgs e)
        {
            var mods = Keyboard.Modifiers;
            if ((mods & ModifierKeys.Control) != 0)
            {
                StepZoom(e.Delta > 0 ? 1 : -1, e.GetPosition(scroll));
                e.Handled = true;
            }
            else if ((mods & ModifierKeys.Shift) != 0)
            {
                scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - e.Delta);
                e.Handled = true;
            }
        }

        // ── 그리기 판 ──

        void PaintLayer(DrawingContext dc)
        {
            if (source == null) return;
            IList<CapMark> list = state.Marks;
            if (drawing != null)
            {
                var more = new List<CapMark>(state.Marks);
                more.Add(drawing);
                list = more;
            }
            CapPaint.DrawMarks(dc, list, imgW, imgH, textMark);
            double px = 1 / Scale;
            foreach (var m in list)
            {
                if (m.Kind == CapKind.Blur && (m == drawing || (m == selected && (drag == Drag.Move || drag == Drag.Handle)))) CapPaint.DrawPending(dc, m, px);
            }
            if (hover != null && hover != selected && tool != "crop") Outline(dc, hover.Bounds, px, false);
            if (selected != null && drawing == null && textMark == null && tool != "crop")
            {
                // 화살표·선은 두 끝의 손잡이만 보인다(둘레 네모는 그림을 가리기만 한다)
                if (!selected.TwoPoint) Outline(dc, selected.Bounds, px, true);
                foreach (var h in Handles(selected)) Knob(dc, h, px);
            }
            if (tool == "crop") PaintCrop(dc, px);
        }

        static readonly Brush KnobFill = Theme.Frozen(Colors.White);

        void Outline(DrawingContext dc, Rect r, double px, bool strong)
        {
            if (r.IsEmpty) return;
            r = new Rect(r.X - 3 * px, r.Y - 3 * px, r.Width + 6 * px, r.Height + 6 * px);
            var under = new Pen(Theme.Frozen(Color.FromArgb(0xCC, 255, 255, 255)), 3 * px);
            under.Freeze();
            var over = new Pen(strong ? H.DeepBrush : H.VividBrush, 1.5 * px) { DashStyle = strong ? DashStyles.Solid : new DashStyle(new double[] { 3, 2 }, 0) };
            over.Freeze();
            dc.DrawRectangle(null, under, r);
            dc.DrawRectangle(null, over, r);
        }

        void Knob(DrawingContext dc, Point p, double px)
        {
            var pen = new Pen(H.DeepBrush, 1.6 * px);
            pen.Freeze();
            dc.DrawEllipse(KnobFill, pen, p, 5 * px, 5 * px);
        }

        void PaintCrop(DrawingContext dc, double px)
        {
            var dim = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, imgW, imgH)), new RectangleGeometry(cropDraft));
            dim.Freeze();
            dc.DrawGeometry(Theme.Frozen(Color.FromArgb(0x99, 0x10, 0x12, 0x18)), null, dim);
            var white = new Pen(Brushes.White, 1.5 * px);
            white.Freeze();
            dc.DrawRectangle(null, white, cropDraft);
            if (drag == Drag.CropNew || drag == Drag.CropMove || drag == Drag.CropHandle)
            {
                // 끄는 동안 삼등분 선
                var thin = new Pen(Theme.Frozen(Color.FromArgb(0x88, 255, 255, 255)), px);
                thin.Freeze();
                for (int i = 1; i < 3; i++)
                {
                    double x = cropDraft.X + cropDraft.Width * i / 3, y = cropDraft.Y + cropDraft.Height * i / 3;
                    dc.DrawLine(thin, new Point(x, cropDraft.Top), new Point(x, cropDraft.Bottom));
                    dc.DrawLine(thin, new Point(cropDraft.Left, y), new Point(cropDraft.Right, y));
                }
            }
            foreach (var h in RectHandles(cropDraft)) Knob(dc, h, px);
            string label = (int)Math.Round(cropDraft.Width) + " × " + (int)Math.Round(cropDraft.Height);
            var ft = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Theme.Font, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), 12.5 * px, Brushes.White, 1.0);
            var pill = new Rect(cropDraft.X + 8 * px, cropDraft.Y + 8 * px, ft.Width + 16 * px, ft.Height + 6 * px);
            dc.DrawRoundedRectangle(Theme.Frozen(Color.FromArgb(0xCC, 0x22, 0x25, 0x2F)), null, pill, 8 * px, 8 * px);
            dc.DrawText(ft, new Point(pill.X + 8 * px, pill.Y + 3 * px));
        }

        // ── 손잡이 ──

        /// 네모류: 0 왼위 1 위 2 오위 3 오른 4 오아래 5 아래 6 왼아래 7 왼. 두 점: 0 시작 1 끝.
        internal static List<Point> Handles(CapMark m)
        {
            if (m.TwoPoint) return new List<Point> { new Point(m.X1, m.Y1), new Point(m.X2, m.Y2) };
            if (!m.Boxed) return new List<Point>();
            return RectHandles(m.Area);
        }

        internal static List<Point> RectHandles(Rect r)
        {
            double cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
            return new List<Point>
            {
                r.TopLeft, new Point(cx, r.Top), r.TopRight, new Point(r.Right, cy),
                r.BottomRight, new Point(cx, r.Bottom), r.BottomLeft, new Point(r.Left, cy)
            };
        }

        int HandleAt(List<Point> handles, Point p)
        {
            double t = 8 / Scale;
            for (int i = handles.Count - 1; i >= 0; i--)
            {
                if (Math.Abs(p.X - handles[i].X) <= t && Math.Abs(p.Y - handles[i].Y) <= t) return i;
            }
            return -1;
        }

        /// 손잡이 h를 p로 옮긴 네모(뒤집혀도 바르게)
        internal static Rect ResizeRect(Rect r, int h, Point p)
        {
            double l = r.Left, t = r.Top, rr = r.Right, b = r.Bottom;
            if (h == 0 || h == 6 || h == 7) l = p.X;
            if (h == 2 || h == 3 || h == 4) rr = p.X;
            if (h == 0 || h == 1 || h == 2) t = p.Y;
            if (h == 4 || h == 5 || h == 6) b = p.Y;
            return new Rect(new Point(l, t), new Point(rr, b));
        }

        static Cursor CursorFor(int h)
        {
            if (h == 0 || h == 4) return Cursors.SizeNWSE;
            if (h == 2 || h == 6) return Cursors.SizeNESW;
            if (h == 1 || h == 5) return Cursors.SizeNS;
            return Cursors.SizeWE;
        }

        /// 15도씩 끊은 방향
        internal static Point SnapAngle(Point a, Point p, double step)
        {
            Vector v = p - a;
            double len = v.Length;
            if (len < 1e-6) return p;
            double ang = Math.Atan2(v.Y, v.X);
            double s = step * Math.PI / 180;
            ang = Math.Round(ang / s) * s;
            return new Point(a.X + Math.Cos(ang) * len, a.Y + Math.Sin(ang) * len);
        }

        /// 정사각형·정원으로(Shift)
        static Point Square(Point a, Point p)
        {
            double dx = p.X - a.X, dy = p.Y - a.Y, s = Math.Max(Math.Abs(dx), Math.Abs(dy));
            return new Point(a.X + (dx < 0 ? -s : s), a.Y + (dy < 0 ? -s : s));
        }

        CapMark MarkAt(Point p)
        {
            double t = Tol;
            // 위에 그린 표시를 먼저. 넓게 덮는 가리기·강조는 맨 나중에.
            for (int i = state.Marks.Count - 1; i >= 0; i--)
            {
                var m = state.Marks[i];
                if (m.Kind == CapKind.Blur || m.Kind == CapKind.Spot) continue;
                if (m.Hit(p, t)) return m;
            }
            for (int i = state.Marks.Count - 1; i >= 0; i--)
            {
                var m = state.Marks[i];
                if ((m.Kind == CapKind.Blur || m.Kind == CapKind.Spot) && m.Hit(p, t)) return m;
            }
            return null;
        }

        static bool Under<T>(object src, DependencyObject stop) where T : DependencyObject
        {
            var d = src as DependencyObject;
            while (d != null && d != stop)
            {
                if (d is T) return true;
                d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return false;
        }

        void Select(CapMark m)
        {
            if (selected == m) return;
            selected = m;
            RebuildOptions();
            layer.InvalidateVisual();
        }

        // ── 마우스 ──

        void StageDown(object sender, MouseButtonEventArgs e)
        {
            if (source == null || drag != Drag.None) return;
            if (Under<ScrollBar>(e.OriginalSource, scroll) || Under<TextBox>(e.OriginalSource, scroll)) return;
            if (textBox != null)
            {
                // 글자 밖을 누르면 글자 넣기를 마친다(새 표시는 만들지 않는다)
                EndText(true);
                e.Handled = true;
                return;
            }
            scroll.Focus();
            Point p = e.GetPosition(layer);
            if (spaceDown)
            {
                BeginPan(e.GetPosition(scroll));
                e.Handled = true;
                return;
            }
            if (e.ClickCount == 2)
            {
                DoubleClick(p);
                e.Handled = true;
                return;
            }
            PressAt(p, (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
            if (drag != Drag.None) scroll.CaptureMouse();
            layer.InvalidateVisual();
            e.Handled = true;
        }

        /// 그림 위 p(그림 픽셀)를 눌렀다. shift: 반듯하게. 자동 시험도 이 길로 누른다.
        internal void PressAt(Point p, bool shift)
        {
            if (source == null || drag != Drag.None) return;
            dragStart = p;
            dragMoved = false;
            dragAdded = false;
            straight = shift;
            if (tool == "crop") CropDown(p);
            else
            {
                int h = selected != null ? HandleAt(Handles(selected), p) : -1;
                if (h >= 0)
                {
                    drag = Drag.Handle;
                    handle = h;
                    StartEdit(selected);
                }
                else if (tool == "select")
                {
                    var m = MarkAt(p);
                    Select(m);
                    if (m != null)
                    {
                        drag = Drag.Move;
                        StartEdit(m);
                    }
                }
                else if (tool == "text")
                {
                    var m = MarkAt(p);
                    if (m != null && m.Kind == CapKind.Text) BeginText(m, false);
                    else BeginText(NewMark("text", p), true);
                    return;
                }
                else if (selected != null && selected.Hit(p, Tol))
                {
                    drag = Drag.Move;
                    StartEdit(selected);
                }
                else if (tool == "step")
                {
                    var m = NewMark("step", p);
                    dragBefore = state.Copy();
                    state.Marks.Add(m);
                    stepNext = m.Number + 1;
                    dragAdded = true;
                    selected = m;
                    dragOrig = m.Copy();
                    drag = Drag.Move;
                    RebuildOptions();
                }
                else
                {
                    selected = null;
                    drawing = NewMark(tool, p);
                    drag = Drag.Draw;
                }
            }
        }

        /// 있는 표시를 옮기거나 크기를 바꾸기 시작
        void StartEdit(CapMark m)
        {
            dragBefore = state.Copy();
            dragOrig = m.Copy();
            if (m.Kind == CapKind.Blur) RefreshShown(m);
        }

        void StageMove(object sender, MouseEventArgs e)
        {
            if (source == null) return;
            if (drag == Drag.Pan)
            {
                var q = e.GetPosition(scroll);
                scroll.ScrollToHorizontalOffset(panH - (q.X - panStart.X));
                scroll.ScrollToVerticalOffset(panV - (q.Y - panStart.Y));
                return;
            }
            Point p = e.GetPosition(layer);
            if (drag == Drag.None)
            {
                Hover(p, e.OriginalSource);
                return;
            }
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                EndDrag(p);
                return;
            }
            DragTo(p, (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
        }

        /// 누른 채 p(그림 픽셀)까지 끌었다
        internal void DragTo(Point p, bool shift)
        {
            if (drag == Drag.None || drag == Drag.Pan) return;
            if (!dragMoved && (p - dragStart).Length * Scale < 2) return;
            dragMoved = true;
            switch (drag)
            {
                case Drag.Draw:
                    Drawing(p, shift);
                    break;
                case Drag.Move:
                    Restore(selected, dragOrig);
                    selected.Offset(p.X - dragStart.X, p.Y - dragStart.Y);
                    break;
                case Drag.Handle:
                    Restore(selected, dragOrig);
                    if (selected.TwoPoint)
                    {
                        Point fixedEnd = handle == 0 ? new Point(dragOrig.X2, dragOrig.Y2) : new Point(dragOrig.X1, dragOrig.Y1);
                        Point q = shift ? SnapAngle(fixedEnd, p, 15) : p;
                        if (handle == 0)
                        {
                            selected.X1 = q.X;
                            selected.Y1 = q.Y;
                        }
                        else
                        {
                            selected.X2 = q.X;
                            selected.Y2 = q.Y;
                        }
                    }
                    else
                    {
                        Rect r = ResizeRect(dragOrig.Area, handle, p);
                        selected.X1 = r.Left;
                        selected.Y1 = r.Top;
                        selected.X2 = r.Right;
                        selected.Y2 = r.Bottom;
                    }
                    break;
                case Drag.CropNew:
                    {
                        Point a = ClampIn(dragStart), b = ClampIn(shift ? Square(dragStart, p) : p);
                        cropDraft = new Rect(a, b);
                        UpdateCropReadout();
                        break;
                    }
                case Drag.CropMove:
                    {
                        double x = Math.Max(0, Math.Min(imgW - cropOrig.Width, cropOrig.X + p.X - dragStart.X));
                        double y = Math.Max(0, Math.Min(imgH - cropOrig.Height, cropOrig.Y + p.Y - dragStart.Y));
                        cropDraft = new Rect(x, y, cropOrig.Width, cropOrig.Height);
                        break;
                    }
                case Drag.CropHandle:
                    cropDraft = ResizeRect(cropOrig, handle, ClampIn(p));
                    UpdateCropReadout();
                    break;
            }
            layer.InvalidateVisual();
        }

        static void Restore(CapMark m, CapMark from)
        {
            m.X1 = from.X1;
            m.Y1 = from.Y1;
            m.X2 = from.X2;
            m.Y2 = from.Y2;
            if (from.Points != null) m.Points = new List<Point>(from.Points);
        }

        Point ClampIn(Point p)
        {
            return new Point(Math.Max(0, Math.Min(imgW, p.X)), Math.Max(0, Math.Min(imgH, p.Y)));
        }

        /// 그리는 중인 표시의 끝을 p로. 그림 밖으로는 나가지 않는다(밖에 놓인 손잡이는 다시 잡을 수 없다).
        void Drawing(Point p, bool shift)
        {
            var m = drawing;
            if (m.Kind == CapKind.Pen || m.Kind == CapKind.Marker)
            {
                if (straight)
                {
                    Point a = m.Points[0];
                    m.Points = new List<Point> { a, ClampIn(shift ? SnapAngle(a, p, 45) : p) };
                    return;
                }
                p = ClampIn(p);
                Point last = m.Points[m.Points.Count - 1];
                if ((p - last).Length * Scale >= 1.5) m.Points.Add(p);
                return;
            }
            var start = new Point(m.X1, m.Y1);
            if (shift) p = m.TwoPoint ? SnapAngle(start, p, 15) : Square(start, p);
            p = ClampIn(p);
            m.X2 = p.X;
            m.Y2 = p.Y;
        }

        void StageUp(object sender, MouseButtonEventArgs e)
        {
            if (drag == Drag.None || drag == Drag.Pan) return;
            EndDrag(e.GetPosition(layer));
            e.Handled = true;
        }

        /// p(그림 픽셀)에서 마우스를 뗐다
        internal void ReleaseAt(Point p)
        {
            if (drag == Drag.None || drag == Drag.Pan) return;
            EndDrag(p);
        }

        void EndDrag(Point p)
        {
            var d = drag;
            drag = Drag.None;
            if (scroll.IsMouseCaptured) scroll.ReleaseMouseCapture();
            switch (d)
            {
                case Drag.Pan:
                    Hover(p, null);
                    return;
                case Drag.Draw:
                    {
                        var m = drawing;
                        drawing = null;
                        if (m == null) break;
                        if (BigEnough(m))
                        {
                            var before = state.Copy();
                            m.Normalize();
                            state.Marks.Add(m);
                            Commit(before);
                            selected = m;
                            if (m.Kind == CapKind.Blur) RefreshShown(null);
                        }
                        else if (!dragMoved)
                        {
                            // 그리는 도구로 그냥 누르면 그 자리의 표시를 고른다(바로 고칠 수 있게)
                            selected = MarkAt(p);
                        }
                        RebuildOptions();
                        break;
                    }
                case Drag.Move:
                case Drag.Handle:
                    {
                        if (selected != null) selected.Normalize();
                        if ((dragMoved || dragAdded) && dragBefore != null) Commit(dragBefore);
                        if (selected != null && selected.Kind == CapKind.Blur) RefreshShown(null);
                        break;
                    }
                case Drag.CropNew:
                case Drag.CropMove:
                case Drag.CropHandle:
                    {
                        if (d == Drag.CropNew && !dragMoved) cropDraft = cropOrig;
                        cropDraft = RoundRect(cropDraft);
                        if (cropDraft.Width < 1 || cropDraft.Height < 1) cropDraft = cropOrig;
                        UpdateCropReadout();
                        break;
                    }
            }
            dragBefore = null;
            dragOrig = null;
            layer.InvalidateVisual();
            UpdateButtons();
            UpdateSize();
        }

        /// 그리다 만 것처럼 작은 것은 버린다(화면 점 기준)
        bool BigEnough(CapMark m)
        {
            double k = Scale;
            if (m.Kind == CapKind.Pen || m.Kind == CapKind.Marker) return m.Points != null && m.Points.Count > 0;
            if (m.TwoPoint) return m.Length * k >= 6;
            Rect r = m.Area;
            return r.Width * k >= 4 && r.Height * k >= 4;
        }

        static Rect RoundRect(Rect r)
        {
            double l = Math.Round(r.Left), t = Math.Round(r.Top), rr = Math.Round(r.Right), b = Math.Round(r.Bottom);
            return new Rect(l, t, Math.Max(0, rr - l), Math.Max(0, b - t));
        }

        /// 끌던 것을 없던 일로(Esc·창 바뀜)
        void CancelDrag()
        {
            var d = drag;
            drag = Drag.None;
            if (scroll.IsMouseCaptured) scroll.ReleaseMouseCapture();
            if ((d == Drag.Move || d == Drag.Handle) && dragBefore != null)
            {
                state = dragBefore;
                selected = null;
                RefreshShown(null);
            }
            if (d == Drag.CropNew || d == Drag.CropMove || d == Drag.CropHandle) cropDraft = cropOrig;
            drawing = null;
            dragBefore = null;
            dragOrig = null;
            layer.InvalidateVisual();
            RebuildOptions();
        }

        void Hover(Point p, object src)
        {
            if (src != null && Under<ScrollBar>(src, scroll))
            {
                scroll.Cursor = null;
                return;
            }
            Cursor c = Cursors.Cross;
            CapMark over = null;
            if (spaceDown) c = Cursors.SizeAll;
            else if (tool == "crop")
            {
                int h = HandleAt(RectHandles(cropDraft), p);
                c = h >= 0 ? CursorFor(h) : cropDraft.Contains(p) && !CropIsFull() ? Cursors.SizeAll : Cursors.Cross;
            }
            else
            {
                int h = selected != null ? HandleAt(Handles(selected), p) : -1;
                if (h >= 0) c = selected.TwoPoint ? Cursors.SizeAll : CursorFor(h);
                else if (selected != null && selected.Hit(p, Tol) && tool != "text") c = Cursors.SizeAll;
                else if (tool == "select")
                {
                    over = MarkAt(p);
                    c = over != null ? Cursors.SizeAll : Cursors.Arrow;
                }
                else if (tool == "text")
                {
                    var m = MarkAt(p);
                    if (m != null && m.Kind == CapKind.Text) over = m;
                    c = Cursors.IBeam;
                }
            }
            scroll.Cursor = c;
            if (over != hover)
            {
                hover = over;
                layer.InvalidateVisual();
            }
        }

        void BeginPan(Point inScroll)
        {
            drag = Drag.Pan;
            panStart = inScroll;
            panH = scroll.HorizontalOffset;
            panV = scroll.VerticalOffset;
            scroll.CaptureMouse();
            scroll.Cursor = Cursors.SizeAll;
        }

        void DoubleClick(Point p)
        {
            if (tool == "crop")
            {
                ApplyCrop();
                return;
            }
            var m = MarkAt(p);
            if (m != null && m.Kind == CapKind.Text) BeginText(m, false);
        }

        // ── 자르기 ──

        bool CropIsFull()
        {
            return cropDraft.X <= 0.5 && cropDraft.Y <= 0.5 && cropDraft.Width >= imgW - 0.5 && cropDraft.Height >= imgH - 0.5;
        }

        void CropDown(Point p)
        {
            cropOrig = cropDraft;
            int h = HandleAt(RectHandles(cropDraft), p);
            if (h >= 0)
            {
                drag = Drag.CropHandle;
                handle = h;
            }
            else if (!CropIsFull() && cropDraft.Contains(p)) drag = Drag.CropMove;
            else drag = Drag.CropNew;
        }

        void ApplyCrop()
        {
            if (tool != "crop") return;
            Rect r = RoundRect(Rect.Intersect(cropDraft, new Rect(0, 0, imgW, imgH)));
            var before = state.Copy();
            if (r.IsEmpty || r.Width < 1 || r.Height < 1 || (r.X == 0 && r.Y == 0 && r.Width == imgW && r.Height == imgH)) state.Crop = new Int32Rect();
            else state.Crop = new Int32Rect((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height);
            bool changed = before.Crop != state.Crop;
            if (changed) Commit(before);
            SetTool(toolBeforeCrop == "crop" ? "select" : toolBeforeCrop);
            fitMode = true;
            Fit();
            if (changed) SetStatus(state.HasCrop ? "잘랐어요 · " + state.Crop.Width + " × " + state.Crop.Height : "자르기를 없앴어요.", false);
        }

        void CancelCrop()
        {
            SetTool(toolBeforeCrop == "crop" ? "select" : toolBeforeCrop);
        }

        /// 내용에 맞추기: 둘레의 한 가지 바탕색을 걷어 낸다
        void TrimCrop()
        {
            try
            {
                Rect r = RoundRect(Rect.Intersect(cropDraft, new Rect(0, 0, imgW, imgH)));
                if (r.IsEmpty || r.Width < 3 || r.Height < 3) return;
                BitmapSource shownNow = picture.Source as BitmapSource ?? source;
                var part = new CroppedBitmap(shownNow, new Int32Rect((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height));
                var t = CaptureDesk.TrimPixels(Bgra.From(part), 6);
                cropDraft = new Rect(r.X + t.X, r.Y + t.Y, t.Width, t.Height);
                UpdateCropReadout();
                layer.InvalidateVisual();
            }
            catch (Exception ex)
            {
                Log.Write("캡처 내용에 맞추기 실패: " + ex.GetType().Name);
            }
        }

        TextBlock cropReadout;

        void UpdateCropReadout()
        {
            if (cropReadout != null) cropReadout.Text = (int)Math.Round(cropDraft.Width) + " × " + (int)Math.Round(cropDraft.Height);
            UpdateSize();
        }

        // ── 글자 넣기 ──

        void BeginText(CapMark m, bool isNew)
        {
            EndText(true);
            textMark = m;
            textNew = isNew;
            selected = isNew ? null : m;
            double px, py;
            CapPaint.Pads(m, out px, out py);
            Color c = CapPaint.ColorOf(m.Rgb);
            bool box = m.Style == "box";
            bool light = CapPaint.IsLight(m.Rgb);
            var tb = new TextBox
            {
                Text = m.Text ?? "",
                AcceptsReturn = true,
                AcceptsTab = false,
                TextWrapping = TextWrapping.NoWrap,
                FontFamily = Theme.Font,
                FontSize = Math.Max(4, m.Size),
                FontWeight = m.Bold ? FontWeights.Bold : FontWeights.Normal,
                Foreground = box ? (light ? Theme.Frozen(Theme.Hex(0x22252F)) : Brushes.White) : CapPaint.BrushOf(c),
                Background = box ? CapPaint.BrushOf(c) : Theme.Frozen(Color.FromArgb(0xC8, 255, 255, 255)),
                BorderBrush = H.DeepBrush,
                BorderThickness = new Thickness(Math.Max(1, 1.5 / Scale)),
                Padding = new Thickness(Math.Max(0, px - 2), Math.Max(0, py - 1), Math.Max(0, px - 2), Math.Max(0, py - 1)),
                MinWidth = Math.Max(m.Size * 2, 24 / Scale),
                CaretBrush = box ? (light ? Theme.Frozen(Theme.Hex(0x22252F)) : Brushes.White) : CapPaint.BrushOf(c)
            };
            var v = ViewRect();
            Canvas.SetLeft(tb, m.X1 - v.X);
            Canvas.SetTop(tb, m.Y1 - v.Y);
            tb.PreviewKeyDown += TextKey;
            tb.LostKeyboardFocus += delegate
            {
                if (textBox == tb) EndText(true);
            };
            textBox = tb;
            page.Children.Add(tb);
            tb.Loaded += delegate
            {
                tb.Focus();
                Keyboard.Focus(tb);
                if (!isNew) tb.SelectAll();
                else tb.CaretIndex = tb.Text.Length;
            };
            RebuildOptions();
            layer.InvalidateVisual();
        }

        void TextKey(object sender, KeyEventArgs e)
        {
            Key k = e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
            if (k == Key.Escape)
            {
                e.Handled = true;
                EndText(false);
                scroll.Focus();
                return;
            }
            if (k == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
            {
                e.Handled = true;
                // 한글 입력 중이면 마지막 글자가 들어간 뒤에 마친다
                var tb = textBox;
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (textBox == tb) EndText(true);
                    scroll.Focus();
                }), DispatcherPriority.Background);
            }
        }

        /// keep: 쓴 글을 남길지(Esc는 버림)
        void EndText(bool keep)
        {
            if (textBox == null) return;
            var tb = textBox;
            var m = textMark;
            textBox = null;
            textMark = null;
            page.Children.Remove(tb);
            string s = (tb.Text ?? "").Replace("\r\n", "\n").TrimEnd();
            if (keep && m != null)
            {
                if (textNew)
                {
                    if (s.Trim().Length > 0)
                    {
                        var before = state.Copy();
                        m.Text = s;
                        state.Marks.Add(m);
                        Commit(before);
                        selected = m;
                    }
                }
                else if (s.Trim().Length == 0)
                {
                    var before = state.Copy();
                    state.Marks.Remove(m);
                    Commit(before);
                    selected = null;
                }
                else if (s != m.Text)
                {
                    var before = state.Copy();
                    m.Text = s;
                    Commit(before);
                    selected = m;
                }
            }
            RebuildOptions();
            layer.InvalidateVisual();
            UpdateButtons();
        }

        // ── 되돌리기 ──

        void Commit(CapState before)
        {
            undo.Add(before);
            if (undo.Count > 100) undo.RemoveAt(0);
            redo.Clear();
            changes++;
            nudgeMark = null;
            UpdateButtons();
            UpdateSize();
        }

        void Undo()
        {
            EndText(true);
            if (drag != Drag.None || undo.Count == 0) return;
            redo.Add(state);
            state = undo[undo.Count - 1];
            undo.RemoveAt(undo.Count - 1);
            changes++;
            AfterSwap();
        }

        void Redo()
        {
            EndText(true);
            if (drag != Drag.None || redo.Count == 0) return;
            undo.Add(state);
            state = redo[redo.Count - 1];
            redo.RemoveAt(redo.Count - 1);
            changes++;
            AfterSwap();
        }

        void AfterSwap()
        {
            selected = hover = null;
            nudgeMark = null;
            stepNext = CapPaint.NextNumber(state.Marks);
            if (tool == "crop") cropDraft = state.HasCrop ? new Rect(state.Crop.X, state.Crop.Y, state.Crop.Width, state.Crop.Height) : new Rect(0, 0, imgW, imgH);
            RefreshShown(null);
            UpdateView();
            if (fitMode) Fit();
            UpdateButtons();
            RebuildOptions();
        }

        void ResetAll()
        {
            EndText(true);
            if (drag != Drag.None || state.IsPlain) return;
            var before = state.Copy();
            state = new CapState();
            Commit(before);
            if (tool == "crop") tool = toolBeforeCrop == "crop" ? "select" : toolBeforeCrop;
            SyncTabs();
            AfterSwap();
            SetStatus("찍은 그대로 돌렸어요 · Ctrl+Z를 누르면 다시 돌아와요.", false);
        }

        void UpdateButtons()
        {
            if (undoBtn == null) return;
            undoBtn.IsEnabled = undo.Count > 0;
            redoBtn.IsEnabled = redo.Count > 0;
            resetBtn.IsEnabled = !state.IsPlain;
        }

        void DeleteSelected()
        {
            if (selected == null) return;
            var before = state.Copy();
            bool blur = selected.Kind == CapKind.Blur;
            state.Marks.Remove(selected);
            selected = null;
            hover = null;
            Commit(before);
            stepNext = CapPaint.NextNumber(state.Marks);
            if (blur) RefreshShown(null);
            RebuildOptions();
            layer.InvalidateVisual();
        }

        void Nudge(double dx, double dy)
        {
            if (selected == null) return;
            var mark = selected;
            bool merge = nudgeMark == mark && (DateTime.Now - nudgeAt).TotalMilliseconds < 1200 && undo.Count > 0;
            var before = state.Copy();
            mark.Offset(dx, dy);
            if (merge)
            {
                redo.Clear();
                changes++;
            }
            else Commit(before);
            nudgeMark = mark;
            nudgeAt = DateTime.Now;
            if (mark.Kind == CapKind.Blur) RefreshShown(null);
            layer.InvalidateVisual();
        }

        /// 화면에 보일 그림을 가리기까지 해서 다시 만든다. skip은 끄는 중이라 아직 적용하지 않을 가리기.
        void RefreshShown(CapMark skip)
        {
            bool any = state.Marks.Any(m => m.Kind == CapKind.Blur && m != skip);
            try
            {
                picture.Source = any ? CapPaint.Redact(source, state.Marks, Pixels(), skip) : source;
            }
            catch (Exception ex)
            {
                Log.Write("캡처 가리기 그리기 실패: " + ex.GetType().Name);
                picture.Source = source;
            }
        }

        Bgra Pixels()
        {
            if (pixels == null) pixels = Bgra.From(source);
            return pixels;
        }

        // ── 도구 설정 줄 ──

        void RebuildOptions()
        {
            if (optionBar == null) return;
            building = true;
            optionBar.Children.Clear();
            cropReadout = null;
            try
            {
                if (tool == "crop")
                {
                    CropOptions();
                    return;
                }
                string t = selected != null ? ToolOf(selected.Kind) : textMark != null ? "text" : tool;
                if (t == "select")
                {
                    Hint("표시를 눌러 고르고 끌어서 옮겨요. 손잡이로 크기를 바꾸고, Delete로 지우고, 화살표로 1픽셀씩(Shift는 10) 옮겨요.");
                    return;
                }
                CapMark target = selected ?? textMark;
                var pr = prefs[t];
                uint rgb = target != null ? target.Rgb : pr.Rgb;
                if (target != null)
                {
                    var tag = Theme.Tag(Label(t), H);
                    tag.Margin = new Thickness(0, 0, 10, 0);
                    optionBar.Children.Add(tag);
                }
                bool colors = t != "spot" && !(t == "blur" && (target != null ? target.Style : pr.Style) != "fill");
                if (colors) AddColors(rgb, delegate (uint c) { Change(t, delegate (CapMark m) { m.Rgb = c; }, delegate (Prefs p) { p.Rgb = c; }); });
                if (t == "rect" || t == "oval" || t == "arrow" || t == "line" || t == "pen" || t == "marker")
                {
                    int lv = target != null ? LevelOf(target) : pr.Level;
                    AddLevels("굵기", lv, false, delegate (int v) { Change(t, delegate (CapMark m) { m.Size = SizeFor(t, v); }, delegate (Prefs p) { p.Level = v; }); });
                }
                if (t == "rect" || t == "oval")
                {
                    int fill = target != null ? target.Fill : pr.Fill;
                    AddChoice("속", new[] { "비움", "옅게", "꽉" }, fill, delegate (int v) { Change(t, delegate (CapMark m) { m.Fill = v; }, delegate (Prefs p) { p.Fill = v; }); });
                }
                if (t == "text")
                {
                    int lv = target != null ? LevelOf(target) : pr.Level;
                    AddLevels("크기", lv, true, delegate (int v) { Change(t, delegate (CapMark m) { m.Size = SizeFor(t, v); }, delegate (Prefs p) { p.Level = v; }); });
                    string style = target != null ? target.Style : pr.Style;
                    AddChoice("모양", new[] { "테두리 글자", "색 상자" }, style == "box" ? 1 : 0, delegate (int v) { string sv = v == 1 ? "box" : "plain"; Change(t, delegate (CapMark m) { m.Style = sv; }, delegate (Prefs p) { p.Style = sv; }); });
                    bool bold = target != null ? target.Bold : pr.Bold;
                    AddChoice("", new[] { "굵게", "보통" }, bold ? 0 : 1, delegate (int v) { bool bv = v == 0; Change(t, delegate (CapMark m) { m.Bold = bv; }, delegate (Prefs p) { p.Bold = bv; }); });
                    if (textMark == null) Hint("그림을 누르고 쓰세요. Enter로 마치고, Shift+Enter로 줄을 바꿔요.");
                }
                if (t == "step")
                {
                    int lv = target != null ? LevelOf(target) : pr.Level;
                    AddLevels("크기", lv, false, delegate (int v) { Change(t, delegate (CapMark m) { m.Size = SizeFor(t, v); }, delegate (Prefs p) { p.Level = v; }); });
                    var next = Theme.Text("다음 번호 " + stepNext, 13, FontWeights.Bold, Theme.Ink2);
                    next.VerticalAlignment = VerticalAlignment.Center;
                    next.Margin = new Thickness(6, 0, 6, 0);
                    optionBar.Children.Add(next);
                    // 고른 번호가 있으면 뒤에 [지우기]가 테두리 단추로 온다. 그때 이 단추는 조용하게.
                    optionBar.Children.Add(OptionButton("1부터 다시", selected != null ? "Quiet" : "Line", delegate
                    {
                        stepNext = 1;
                        RebuildOptions();
                    }));
                }
                if (t == "blur")
                {
                    string style = target != null ? target.Style : pr.Style;
                    int i = style == "blur" ? 1 : style == "fill" ? 2 : 0;
                    AddChoice("방식", new[] { "모자이크", "흐림", "칠하기" }, i, delegate (int v)
                    {
                        string sv = v == 1 ? "blur" : v == 2 ? "fill" : "mosaic";
                        Change(t, delegate (CapMark m) { m.Style = sv; }, delegate (Prefs p) { p.Style = sv; });
                        RebuildOptions();
                    });
                    var find = OptionButton("개인정보 찾기", selected != null ? "Quiet" : "Line", FindPrivate);
                    find.ToolTip = "전화번호·주민등록번호·이메일·이름·얼굴을 이 PC 안에서 찾아 가려요. 찾은 곳은 하나씩 고르고 옮기고 지울 수 있어요.";
                    optionBar.Children.Add(find);
                    Hint("이름·전화번호처럼 꼭 숨길 것은 '칠하기'가 가장 안전해요.");
                }
                if (t == "spot")
                {
                    string style = target != null ? target.Style : pr.Style;
                    AddChoice("모양", new[] { "네모", "동그라미" }, style == "oval" ? 1 : 0, delegate (int v) { string sv = v == 1 ? "oval" : "rect"; Change(t, delegate (CapMark m) { m.Style = sv; }, delegate (Prefs p) { p.Style = sv; }); });
                    Hint("고른 곳만 밝게 두고 나머지를 어둡게 해요. 여러 곳을 고를 수 있어요.");
                }
                if (t == "pen" || t == "marker") Hint("Shift를 누른 채 끌면 곧은 줄이에요.");
                if ((t == "rect" || t == "oval") && target == null) Hint("Shift를 누르면 정사각형·원이에요.");
                if ((t == "arrow" || t == "line") && target == null) Hint("Shift를 누르면 15도씩 꺾여요.");
                if (selected != null)
                {
                    var del = OptionButton("지우기", "Line", DeleteSelected);
                    del.ToolTip = "고른 표시 지우기 (Delete)";
                    optionBar.Children.Add(del);
                }
            }
            finally
            {
                building = false;
            }
        }

        static string Label(string t)
        {
            foreach (var x in Tools)
            {
                if (x[0] == t) return x[1];
            }
            return t;
        }

        /// 설정을 바꾼다: 고른(또는 쓰는 중인) 표시가 있으면 그것을 고치고(되돌리기 됨), 다음에 그릴 값도 바꾼다.
        void Change(string t, Action<CapMark> edit, Action<Prefs> keep)
        {
            if (building) return;
            keep(prefs[t]);
            var s = AppSettings.Current;
            if (t != "marker" && t != "blur" && t != "spot")
            {
                s.CaptureInk = prefs[t].Rgb;
                if (t != "text" && t != "step") s.CaptureStroke = prefs[t].Level + 1;
                s.SaveQuietly();
            }
            if (textMark != null && textBox != null)
            {
                edit(textMark);
                // 쓰는 중인 글 상자도 같은 모양으로
                var m = textMark;
                textBox.FontSize = Math.Max(4, m.Size);
                textBox.FontWeight = m.Bold ? FontWeights.Bold : FontWeights.Normal;
                Color c = CapPaint.ColorOf(m.Rgb);
                bool light = CapPaint.IsLight(m.Rgb);
                textBox.Foreground = m.Style == "box" ? (light ? Theme.Frozen(Theme.Hex(0x22252F)) : Brushes.White) : CapPaint.BrushOf(c);
                textBox.Background = m.Style == "box" ? CapPaint.BrushOf(c) : Theme.Frozen(Color.FromArgb(0xC8, 255, 255, 255));
                textBox.Focus();
                return;
            }
            if (selected != null)
            {
                var before = state.Copy();
                edit(selected);
                Commit(before);
                if (selected.Kind == CapKind.Blur) RefreshShown(null);
                layer.InvalidateVisual();
            }
        }

        void AddColors(uint current, Action<uint> pick)
        {
            var row = OptionGroup("");
            string group = "ink" + GetHashCode();
            bool known = false;
            foreach (uint c in Palette)
            {
                uint color = c;
                var r = new RadioButton
                {
                    Style = Theme.GetStyle("Swatch"),
                    GroupName = group,
                    Background = Theme.Frozen(Theme.Hex(color)),
                    IsChecked = color == current,
                    ToolTip = ColorName(color)
                };
                if (color == current) known = true;
                r.Checked += delegate
                {
                    if (!building) pick(color);
                };
                row.Children.Add(r);
            }
            // 다른 색: 윈도우 색 고르기 창
            var more = new RadioButton
            {
                Style = Theme.GetStyle("Swatch"),
                GroupName = group,
                Background = known ? (Brush)RainbowBrush() : Theme.Frozen(Theme.Hex(current)),
                IsChecked = !known,
                ToolTip = "다른 색 고르기"
            };
            more.Click += delegate
            {
                uint picked;
                if (PickColor(current, out picked)) pick(picked);
                RebuildOptions();
            };
            row.Children.Add(more);
            optionBar.Children.Add(row);
        }

        static Brush rainbow;

        static Brush RainbowBrush()
        {
            if (rainbow != null) return rainbow;
            var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            b.GradientStops.Add(new GradientStop(Theme.Hex(0xF03E3E), 0));
            b.GradientStops.Add(new GradientStop(Theme.Hex(0xFAB005), 0.33));
            b.GradientStops.Add(new GradientStop(Theme.Hex(0x40C057), 0.66));
            b.GradientStops.Add(new GradientStop(Theme.Hex(0x7950F2), 1));
            b.Freeze();
            rainbow = b;
            return b;
        }

        static string ColorName(uint c)
        {
            switch (c)
            {
                case 0xF03E3E: return "빨강";
                case 0xFD7E14: return "주황";
                case 0xFAB005: return "노랑";
                case 0x40C057: return "초록";
                case 0x228BE6: return "파랑";
                case 0x7950F2: return "보라";
                case 0x212529: return "검정";
                case 0xFFFFFF: return "흰색";
                default: return "#" + c.ToString("X6", CultureInfo.InvariantCulture);
            }
        }

        bool PickColor(uint current, out uint picked)
        {
            picked = current;
            try
            {
                using (var d = new System.Windows.Forms.ColorDialog { FullOpen = true, AnyColor = true, Color = System.Drawing.Color.FromArgb((int)((current >> 16) & 255), (int)((current >> 8) & 255), (int)(current & 255)) })
                {
                    if (d.ShowDialog(new Win32Owner(new WindowInteropHelper(this).Handle)) != System.Windows.Forms.DialogResult.OK) return false;
                    picked = ((uint)d.Color.R << 16) | ((uint)d.Color.G << 8) | d.Color.B;
                    return true;
                }
            }
            catch (Exception ex)
            {
                Log.Write("캡처 색 고르기 실패: " + ex.GetType().Name);
                return false;
            }
        }

        sealed class Win32Owner : System.Windows.Forms.IWin32Window
        {
            readonly IntPtr handle;

            public Win32Owner(IntPtr h)
            {
                handle = h;
            }

            public IntPtr Handle
            {
                get { return handle; }
            }
        }

        /// 굵기·크기 다섯 단계(점이나 '가'가 점점 커진다)
        void AddLevels(string name, int current, bool letters, Action<int> pick)
        {
            var row = OptionGroup(name);
            string group = "lv" + name + GetHashCode();
            for (int i = 0; i < 5; i++)
            {
                int level = i;
                FrameworkElement face;
                if (letters)
                {
                    var t = new TextBlock { Text = "가", FontSize = 12 + i * 2.5, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
                    face = t;
                }
                else
                {
                    double d = 3 + i * 2.4;
                    var dot = new Ellipse { Width = d, Height = d, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                    var bind = new Binding("Foreground") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(RadioButton), 1) };
                    BindingOperations.SetBinding(dot, Shape.FillProperty, bind);
                    face = new Grid { Width = 16, Height = 16, Children = { dot } };
                }
                var r = new RadioButton
                {
                    Style = Theme.GetStyle("Chip"),
                    Tag = H,
                    GroupName = group,
                    MinHeight = 34,
                    MinWidth = 38,
                    Margin = new Thickness(0, 0, 4, 0),
                    Content = face,
                    IsChecked = i == current,
                    ToolTip = name + " " + (i + 1) + "단계"
                };
                r.Checked += delegate
                {
                    if (!building) pick(level);
                };
                row.Children.Add(r);
            }
            optionBar.Children.Add(row);
        }

        void AddChoice(string name, string[] labels, int current, Action<int> pick)
        {
            var row = OptionGroup(name);
            string group = "ch" + name + labels[0] + GetHashCode();
            for (int i = 0; i < labels.Length; i++)
            {
                int v = i;
                var r = new RadioButton
                {
                    Style = Theme.GetStyle("Chip"),
                    Tag = H,
                    GroupName = group,
                    MinHeight = 34,
                    FontSize = 13.5,
                    Margin = new Thickness(0, 0, 4, 0),
                    Content = labels[i],
                    IsChecked = i == current
                };
                r.Checked += delegate
                {
                    if (!building) pick(v);
                };
                row.Children.Add(r);
            }
            optionBar.Children.Add(row);
        }

        void AddLabel(string name)
        {
            optionBar.Children.Add(OptionLabel(name));
        }

        static TextBlock OptionLabel(string name)
        {
            var t = Theme.Text(name, 13, FontWeights.Bold, Theme.Ink3);
            t.TextWrapping = TextWrapping.NoWrap;
            t.VerticalAlignment = VerticalAlignment.Center;
            t.Margin = new Thickness(0, 0, 8, 0);
            return t;
        }

        /// 이름표 + 고를 칩들 한 묶음. 줄이 바뀔 때 묶음째로 내려간다
        /// (2026-12-01: 따로 넣었더니 좁은 창에서 '모양' 이름표만 앞줄 끝에 남았다).
        static StackPanel OptionGroup(string name)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 12, 2) };
            if (!string.IsNullOrEmpty(name)) row.Children.Add(OptionLabel(name));
            return row;
        }

        void Hint(string text)
        {
            var t = Theme.MetaLabel(text);
            t.VerticalAlignment = VerticalAlignment.Center;
            t.Margin = new Thickness(2, 0, 12, 0);
            t.MaxWidth = 520;
            optionBar.Children.Add(t);
        }

        static Button OptionButton(string text, string style, Action click)
        {
            var b = Theme.MakeButton(text, style);
            b.Height = 34;
            b.FontSize = 13.5;
            b.Padding = new Thickness(12, 0, 12, 0);
            b.Margin = new Thickness(0, 0, 6, 0);
            b.VerticalAlignment = VerticalAlignment.Center;
            b.Click += delegate { click(); };
            return b;
        }

        void CropOptions()
        {
            AddLabel("자를 곳");
            cropReadout = Theme.Text("", 14, FontWeights.Bold, Theme.Ink);
            cropReadout.VerticalAlignment = VerticalAlignment.Center;
            cropReadout.Margin = new Thickness(0, 0, 14, 0);
            cropReadout.MinWidth = 96;
            optionBar.Children.Add(cropReadout);
            UpdateCropReadout();
            var fit = OptionButton("내용에 맞추기", "Quiet", TrimCrop);
            fit.ToolTip = "둘레의 빈 바탕을 걷어 내요";
            optionBar.Children.Add(fit);
            var full = OptionButton("전체", "Quiet", delegate
            {
                cropDraft = new Rect(0, 0, imgW, imgH);
                UpdateCropReadout();
                layer.InvalidateVisual();
            });
            full.ToolTip = "그림 전체로(자르지 않음)";
            optionBar.Children.Add(full);
            var cancel = Theme.MakeButton("취소", "Quiet");
            cancel.Height = 34;
            cancel.FontSize = 13.5;
            cancel.Margin = new Thickness(6, 0, 6, 0);
            cancel.VerticalAlignment = VerticalAlignment.Center;
            cancel.ToolTip = "자르지 않고 돌아가기 (Esc)";
            cancel.Click += delegate { CancelCrop(); };
            optionBar.Children.Add(cancel);
            var apply = Theme.MakeButton("자르기", "Primary");
            apply.Height = 34;
            apply.FontSize = 13.5;
            apply.Padding = new Thickness(16, 0, 16, 0);
            apply.VerticalAlignment = VerticalAlignment.Center;
            apply.ToolTip = "고른 곳만 남기기 (Enter · 안을 두 번 누르기)";
            apply.Margin = new Thickness(0, 0, 12, 0);
            apply.Click += delegate { ApplyCrop(); };
            optionBar.Children.Add(apply);
            Hint("끌어서 남길 곳을 고르세요. 손잡이로 맞추고, 안을 끌면 옮겨요.");
        }

        // ── 아래 줄 ──

        void SetStatus(string text, bool folder)
        {
            if (statusText == null) return;
            statusText.Text = Theme.Keep(text ?? "");
            folderBtn.Visibility = folder && lastSaved != null ? Visibility.Visible : Visibility.Collapsed;
        }

        void UpdateSize()
        {
            if (sizeText == null || source == null) return;
            if (tool == "crop")
            {
                sizeText.Text = (int)Math.Round(cropDraft.Width) + " × " + (int)Math.Round(cropDraft.Height);
                return;
            }
            int ow, oh;
            CapPaint.OutputSize(imgW, imgH, state, out ow, out oh);
            string s = ow + " × " + oh;
            if (state.Percent != 100) s += " (" + state.Percent + "%)";
            sizeText.Text = s;
        }

        // ── 키 ──

        void OnKey(object sender, KeyEventArgs e)
        {
            if (textBox != null) return;
            if (Keyboard.FocusedElement is TextBox) return;
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (HandleKey(key, Keyboard.Modifiers)) e.Handled = true;
        }

        /// 전역 단축키가 이 창의 키와 겹칠 때(이 창이 앞에 있으면 이 창의 일이 먼저). 글자를 고치는 중에는 받지 않는다.
        bool IHotkeyTaker.TakeKey(Key key, ModifierKeys mods)
        {
            if (textBox != null || Keyboard.FocusedElement is TextBox) return false;
            return HandleKey(key, mods);
        }

        /// 키 하나를 처리한다(자동 시험도 이 길로 누른다). 처리했으면 true.
        internal bool HandleKey(Key key, ModifierKeys mods)
        {
            bool ctrl = (mods & ModifierKeys.Control) != 0, shift = (mods & ModifierKeys.Shift) != 0, alt = (mods & ModifierKeys.Alt) != 0;
            if (ctrl && !alt)
            {
                switch (key)
                {
                    case Key.C: Copy(); break;
                    case Key.S:
                        if (shift) QuickSave();
                        else SaveAs();
                        break;
                    case Key.Z:
                        if (shift) Redo();
                        else Undo();
                        break;
                    case Key.Y: Redo(); break;
                    case Key.N: NewCapture("smart"); break;
                    case Key.P: Print(); break;
                    case Key.T: Pin(); break;
                    case Key.E: ReadText(); break;
                    case Key.M: SendOut(); break;
                    case Key.H: CaptureHistoryWindow.Open(); break;
                    case Key.D0:
                    case Key.NumPad0: Fit(); break;
                    case Key.D1:
                    case Key.NumPad1: SetZoom(1, null); break;
                    case Key.OemPlus:
                    case Key.Add: StepZoom(1, null); break;
                    case Key.OemMinus:
                    case Key.Subtract: StepZoom(-1, null); break;
                    default: return false;
                }
                return true;
            }
            if (alt || ctrl) return false;
            switch (key)
            {
                case Key.Escape:
                    Escape();
                    return true;
                case Key.Enter:
                    if (tool != "crop") return false;
                    ApplyCrop();
                    return true;
                case Key.Delete:
                case Key.Back:
                    if (selected == null || drag != Drag.None) return false;
                    DeleteSelected();
                    return true;
                case Key.Left:
                case Key.Right:
                case Key.Up:
                case Key.Down:
                    {
                        if (selected == null || drag != Drag.None || tool == "crop") return false;
                        double step = shift ? 10 : 1;
                        Nudge(key == Key.Left ? -step : key == Key.Right ? step : 0, key == Key.Up ? -step : key == Key.Down ? step : 0);
                        return true;
                    }
                case Key.Space:
                    if (!scroll.IsMouseOver || Keyboard.FocusedElement is ButtonBase) return false;
                    if (!spaceDown)
                    {
                        spaceDown = true;
                        scroll.Cursor = Cursors.SizeAll;
                    }
                    return true;
            }
            if (shift || drag != Drag.None) return false;
            string letter = key >= Key.A && key <= Key.Z ? key.ToString() : null;
            if (letter == null) return false;
            foreach (var t in Tools)
            {
                if (t[3] == letter)
                {
                    SetTool(t[0]);
                    return true;
                }
            }
            return false;
        }

        void OnKeyUp(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Space && spaceDown)
            {
                spaceDown = false;
                scroll.Cursor = null;
                e.Handled = true;
            }
        }

        void Escape()
        {
            if (aiBusy)
            {
                // 모델을 받는 중이거나 돌리는 중: 창을 닫지 않고 그 일만 멈춘다
                aiCancel = true;
                SetStatus("멈추는 중이에요…", false);
                return;
            }
            if (drag != Drag.None)
            {
                CancelDrag();
                return;
            }
            if (tool == "crop")
            {
                CancelCrop();
                return;
            }
            if (selected != null)
            {
                Select(null);
                return;
            }
            Close();
        }

        // ── 메뉴 ──

        void ShowModes(FrameworkElement target)
        {
            var items = new List<CapMenuItem>();
            string[] ids = { "smart", "area", "window", "unit", "full", "fixed", "scroll", "pin", "last", "delay", "history" };
            string[] glyphs = { "capture", "crop", "frame", "target", "image", "resize", "scroll", "pin", "undo", "clock", "book" };
            for (int i = 0; i < ids.Length; i++)
            {
                string id = ids[i];
                string key = CaptureUi.KeyOf(id);
                if (id == "smart" && string.IsNullOrEmpty(key)) key = "Ctrl+N";
                items.Add(new CapMenuItem { Text = CaptureUi.LabelOf(id), Glyph = glyphs[i], Key = key, Run = delegate { NewCapture(id); } });
                if (id == "pin") items.Add(null);
            }
            CapMenu.Show(target, items, false);
        }

        void ShowMore(FrameworkElement target)
        {
            EndText(true);
            CapMenu.Show(target, MoreItems(), false);
        }

        /// [더 보기]의 줄들(null은 나눔 선)
        internal List<CapMenuItem> MoreItems()
        {
            var items = new List<CapMenuItem>
            {
                new CapMenuItem { Text = "글자 뽑기", Glyph = "letter", Key = "Ctrl+E", Run = ReadText },
                new CapMenuItem { Text = "개인정보 찾아 가리기", Glyph = "blur", Run = FindPrivate },
                new CapMenuItem { Text = "배경 지우기", Glyph = "cut", Run = CutBackground },
                new CapMenuItem { Text = "화질 개선", Glyph = "spark", Run = Sharpen },
                null,
                new CapMenuItem { Text = "화면에 고정", Glyph = "pin", Key = "Ctrl+T", Run = Pin },
                new CapMenuItem { Text = "캡처 폴더에 바로 저장", Glyph = "save", Key = "Ctrl+Shift+S", Run = QuickSave },
                new CapMenuItem { Text = "캡처 폴더 열기", Glyph = "folder", Run = delegate
                {
                    try { Util.Reveal(CaptureUi.Folder()); }
                    catch (Exception ex) { Log.Write("캡처 폴더 열기 실패: " + ex.GetType().Name); }
                } },
                new CapMenuItem { Text = "인쇄", Glyph = "print", Key = "Ctrl+P", Run = Print },
                new CapMenuItem { Text = "바꿈 메뉴로 보내기", Glyph = "export", Key = "Ctrl+M", Run = SendOut },
                null
            };
            string[] frames = { "none", "line", "shadow" };
            string[] frameNames = { "테두리 없음", "테두리: 얇은 선", "테두리: 그림자" };
            for (int i = 0; i < frames.Length; i++)
            {
                string f = frames[i];
                items.Add(new CapMenuItem { Text = frameNames[i], Check = (state.Frame ?? "none") == f, Run = delegate { SetFrame(f); } });
            }
            items.Add(null);
            foreach (int p in new[] { 100, 75, 50, 25 })
            {
                int pc = p;
                items.Add(new CapMenuItem { Text = "저장 크기 " + p + "%", Check = state.Percent == p, Run = delegate { SetPercent(pc); } });
            }
            items.Add(null);
            items.Add(new CapMenuItem { Text = "캡처 목록", Glyph = "book", Key = "Ctrl+H", Run = delegate { CaptureHistoryWindow.Open(); } });
            items.Add(new CapMenuItem { Text = "캡처 설정", Glyph = "settings", Run = delegate { App.OpenSettings("capture"); } });
            long used = CaptureModels.UsedBytes();
            if (used > 0) items.Add(new CapMenuItem { Text = "받은 AI 모델 지우기 (" + WhisperModels.Words(used) + ")", Glyph = "trash", Run = DeleteModels });
            return items;
        }

        void SetFrame(string f)
        {
            if ((state.Frame ?? "none") == f) return;
            var before = state.Copy();
            state.Frame = f;
            Commit(before);
            UpdateView();
        }

        void SetPercent(int p)
        {
            if (state.Percent == p) return;
            var before = state.Copy();
            state.Percent = p;
            Commit(before);
            UpdateSize();
        }

        // ── 내보내기 ──

        /// 저장·복사할 그림(실패하면 알리고 null)
        BitmapSource Output()
        {
            try
            {
                bool blur = state.Marks.Any(m => m.Kind == CapKind.Blur);
                return CapPaint.Render(source, state, blur ? Pixels() : null);
            }
            catch (Exception ex)
            {
                Log.Write("캡처 결과 그리기 실패: " + ex.GetType().Name);
                SetStatus("그림을 만들지 못했어요. 그림이 너무 크면 저장 크기를 줄여 보세요.", false);
                return null;
            }
        }

        // ── 글자 뽑기 · 개인정보 찾기 ──

        /// 글자를 읽을 그림과 그 그림이 원래 그림에서 놓인 자리: 가리기까지 하고 자른 것.
        /// 표시(화살표·네모·글자)는 얹지 않는다. 글자 위에 얹힌 표시 때문에 잘못 읽히지 않게, 그리고 가린 곳은 읽히지 않게.
        BitmapSource ReadSource(out Int32Rect crop)
        {
            crop = CapPaint.CropIn(state, imgW, imgH);
            bool blur = state.Marks.Any(m => m.Kind == CapKind.Blur);
            BitmapSource img = CapPaint.Redact(source, state.Marks, blur ? Pixels() : null, null);
            if (crop.Width != imgW || crop.Height != imgH)
            {
                var c = new CroppedBitmap(img, crop);
                c.Freeze();
                img = c;
            }
            if (!img.IsFrozen && img.CanFreeze) img.Freeze();
            return img;
        }

        /// 그림의 글자를 읽어 복사하고 '뽑은 글자' 창에 보여 준다(윈도우 글자 인식, 인터넷을 쓰지 않는다)
        void ReadText()
        {
            EndText(true);
            if (reading) return;
            BitmapSource img;
            try
            {
                Int32Rect crop;
                img = ReadSource(out crop);
            }
            catch (Exception ex)
            {
                Log.Write("글자 뽑기 준비 실패: " + ex.GetType().Name);
                SetStatus("글자를 읽지 못했어요.", false);
                return;
            }
            reading = true;
            int round = ++readRound;
            SetStatus("글자를 읽는 중이에요…", false);
            CaptureUi.InBackground(delegate { return CaptureRead.TextOf(CaptureRead.Lines(img)); }, "글자를 읽지 못했어요. 다시 해 주세요.", delegate (string text, string error)
            {
                if (round != readRound) return;
                reading = false;
                if (error != null)
                {
                    SetStatus("글자를 읽지 못했어요.", false);
                    Dialog.Ask(this, H, "letter", "글자를 읽지 못했어요", error, null, "확인");
                    return;
                }
                ShowText(text);
            });
        }

        /// 읽은 글자를 복사하고 창에 보여 준다. 글자가 없으면 알리기만 한다. 창을 열었으면 그 창.
        internal CaptureTextWindow ShowText(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                SetStatus("글자를 찾지 못했어요. 글자가 있는 곳만 남게 자른 뒤 다시 해 보세요.", false);
                return null;
            }
            bool copied = CaptureUi.CopyText(text);
            SetStatus(copied ? "글자 " + CaptureRead.LineCount(text) + "줄을 복사했어요 · 붙여 넣을 곳에서 Ctrl+V를 누르세요." : "글자를 읽었어요. 뽑은 글자 창에서 [복사]를 눌러 주세요.", false);
            return forceClose ? CaptureTextWindow.Build(text, copied) : CaptureTextWindow.Open(this, text, copied);
        }

        sealed class Found
        {
            public List<PrivateHit> Hits = new List<PrivateHit>();
            /// 글자나 얼굴 가운데 한쪽을 못 찾았을 때 그 까닭(둘 다 못 하면 오류로 끝낸다)
            public string Note;
        }

        /// 전화번호·주민등록번호·이메일·이름·얼굴을 찾아 가리기 표시로 얹는다. 찾은 곳은 보통 가리기 표시라 고르고 옮기고 지울 수 있다.
        void FindPrivate()
        {
            EndText(true);
            if (reading) return;
            if (tool == "crop") CancelCrop();
            if (drag != Drag.None) CancelDrag();
            BitmapSource img;
            Int32Rect crop;
            try
            {
                img = ReadSource(out crop);
            }
            catch (Exception ex)
            {
                Log.Write("개인정보 찾기 준비 실패: " + ex.GetType().Name);
                SetStatus("개인정보를 찾지 못했어요. 끌어서 직접 가려 주세요.", false);
                return;
            }
            reading = true;
            int round = ++readRound;
            SetStatus("개인정보를 찾는 중이에요…", false);
            CaptureUi.InBackground(delegate { return Search(img); }, "개인정보를 찾지 못했어요. 끌어서 직접 가려 주세요.", delegate (Found found, string error)
            {
                if (round != readRound) return;
                reading = false;
                if (error != null)
                {
                    SetStatus("개인정보를 찾지 못했어요. 끌어서 직접 가려 주세요.", false);
                    Dialog.Ask(this, H, "blur", "개인정보를 찾지 못했어요", error, null, "확인");
                    return;
                }
                ApplyPrivate(found.Hits, crop.X, crop.Y, found.Note);
            });
        }

        /// 글자에서 찾고 얼굴도 찾는다. 한쪽만 되는 PC에서는 되는 쪽만 하고 까닭을 적는다.
        static Found Search(BitmapSource img)
        {
            var found = new Found();
            UserFacingException textError = null;
            try
            {
                found.Hits.AddRange(CaptureRead.FindPrivate(CaptureRead.Lines(img)));
            }
            catch (UserFacingException ex)
            {
                textError = ex;
            }
            try
            {
                found.Hits.AddRange(CaptureRead.Faces(img));
            }
            catch (UserFacingException ex)
            {
                // 글자도 얼굴도 못 찾는 PC: 글자 인식을 까는 법을 알린다
                if (textError != null) throw textError;
                Log.Write("캡처 얼굴 찾기를 못 씀: " + ex.Message);
                found.Note = "얼굴은 이 PC에서 찾을 수 없어요.";
            }
            catch (Exception ex)
            {
                if (textError != null) throw textError;
                Log.Write("캡처 얼굴 찾기 실패: " + ex.GetType().Name + " 0x" + ex.HResult.ToString("X8"));
                found.Note = "얼굴은 찾지 못했어요.";
            }
            if (textError != null) found.Note = "글자 인식이 없어서 얼굴만 찾았어요.";
            return found;
        }

        /// 찾은 곳을 가리기 표시로 얹는다(한 번에 되돌릴 수 있게 한 묶음으로). dx·dy: 읽은 그림이 원래 그림에서 놓인 자리. 얹은 개수.
        internal int ApplyPrivate(IList<PrivateHit> hits, int dx, int dy, string note)
        {
            if (tool != "blur") SetTool("blur");
            var pr = prefs["blur"];
            var bounds = new Rect(0, 0, imgW, imgH);
            var before = state.Copy();
            var added = new List<PrivateHit>();
            foreach (var h in hits)
            {
                Rect r = Rect.Intersect(new Rect(h.Box.X + dx, h.Box.Y + dy, h.Box.Width, h.Box.Height), bounds);
                if (r.IsEmpty) continue;
                r = RoundRect(r);
                if (r.Width < 2 || r.Height < 2) continue;
                state.Marks.Add(new CapMark { Kind = CapKind.Blur, X1 = r.Left, Y1 = r.Top, X2 = r.Right, Y2 = r.Bottom, Rgb = pr.Rgb, Style = pr.Style, Size = SizeFor("blur", pr.Level) });
                added.Add(h);
            }
            string tail = string.IsNullOrEmpty(note) ? "" : " " + note;
            if (added.Count == 0)
            {
                SetStatus("가릴 곳을 찾지 못했어요. 숨길 곳이 있으면 끌어서 직접 가려 주세요." + tail, false);
                return 0;
            }
            selected = null;
            Commit(before);
            RefreshShown(null);
            RebuildOptions();
            layer.InvalidateVisual();
            SetStatus(CaptureRead.Summary(added) + "곳을 가렸어요 · 빠진 곳은 끌어서 더 가리고, 잘못 가린 곳은 눌러서 Delete로 지우세요." + tail, false);
            return added.Count;
        }

        // ── AI 도구: 배경 지우기 · 화질 개선 ──

        /// 배경 지우기: 가운데 되는 것만 남기고 나머지를 투명하게 한 그림을 새 결과 창에 연다
        void CutBackground()
        {
            RunAi(CaptureModels.Cut, "배경 지우기", "cut", "배경을 지우는 중", "배경 지움",
                "배경을 지웠어요 · 투명한 곳은 PNG로 저장하면 그대로 남아요. 덜 지워진 곳은 [자르기]로 다듬어 다시 해 보세요.",
                delegate (BitmapSource img, Action<double> progress, Func<bool> stop) { return CaptureCut.Run(img, stop); });
        }

        /// 화질 개선: 2배나 4배로 키우며 또렷하게 한 그림을 새 결과 창에 연다
        void Sharpen()
        {
            EndText(true);
            int w, h;
            CapPaint.OutputSize(imgW, imgH, state, out w, out h);
            string why = CaptureSharp.WhyNot(w, h);
            if (why != null)
            {
                Dialog.Ask(this, H, "spark", "화질 개선을 할 수 없어요", why, null, "확인");
                return;
            }
            string scale = "2";
            var panel = new StackPanel();
            var cap = Prompts.Caption("얼마나 키울까요?");
            cap.Margin = new Thickness(0, 0, 0, 6);
            panel.Children.Add(cap);
            panel.Children.Add(Prompts.Chips(H, new[] { "2", "4" }, new[] { "2배 (" + w * 2 + " × " + h * 2 + ")", "4배 (" + w * 4 + " × " + h * 4 + ")" }, scale, delegate (string v) { scale = v; }));
            int tiles = CaptureSharp.TileCount(w, h);
            var note = Theme.MetaLabel("작거나 흐린 그림을 키우면서 글자와 선을 또렷하게 다시 그려요. 없던 것을 지어낼 수 있으니 숫자·이름은 원본과 맞는지 확인해 주세요. 이 크기는 조각 " + tiles + "개라 보통 " + SecondsText(tiles) + "쯤 걸려요(PC마다 달라요). Esc로 멈출 수 있어요.");
            note.Margin = new Thickness(0, 6, 0, 0);
            panel.Children.Add(note);
            if (Dialog.Ask(this, H, "spark", "화질을 개선할까요?", null, panel, "취소", "개선하기") != 1) return;
            int k = scale == "4" ? 4 : 2;
            RunAi(CaptureModels.Sharp, "화질 개선", "spark", "화질을 개선하는 중", "화질 개선 " + k + "배",
                k + "배로 키웠어요 · 숫자·이름처럼 틀리면 안 되는 곳은 원본과 맞는지 확인해 주세요.",
                delegate (BitmapSource img, Action<double> progress, Func<bool> stop) { return CaptureSharp.Run(img, k, progress, stop); });
        }

        /// 조각 수로 어림한 시간(2026-12-01 실측: 조각 하나에 0.6초쯤)
        internal static string SecondsText(int tiles)
        {
            int s = (int)Math.Ceiling(tiles * 0.7);
            if (s < 10) return "몇 초";
            if (s < 50) return ((s + 9) / 10 * 10) + "초";
            return "1분" + (s >= 80 ? " 넘게" : "");
        }

        /// 모델을 (없으면 묻고 받아서) 돌리고 결과를 새 결과 창에 연다. 창은 그동안 그대로 쓸 수 있고 Esc로 멈춘다.
        void RunAi(CaptureModel m, string title, string glyph, string doing, string tag, string doneText, Func<BitmapSource, Action<double>, Func<bool>, BitmapSource> work)
        {
            EndText(true);
            if (reading || aiBusy)
            {
                SetStatus("하던 일이 끝난 뒤에 다시 눌러 주세요.", false);
                return;
            }
            var img = Output();
            if (img == null) return;
            if (!img.IsFrozen && img.CanFreeze) img.Freeze();
            if (!CaptureModels.AskDownload(this, H, glyph, m, title)) return;
            reading = true;
            aiBusy = true;
            aiCancel = false;
            int round = ++readRound;
            SetStatus(doing + "이에요… · Esc로 멈추기", false);
            var ui = Dispatcher;
            int lastPercent = -1;
            string lastWhat = null;
            Action<string, double> say = delegate (string what, double p)
            {
                int percent = (int)Math.Round(Math.Max(0, Math.Min(1, p)) * 100);
                if (percent == lastPercent && what == lastWhat) return;
                lastPercent = percent;
                lastWhat = what;
                ui.BeginInvoke(new Action(delegate
                {
                    if (round == readRound && aiBusy) SetStatus(what + " " + percent + "% · Esc로 멈추기", false);
                }));
            };
            Func<bool> stop = delegate { return aiCancel; };
            CaptureUi.InBackground(delegate
            {
                try
                {
                    CaptureModels.Prepare(m, say, stop);
                    return work(img, delegate (double p) { say(doing, p); }, stop);
                }
                catch (OperationCanceledException)
                {
                    return null;
                }
            }, Object(title) + " 하지 못했어요. 다시 해 주세요.", delegate (BitmapSource result, string error)
            {
                aiBusy = false;
                if (round != readRound) return;
                reading = false;
                if (error != null)
                {
                    SetStatus(Object(title) + " 하지 못했어요.", false);
                    Dialog.Ask(this, H, glyph, Object(title) + " 하지 못했어요", error, null, "확인");
                    return;
                }
                if (result == null)
                {
                    SetStatus("멈췄어요. 받던 모델은 다음에 이어서 받아요.", false);
                    return;
                }
                ShowAiResult(result, tag, doneText);
            });
        }

        /// 목적어 꼴: 받침이 있으면 '을', 없으면 '를'(화질 개선을 · 배경 지우기를)
        internal static string Object(string word)
        {
            if (string.IsNullOrEmpty(word)) return word;
            char c = word[word.Length - 1];
            bool closed = c >= '가' && c <= '힣' && (c - '가') % 28 != 0;
            return word + (closed ? "을" : "를");
        }

        internal CaptureEditor LastAiForTest;

        /// AI 도구가 만든 그림을 새 결과 창에 연다(이 창의 원본·손질은 그대로 둔다). 캡처 목록에도 남긴다.
        internal CaptureEditor ShowAiResult(BitmapSource result, string tag, string doneText)
        {
            var r = new CaptureResult
            {
                Image = result,
                Region = new System.Drawing.Rectangle(shot.Region.X, shot.Region.Y, result.PixelWidth, result.PixelHeight),
                Title = string.IsNullOrEmpty(shot.Title) ? tag : shot.Title + " · " + tag,
                Time = DateTime.Now,
                Mode = shot.Mode,
                Scale = shot.Scale
            };
            if (AppSettings.Current.CaptureHistory) CaptureStore.Add(r);
            CaptureEditor w;
            if (forceClose) w = ForTest(r);
            else
            {
                w = new CaptureEditor(r, false);
                w.Open();
                w.Activate();
            }
            w.SetStatus(doneText, false);
            LastAiForTest = w;
            SetStatus(tag + " 그림을 새 창에 열었어요.", false);
            return w;
        }

        /// 받은 AI 모델(배경 지우기·화질 개선)을 모두 지운다. 다음에 쓸 때 다시 묻고 받는다.
        void DeleteModels()
        {
            if (aiBusy)
            {
                SetStatus("AI 도구가 끝난 뒤에 지워 주세요.", false);
                return;
            }
            long used = CaptureModels.UsedBytes();
            if (Dialog.Ask(this, H, "trash", "받은 AI 모델을 지울까요?", "배경 지우기·화질 개선 모델 " + WhisperModels.Words(used) + "를 이 PC에서 지워요. 다음에 쓸 때 다시 물어보고 받아요.", null, "취소", "지우기") != 1) return;
            try
            {
                CaptureModels.DeleteAll();
                SetStatus("받은 AI 모델을 지웠어요.", false);
            }
            catch (Exception ex)
            {
                Log.Write("캡처 AI 모델 지우기 실패: " + ex.GetType().Name);
                SetStatus("지우지 못했어요. 잠시 뒤 다시 해 주세요.", false);
            }
        }

        internal Rect PictureSizeForTest
        {
            get { return new Rect(0, 0, imgW, imgH); }
        }

        internal string TitleForTest
        {
            get { return shot.Title; }
        }

        internal string StatusForTest
        {
            get { return statusText.Text; }
        }

        /// 지금 보이는 그대로(표시를 얹은 그림)를 화면 맨 위에 띄워 둔다
        void Pin()
        {
            EndText(true);
            var img = Output();
            if (img == null) return;
            try
            {
                CapturePin.Show(img, shot.Time, shot.Title);
                SetStatus("화면에 띄웠어요 · 끌어서 옮기고, 휠로 크게·작게 해요.", false);
            }
            catch (Exception ex)
            {
                Log.Write("화면에 고정 실패: " + ex.GetType().Name);
                SetStatus("그림을 화면에 띄우지 못했어요.", false);
            }
        }

        void Copy()
        {
            EndText(true);
            var img = Output();
            if (img == null) return;
            if (CaptureUi.Copy(img))
            {
                savedAt = changes;
                SetStatus("복사했어요 · 붙여 넣을 곳에서 Ctrl+V를 누르세요.", false);
            }
            else SetStatus("다른 프로그램이 클립보드를 쓰고 있어서 복사하지 못했어요. 잠시 뒤 다시 눌러 주세요.", false);
        }

        void SaveAs()
        {
            EndText(true);
            var img = Output();
            if (img == null) return;
            string fmt = AppSettings.Current.CaptureFormat == "jpg" ? "jpg" : "png";
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "캡처 저장",
                Filter = "PNG 그림 (*.png)|*.png|JPG 그림 (*.jpg)|*.jpg|BMP 그림 (*.bmp)|*.bmp|WebP 그림 (*.webp)|*.webp",
                FilterIndex = fmt == "jpg" ? 2 : 1,
                FileName = Path.GetFileNameWithoutExtension(CaptureUi.FileName(shot.Time, ".png")),
                AddExtension = true,
                DefaultExt = "." + fmt,
                OverwritePrompt = true
            };
            try { dlg.InitialDirectory = saveDir ?? CaptureUi.Folder(); }
            catch (Exception ex) { Log.Write("캡처 저장 폴더 만들기 실패: " + ex.GetType().Name); }
            if (dlg.ShowDialog(this) != true) return;
            string path = dlg.FileName;
            string ext = Path.GetExtension(path).ToLowerInvariant();
            string[] byIndex = { "png", "jpg", "bmp", "webp" };
            string f = ext == ".jpg" || ext == ".jpeg" ? "jpg" : ext == ".bmp" ? "bmp" : ext == ".webp" ? "webp" : ext == ".png" ? "png" : null;
            if (f == null)
            {
                f = byIndex[Math.Max(0, Math.Min(3, dlg.FilterIndex - 1))];
                path += "." + f;
            }
            try
            {
                File.WriteAllBytes(path, CaptureUi.Encode(img, f));
                saveDir = Path.GetDirectoryName(path);
                Saved(path);
            }
            catch (Exception ex)
            {
                Log.Write("캡처 저장 실패: " + ex.GetType().Name);
                SetStatus("저장하지 못했어요. 다른 폴더를 골라 주세요.", false);
            }
        }

        void QuickSave()
        {
            EndText(true);
            var img = Output();
            if (img == null) return;
            try
            {
                Saved(CaptureUi.SaveToFolder(img, shot.Time));
            }
            catch (Exception ex)
            {
                Log.Write("캡처 바로 저장 실패: " + ex.GetType().Name);
                SetStatus(ex is UserFacingException ? ex.Message : "캡처 폴더에 저장하지 못했어요. 설정에서 저장 폴더를 확인해 주세요.", false);
            }
        }

        /// 손질한 그림을 캡처 폴더에 저장하고 그 파일로 바꿈 메뉴를 연다(PDF로·형식 바꾸기·용량 줄이기·AI로 …)
        void SendOut()
        {
            EndText(true);
            var img = Output();
            if (img == null) return;
            string path;
            try
            {
                path = CaptureUi.SaveToFolder(img, shot.Time);
            }
            catch (Exception ex)
            {
                Log.Write("캡처 메뉴로 보내기 저장 실패: " + ex.GetType().Name);
                SetStatus(ex is UserFacingException ? ex.Message : "캡처 폴더에 저장하지 못했어요. 설정에서 저장 폴더를 확인해 주세요.", false);
                return;
            }
            Saved(path);
            SetStatus("저장하고 바꿈 메뉴를 열었어요 · " + Path.GetFileName(path), true);
            CaptureUi.SendToMenu(new List<string> { path });
        }

        /// 녹화를 시작했을 때: 숨겨 둔 창을 찍히지 않게 작업 표시줄로 내려 둔다
        internal void RevealMinimized()
        {
            if (IsVisible) return;
            WindowState = WindowState.Minimized;
            ShowActivated = false;
            Show();
            ShowActivated = true;
        }

        void Saved(string path)
        {
            lastSaved = path;
            savedAt = changes;
            SetStatus("저장했어요 · " + Path.GetFileName(path), true);
        }

        void Print()
        {
            EndText(true);
            var img = Output();
            if (img == null) return;
            try
            {
                var pd = new PrintDialog();
                if (pd.ShowDialog() != true) return;
                double pw = pd.PrintableAreaWidth, ph = pd.PrintableAreaHeight, margin = 48;
                // 화면에서 보던 크기로, 종이보다 크면 종이에 맞춰 줄인다
                double k = Math.Min(1.0 / markScale, Math.Min((pw - margin * 2) / img.PixelWidth, (ph - margin * 2) / img.PixelHeight));
                double w = img.PixelWidth * k, h = img.PixelHeight * k;
                var dv = new DrawingVisual();
                RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.HighQuality);
                using (var dc = dv.RenderOpen()) dc.DrawImage(img, new Rect((pw - w) / 2, margin, w, h));
                pd.PrintVisual(dv, AppInfo.Name + " 캡처");
                SetStatus("인쇄로 보냈어요.", false);
            }
            catch (Exception ex)
            {
                Log.Write("캡처 인쇄 실패: " + ex.GetType().Name);
                SetStatus("인쇄하지 못했어요. 프린터를 확인해 주세요.", false);
            }
        }

        /// 그림 파일로 끌어서 다른 프로그램(한글·PPT·카톡·탐색기)에 넣는다
        void DragOut(DependencyObject from)
        {
            EndText(true);
            var img = Output();
            if (img == null) return;
            string path;
            try
            {
                path = CaptureUi.DragFile(img, shot.Time);
            }
            catch (Exception ex)
            {
                Log.Write("캡처 끌기 파일 실패: " + ex.GetType().Name);
                SetStatus("끌어 넣을 파일을 만들지 못했어요.", false);
                return;
            }
            var data = new DataObject();
            data.SetFileDropList(new StringCollection { path });
            try
            {
                DragDrop.DoDragDrop(from, data, DragDropEffects.Copy);
            }
            catch (Exception ex)
            {
                Log.Write("캡처 끌기 실패: " + ex.GetType().Name);
            }
        }

        void NewCapture(string mode)
        {
            EndText(true);
            if (mode == "history")
            {
                CaptureHistoryWindow.Open();
                return;
            }
            if (CaptureUi.Busy) return;
            // 이 창이 화면에서 빠진 뒤에 얼린다
            Hide();
            CaptureUi.Start(mode, 120, this);
        }

        // ── 닫기 ──

        void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            EndText(true);
            if (drag != Drag.None) CancelDrag();
            aiCancel = true;
            if (forceClose || !Dirty) return;
            bool kept = AppSettings.Current.CaptureHistory;
            int a = Dialog.Ask(this, H, "capture", "손질한 캡처를 두고 닫을까요?",
                "표시나 자르기를 아직 복사하거나 저장하지 않았어요." + (kept ? " 처음 찍은 그림은 캡처 목록에 남아 있어요." : ""), null,
                "취소", "그냥 닫기", "복사하고 닫기");
            if (a == 2)
            {
                Copy();
                if (Dirty) e.Cancel = true;
            }
            else if (a != 1) e.Cancel = true;
        }
    }

    /// 그림 위 표시를 그리는 판(좌표 = 찍은 그림의 픽셀)
    sealed class CapLayer : FrameworkElement
    {
        public Action<DrawingContext> Paint;

        protected override void OnRender(DrawingContext dc)
        {
            if (Paint != null) Paint(dc);
        }
    }

    /// 작은 고르기 칸의 한 줄. null은 나눔 선.
    sealed class CapMenuItem
    {
        public string Text = "";
        public string Glyph;
        public string Key;
        public bool Check;
        public bool Enabled = true;
        public Action Run;
    }

    /// 단추 아래(또는 마우스 자리)에 뜨는 작은 고르기 칸: 흰 카드 + 조용한 단추 줄
    static class CapMenu
    {
        public static Popup Show(FrameworkElement target, IList<CapMenuItem> items, bool atMouse)
        {
            var stack = new StackPanel();
            Popup pop = new Popup
            {
                AllowsTransparency = true,
                StaysOpen = false,
                PlacementTarget = target,
                Placement = atMouse ? PlacementMode.MousePoint : PlacementMode.Bottom,
                PopupAnimation = PopupAnimation.Fade
            };
            double width = 0;
            foreach (var it in items)
            {
                if (it != null) width = Math.Max(width, 60 + it.Text.Length * 14.5 + (string.IsNullOrEmpty(it.Key) ? 0 : 24 + it.Key.Length * 7.5));
            }
            width = Math.Max(220, Math.Min(340, width));
            foreach (var it in items)
            {
                if (it == null)
                {
                    stack.Children.Add(new Border { Height = 1, Background = Theme.Line, Margin = new Thickness(10, 4, 10, 4) });
                    continue;
                }
                var item = it;
                var row = new DockPanel { Width = width - 24 };
                FrameworkElement icon;
                if (item.Check) icon = Theme.Glyph("check", 16, Theme.Ink, 2.3);
                else if (item.Glyph != null) icon = Theme.Glyph(item.Glyph, 16, Theme.Ink2, 1.9);
                else icon = new Border { Width = 16, Height = 16 };
                icon.Margin = new Thickness(0, 0, 10, 0);
                icon.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(icon, Dock.Left);
                row.Children.Add(icon);
                if (!string.IsNullOrEmpty(item.Key))
                {
                    var k = Theme.Text(item.Key, 12, FontWeights.Normal, Theme.Ink3);
                    k.TextWrapping = TextWrapping.NoWrap;
                    k.VerticalAlignment = VerticalAlignment.Center;
                    k.Margin = new Thickness(14, 0, 0, 0);
                    DockPanel.SetDock(k, Dock.Right);
                    row.Children.Add(k);
                }
                var t = Theme.Text(item.Text, 14, item.Check ? FontWeights.Bold : FontWeights.Normal, Theme.Ink);
                t.TextWrapping = TextWrapping.NoWrap;
                t.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(t);
                var b = new Button
                {
                    Style = Theme.GetStyle("Quiet"),
                    Height = 36,
                    Padding = new Thickness(12, 0, 12, 0),
                    Content = row,
                    IsEnabled = item.Enabled,
                    HorizontalAlignment = HorizontalAlignment.Stretch
                };
                b.Click += delegate
                {
                    pop.IsOpen = false;
                    if (item.Run != null) item.Run();
                };
                stack.Children.Add(b);
            }
            var card = Theme.Card(stack, 6);
            card.Margin = new Thickness(10, 4, 10, 14);
            pop.Child = card;
            pop.IsOpen = true;
            return pop;
        }
    }
}
