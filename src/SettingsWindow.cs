// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 설정 창: 왼쪽 메뉴(메뉴 모양 · 메뉴 칸 · 메뉴를 띄우는 키 · 화면 캡처 · AI 연결 · 그 밖에)에서 고른 쪽 하나만 오른쪽에 보인다.
// 바꾸면 바로 적용되고, [설정 완료]로 닫아야 남는다. 창의 X로 닫으면 열 때의 값으로 되돌린다(2026-11-10 사용자 요청).
// 디자인(DESIGN.md): 책상색 바탕, 쪽마다 색 칩 머리 + 흰 카드. 고른 메뉴는 흰 면 + 그 색 테두리.
// AI 연결은 고르면 펼쳐지는 카드: 고른 카드는 그 연결의 색 테두리와 색 그림자로 떠오른다.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Bakkum
{
    public partial class SettingsWindow : Window
    {
        /// 그림으로 확인할 때: 네트워크·Claude Code를 부르지 않고 보기용 상태를 쓴다. 설정도 저장하지 않는다.
        public static bool Demo;

        readonly AppSettings s = AppSettings.Current;
        bool loading = true;
        readonly List<ProviderRow> rows = new List<ProviderRow>();
        TextBlock headSub;

        StatusPill claudePill;
        Button claudeLogin, claudeRecheck, claudeInstall;

        StatusPill agyPill;
        Button agyLogin, agyRecheck, agyInstall;

        StatusPill gptPill;
        Button gptSignIn, gptCancel, gptUsage, gptSignOut;
        volatile bool gptCancelled;
        bool gptBusy;

        StatusPill geminiPill;
        PasswordBox geminiBox;
        FrameworkElement geminiEntry, geminiSaved, geminiPaste;
        Button geminiGet, geminiStop, geminiKeep;
        bool geminiEntryOpen;
        int geminiBoxLength, geminiTicket;
        DispatcherTimer geminiWatch;
        uint geminiClipSeq;
        DateTime geminiWatchUntil;

        [DllImport("user32.dll")]
        static extern uint GetClipboardSequenceNumber();

        StatusPill orPill;
        Button orConnect, orCancel, orDisconnect, orPasteToggle;
        FrameworkElement orPasteArea;
        PasswordBox orBox;
        volatile bool orCancelled;
        bool orBusy;
        int quotaTicket;

        // ── 왼쪽 메뉴와 쪽 ──
        // 쪽은 모두 처음에 만들어 두고 보이기만 바꾼다(AI 상태 확인·시험이 쪽과 상관없이 돌게).

        /// 왼쪽 메뉴 차례. 다른 곳에서 설정을 열 때 이 이름으로 쪽을 고른다(예: App.OpenSettings("ai")).
        public static readonly string[] PageIds = { "shape", "slots", "key", "capture", "say", "ai", "other" };
        static string lastPage = "shape";

        readonly List<RadioButton> navs = new List<RadioButton>();
        readonly List<FrameworkElement> pages = new List<FrameworkElement>();
        ScrollViewer pageScroll;
        StatusPill unsavedPill;

        /// 창을 열 때의 값. 창의 X로 닫으면 이 값으로 되돌린다.
        readonly Choices opened;
        /// [설정 완료]·[프로그램 종료]로 닫을 때 true: 바꾼 것을 그대로 둔다.
        bool keep;

        public SettingsWindow() : this(null) { }

        public SettingsWindow(string page)
        {
            Title = "설정 · " + AppInfo.Name;
            // 2026-11-10: 높이 880은 이 PC 작업 영역(816)보다 커서 제목 줄의 X가 화면 위로 숨었다. 화면 안에 들어오게 줄인다.
            var area = Dpi.PrimaryWorkArea;
            Width = Math.Max(640, Math.Min(900, area.Width - 40));
            Height = Math.Max(440, Math.Min(660, area.Height - 40));
            MinWidth = Math.Min(760, Width);
            MinHeight = Math.Min(480, Height);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Theme.Polish(this);
            try { Icon = App.WindowIcon; } catch { }

            opened = Choices.Of(s);

            var keyHead = Theme.DialogHead("메뉴를 띄우는 키", "", Theme.Orange, "key");
            headSub = FindSub(keyHead);
            UpdateHeadSub();

            var nav = new StackPanel();
            nav.Children.Add(NavItem("shape", "모양·스타일", Theme.Purple, "shape"));
            nav.Children.Add(NavItem("slots", "메뉴 칸", Theme.Yellow, "star"));
            nav.Children.Add(NavItem("key", "메뉴를 띄우는 키", Theme.Orange, "key"));
            nav.Children.Add(NavItem("capture", "화면 캡처", Theme.Indigo, "capture"));
            nav.Children.Add(NavItem("say", "대신 말하기", Theme.Teal, "wave"));
            nav.Children.Add(NavItem("ai", "AI 연결", Theme.Blue, "spark"));
            nav.Children.Add(NavItem("other", "그 밖에", Theme.Green, "check"));

            pages.Add(Page(Theme.DialogHead("모양·스타일", "메뉴 모양과 화면 스타일·색감을 골라요.", Theme.Purple, "shape"), TitledCard("메뉴 모양", ShapeSection()), TitledCard("화면 스타일과 색감", StyleSection())));
            pages.Add(Page(Theme.DialogHead("메뉴 칸", "메뉴에 나올 칸과 차례를 정해요.", Theme.Yellow, "star"), Card(SlotSection())));
            pages.Add(Page(keyHead, Card(KeySection())));
            pages.Add(Page(Theme.DialogHead("화면 캡처", "단축키와 찍은 뒤 할 일, 영역을 고를 때의 도움, 최근 캡처 목록을 정해요.", Theme.Indigo, "capture"), CaptureCards()));
            pages.Add(Page(Theme.DialogHead("대신 말하기", "목이 아플 때 미리 넣어 둔 문장을 스피커로 말해 줘요. 소리는 이 PC 안에서만 만들어요.", Theme.Teal, "wave"), SayCards()));
            pages.Add(Page(Theme.DialogHead("AI 연결", "'AI로' 칸의 요약·번역·문제 만들기와 글자 뽑기의 'AI로'에 써요. 선생님 계정을 이어 쓰고, 보낼 때마다 먼저 물어봐요.", Theme.Blue, "spark"), Card(AiSection())));
            pages.Add(Page(Theme.DialogHead("그 밖에", "켤 때와 다 된 뒤, 새 버전 알림, 이용자 수 알리기, 이 프로그램 정보를 모았어요.", Theme.Green, "check"), OtherCards()));

            var body = new Grid { Margin = new Thickness(30, 28, 30, 12) };
            foreach (var p in pages) body.Children.Add(p);
            pageScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body, Focusable = false };

            var right = new DockPanel();
            var footer = Footer();
            DockPanel.SetDock(footer, Dock.Bottom);
            right.Children.Add(footer);
            right.Children.Add(pageScroll);

            var root = new Grid();
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(238) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var side = Sidebar(nav);
            root.Children.Add(side);
            Grid.SetColumn(right, 1);
            root.Children.Add(right);
            Content = root;

            ShowPage(page ?? lastPage);
            loading = false;
            if (Demo && DemoSignedIn("unsaved")) ShowUnsaved(true);
            Loaded += delegate { RefreshAi(); };
            Closing += delegate
            {
                // 창의 X(또는 Alt+F4): 저장하지 않고 닫는다. 이 창에서 바꾼 고르기·스위치·차례를 열 때 값으로 되돌린다.
                // 로그인·키 저장·새 버전 받기처럼 단추로 바로 한 일은 되돌리지 않는다. 이용자 수 알리기도 켜고 끄는 즉시 보내거나 지우므로 되돌리지 않는다.
                if (keep || Demo || App.Quitting) return;
                if (opened.Same(Choices.Of(s))) return;
                opened.ApplyTo(s);
                s.Save();
                Log.Write("설정 창을 X로 닫음: 바꾼 설정을 열 때 값으로 되돌림");
            };
            Closed += delegate
            {
                gptCancelled = true;
                orCancelled = true;
                StopGeminiWatch();
            };
        }

        /// 왼쪽 판: 로고 + '설정' + 버전, 그 아래 메뉴 여섯 줄, 맨 아래 구석에 만든 사람
        static FrameworkElement Sidebar(StackPanel nav)
        {
            // 행 [위 | 빈칸 | 만든 사람]: 창이 낮으면 메뉴 줄이 아니라 아래 구석이 먼저 잘린다. Tab도 메뉴 다음에 온다.
            var side = new Grid();
            side.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            side.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            side.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            side.Children.Add(SidebarTop(nav));
            var credit = Credit();
            Grid.SetRow(credit, 2);
            side.Children.Add(credit);
            return side;
        }

        /// 왼쪽 아래 구석: made by hirame.ki × moonsune.zip. 이름마다 그 사람의 인스타그램으로 가는 작은 단추.
        static FrameworkElement Credit()
        {
            var box = new StackPanel { Margin = new Thickness(18, 0, 8, 16) };
            var by = Theme.Text("made by", 12, FontWeights.Normal, Theme.Ink3);
            by.Margin = new Thickness(2, 0, 0, 6);
            box.Children.Add(by);
            // 폭이 모자라면(글꼴·배율) 두 번째 이름이 다음 줄로 내려간다
            var row = new WrapPanel();
            row.Children.Add(InstaButton("hirame.ki", "https://www.instagram.com/hirame.ki/"));
            var x = Theme.Text("×", 12, FontWeights.Normal, Theme.Ink3);
            x.VerticalAlignment = VerticalAlignment.Center;
            x.Margin = new Thickness(3, 0, 3, 4);
            row.Children.Add(x);
            row.Children.Add(InstaButton("moonsune.zip", "https://www.instagram.com/moonsune.zip/"));
            box.Children.Add(row);
            return box;
        }

        static Button InstaButton(string handle, string url)
        {
            var mark = InstaMark(11, Theme.Ink2);
            mark.Margin = new Thickness(0, 0, 4, 0);
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(mark);
            content.Children.Add(new TextBlock { Text = handle, VerticalAlignment = VerticalAlignment.Center });
            var b = new Button
            {
                // 테두리 단추는 '지금 할 일'에만 쓴다(DESIGN.md). 구석 링크는 조용한 단추, 마우스를 올리면 옅은 면.
                Style = Theme.GetStyle("Quiet"),
                Content = content,
                Height = 28,
                FontSize = 12,
                Padding = new Thickness(6, 0, 7, 0),
                Margin = new Thickness(0, 0, 0, 4),
                ToolTip = "인스타그램 " + handle + " 열기"
            };
            System.Windows.Automation.AutomationProperties.SetName(b, "인스타그램 " + handle);
            b.Click += delegate { Open(url); };
            return b;
        }

        /// 인스타그램 모양(둥근 네모 + 렌즈 + 점)을 선으로 그린다. 로고 그림 파일은 넣지 않는다.
        static FrameworkElement InstaMark(double size, Brush ink)
        {
            var g = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
            double t = Math.Max(1.2, size / 9);
            g.Children.Add(new Border { BorderBrush = ink, BorderThickness = new Thickness(t), CornerRadius = new CornerRadius(size * 0.3) });
            double lens = size * 0.46;
            g.Children.Add(new System.Windows.Shapes.Ellipse { Width = lens, Height = lens, Stroke = ink, StrokeThickness = t, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            double dot = Math.Max(1.6, size * 0.14);
            g.Children.Add(new System.Windows.Shapes.Ellipse { Width = dot, Height = dot, Fill = ink, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, size * 0.17, size * 0.17, 0) });
            return g;
        }

        static FrameworkElement SidebarTop(StackPanel nav)
        {
            var stack = new StackPanel { Margin = new Thickness(18, 26, 14, 18) };
            var head = new DockPanel { Margin = new Thickness(6, 0, 0, 26) };
            var logo = Theme.Logo(40);
            logo.Margin = new Thickness(0, 0, 12, 0);
            DockPanel.SetDock(logo, Dock.Left);
            head.Children.Add(logo);
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(Theme.Text("설정", 20, FontWeights.Bold, Theme.Ink));
            var ver = Theme.MetaLabel(AppInfo.Name + " " + AppInfo.Version);
            ver.Margin = new Thickness(0, 1, 0, 0);
            words.Children.Add(ver);
            head.Children.Add(words);
            stack.Children.Add(head);
            stack.Children.Add(nav);
            return stack;
        }

        /// 왼쪽 메뉴 한 줄: 색 칩(그림) + 이름. 고르면 그 쪽만 오른쪽에 보인다.
        RadioButton NavItem(string id, string label, Hue hue, string glyph)
        {
            var row = new DockPanel();
            var chip = Theme.GlyphChip(glyph, hue, 32);
            chip.Margin = new Thickness(0, 0, 11, 0);
            DockPanel.SetDock(chip, Dock.Left);
            row.Children.Add(chip);
            row.Children.Add(new TextBlock { Text = Theme.Keep(label), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var rb = new RadioButton { Style = Theme.GetStyle("Nav"), GroupName = "page", Tag = hue, Content = row, Margin = new Thickness(0, 0, 0, 6) };
            rb.Checked += delegate { ShowPage(id); };
            navs.Add(rb);
            return rb;
        }

        /// 오른쪽 한 쪽: 색 칩 머리 + 흰 카드(들)
        static FrameworkElement Page(FrameworkElement head, params FrameworkElement[] cards)
        {
            var stack = new StackPanel { Visibility = Visibility.Collapsed };
            head.Margin = new Thickness(2, 0, 0, 22);
            stack.Children.Add(head);
            for (int i = 0; i < cards.Length; i++)
            {
                cards[i].Margin = new Thickness(0, i == 0 ? 0 : 16, 0, 0);
                stack.Children.Add(cards[i]);
            }
            return stack;
        }

        static FrameworkElement Card(UIElement content)
        {
            return Theme.Card(content, 24);
        }

        /// 제목이 붙은 카드(한 쪽에 카드가 여러 장일 때)
        static FrameworkElement TitledCard(string title, UIElement content)
        {
            var stack = new StackPanel();
            var t = Theme.Text(title, 15.5, FontWeights.Bold, Theme.Ink);
            t.Margin = new Thickness(0, 0, 0, 14);
            stack.Children.Add(t);
            stack.Children.Add(content);
            return Theme.Card(stack, 24);
        }

        /// 쪽 고르기(shape · slots · key · capture · say · ai · other). 모르는 이름이면 첫 쪽.
        public void ShowPage(string id)
        {
            int at = Array.IndexOf(PageIds, id);
            if (at < 0) at = 0;
            lastPage = PageIds[at];
            for (int i = 0; i < pages.Count; i++) pages[i].Visibility = i == at ? Visibility.Visible : Visibility.Collapsed;
            if (navs[at].IsChecked != true) navs[at].IsChecked = true;
            if (pageScroll != null) pageScroll.ScrollToTop();
        }

        /// 그림 확인용: 창에서 내용을 떼어 낸다. 쪽 내용을 스크롤 없이 끝까지 펼쳐 찍을 때 쓴다.
        public FrameworkElement DetachForPreview()
        {
            var root = (FrameworkElement)Content;
            Content = null;
            RefreshAi();
            return root;
        }

        void Save()
        {
            if (loading || Demo) return;
            s.Save();
            ShowUnsaved(!opened.Same(Choices.Of(s)));
        }

        /// 바꾼 것이 있으면 아래 줄 왼쪽에 '아직 남지 않았다'는 알약을 보인다.
        void ShowUnsaved(bool on)
        {
            if (unsavedPill == null) return;
            unsavedPill.Set(on ? "[설정 완료]를 눌러야 바꾼 설정이 남아요" : "", Theme.Orange);
        }

        /// 이 창에서 고르고 켜고 끄는 값들. X로 닫을 때 되돌리는 범위다.
        /// 로그인·키·즐겨찾기·쓴 횟수처럼 다른 단추나 메뉴가 바로 정하는 값은 넣지 않는다.
        sealed class Choices
        {
            string menuShape, triggerKey, aiProvider, uiStyle, uiMood, sayVoice;
            bool anySource, startWithWindows, revealResult, claudeMetered, agyMetered, orNoTraining, autoOrder, checkUpdates;
            // 화면 캡처 쪽
            Dictionary<string, string> captureKeys;
            string captureAfter, captureFolder, captureFormat;
            bool captureQuick, captureCursor, captureMagnifier, captureAutoSave, captureHistory, captureAllScreens;
            int captureFixedW, captureFixedH, captureDelay;
            double zoomStart;
            bool zoomSmooth, zoomSoft;
            List<string> slotOrder, hiddenSlots;

            public static Choices Of(AppSettings s)
            {
                return new Choices
                {
                    menuShape = s.MenuShape,
                    uiStyle = s.UiStyle,
                    uiMood = s.UiMood ?? "",
                    triggerKey = s.TriggerKey,
                    aiProvider = s.AiProvider,
                    anySource = s.AnySource,
                    startWithWindows = s.StartWithWindows,
                    revealResult = s.RevealResult,
                    claudeMetered = s.ClaudeAllowMetered,
                    agyMetered = s.AgyAllowMetered,
                    orNoTraining = s.OpenRouterNoTraining,
                    autoOrder = s.AutoOrder,
                    checkUpdates = s.CheckUpdates,
                    slotOrder = s.SlotOrder == null ? new List<string>() : new List<string>(s.SlotOrder),
                    hiddenSlots = s.HiddenSlots == null ? new List<string>() : new List<string>(s.HiddenSlots),
                    captureKeys = s.CaptureKeys == null ? null : new Dictionary<string, string>(s.CaptureKeys),
                    captureAfter = s.CaptureAfter,
                    captureFolder = s.CaptureFolder,
                    captureFormat = s.CaptureFormat,
                    captureQuick = s.CaptureQuick,
                    captureCursor = s.CaptureCursor,
                    captureMagnifier = s.CaptureMagnifier,
                    captureAutoSave = s.CaptureAutoSave,
                    captureHistory = s.CaptureHistory,
                    captureAllScreens = s.CaptureAllScreens,
                    captureFixedW = s.CaptureFixedW,
                    captureFixedH = s.CaptureFixedH,
                    captureDelay = s.CaptureDelay,
                    zoomStart = s.CaptureZoomStart,
                    zoomSmooth = s.CaptureZoomSmooth,
                    zoomSoft = s.CaptureZoomSoft,
                    sayVoice = s.SayVoice ?? ""
                };
            }

            public bool Same(Choices o)
            {
                return menuShape == o.menuShape && uiStyle == o.uiStyle && uiMood == o.uiMood && triggerKey == o.triggerKey && (aiProvider ?? "none") == (o.aiProvider ?? "none")
                    && anySource == o.anySource && startWithWindows == o.startWithWindows && revealResult == o.revealResult
                    && claudeMetered == o.claudeMetered && agyMetered == o.agyMetered && orNoTraining == o.orNoTraining && autoOrder == o.autoOrder
                    && checkUpdates == o.checkUpdates
                    && CaptureKeys.Signature(captureKeys) == CaptureKeys.Signature(o.captureKeys)
                    && captureAfter == o.captureAfter && (captureFolder ?? "") == (o.captureFolder ?? "") && captureFormat == o.captureFormat
                    && captureQuick == o.captureQuick && captureCursor == o.captureCursor && captureMagnifier == o.captureMagnifier
                    && captureAutoSave == o.captureAutoSave && captureHistory == o.captureHistory && captureAllScreens == o.captureAllScreens
                    && captureFixedW == o.captureFixedW && captureFixedH == o.captureFixedH && captureDelay == o.captureDelay
                    && zoomStart == o.zoomStart && zoomSmooth == o.zoomSmooth && zoomSoft == o.zoomSoft
                    && sayVoice == o.sayVoice
                    && System.Linq.Enumerable.SequenceEqual(slotOrder, o.slotOrder)
                    && System.Linq.Enumerable.SequenceEqual(System.Linq.Enumerable.OrderBy(hiddenSlots, x => x), System.Linq.Enumerable.OrderBy(o.hiddenSlots, x => x));
            }

            public void ApplyTo(AppSettings s)
            {
                s.MenuShape = menuShape;
                s.UiStyle = uiStyle;
                s.UiMood = uiMood;
                s.TriggerKey = triggerKey;
                s.AiProvider = aiProvider;
                s.AnySource = anySource;
                s.StartWithWindows = startWithWindows;
                s.RevealResult = revealResult;
                s.ClaudeAllowMetered = claudeMetered;
                s.AgyAllowMetered = agyMetered;
                s.OpenRouterNoTraining = orNoTraining;
                s.AutoOrder = autoOrder;
                s.CheckUpdates = checkUpdates;
                s.SlotOrder = new List<string>(slotOrder);
                s.HiddenSlots = new List<string>(hiddenSlots);
                s.CaptureKeys = captureKeys == null ? null : new Dictionary<string, string>(captureKeys);
                s.CaptureAfter = captureAfter;
                s.CaptureFolder = captureFolder;
                s.CaptureFormat = captureFormat;
                s.CaptureQuick = captureQuick;
                s.CaptureCursor = captureCursor;
                s.CaptureMagnifier = captureMagnifier;
                s.CaptureAutoSave = captureAutoSave;
                s.CaptureHistory = captureHistory;
                s.CaptureAllScreens = captureAllScreens;
                s.CaptureFixedW = captureFixedW;
                s.CaptureFixedH = captureFixedH;
                s.CaptureDelay = captureDelay;
                s.CaptureZoomStart = zoomStart;
                s.CaptureZoomSmooth = zoomSmooth;
                s.CaptureZoomSoft = zoomSoft;
                s.SayVoice = sayVoice;
            }
        }

        static TextBlock FindSub(FrameworkElement head)
        {
            var dock = head as DockPanel;
            if (dock == null) return null;
            foreach (var c in dock.Children)
            {
                var words = c as StackPanel;
                if (words == null) continue;
                if (words.Children.Count > 1) return words.Children[1] as TextBlock;
                var t = Theme.MetaLabel("");
                t.FontSize = 13.5;
                t.Margin = new Thickness(0, 3, 0, 0);
                words.Children.Add(t);
                return t;
            }
            return null;
        }

        void UpdateHeadSub()
        {
            if (headSub == null) return;
            string k = s.TriggerKey;
            string open = "파일을 오른쪽 클릭 → 보내기 → '" + AppInfo.Name + "'으로도 열 수 있어요.";
            if (k == "Off") headSub.Text = Theme.Keep("파일을 오른쪽 클릭 → 보내기 → '" + AppInfo.Name + "'으로 메뉴를 열어요.");
            else headSub.Text = Theme.Keep("탐색기에서 파일을 끌다가 " + (k == "Ctrl" ? "Ctrl을" : k == "Q" ? "Q를" : "Shift를") + " 누르면 메뉴가 떠요. " + open);
        }

        // ── 메뉴 모양 ──

        UIElement ShapeSection()
        {
            var stack = new StackPanel();
            var grid = new UniformGrid { Columns = 4, Margin = new Thickness(-5, 0, -5, 0) };
            var shapes = new[]
            {
                new[] { "index", "색인" },
                new[] { "fan", "부채" },
                new[] { "wave", "물결" },
                new[] { "honeycomb", "벌집" }
            };
            foreach (var pair in shapes)
            {
                string id = pair[0];
                var tile = new StackPanel();
                var frame = new Border { Background = Theme.Desk, CornerRadius = new CornerRadius(12), Height = 96, Padding = new Thickness(6) };
                var img = new Image { Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                try { img.Source = MenuWindow.Preview(id, 1, new List<string>(), null, 0.6); }
                catch (Exception ex) { Log.Write("미리보기 실패: " + ex.GetType().Name); }
                frame.Child = img;
                tile.Children.Add(frame);
                var label = new DockPanel { Margin = new Thickness(4, 9, 2, 1) };
                if (id == "index")
                {
                    // 고른 칸은 바탕이 옅은 보라라서, 꼬리표는 흰 바탕 + 옅은 보라 테두리로 어느 쪽에서도 보이게
                    var tag = Theme.Tag("기본", Theme.Purple);
                    tag.Background = Theme.Sheet;
                    tag.BorderBrush = Theme.Purple.TintBrush;
                    tag.BorderThickness = new Thickness(1);
                    tag.Padding = new Thickness(7, 1, 7, 2);
                    DockPanel.SetDock(tag, Dock.Right);
                    label.Children.Add(tag);
                }
                var name = new TextBlock { Text = pair[1], VerticalAlignment = VerticalAlignment.Center };
                label.Children.Add(name);
                tile.Children.Add(label);
                var rb = new RadioButton { Style = Theme.GetStyle("Tile"), GroupName = "shape", Content = tile, Tag = Theme.Purple, Margin = new Thickness(5, 0, 5, 0) };
                rb.IsChecked = s.MenuShape == id;
                rb.Checked += delegate
                {
                    s.MenuShape = id;
                    Save();
                };
                grid.Children.Add(rb);
            }
            stack.Children.Add(grid);
            var tip = Theme.MetaLabel("메뉴를 띄운 채 숫자 키(1~9)로도 고를 수 있어요. Esc를 누르면 닫혀요.");
            tip.Margin = new Thickness(2, 14, 0, 0);
            stack.Children.Add(tip);
            return stack;
        }

        // ── 화면 스타일과 색감(Look.cs). 고른 것은 다시 켤 때 보인다 ──

        readonly List<KeyValuePair<UiStyle, Border>> stylePreviews = new List<KeyValuePair<UiStyle, Border>>();
        TextBlock moodName;
        FrameworkElement lookNote;

        UIElement StyleSection()
        {
            var stack = new StackPanel();
            var grid = new UniformGrid { Columns = 3, Margin = new Thickness(-5, 0, -5, 0) };
            var mood = Look.MoodOf(s.UiMood);
            foreach (var st in Look.Styles)
            {
                var pick = st;
                var tile = new StackPanel();
                var frame = new Border { Child = Look.Preview(st, mood) };
                stylePreviews.Add(new KeyValuePair<UiStyle, Border>(st, frame));
                tile.Children.Add(frame);
                var label = new DockPanel { Margin = new Thickness(4, 9, 2, 0) };
                if (st == Look.Styles[0])
                {
                    var tag = Theme.Tag("기본", Theme.Purple);
                    tag.Background = Theme.Sheet;
                    tag.BorderBrush = Theme.Purple.TintBrush;
                    tag.BorderThickness = new Thickness(1);
                    tag.Padding = new Thickness(7, 1, 7, 2);
                    DockPanel.SetDock(tag, Dock.Right);
                    label.Children.Add(tag);
                }
                label.Children.Add(new TextBlock { Text = st.Name, VerticalAlignment = VerticalAlignment.Center });
                tile.Children.Add(label);
                var desc = Theme.MetaLabel(st.Desc);
                desc.Margin = new Thickness(4, 3, 2, 2);
                tile.Children.Add(desc);
                var rb = new RadioButton { Style = Theme.GetStyle("Tile"), GroupName = "uistyle", Content = tile, Tag = Theme.Purple, Margin = new Thickness(5, 0, 5, 10) };
                rb.IsChecked = Look.StyleOf(s.UiStyle) == st;
                rb.Checked += delegate
                {
                    s.UiStyle = pick.Id;
                    Save();
                    ShowLookNote();
                };
                grid.Children.Add(rb);
            }
            stack.Children.Add(grid);

            var head = new DockPanel { Margin = new Thickness(2, 10, 0, 10) };
            moodName = Theme.MetaLabel("");
            moodName.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(moodName, Dock.Right);
            head.Children.Add(moodName);
            head.Children.Add(Theme.Text("색감", 14.5, FontWeights.Bold, Theme.Ink));
            stack.Children.Add(head);
            var swatches = new WrapPanel();
            swatches.Children.Add(MoodSwatch(null));
            foreach (var m in Look.Moods) swatches.Children.Add(MoodSwatch(m));
            stack.Children.Add(swatches);
            ShowMoodName();

            lookNote = Theme.Note("고른 스타일·색감은 바꿈을 다시 켜면 보여요. [설정 완료]를 누르면 지금 다시 켤지 물어봐요.", Theme.Purple);
            stack.Children.Add(Spaced(lookNote, 14));
            ShowLookNote();
            return stack;
        }

        FrameworkElement MoodSwatch(UiMood m)
        {
            var rb = new RadioButton
            {
                Style = Theme.GetStyle("Swatch"),
                GroupName = "uimood",
                Background = Theme.Frozen(m == null ? Theme.Hex(0xF6F3EE) : m.Color),
                ToolTip = m == null ? "기본 색감" : m.Name,
                IsChecked = Look.MoodOf(s.UiMood) == m
            };
            System.Windows.Automation.AutomationProperties.SetName(rb, m == null ? "기본 색감" : m.Name);
            rb.Checked += delegate
            {
                s.UiMood = m == null ? "" : m.Id;
                Save();
                foreach (var pair in stylePreviews) pair.Value.Child = Look.Preview(pair.Key, m);
                ShowMoodName();
                ShowLookNote();
            };
            var label = Theme.MetaLabel(m == null ? "기본" : m.Name);
            label.FontSize = 12;
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var cell = new StackPanel { Width = 62, Margin = new Thickness(0, 0, 4, 8) };
            rb.HorizontalAlignment = HorizontalAlignment.Center;
            cell.Children.Add(rb);
            cell.Children.Add(label);
            return cell;
        }

        void ShowMoodName()
        {
            var m = Look.MoodOf(s.UiMood);
            if (moodName != null) moodName.Text = "고른 색감: " + (m == null ? "기본" : m.Name);
        }

        void ShowLookNote()
        {
            if (lookNote != null) lookNote.Visibility = Look.Pending(s) ? Visibility.Visible : Visibility.Collapsed;
        }

        // ── 메뉴 칸: 보이기·차례 ──

        StackPanel slotList;

        UIElement SlotSection()
        {
            var stack = new StackPanel();
            stack.Children.Add(Theme.Body("끈 파일에 맞는 칸만 메뉴에 나와요. 안 쓰는 칸은 끄고, 화살표로 차례를 바꿀 수 있어요."));
            slotList = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            stack.Children.Add(slotList);
            var auto = Theme.Switch("자주 쓰는 칸을 저절로 앞으로", "켜 두면 화살표로 정한 차례 대신 많이 쓴 칸부터 나와요.", s.AutoOrder, delegate (bool on)
            {
                s.AutoOrder = on;
                Save();
                RefreshSlots();
            });
            stack.Children.Add(Spaced(auto, 16));
            var tip = Theme.MetaLabel("메뉴에서 고를 거리를 오른쪽 단추로 누르면 즐겨찾기에 들어가요(3개까지).");
            tip.Margin = new Thickness(2, 12, 0, 0);
            stack.Children.Add(tip);
            RefreshSlots();
            return stack;
        }

        List<MenuAction> SlotsInOrder()
        {
            var order = s.SlotOrder ?? new List<string>();
            return System.Linq.Enumerable.ToList(System.Linq.Enumerable.OrderBy(System.Linq.Enumerable.Where(MenuAction.All, a => !a.IsSettings), a =>
            {
                int i = order.IndexOf(a.Id);
                return i >= 0 ? i : 1000 + MenuAction.All.IndexOf(a);
            }));
        }

        // 시험(/selftest-tools update)에서만 쓴다
        internal List<string> SlotIdsForTest()
        {
            var ids = new List<string>();
            foreach (var a in SlotsInOrder()) ids.Add(a.Id);
            return ids;
        }

        internal List<CheckBox> SlotSwitchesForTest()
        {
            var boxes = new List<CheckBox>();
            foreach (UIElement row in slotList.Children) boxes.Add((CheckBox)((DockPanel)row).Children[0]);
            return boxes;
        }

        internal void MoveSlot(int index, int delta)
        {
            var ids = new List<string>();
            foreach (var a in SlotsInOrder()) ids.Add(a.Id);
            int to = index + delta;
            if (to < 0 || to >= ids.Count) return;
            string id = ids[index];
            ids[index] = ids[to];
            ids[to] = id;
            s.SlotOrder = ids;
            Save();
            RefreshSlots();
        }

        Button SlotArrow(string glyph, string tip, bool enabled, Action click)
        {
            var b = new Button { Style = Theme.GetStyle("Quiet"), Width = 34, Height = 34, Padding = new Thickness(0), ToolTip = tip, IsEnabled = enabled, Content = Theme.Glyph(glyph, 15, enabled ? Theme.Ink2 : Theme.Line2, 2) };
            b.Click += delegate { click(); };
            return b;
        }

        void RefreshSlots()
        {
            slotList.Children.Clear();
            var list = SlotsInOrder();
            if (s.HiddenSlots == null) s.HiddenSlots = new List<string>();
            for (int i = 0; i < list.Count; i++)
            {
                var a = list[i];
                int at = i;
                var row = new DockPanel { Margin = new Thickness(0, i == 0 ? 0 : 8, 0, 0) };
                bool shown = !s.HiddenSlots.Contains(a.Id);
                var toggle = Theme.Switch("", null, shown, delegate (bool on)
                {
                    if (on) s.HiddenSlots.Remove(a.Id);
                    else if (s.HiddenSlots.Count < list.Count - 1) s.HiddenSlots.Add(a.Id);
                    else
                    {
                        // 칸이 하나도 안 남게 할 수는 없다
                        Dispatcher.BeginInvoke(new Action(RefreshSlots));
                        return;
                    }
                    Save();
                });
                toggle.Margin = new Thickness(8, 0, 0, 0);
                toggle.VerticalAlignment = VerticalAlignment.Center;
                toggle.ToolTip = "메뉴에 보이기";
                DockPanel.SetDock(toggle, Dock.Right);
                row.Children.Add(toggle);
                bool manual = !s.AutoOrder;
                var down = SlotArrow("chevdown", "뒤로", manual && i < list.Count - 1, delegate { MoveSlot(at, 1); });
                DockPanel.SetDock(down, Dock.Right);
                row.Children.Add(down);
                var up = SlotArrow("up", "앞으로", manual && i > 0, delegate { MoveSlot(at, -1); });
                DockPanel.SetDock(up, Dock.Right);
                row.Children.Add(up);
                var chip = Theme.GlyphChip(a.Id, Theme.HueOf(a.Id), 34);
                chip.Margin = new Thickness(0, 0, 12, 0);
                DockPanel.SetDock(chip, Dock.Left);
                row.Children.Add(chip);
                var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                words.Children.Add(Theme.Text(a.Label, 14.5, FontWeights.Bold, Theme.Ink));
                words.Children.Add(Theme.MetaLabel(a.Hint));
                row.Children.Add(words);
                slotList.Children.Add(row);
            }
        }

        // ── 메뉴를 띄우는 키 ──

        UIElement KeySection()
        {
            // 무슨 키인지·어떻게 뜨는지는 쪽 머리 설명(UpdateHeadSub)이 키에 맞춰 알려 준다
            var stack = new StackPanel();
            var grid = new UniformGrid { Columns = 4, Margin = new Thickness(-5, 0, -5, 0) };
            var keys = new[] { new[] { "Shift", "Shift" }, new[] { "Ctrl", "Ctrl" }, new[] { "Q", "Q" }, new[] { "Off", "끄기" } };
            foreach (var pair in keys)
            {
                string id = pair[0];
                var rb = new RadioButton { Style = Theme.GetStyle("Chip"), GroupName = "key", Content = pair[1], Tag = Theme.Orange, Margin = new Thickness(5, 0, 5, 0) };
                rb.IsChecked = s.TriggerKey == id;
                rb.Checked += delegate
                {
                    s.TriggerKey = id;
                    UpdateHeadSub();
                    Save();
                };
                grid.Children.Add(rb);
            }
            stack.Children.Add(grid);
            var any = Theme.Switch("탐색기 말고 다른 프로그램에서 끌 때도 띄우기", "메일·메신저에서 파일을 끌 때도 메뉴가 떠요.", s.AnySource, delegate (bool on)
            {
                s.AnySource = on;
                Save();
            });
            any.Margin = new Thickness(0, 18, 0, 0);
            stack.Children.Add(any);
            return stack;
        }

        // ── AI 연결 ──

        UIElement AiSection()
        {
            // 어디에 쓰는지는 쪽 머리 설명에 있다
            var stack = new StackPanel();
            var list = new StackPanel();
            stack.Children.Add(list);

            var none = AddRow(list, "none", "쓰지 않음", "문서를 밖으로 보내지 않아요. 글자 뽑기도 이 PC 안에서만 해요.", null, Theme.Slate);
            none.Details.Children.Clear();

            var claude = AddRow(list, Ai.ClaudeId, "Claude", "Claude Pro·Max 구독 · 이 PC의 Claude Code로", "구독", Theme.Orange);
            ClaudeDetails(claude.Details);

            var gpt = AddRow(list, Ai.ChatGptId, "ChatGPT", "ChatGPT Plus·Pro 요금제 · OpenAI 로그인", "구독", Theme.Green);
            ChatGptDetails(gpt.Details);

            var agy = AddRow(list, Ai.AgyId, "Antigravity", "구글 계정의 Gemini · 이 PC의 Antigravity CLI로", "시험", Theme.Teal);
            AgyDetails(agy.Details);

            var gemini = AddRow(list, Ai.GeminiId, "Gemini", "Google AI Studio 키 · 무료 키도 돼요", "키", Theme.Blue);
            GeminiDetails(gemini.Details);

            var or = AddRow(list, Ai.OpenRouterId, "OpenRouter", "무료 AI 모델 · OpenRouter 로그인", "무료", Theme.Purple);
            OpenRouterDetails(or.Details);

            foreach (var r in rows) r.Refresh(false);
            return stack;
        }

        ProviderRow AddRow(StackPanel list, string id, string name, string sub, string tag, Hue hue)
        {
            var row = new ProviderRow(id, name, sub, tag, hue);
            row.Margin = new Thickness(0, 0, 0, 10);
            row.Radio.IsChecked = (s.AiProvider ?? "none") == id;
            row.Radio.Checked += delegate
            {
                if (loading) return;
                s.AiProvider = id;
                Save();
                if (id != Ai.GeminiId) StopGeminiWatch();
                foreach (var r in rows) r.Refresh(true);
                RefreshAi();
            };
            row.Radio.Unchecked += delegate { row.Refresh(true); };
            rows.Add(row);
            list.Children.Add(row);
            return row;
        }

        static TextBlock DetailText(string text)
        {
            var t = Theme.Body(text);
            t.FontSize = 14;
            t.Margin = new Thickness(0, 10, 0, 0);
            return t;
        }

        static FrameworkElement Spaced(FrameworkElement e, double top)
        {
            e.Margin = new Thickness(0, top, 0, 0);
            return e;
        }

        void ClaudeDetails(StackPanel d)
        {
            claudePill = new StatusPill();
            d.Children.Add(claudePill);
            d.Children.Add(DetailText("이 PC에 설치된 Claude Code에 선생님의 Claude 구독으로 로그인해 두면 이어 써요. 로그인은 Anthropic 화면에서 하고, 이 프로그램은 로그인 정보를 보거나 저장하지 않아요."));
            claudeLogin = Theme.MakeButton("로그인 창 열기", "Line");
            claudeLogin.Click += delegate
            {
                if (!ClaudeCode.OpenLogin()) claudePill.Set("로그인 창을 열지 못했어요", Theme.Coral);
                else claudePill.Set("로그인 창에서 마친 뒤 [다시 확인]을 눌러 주세요", Theme.Orange);
            };
            claudeRecheck = Theme.MakeButton("다시 확인", "Quiet");
            claudeRecheck.Click += delegate
            {
                ClaudeCode.Forget();
                RefreshAi();
            };
            claudeInstall = Theme.MakeButton("설치 방법", "Line");
            claudeInstall.Click += delegate { ShowInstallHelp(); };
            d.Children.Add(Spaced(Theme.ButtonRow(claudeInstall, claudeLogin, claudeRecheck), 14));
            ClaudeButtons(true, true);   // 확인이 끝날 때까지는 [다시 확인]만
            var metered = Theme.Switch("구독이 아닌 계정(쓴 만큼 요금)이어도 쓰기", "켜면 Anthropic 요금이 나갈 수 있어요.", s.ClaudeAllowMetered, delegate (bool on)
            {
                s.ClaudeAllowMetered = on;
                Save();
            });
            d.Children.Add(Spaced(metered, 16));
        }

        void AgyDetails(StackPanel d)
        {
            agyPill = new StatusPill();
            d.Children.Add(agyPill);
            d.Children.Add(DetailText("구글이 만든 Antigravity CLI(agy)를 이 PC에 깔고 구글 계정으로 로그인해 두면, 그 계정의 Gemini 사용량으로 이어 써요. 무료 계정도 돼요. 로그인은 구글 화면에서 하고, 이 프로그램은 로그인 정보를 보거나 저장하지 않아요."));
            agyLogin = Theme.MakeButton("로그인 창 열기", "Line");
            agyLogin.Click += delegate
            {
                if (!Antigravity.OpenLogin()) agyPill.Set("로그인 창을 열지 못했어요", Theme.Coral);
                else agyPill.Set("로그인 창에서 마친 뒤 [다시 확인]을 눌러 주세요", Theme.Orange);
            };
            agyRecheck = Theme.MakeButton("다시 확인", "Quiet");
            agyRecheck.Click += delegate
            {
                Antigravity.Forget();
                RefreshAi();
            };
            agyInstall = Theme.MakeButton("설치 방법", "Line");
            agyInstall.Click += delegate { ShowAgyInstall(); };
            d.Children.Add(Spaced(Theme.ButtonRow(agyInstall, agyLogin, agyRecheck), 14));
            AgyButtons(true, true);   // 확인이 끝날 때까지는 [다시 확인]만
            var metered = Theme.Switch("요금제를 확인하지 못한 계정이어도 쓰기", "켜면 Google 요금이 나갈 수 있어요.", s.AgyAllowMetered, delegate (bool on)
            {
                s.AgyAllowMetered = on;
                Save();
            });
            d.Children.Add(Spaced(metered, 16));
            // 쓰지 말라는 말로 읽히지 않게: 허용된 방법이라는 것을 먼저 차분히 알리고(알림 상자), 보낸 내용의 쓰임은 다른 연결과 같은 경고 상자로 짧게.
            d.Children.Add(Spaced(Theme.Note("Google이 허용한 방법으로 연결해요. 구글의 공식 Antigravity CLI를 고치지 않고 그대로 부르는 방식이라, 지금 Google 약관 안에서 쓰는 거예요. Google이 규정을 바꾸면 이 연결은 쓸 수 없게 될 수 있어요.", Theme.Teal), 14));
            d.Children.Add(Spaced(Theme.Warning("보낸 내용은 Google 제품 개선에 쓰이고 사람이 볼 수도 있어요. 만 18세 이상 개인 구글 계정으로 써 주세요. 학교 계정은 안 될 수 있어요."), 10));
        }

        void ChatGptDetails(StackPanel d)
        {
            gptPill = new StatusPill();
            d.Children.Add(gptPill);
            d.Children.Add(DetailText("브라우저에서 OpenAI 로그인 화면이 열려요. Plus·Pro 요금제가 있어야 하고, 쓴 만큼 ChatGPT 사용량에서 빠져요. 이 프로그램은 비밀번호를 보지 않아요."));
            gptSignIn = Theme.MakeButton("ChatGPT로 계속하기", "Primary");
            gptSignIn.Click += delegate { StartChatGptSignIn(); };
            gptCancel = Theme.MakeButton("취소", "Line");
            gptCancel.Click += delegate { gptCancelled = true; };
            gptUsage = Theme.MakeButton("사용량 보기", "Line");
            gptUsage.Click += delegate { Open(ChatGpt.UsagePage); };
            gptSignOut = Theme.MakeButton("로그아웃", "Quiet");
            gptSignOut.Click += delegate
            {
                gptSignOut.IsEnabled = false;
                gptPill.Set("로그아웃하는 중", Theme.Slate);
                Task.Run(() => ChatGpt.SignOut()).ContinueWith(t => Dispatcher.BeginInvoke(new Action(delegate
                {
                    gptSignOut.IsEnabled = true;
                    if (!IsLoaded) return;
                    ShowChatGpt();
                    // OpenAI 쪽 연결 해제를 확인하지 못했으면(인터넷이 끊겼을 때 등) 그렇게 알린다. 이 PC의 로그인은 이미 지웠다.
                    string notice = t.IsFaulted ? ChatGpt.SignOutUnconfirmed : t.Result;
                    if (notice != null) Dialog.Ask(this, Theme.Orange, "box", "이 PC에서는 로그아웃했어요", notice, null, "확인");
                })));
            };
            d.Children.Add(Spaced(Theme.ButtonRow(gptSignIn, gptCancel, gptUsage, gptSignOut), 14));
        }

        void StartChatGptSignIn()
        {
            if (gptBusy) return;
            gptBusy = true;
            gptCancelled = false;
            ShowChatGpt();
            gptPill.Set("브라우저에서 로그인을 마쳐 주세요", Theme.Orange);
            Task.Run(() =>
            {
                string failure;
                bool ok = ChatGpt.SignIn(() => gptCancelled, out failure);
                return new KeyValuePair<bool, string>(ok, failure);
            }).ContinueWith(t => Dispatcher.BeginInvoke(new Action(delegate
            {
                gptBusy = false;
                if (!IsLoaded) return;
                bool ok = !t.IsFaulted && t.Result.Key;
                string failure = t.IsFaulted ? "로그인하지 못했어요." : t.Result.Value;
                ShowChatGpt();
                if (ok)
                {
                    Activate();
                    if (ChatGpt.TakeFirstNotice())
                    {
                        int pick = Dialog.Ask(this, Theme.Green, "check", "ChatGPT 요금제를 사용하고 있어요",
                            "AI로 글자를 뽑으면 선생님의 ChatGPT 요금제 사용량에서 빠져요. 남은 사용량은 chatgpt.com의 설정 → 사용량에서 볼 수 있어요.",
                            null, "사용량 보기", "확인");
                        if (pick == 0) Open(ChatGpt.UsagePage);
                    }
                }
                else if (failure != null) gptPill.Set(failure, Theme.Coral);
            })));
        }

        void ShowChatGpt()
        {
            bool signedIn = Demo ? DemoSignedIn("chatgpt") : ChatGpt.SignedIn;
            gptSignIn.Visibility = !gptBusy && !signedIn ? Visibility.Visible : Visibility.Collapsed;
            gptCancel.Visibility = gptBusy ? Visibility.Visible : Visibility.Collapsed;
            gptUsage.Visibility = !gptBusy && signedIn ? Visibility.Visible : Visibility.Collapsed;
            gptSignOut.Visibility = !gptBusy && signedIn ? Visibility.Visible : Visibility.Collapsed;
            if (gptBusy) return;
            if (signedIn)
            {
                string who = Demo ? null : ChatGpt.Account;
                gptPill.Set(who == null ? "연결됨 · ChatGPT 요금제를 쓰고 있어요" : "연결됨 · " + who, Theme.Green);
            }
            else gptPill.Set("로그인이 필요해요", Theme.Orange);
        }

        void GeminiDetails(StackPanel d)
        {
            geminiPill = new StatusPill();
            d.Children.Add(geminiPill);

            // 키 받기: 키가 없을 때, 또는 [다른 키 넣기]를 눌렀을 때만
            var entry = new StackPanel();
            entry.Children.Add(DetailText("1. [키 받으러 가기]를 누르고 구글에 로그인해요.\n2. 구글 화면에서 키를 만들고 복사 단추를 눌러요.\n3. 복사하면 바꿈이 알아서 넣고 확인해요."));
            geminiGet = Theme.MakeButton("키 받으러 가기", "Primary");
            geminiGet.Click += delegate { StartGeminiWatch(); };
            geminiStop = Theme.MakeButton("기다리기 멈추기", "Line");
            geminiStop.Click += delegate
            {
                StopGeminiWatch();
                ShowGemini();
            };
            var pasteToggle = Theme.MakeButton("키를 직접 넣을게요", "Quiet");
            pasteToggle.Click += delegate
            {
                geminiPaste.Visibility = geminiPaste.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
                if (geminiPaste.Visibility == Visibility.Visible) geminiBox.Focus();
            };
            geminiKeep = Theme.MakeButton("취소", "Quiet");
            geminiKeep.Click += delegate
            {
                geminiPaste.Visibility = Visibility.Collapsed;
                geminiBox.Password = "";
                geminiEntryOpen = false;
                ShowGemini();
            };
            entry.Children.Add(Spaced(Theme.ButtonRow(geminiGet, geminiStop, pasteToggle, geminiKeep), 14));

            // 직접 넣는 곳. 키 칸에는 오른쪽 클릭 메뉴가 없어서 [붙여넣기]를 따로 둔다.
            var paste = new StackPanel { Visibility = Demo && DemoSignedIn("pastekey") ? Visibility.Visible : Visibility.Collapsed };
            var label = Theme.Text("Gemini API 키", 13, FontWeights.Bold, Theme.Ink2);
            label.Margin = new Thickness(0, 14, 0, 7);
            paste.Children.Add(label);
            var line = new DockPanel();
            var save = Theme.MakeButton("저장", "Quiet");
            save.Margin = new Thickness(4, 0, 0, 0);
            DockPanel.SetDock(save, Dock.Right);
            line.Children.Add(save);
            var pasteNow = Theme.MakeButton("붙여넣기", "Line");
            pasteNow.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(pasteNow, Dock.Right);
            line.Children.Add(pasteNow);
            geminiBox = new PasswordBox { Style = Theme.GetStyle("Field") };
            line.Children.Add(geminiBox);
            paste.Children.Add(line);
            paste.Children.Add(Spaced(LinkLine("키 만들기: ", "aistudio.google.com/apikey", Gemini.KeyPage), 8));
            pasteNow.Click += delegate
            {
                string copied;
                TryReadCopied(out copied);
                if (!GeminiCopied(copied)) geminiPill.Set("복사해 둔 글이 Gemini 키 모양이 아니에요. 구글 화면에서 키를 다시 복사해 주세요", Theme.Coral);
            };
            save.Click += delegate
            {
                string k = Web.CleanSecret(geminiBox.Password);
                if (k == null)
                {
                    geminiPill.Set("키 모양이 맞지 않아요. AI Studio에서 복사한 키를 그대로 붙여 넣어 주세요", Theme.Coral);
                    return;
                }
                TakeGeminiKey(k);
            };
            geminiBox.PasswordChanged += delegate
            {
                // 한 번에 들어온 글(붙여넣기)이 키 모양이면 [저장]을 기다리지 않는다
                int before = geminiBoxLength;
                string now = geminiBox.Password;
                geminiBoxLength = now.Length;
                if (now.Length - before >= 20) Dispatcher.BeginInvoke(new Action(delegate { GeminiCopied(now); }));
            };
            geminiPaste = paste;
            entry.Children.Add(paste);
            entry.Children.Add(Spaced(Theme.Note("구글 로그인 정보는 바꿈에 들어오지 않아요. 구글이 앱에 쓰라고 안내한 API 키만 써요. 기다리는 동안 복사한 글은 키 모양인지만 보고, 저장하거나 보내지 않아요.", Theme.Blue), 14));
            geminiEntry = entry;
            d.Children.Add(entry);

            // 키가 저장돼 있을 때의 단추들
            var check = Theme.MakeButton("키 확인", "Line");
            check.Click += delegate { CheckGeminiKey(); };
            var change = Theme.MakeButton("다른 키 넣기", "Quiet");
            change.Click += delegate
            {
                geminiEntryOpen = true;
                ShowGemini();
            };
            var clear = Theme.MakeButton("지우기", "Quiet");
            clear.Click += delegate
            {
                s.GeminiKey = "";
                Save();
                geminiEntryOpen = false;
                ShowGemini();
            };
            geminiSaved = Spaced(Theme.ButtonRow(check, change, clear), 14);
            d.Children.Add(geminiSaved);
            geminiEntryOpen = Demo && DemoSignedIn("changekey");
            d.Children.Add(Spaced(Theme.Warning("무료 키로 보낸 내용은 Google 서비스 개선에 쓰이고 사람이 볼 수도 있어요. 만 18세 이상만 쓸 수 있고, 결제를 연결한 프로젝트의 키는 요금이 나갈 수 있어요. 키는 다른 사람과 나눠 쓰지 마세요."), 14));
        }

        void ShowGemini()
        {
            geminiTicket++;   // 진행 중인 키 확인의 결과는 이제 보이지 않게
            bool has = Demo ? DemoSignedIn("gemini") : !string.IsNullOrEmpty(s.GeminiKey);
            bool waiting = Demo ? DemoSignedIn("waitkey") : geminiWatch != null;
            bool open = !has || geminiEntryOpen;
            geminiEntry.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            geminiSaved.Visibility = has && !open ? Visibility.Visible : Visibility.Collapsed;
            geminiGet.Visibility = waiting ? Visibility.Collapsed : Visibility.Visible;
            geminiStop.Visibility = waiting ? Visibility.Visible : Visibility.Collapsed;
            geminiKeep.Visibility = has && !waiting ? Visibility.Visible : Visibility.Collapsed;
            if (waiting) geminiPill.Set("구글 화면에서 키를 복사하면 바로 넣어요", Theme.Orange);
            else if (has) geminiPill.Set("키 저장됨 · 이 PC의 내 계정에서만 풀리게 암호화", Theme.Green);
            else geminiPill.Set("저장된 키가 없어요", Theme.Orange);
        }

        /// [키 받으러 가기]: 구글의 키 화면을 열고, 키가 복사되기를 최대 10분 기다린다.
        /// 이 단추를 누른 뒤에만, 복사한 글이 바뀔 때만 읽고, 키 모양이 아니면 바로 버린다.
        void StartGeminiWatch()
        {
            if (geminiWatch != null) return;
            string copied;
            TryReadCopied(out copied);
            string ready = Gemini.FindKey(copied);
            if (ready != null && ready != s.GeminiKey)
            {
                TakeGeminiKey(ready);   // 이미 복사해 둔 키면 브라우저를 열 것 없이 바로
                return;
            }
            geminiClipSeq = GetClipboardSequenceNumber();
            geminiWatchUntil = DateTime.UtcNow.AddMinutes(10);
            geminiWatch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            geminiWatch.Tick += delegate { GeminiWatchTick(); };
            geminiWatch.Start();
            ShowGemini();
            Open(Gemini.KeyPage);
        }

        void StopGeminiWatch()
        {
            if (geminiWatch == null) return;
            geminiWatch.Stop();
            geminiWatch = null;
        }

        void GeminiWatchTick()
        {
            if (DateTime.UtcNow > geminiWatchUntil)
            {
                StopGeminiWatch();
                ShowGemini();
                geminiPill.Set("10분 동안 복사한 키가 없어서 기다리기를 멈췄어요. [키 받으러 가기]를 다시 눌러 주세요", Theme.Orange);
                return;
            }
            uint now = GetClipboardSequenceNumber();
            if (now == geminiClipSeq) return;
            string copied;
            if (!TryReadCopied(out copied)) return;   // 다른 프로그램이 쓰는 중이면 다음 차례에 다시 본다
            geminiClipSeq = now;
            if (GeminiCopied(copied)) BringForward();
        }

        /// 복사한 글이 키 모양이면 넣고 true. 아니면 아무것도 남기지 않고 false.
        public bool GeminiCopied(string copied)
        {
            string k = Gemini.FindKey(copied);
            if (k == null) return false;
            TakeGeminiKey(k);
            return true;
        }

        /// 키를 저장하고, 복사해 둔 키를 지우고, 구글에 쓸 수 있는 키인지 바로 확인한다.
        void TakeGeminiKey(string k)
        {
            StopGeminiWatch();
            s.GeminiKey = k;
            Save();
            ForgetCopiedKey(k);
            geminiBox.Password = "";
            geminiPaste.Visibility = Visibility.Collapsed;
            geminiEntryOpen = false;
            ShowGemini();
            CheckGeminiKey();
        }

        void CheckGeminiKey()
        {
            string k = s.GeminiKey;
            if (string.IsNullOrEmpty(k))
            {
                geminiPill.Set("먼저 키를 저장해 주세요", Theme.Orange);
                return;
            }
            if (Demo)
            {
                geminiPill.Set("키가 맞아요 · 쓸 수 있어요", Theme.Green);
                return;
            }
            int ticket = ++geminiTicket;
            geminiPill.Set("확인 중", Theme.Slate);
            Task.Run(() => Gemini.CheckKey(k)).ContinueWith(t => Dispatcher.BeginInvoke(new Action(delegate
            {
                if (ticket != geminiTicket) return;
                string problem = t.IsFaulted ? "확인하지 못했어요" : t.Result;
                if (problem == null) geminiPill.Set("키가 맞아요 · 쓸 수 있어요", Theme.Green);
                else geminiPill.Set(problem, Theme.Coral);
            })));
        }

        /// 복사해 둔 글을 읽는다. 다른 프로그램이 쓰고 있어 못 읽으면 false.
        static bool TryReadCopied(out string text)
        {
            text = null;
            try
            {
                if (Clipboard.ContainsText()) text = Clipboard.GetText();
                return true;
            }
            catch { return false; }
        }

        /// 넣은 키가 복사해 둔 글로 남아 있으면 지운다. 그 사이 다른 글을 복사했으면 건드리지 않는다.
        static void ForgetCopiedKey(string k)
        {
            if (Demo) return;
            string copied;
            if (!TryReadCopied(out copied) || Gemini.FindKey(copied) != k) return;
            try { Clipboard.Clear(); }
            catch { }
        }

        /// 브라우저 뒤에 가려진 설정 창을 앞으로 꺼내 결과가 보이게 한다.
        void BringForward()
        {
            try
            {
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                Topmost = true;
                Topmost = false;
                Activate();
            }
            catch { }
        }

        void OpenRouterDetails(StackPanel d)
        {
            orPill = new StatusPill();
            d.Children.Add(orPill);
            d.Children.Add(DetailText("OpenRouter 계정으로 무료 AI 모델을 써요. 하루 50번까지 무료이고, 붐비는 모델은 건너뛰어 다른 무료 모델로 읽어요."));
            orConnect = Theme.MakeButton("OpenRouter로 연결", "Primary");
            orConnect.Click += delegate { StartOpenRouterSignIn(); };
            orCancel = Theme.MakeButton("취소", "Line");
            orCancel.Click += delegate { orCancelled = true; };
            orDisconnect = Theme.MakeButton("연결 끊기", "Line");
            orDisconnect.Click += delegate
            {
                s.OpenRouterKey = "";
                Save();
                ShowOpenRouter();
            };
            orPasteToggle = Theme.MakeButton("키를 직접 넣을게요", "Quiet");
            orPasteToggle.Click += delegate
            {
                orPasteArea.Visibility = orPasteArea.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
                if (orPasteArea.Visibility == Visibility.Visible) orBox.Focus();
            };
            d.Children.Add(Spaced(Theme.ButtonRow(orConnect, orCancel, orDisconnect, orPasteToggle), 14));

            var paste = new StackPanel { Visibility = Visibility.Collapsed };
            var label = Theme.Text("OpenRouter API 키", 13, FontWeights.Bold, Theme.Ink2);
            label.Margin = new Thickness(0, 14, 0, 7);
            paste.Children.Add(label);
            var line = new DockPanel();
            var save = Theme.MakeButton("저장", "Line");
            save.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(save, Dock.Right);
            line.Children.Add(save);
            orBox = new PasswordBox { Style = Theme.GetStyle("Field") };
            line.Children.Add(orBox);
            paste.Children.Add(line);
            paste.Children.Add(Spaced(LinkLine("키 만들기: ", "openrouter.ai/settings/keys", OpenRouter.KeysPage), 8));
            save.Click += delegate
            {
                string k = OpenRouter.CleanKey(orBox.Password);
                if (k == null)
                {
                    orPill.Set("OpenRouter 키 모양이 아니에요. Keys 화면에서 만든 키(sk-or-로 시작)를 그대로 붙여 넣어 주세요", Theme.Coral);
                    return;
                }
                orPill.Set("키 확인 중", Theme.Slate);
                Task.Run(() => OpenRouter.CheckKey(k)).ContinueWith(t => Dispatcher.BeginInvoke(new Action(delegate
                {
                    string problem = t.IsFaulted ? "확인하지 못했어요" : t.Result;
                    if (problem != null)
                    {
                        orPill.Set(problem, Theme.Coral);
                        return;
                    }
                    s.OpenRouterKey = k;
                    Save();
                    orBox.Password = "";
                    orPasteArea.Visibility = Visibility.Collapsed;
                    ShowOpenRouter();
                })));
            };
            orPasteArea = paste;
            d.Children.Add(paste);

            var privacy = Theme.Switch("기록·학습하지 않는 곳으로만 보내기", "켜면 쓸 수 있는 무료 모델이 줄어요.", s.OpenRouterNoTraining, delegate (bool on)
            {
                s.OpenRouterNoTraining = on;
                Save();
            });
            d.Children.Add(Spaced(privacy, 16));
            d.Children.Add(Spaced(Theme.Warning("무료 모델은 그 모델을 운영하는 회사가 보낸 내용을 기록하거나 학습에 쓸 수 있어요. 학생 개인정보가 담긴 문서는 보내지 마세요."), 14));
        }

        void StartOpenRouterSignIn()
        {
            if (orBusy) return;
            orBusy = true;
            orCancelled = false;
            ShowOpenRouter();
            orPill.Set("브라우저에서 로그인을 마쳐 주세요", Theme.Orange);
            Task.Run(() =>
            {
                string failure;
                string key = OpenRouter.SignIn(() => orCancelled, out failure);
                return new KeyValuePair<string, string>(key, failure);
            }).ContinueWith(t => Dispatcher.BeginInvoke(new Action(delegate
            {
                orBusy = false;
                if (!IsLoaded) return;
                string key = t.IsFaulted ? null : t.Result.Key;
                string failure = t.IsFaulted ? "연결하지 못했어요." : t.Result.Value;
                if (key != null)
                {
                    s.OpenRouterKey = key;
                    Save();
                    Activate();
                }
                ShowOpenRouter();
                if (key == null && failure != null) orPill.Set(failure, Theme.Coral);
            })));
        }

        void ShowOpenRouter()
        {
            bool has = Demo ? DemoSignedIn("openrouter") : !string.IsNullOrEmpty(s.OpenRouterKey);
            orConnect.Visibility = !orBusy && !has ? Visibility.Visible : Visibility.Collapsed;
            orCancel.Visibility = orBusy ? Visibility.Visible : Visibility.Collapsed;
            orDisconnect.Visibility = !orBusy && has ? Visibility.Visible : Visibility.Collapsed;
            orPasteToggle.Visibility = !orBusy && !has ? Visibility.Visible : Visibility.Collapsed;
            if (has) orPasteArea.Visibility = Visibility.Collapsed;
            if (orBusy) return;
            if (!has)
            {
                orPill.Set("연결이 필요해요", Theme.Orange);
                return;
            }
            orPill.Set("연결됨", Theme.Green);
            if (Demo)
            {
                orPill.Set("연결됨 · 오늘 무료 사용 50번 중 38번 남음", Theme.Green);
                return;
            }
            int ticket = ++quotaTicket;
            string key = s.OpenRouterKey;
            Task.Run(() => OpenRouter.TodayQuota(key)).ContinueWith(t => Dispatcher.BeginInvoke(new Action(delegate
            {
                if (ticket != quotaTicket || t.IsFaulted || t.Result == null) return;
                if (string.IsNullOrEmpty(s.OpenRouterKey)) return;
                var q = t.Result;
                orPill.Set("연결됨 · 오늘 무료 사용 " + q.Limit + "번 중 " + q.Remaining + "번 남음", q.Remaining > 0 ? Theme.Green : Theme.Orange);
            })));
        }

        static bool DemoSignedIn(string what)
        {
            return DemoState.Contains(what);
        }

        /// 그림 확인용 상태(예: "chatgpt,openrouter" = 그 둘은 연결된 것으로 보이기)
        public static string DemoState = "";

        void RefreshAi()
        {
            string p = s.AiProvider ?? "none";
            if (p == Ai.ClaudeId) RefreshClaude();
            if (p == Ai.ChatGptId) ShowChatGpt();
            if (p == Ai.AgyId) RefreshAgy();
            if (p == Ai.GeminiId) ShowGemini();
            if (p == Ai.OpenRouterId) ShowOpenRouter();
        }

        void RefreshClaude()
        {
            if (Demo)
            {
                bool on = DemoSignedIn("claude");
                ClaudeButtons(on, on);
                if (on) claudePill.Set("연결됨 · Claude 구독 계정으로 로그인돼 있어요", Theme.Green);
                else claudePill.Set("이 PC에서 Claude Code를 찾지 못했어요 · [설치 방법]을 눌러 보세요", Theme.Orange);
                return;
            }
            claudePill.Set("확인 중", Theme.Slate);
            Task.Run(() => ClaudeCode.Status()).ContinueWith(t =>
            {
                var st = t.IsFaulted ? null : t.Result;
                Dispatcher.BeginInvoke(new Action(delegate { ShowClaude(st); }));
            });
        }

        /// 상황에 맞는 단추만: 없으면 [설치 방법], 로그인 전이면 [로그인 창 열기], 연결되면 [다시 확인]만 테두리 단추로
        void ClaudeButtons(bool found, bool loggedIn)
        {
            claudeInstall.Visibility = found ? Visibility.Collapsed : Visibility.Visible;
            claudeLogin.Visibility = found && !loggedIn ? Visibility.Visible : Visibility.Collapsed;
            claudeRecheck.Style = Theme.GetStyle(found && loggedIn ? "Line" : "Quiet");
        }

        void ShowClaude(ClaudeCode.StatusInfo st)
        {
            if (st == null)
            {
                claudePill.Set("상태를 확인하지 못했어요", Theme.Coral);
                return;
            }
            ClaudeButtons(st.Found, st.LoggedIn);
            if (!st.Found) claudePill.Set("이 PC에서 Claude Code를 찾지 못했어요 · [설치 방법]을 눌러 보세요", Theme.Orange);
            else if (!st.LoggedIn) claudePill.Set(st.Problem ?? "로그인이 필요해요 · [로그인 창 열기]를 눌러 주세요", Theme.Orange);
            else if (st.Subscription) claudePill.Set("연결됨 · Claude 구독 계정으로 로그인돼 있어요", Theme.Green);
            else claudePill.Set("'쓴 만큼 요금' 계정이에요 · 아래 스위치를 켜야 써요", Theme.Orange);
        }

        void RefreshAgy()
        {
            if (Demo)
            {
                bool on = DemoSignedIn("agy");
                AgyButtons(on, on);
                if (on) agyPill.Set("연결됨 · 구글 계정(Google AI Pro)으로 로그인돼 있어요", Theme.Green);
                else agyPill.Set("이 PC에서 Antigravity CLI를 찾지 못했어요 · [설치 방법]을 눌러 보세요", Theme.Orange);
                return;
            }
            agyPill.Set("확인 중", Theme.Slate);
            Task.Run(() => Antigravity.Status()).ContinueWith(t =>
            {
                var st = t.IsFaulted ? null : t.Result;
                Dispatcher.BeginInvoke(new Action(delegate { ShowAgy(st); }));
            });
        }

        /// 상황에 맞는 단추만: 없으면 [설치 방법], 로그인 전이면 [로그인 창 열기], 연결되면 [다시 확인]만 테두리 단추로
        void AgyButtons(bool found, bool loggedIn)
        {
            agyInstall.Visibility = found ? Visibility.Collapsed : Visibility.Visible;
            agyLogin.Visibility = found && !loggedIn ? Visibility.Visible : Visibility.Collapsed;
            agyRecheck.Style = Theme.GetStyle(found && loggedIn ? "Line" : "Quiet");
        }

        void ShowAgy(Antigravity.StatusInfo st)
        {
            if (st == null)
            {
                agyPill.Set("상태를 확인하지 못했어요", Theme.Coral);
                return;
            }
            AgyButtons(st.Found, st.LoggedIn);
            if (!st.Found) agyPill.Set("이 PC에서 Antigravity CLI를 찾지 못했어요 · [설치 방법]을 눌러 보세요", Theme.Orange);
            else if (!st.LoggedIn) agyPill.Set(st.Problem ?? "로그인이 필요해요 · [로그인 창 열기]를 눌러 주세요", Theme.Orange);
            else if (st.Personal) agyPill.Set("연결됨 · 구글 계정(" + st.Plan + ")으로 로그인돼 있어요", Theme.Green);
            else agyPill.Set("요금제를 확인하지 못했어요 · 아래 스위치를 켜야 써요", Theme.Orange);
        }

        /// 설치 명령은 구글이 바꿀 수 있어 여기 적지 않고, 구글의 설치 안내 쪽을 연다.
        void ShowAgyInstall()
        {
            var steps = new StackPanel();
            steps.Children.Add(Theme.Body("① [안내 쪽 열기]를 누르면 구글의 설치 안내가 브라우저에서 열려요."));
            var two = Theme.Body("② 'Antigravity CLI' 칸의 Windows (PowerShell) 명령을 복사해, 시작 메뉴에서 연 PowerShell에 붙여 넣고 Enter를 눌러요.");
            two.Margin = new Thickness(0, 8, 0, 0);
            steps.Children.Add(two);
            var three = Theme.Body("③ 설치가 끝나면 설정 창에서 [다시 확인] → [로그인 창 열기]를 눌러요.");
            three.Margin = new Thickness(0, 8, 0, 0);
            steps.Children.Add(three);
            int pick = Dialog.Ask(this, Theme.Teal, "box", "Antigravity CLI 설치 방법",
                "Antigravity CLI(agy)는 구글이 만든 프로그램이에요. 한 번만 설치하면 돼요.", steps, "닫기", "안내 쪽 열기");
            if (pick == 1) Open(Antigravity.InstallPage);
        }

        void ShowInstallHelp()
        {
            const string cmd = "irm https://claude.ai/install.ps1 | iex";
            var steps = new StackPanel();
            steps.Children.Add(Theme.CodeBox(cmd));
            var after = Theme.Body("시작 메뉴에서 PowerShell을 열고, 위 명령을 붙여 넣은 뒤 Enter를 눌러요. 설치가 끝나면 설정 창에서 [로그인 창 열기]를 눌러요.");
            after.Margin = new Thickness(0, 12, 0, 0);
            steps.Children.Add(after);
            int pick = Dialog.Ask(this, Theme.Orange, "box", "Claude Code 설치 방법",
                "Claude Code는 Anthropic이 만든 프로그램이에요. 한 번만 설치하면 돼요.", steps, "닫기", "명령 복사");
            if (pick == 1)
            {
                try { Clipboard.SetText(cmd); } catch { }
            }
        }

        static FrameworkElement LinkLine(string lead, string text, string url)
        {
            var t = new TextBlock { FontSize = 13.5, TextWrapping = TextWrapping.Wrap, Foreground = Theme.Ink3 };
            t.Inlines.Add(new Run(lead));
            var link = new Hyperlink(new Run(text));
            link.Click += delegate { Open(url); };
            t.Inlines.Add(link);
            return t;
        }

        // ── 그 밖에 ──

        /// 켜기와 결과 · 새 버전 · 이 프로그램(예전 아래 줄의 라이선스·지우기도 여기로)
        FrameworkElement[] OtherCards()
        {
            var start = new StackPanel();
            var startup = Theme.Switch("윈도우를 켤 때 같이 켜기", "꺼 두면 윈도우를 켤 때마다 바꿈을 직접 열어야 메뉴가 떠요.", s.StartWithWindows, delegate (bool on)
            {
                s.StartWithWindows = on;
                Save();
            });
            start.Children.Add(startup);
            var reveal = Theme.Switch("다 되면 결과가 있는 폴더 열기", null, s.RevealResult, delegate (bool on)
            {
                s.RevealResult = on;
                Save();
            });
            start.Children.Add(Spaced(reveal, 14));
            start.Children.Add(Spaced(Theme.Note("결과 파일은 원본 옆에 만들어요. 원본 폴더에 쓸 수 없으면 문서 폴더의 '변환 결과'에 둬요. 원본은 바꾸지 않아요.", Theme.Green), 18));
            return new[]
            {
                TitledCard("켜기와 결과", start),
                TitledCard("새 버전", UpdateArea()),
                TitledCard("이용자 수 알리기", Theme.Switch("몇 명이 쓰는지 알리기", "켠 날 하루 한 번, 처음 보낼 때 만든 임의 번호와 버전·날짜만 문수네집 서버에 남겨요. 파일·이름·PC 정보는 보내지 않아요. 끄면 남긴 것도 지워요.", !s.UsageOff, delegate (bool on)
                {
                    if (!Demo) Usage.Set(on);
                })),
                TitledCard("이 프로그램", AboutArea())
            };
        }

        /// 버전 · [사용법 다시 보기] · [라이선스·고지] · [프로그램 지우기](설치된 것을 켰을 때만)
        FrameworkElement AboutArea()
        {
            var stack = new StackPanel();
            stack.Children.Add(Theme.Body(AppInfo.Name + " " + AppInfo.Version));
            var guide = Theme.MakeButton("사용법 다시 보기", "Line");
            guide.Click += delegate { GuideWindow.Open(); };
            var notice = Theme.MakeButton("라이선스·고지", "Quiet");
            notice.Click += delegate { ShowNotice(this); };
            Button remove = null;
            if (AppInfo.RunningInstalled || Demo)
            {
                remove = Theme.MakeButton("프로그램 지우기", "Quiet");
                remove.Click += delegate
                {
                    try { Process.Start(AppInfo.InstalledExe, "/uninstall"); }
                    catch (Exception ex) { Log.Write("지우기 실행 실패: " + ex.GetType().Name); }
                };
            }
            stack.Children.Add(Spaced(Theme.ButtonRow(guide, notice, remove), 12));
            return stack;
        }

        StatusPill updatePill;
        Button updateCheck, updateApply;

        void ShowAvailable()
        {
            var info = Updater.Available;
            if (info == null) return;
            updatePill.Set("새 버전 " + info.Version + "이 있어요", Theme.Blue);
            updateApply.Visibility = AppInfo.RunningInstalled ? Visibility.Visible : Visibility.Collapsed;
        }

        FrameworkElement UpdateArea()
        {
            var stack = new StackPanel();
            stack.Children.Add(Theme.Switch("새 버전이 나오면 알려 주기", "하루 한 번 버전 번호만 확인해요. 문서 내용은 보내지 않아요.", s.CheckUpdates, delegate (bool on)
            {
                s.CheckUpdates = on;
                Save();
            }));
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
            updateCheck = Theme.MakeButton("지금 확인", "Line");
            updateApply = Theme.MakeButton("새 버전으로 바꾸기", "Primary");
            updateApply.Margin = new Thickness(8, 0, 0, 0);
            updateApply.Visibility = Visibility.Collapsed;
            updatePill = new StatusPill { Margin = new Thickness(0, 10, 0, 0) };
            updatePill.Set("", Theme.Slate);
            row.Children.Add(updateCheck);
            row.Children.Add(updateApply);
            stack.Children.Add(row);
            stack.Children.Add(updatePill);
            ShowAvailable();
            updateApply.Click += delegate
            {
                var info = Updater.Available;
                if (info != null) Updater.Apply(info);
            };
            updateCheck.Click += delegate
            {
                updateCheck.IsEnabled = false;
                updatePill.Set("확인하는 중", Theme.Slate);
                var t = new System.Threading.Thread(delegate ()
                {
                    string problem = null;
                    UpdateInfo found = null;
                    try { found = Updater.Fetch(); }
                    catch (UserFacingException ex) { problem = ex.Message; }
                    catch (Exception ex)
                    {
                        Log.Write("새 버전 확인 실패: " + ex.GetType().Name);
                        problem = "확인하지 못했어요. 잠시 뒤에 다시 해 보세요.";
                    }
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        updateCheck.IsEnabled = true;
                        if (problem != null) updatePill.Set(problem, Theme.Slate);
                        else if (found != null) ShowAvailable();
                        else updatePill.Set("지금이 최신 버전이에요", Theme.Green);
                    }));
                });
                t.IsBackground = true;
                t.Start();
            };
            return stack;
        }

        FrameworkElement Footer()
        {
            var grid = new Grid { Margin = new Thickness(30, 10, 30, 20) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            // 바꾼 것이 있을 때만: [설정 완료]를 눌러야 남는다는 알약(창의 X로 닫으면 되돌리므로)
            unsavedPill = new StatusPill { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            unsavedPill.Set("", Theme.Orange);
            grid.Children.Add(unsavedPill);
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            // 2026-11-08 사용자 시험: 설정 창을 닫으려고 [끝내기]를 눌러 바꿈이 꺼졌고, 그 뒤로 Shift를 눌러도 메뉴가 뜨지 않았다.
            // 같은 날 사용자 의견: [바꿈 끄기]와 [닫기]도 둘 다 닫는 말처럼 들려 차이를 모르겠다고 했다.
            // 그래서 하는 일이 다르게 들리는 [프로그램 종료]와 [설정 완료]로 나누고, 끄기 전에는 한 번 묻는다.
            var quit = Theme.MakeButton("프로그램 종료", "Line");
            quit.ToolTip = "바꿈을 완전히 꺼요. 파일을 끌 때 메뉴도 뜨지 않아요.";
            quit.Click += delegate
            {
                // 변환 중이면 그것부터 묻는다(멈추고 끝낼지)
                if (Jobs.Busy)
                {
                    if (!App.AskStopJobs(this)) return;
                }
                else
                {
                    int r = Dialog.Ask(this, Theme.Coral, "close", "프로그램을 종료할까요?",
                        "종료하면 파일을 끌다가 Shift를 눌러도 메뉴가 뜨지 않아요. 설정만 마치려면 [설정 완료]를 누르세요. 다시 켜려면 바탕 화면이나 시작 메뉴에서 " + AppInfo.Name + "을 열면 돼요.",
                        null, "취소", "종료");
                    if (r != 1) return;
                }
                keep = true;
                App.Quit();
                Hide();   // 작업이 멈추기를 기다리는 동안(최대 8초) 창이 남아 안 꺼진 것처럼 보이지 않게
            };
            // 2026-11-10 사용자 요청: 창의 X는 저장 없이 바로 닫기. 그래서 바꾼 것을 남기며 닫는 단추는 [설정 완료]다([프로그램 종료]도 그대로 둔다).
            var close = Theme.MakeButton("설정 완료", "Primary");
            close.ToolTip = "바꾼 설정을 저장하고 이 창을 닫아요. 바꿈은 계속 켜져 있어요.";
            close.Margin = new Thickness(10, 0, 0, 0);
            close.Click += delegate
            {
                // 녹화 중이면 묻지 않는다(다시 켜면 녹화가 끝난다). 다음에 켤 때 새 스타일이 보인다.
                bool again = !Demo && Look.Pending(s) && !RecordUi.Active
                    && Dialog.Ask(this, Theme.Purple, "shape", "다시 켜면 새 스타일이 보여요", "바꿈을 지금 다시 켤까요? 메뉴는 다시 켠 뒤부터 새 스타일로 떠요.", null, "나중에", "지금 다시 켜기") == 1
                    && App.AskStopJobs(this);
                keep = true;
                Close();
                if (again) App.Restart();
            };
            right.Children.Add(quit);
            right.Children.Add(close);
            Grid.SetColumn(right, 1);
            grid.Children.Add(right);
            return grid;
        }

        static void Open(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex) { Log.Write("링크 열기 실패: " + ex.GetType().Name); }
        }

        public static string NoticeText()
        {
            try
            {
                using (var st = Assembly.GetExecutingAssembly().GetManifestResourceStream("Bakkum.NOTICE.txt"))
                {
                    if (st != null)
                    {
                        using (var r = new StreamReader(st)) return r.ReadToEnd();
                    }
                }
            }
            catch { }
            return "고지 파일을 찾지 못했어요.";
        }

        public static void ShowNotice(Window owner)
        {
            NoticeWindow.Show(owner);
        }
    }

    /// AI 연결 하나: 고르는 줄 + 고르면 펼쳐지는 자세한 칸.
    /// 고른 카드는 그 연결의 진한 색 테두리와 색이 비치는 그림자로 떠오른다(그림자는 글자 없는 뒤판에만).
    class ProviderRow : Grid
    {
        public readonly RadioButton Radio;
        public readonly StackPanel Details;
        readonly Border face, shade;
        readonly Hue hue;
        readonly DropShadowEffect glow;
        static readonly Brush RestLine = Theme.Frozen(Theme.Hex(0xE7E1D7));

        public ProviderRow(string id, string name, string sub, string tag, Hue hue)
        {
            this.hue = hue;
            glow = Theme.Shadow(hue.Deep, 22, 5, 0);
            shade = new Border { CornerRadius = new CornerRadius(17), Background = Theme.Sheet, Effect = glow };
            face = new Border
            {
                CornerRadius = new CornerRadius(17),
                Background = Theme.Sheet,
                BorderThickness = new Thickness(1.5),
                BorderBrush = RestLine
            };
            var header = new DockPanel();
            if (tag != null)
            {
                var t = Theme.Tag(tag, hue);
                t.Margin = new Thickness(10, 0, 0, 0);
                DockPanel.SetDock(t, Dock.Right);
                header.Children.Add(t);
            }
            var words = new StackPanel();
            words.Children.Add(Theme.Text(name, 15.5, FontWeights.Bold, Theme.Ink));
            var subText = Theme.MetaLabel(sub);
            subText.Margin = new Thickness(0, 2, 0, 0);
            words.Children.Add(subText);
            header.Children.Add(words);
            Radio = new RadioButton { Style = Theme.GetStyle("Bare"), GroupName = "ai", Tag = hue, Content = header };
            Details = new StackPanel { Margin = new Thickness(52, 0, 20, 20), Visibility = Visibility.Collapsed };
            var stack = new StackPanel();
            stack.Children.Add(Radio);
            stack.Children.Add(Details);
            face.Child = stack;
            Children.Add(shade);
            Children.Add(face);
            MouseEnter += delegate { Refresh(true); };
            MouseLeave += delegate { Refresh(true); };
        }

        public void Refresh(bool animate)
        {
            bool on = Radio.IsChecked == true;
            face.BorderBrush = on || IsMouseOver ? hue.VividBrush : RestLine;
            Details.Visibility = on && Details.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            double target = on ? 0.22 : 0;
            if (!animate || Math.Abs(glow.Opacity - target) < 0.001)
            {
                glow.BeginAnimation(DropShadowEffect.OpacityProperty, null);
                glow.Opacity = target;
                return;
            }
            glow.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(180)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
        }
    }
}
