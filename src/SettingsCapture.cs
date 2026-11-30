// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 설정 창의 '화면 캡처' 쪽: 단축키 · 찍은 뒤 · 영역을 고를 때 · 캡처 목록.
// 단축키 칸은 누르면(글 상자에 들어가면) 키를 기다리고, 누른 키를 바로 단다. 기다리는 동안은 걸어 둔 단축키를 잠시 푼다.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Bakkum
{
    public partial class SettingsWindow
    {
        /// 방식마다 한 줄 설명(CaptureKeys.Modes 차례)
        static readonly string[] CaptureKeyTips =
        {
            "창이나 칸에 마우스를 올리면 저절로 맞춰져요. 끌면 그 네모를 찍어요.",
            "끌어서 고른 네모만 찍어요.",
            "누른 창 하나를 찍어요.",
            "단추·글상자처럼 화면의 작은 칸을 찍어요.",
            "마우스가 있는 모니터를 바로 찍어요.",
            "정해 둔 크기의 상자를 옮겨서 찍어요.",
            "지난번에 찍은 곳을 바로 다시 찍어요.",
            "몇 초 기다린 뒤 찍어요(펼친 메뉴를 찍을 때).",
            "최근 캡처 목록을 열어요."
        };

        readonly Dictionary<string, TextBox> captureKeyBoxes = new Dictionary<string, TextBox>();
        readonly Dictionary<string, TextBlock> captureKeyNotes = new Dictionary<string, TextBlock>();
        string recordingMode;
        TextBlock captureFolderText;
        Button captureFolderReset;
        Action captureKeysChanged;

        FrameworkElement[] CaptureCards()
        {
            captureKeysChanged = RefreshCaptureKeys;
            CaptureKeys.Changed += captureKeysChanged;
            Closed += delegate
            {
                CaptureKeys.Changed -= captureKeysChanged;
                if (recordingMode != null)
                {
                    recordingMode = null;
                    CaptureKeys.Resume();
                }
            };
            return new[]
            {
                TitledCard("단축키", CaptureKeySection()),
                TitledCard("찍은 뒤", CaptureAfterSection()),
                TitledCard("영역을 고를 때", CapturePickSection()),
                TitledCard("캡처 목록", CaptureHistorySection())
            };
        }

        // ── 단축키 ──

        UIElement CaptureKeySection()
        {
            var stack = new StackPanel();
            var lead = Theme.MetaLabel("바꿈이 켜져 있으면 어느 프로그램에서든 단축키로 바로 찍어요. 칸을 누르고 쓸 키를 함께 누르세요. 칸에서 Delete를 누르면 꺼요.");
            lead.FontSize = 13.5;
            lead.Margin = new Thickness(0, 0, 0, 14);
            stack.Children.Add(lead);
            for (int i = 0; i < CaptureKeys.Modes.Length; i++)
            {
                string mode = CaptureKeys.Modes[i];
                var row = new DockPanel { Margin = new Thickness(0, i == 0 ? 0 : 12, 0, 0) };

                var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
                var box = new TextBox
                {
                    Style = Theme.GetStyle("TextField"),
                    Height = 42,
                    Width = 214,
                    IsReadOnly = true,
                    IsReadOnlyCaretVisible = false,
                    IsUndoEnabled = false,
                    Cursor = Cursors.Hand,
                    FontWeight = FontWeights.Bold,
                    Tag = "없음 · 눌러서 정하기",
                    ToolTip = "누르고 쓸 키를 함께 누르세요 (Esc 취소 · Delete 끄기)"
                };
                InputMethod.SetIsInputMethodEnabled(box, false);
                System.Windows.Automation.AutomationProperties.SetName(box, CaptureUi.LabelOf(mode) + " 단축키");
                box.GotKeyboardFocus += delegate { StartRecording(mode); };
                box.LostKeyboardFocus += delegate { StopRecording(mode); };
                box.PreviewKeyDown += delegate (object sender, KeyEventArgs e) { RecordKey(mode, e, false); };
                box.PreviewKeyUp += delegate (object sender, KeyEventArgs e) { RecordKey(mode, e, true); };
                captureKeyBoxes[mode] = box;
                right.Children.Add(box);
                var off = new Button
                {
                    Style = Theme.GetStyle("Quiet"),
                    Width = 38,
                    Height = 42,
                    Padding = new Thickness(0),
                    Margin = new Thickness(4, 0, 0, 0),
                    ToolTip = "이 단축키 끄기",
                    Content = Theme.Glyph("close", 16, Theme.Ink3, 2)
                };
                System.Windows.Automation.AutomationProperties.SetName(off, CaptureUi.LabelOf(mode) + " 단축키 끄기");
                off.Click += delegate { SetCaptureKey(mode, ""); };
                right.Children.Add(off);
                DockPanel.SetDock(right, Dock.Right);
                row.Children.Add(right);

                var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
                words.Children.Add(Theme.Text(CaptureUi.LabelOf(mode), 14.5, FontWeights.Bold, Theme.Ink));
                var tip = Theme.MetaLabel(CaptureKeyTips[i]);
                tip.Margin = new Thickness(0, 1, 0, 0);
                words.Children.Add(tip);
                var note = Theme.Text("", 13, FontWeights.Bold, Theme.Coral.DeepBrush);
                note.Visibility = Visibility.Collapsed;
                note.Margin = new Thickness(0, 3, 0, 0);
                captureKeyNotes[mode] = note;
                words.Children.Add(note);
                row.Children.Add(words);
                stack.Children.Add(row);
            }
            var prt = Theme.Note("PrtSc 키는 윈도우 캡처 도구가 쓰고 있어요. PrtSc로 바꿈 캡처를 쓰려면 윈도우 설정 → 접근성 → 키보드에서 'Print Screen 키로 화면 캡처 열기'를 끈 뒤 여기서 고르세요.", Theme.Indigo);
            prt.Margin = new Thickness(0, 18, 0, 0);
            stack.Children.Add(prt);
            RefreshCaptureKeys();
            return stack;
        }

        void RefreshCaptureKeys()
        {
            foreach (var mode in CaptureKeys.Modes)
            {
                TextBox box;
                TextBlock note;
                if (!captureKeyBoxes.TryGetValue(mode, out box) || !captureKeyNotes.TryGetValue(mode, out note)) continue;
                if (recordingMode != mode)
                {
                    box.Text = CaptureKeys.Pretty(CaptureKeys.TextOf(mode));
                    box.Tag = "없음 · 눌러서 정하기";
                }
                string bad = Demo ? null : CaptureKeys.FailedOf(mode);
                if (bad != null && recordingMode != mode) KeyNote(mode, "다른 프로그램이 " + CaptureKeys.Pretty(bad) + "를 쓰고 있어서 이 키로는 찍을 수 없어요. 다른 키를 골라 주세요.");
                else if (recordingMode != mode) KeyNote(mode, null);
            }
        }

        void KeyNote(string mode, string text)
        {
            TextBlock note;
            if (!captureKeyNotes.TryGetValue(mode, out note)) return;
            note.Text = Theme.Keep(text ?? "");
            note.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        void StartRecording(string mode)
        {
            if (recordingMode == mode) return;
            if (recordingMode != null) StopRecording(recordingMode);
            recordingMode = mode;
            CaptureKeys.Pause();
            var box = captureKeyBoxes[mode];
            box.Text = "";
            box.Tag = "쓸 키를 함께 누르세요";
            KeyNote(mode, null);
        }

        void StopRecording(string mode)
        {
            if (recordingMode != mode) return;
            recordingMode = null;
            CaptureKeys.Resume();
            RefreshCaptureKeys();
        }

        /// 단축키 칸에서 누른 키. up: 뗄 때(PrtSc는 누를 때가 오지 않는다)
        void RecordKey(string mode, KeyEventArgs e, bool up)
        {
            if (recordingMode != mode) return;
            Key k = CaptureKeys.RealKey(e);
            var mods = Keyboard.Modifiers;
            // Tab은 다음 칸으로(키보드로 다니는 사람이 갇히지 않게)
            if (k == Key.Tab && (mods & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) == 0) return;
            e.Handled = true;
            var box = captureKeyBoxes[mode];
            if (up)
            {
                if (k != Key.PrintScreen) return;
            }
            else if (k == Key.PrintScreen) return;
            if (!up && mods == ModifierKeys.None && k == Key.Escape)
            {
                Keyboard.ClearFocus();
                FocusNext(box);
                return;
            }
            if (!up && mods == ModifierKeys.None && (k == Key.Delete || k == Key.Back))
            {
                SetCaptureKey(mode, "");
                FocusNext(box);
                return;
            }
            if (CaptureKeys.IsModifier(k))
            {
                box.Tag = mods == ModifierKeys.None ? "쓸 키를 함께 누르세요" : CaptureKeys.PrettyMods(mods);
                return;
            }
            string why = CaptureKeys.Problem(mods, k);
            if (why != null)
            {
                KeyNote(mode, why);
                return;
            }
            SetCaptureKey(mode, CaptureKeys.Format(mods, k));
            FocusNext(box);
        }

        /// 키를 정한 뒤 칸에서 나온다(다음에 누르는 키가 또 들어가지 않게)
        void FocusNext(TextBox box)
        {
            var req = new TraversalRequest(FocusNavigationDirection.Next);
            if (!box.MoveFocus(req)) Keyboard.ClearFocus();
            if (box.IsKeyboardFocusWithin) Keyboard.ClearFocus();
        }

        void SetCaptureKey(string mode, string text)
        {
            string moved;
            var map = CaptureKeys.With(mode, text, out moved);
            if (map == null) return;
            if (recordingMode == mode)
            {
                recordingMode = null;
                CaptureKeys.Resume();
            }
            s.CaptureKeys = map;
            Save();
            RefreshCaptureKeys();
            if (moved != null) KeyNote(mode, CaptureUi.LabelOf(moved) + "에 있던 키를 여기로 옮겼어요.");
        }

        // ── 찍은 뒤 ──

        UIElement CaptureAfterSection()
        {
            var stack = new StackPanel();
            var grid = new UniformGrid { Columns = 3, Margin = new Thickness(-5, 0, -5, 0) };
            string[][] choices = { new[] { "both", "복사 + 결과 창" }, new[] { "copy", "복사만" }, new[] { "editor", "결과 창만" } };
            foreach (var c in choices)
            {
                string id = c[0];
                var rb = new RadioButton { Style = Theme.GetStyle("Chip"), GroupName = "captureAfter", Content = c[1], Tag = Theme.Indigo, Margin = new Thickness(5, 0, 5, 0) };
                rb.IsChecked = (s.CaptureAfter ?? "both") == id;
                rb.Checked += delegate
                {
                    s.CaptureAfter = id;
                    Save();
                };
                grid.Children.Add(rb);
            }
            stack.Children.Add(grid);
            var after = Theme.MetaLabel("복사하면 붙여 넣을 곳에서 바로 Ctrl+V를 누르면 돼요. 결과 창에서는 표시·자르기를 하고 다시 복사·저장해요.");
            after.Margin = new Thickness(2, 10, 0, 0);
            stack.Children.Add(after);

            var save = Theme.Switch("찍을 때마다 파일로도 저장", "아래 캡처 폴더에 저장해요.", s.CaptureAutoSave, delegate (bool on)
            {
                s.CaptureAutoSave = on;
                Save();
            });
            stack.Children.Add(Spaced(save, 18));

            var folderRow = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var change = Theme.MakeButton("폴더 바꾸기", "Quiet");
            change.Click += delegate { PickCaptureFolder(); };
            var open = Theme.MakeButton("열기", "Quiet");
            open.Click += delegate
            {
                try { Util.Reveal(CaptureUi.Folder()); }
                catch (Exception ex) { Log.Write("캡처 폴더 열기 실패: " + ex.GetType().Name); }
            };
            captureFolderReset = Theme.MakeButton("처음대로", "Quiet");
            captureFolderReset.ToolTip = "사진 폴더의 '" + AppInfo.Name + " 캡처'로 돌려요";
            captureFolderReset.Click += delegate
            {
                s.CaptureFolder = "";
                Save();
                UpdateCaptureFolder();
            };
            buttons.Children.Add(change);
            buttons.Children.Add(open);
            buttons.Children.Add(captureFolderReset);
            DockPanel.SetDock(buttons, Dock.Right);
            folderRow.Children.Add(buttons);
            var folderWords = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            folderWords.Children.Add(Theme.Text("캡처 폴더", 14.5, FontWeights.Bold, Theme.Ink));
            captureFolderText = Theme.MetaLabel("");
            captureFolderText.TextWrapping = TextWrapping.NoWrap;
            captureFolderText.TextTrimming = TextTrimming.CharacterEllipsis;
            folderWords.Children.Add(captureFolderText);
            folderRow.Children.Add(folderWords);
            stack.Children.Add(folderRow);
            UpdateCaptureFolder();

            var formatRow = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
            var formats = new StackPanel { Orientation = Orientation.Horizontal };
            string[][] fmts = { new[] { "png", "PNG" }, new[] { "jpg", "JPG" } };
            foreach (var f in fmts)
            {
                string id = f[0];
                var rb = new RadioButton { Style = Theme.GetStyle("Chip"), GroupName = "captureFormat", Content = f[1], Tag = Theme.Indigo, MinHeight = 40, MinWidth = 80, Margin = new Thickness(8, 0, 0, 0) };
                rb.IsChecked = (s.CaptureFormat == "jpg" ? "jpg" : "png") == id;
                rb.Checked += delegate
                {
                    s.CaptureFormat = id;
                    Save();
                };
                formats.Children.Add(rb);
            }
            DockPanel.SetDock(formats, Dock.Right);
            formatRow.Children.Add(formats);
            var formatWords = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            formatWords.Children.Add(Theme.Text("파일 형식", 14.5, FontWeights.Bold, Theme.Ink));
            formatWords.Children.Add(Theme.MetaLabel("PNG는 글자가 또렷하고, JPG는 파일이 작아요."));
            formatRow.Children.Add(formatWords);
            stack.Children.Add(formatRow);
            return stack;
        }

        void UpdateCaptureFolder()
        {
            if (captureFolderText == null) return;
            bool custom = !string.IsNullOrEmpty(s.CaptureFolder);
            captureFolderText.Text = custom ? s.CaptureFolder : CaptureUi.DefaultFolder();
            captureFolderText.ToolTip = captureFolderText.Text;
            captureFolderReset.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
        }

        void PickCaptureFolder()
        {
            string start = string.IsNullOrEmpty(s.CaptureFolder) ? CaptureUi.DefaultFolder() : s.CaptureFolder;
            if (!Directory.Exists(start)) start = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            string dir = FolderPicker.Pick(this, "캡처를 저장할 폴더 고르기", start);
            if (dir == null) return;
            s.CaptureFolder = string.Equals(dir.TrimEnd('\\'), CaptureUi.DefaultFolder().TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ? "" : dir;
            Save();
            UpdateCaptureFolder();
        }

        // ── 영역을 고를 때 ──

        UIElement CapturePickSection()
        {
            var stack = new StackPanel();
            stack.Children.Add(Theme.Switch("고르자마자 바로 찍기", "끌기를 마치는 순간 찍어요. 끄면 고른 뒤 크기를 다듬고 막대에서 [캡처]·[복사]·[저장]을 골라요.", s.CaptureQuick, delegate (bool on)
            {
                s.CaptureQuick = on;
                Save();
            }));
            stack.Children.Add(Spaced(Theme.Switch("확대경 보이기", "마우스 둘레를 크게 보여 줘서 한 픽셀까지 맞출 수 있어요. 고르는 중에 M을 눌러도 켜고 꺼요.", s.CaptureMagnifier, delegate (bool on)
            {
                s.CaptureMagnifier = on;
                Save();
            }), 14));
            stack.Children.Add(Spaced(Theme.Switch("마우스 포인터도 찍기", null, s.CaptureCursor, delegate (bool on)
            {
                s.CaptureCursor = on;
                Save();
            }), 14));
            stack.Children.Add(Spaced(Theme.Switch("전체 화면은 모든 모니터를 한 장으로", "끄면 마우스가 있는 모니터만 찍어요.", s.CaptureAllScreens, delegate (bool on)
            {
                s.CaptureAllScreens = on;
                Save();
            }), 14));

            var sizeRow = new DockPanel { Margin = new Thickness(0, 18, 0, 0) };
            var inputs = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var w = SizeBox(s.CaptureFixedW > 0 ? s.CaptureFixedW : 800, "너비", delegate (int v) { s.CaptureFixedW = v; });
            var h = SizeBox(s.CaptureFixedH > 0 ? s.CaptureFixedH : 600, "높이", delegate (int v) { s.CaptureFixedH = v; });
            var x = Theme.Text("×", 15, FontWeights.Bold, Theme.Ink3);
            x.VerticalAlignment = VerticalAlignment.Center;
            x.Margin = new Thickness(8, 0, 8, 0);
            inputs.Children.Add(w);
            inputs.Children.Add(x);
            inputs.Children.Add(h);
            DockPanel.SetDock(inputs, Dock.Right);
            sizeRow.Children.Add(inputs);
            var sizeWords = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            sizeWords.Children.Add(Theme.Text("크기 지정 캡처의 크기", 14.5, FontWeights.Bold, Theme.Ink));
            sizeWords.Children.Add(Theme.MetaLabel("화면의 실제 픽셀이에요. 고르는 중에도 바꿀 수 있어요."));
            sizeRow.Children.Add(sizeWords);
            stack.Children.Add(sizeRow);

            var delayRow = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
            var delays = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            int current = s.CaptureDelay >= 1 && s.CaptureDelay <= 30 ? s.CaptureDelay : 3;
            foreach (int sec in new[] { 3, 5, 10 })
            {
                int v = sec;
                var rb = new RadioButton { Style = Theme.GetStyle("Chip"), GroupName = "captureDelay", Content = sec + "초", Tag = Theme.Indigo, MinHeight = 40, MinWidth = 66, Margin = new Thickness(8, 0, 0, 0) };
                rb.IsChecked = current == sec;
                rb.Checked += delegate
                {
                    s.CaptureDelay = v;
                    Save();
                };
                delays.Children.Add(rb);
            }
            DockPanel.SetDock(delays, Dock.Right);
            delayRow.Children.Add(delays);
            var delayWords = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            delayWords.Children.Add(Theme.Text("시간 두고 캡처", 14.5, FontWeights.Bold, Theme.Ink));
            delayWords.Children.Add(Theme.MetaLabel("기다리는 동안 찍을 메뉴를 펼쳐 두세요."));
            delayRow.Children.Add(delayWords);
            stack.Children.Add(delayRow);
            return stack;
        }

        /// 크기 숫자 칸(16~16384). 칸에서 나오거나 Enter를 누르면 남는다.
        TextBox SizeBox(int value, string name, Action<int> set)
        {
            var box = new TextBox
            {
                Style = Theme.GetStyle("TextField"),
                Height = 42,
                Width = 92,
                Text = value.ToString(CultureInfo.InvariantCulture),
                MaxLength = 5,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                Tag = name
            };
            InputMethod.SetIsInputMethodEnabled(box, false);
            System.Windows.Automation.AutomationProperties.SetName(box, "크기 지정 " + name);
            int last = value;
            Action commit = delegate
            {
                int v;
                if (!int.TryParse(box.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) v = last;
                v = Math.Max(16, Math.Min(16384, v));
                box.Text = v.ToString(CultureInfo.InvariantCulture);
                if (v == last) return;
                last = v;
                set(v);
                Save();
            };
            box.PreviewTextInput += delegate (object sender, TextCompositionEventArgs e)
            {
                foreach (char c in e.Text)
                {
                    if (c < '0' || c > '9') e.Handled = true;
                }
            };
            box.LostKeyboardFocus += delegate { commit(); };
            box.KeyDown += delegate (object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Enter)
                {
                    commit();
                    e.Handled = true;
                }
            };
            return box;
        }

        // ── 캡처 목록 ──

        UIElement CaptureHistorySection()
        {
            var stack = new StackPanel();
            stack.Children.Add(Theme.Switch("최근 캡처를 목록에 남기기", "이 PC에만 최근 " + CaptureStore.MaxItems + "장까지 남아요. 결과 창을 닫아도 목록에서 다시 열 수 있어요.", s.CaptureHistory, delegate (bool on)
            {
                s.CaptureHistory = on;
                Save();
            }));
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0) };
            var open = Theme.MakeButton("캡처 목록 열기", "Line");
            open.Click += delegate { CaptureHistoryWindow.Open(); };
            var clear = Theme.MakeButton("목록 비우기", "Quiet");
            clear.Margin = new Thickness(8, 0, 0, 0);
            clear.Click += delegate
            {
                if (Demo) return;
                int n = CaptureStore.Count;
                if (n == 0)
                {
                    Dialog.Ask(this, Theme.Indigo, "book", "캡처 목록이 비어 있어요", "지울 캡처가 없어요.", null, "확인");
                    return;
                }
                int a = Dialog.Ask(this, Theme.Indigo, "trash", "캡처 목록을 모두 지울까요?", "목록의 " + n + "장이 이 PC에서 지워지고 되돌릴 수 없어요. 따로 저장한 파일은 그대로 남아요.", null, "취소", "모두 지우기");
                if (a == 1) CaptureStore.Clear();
            };
            row.Children.Add(open);
            row.Children.Add(clear);
            stack.Children.Add(row);
            return stack;
        }
    }
}
