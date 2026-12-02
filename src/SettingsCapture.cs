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
            "긴 문서·웹 쪽을 아래로 내려 가며 한 장으로 찍어요.",
            "찍은 그림을 화면 맨 위에 띄워 둬요. 끌어서 옮기며 다른 창과 같이 봐요.",
            "마우스가 있는 화면을 크게 보여 줘요. 휠로 크게·작게, 누르면 그 위에 그려요.",
            "지금 화면 위에 펜·네모·화살표로 그려요. Esc를 누르면 원래대로 돌아가요.",
            "지난번에 찍은 곳을 바로 다시 찍어요.",
            "몇 초 기다린 뒤 찍어요(펼친 메뉴를 찍을 때).",
            "최근 캡처 목록을 열어요."
        };

        readonly Dictionary<string, TextBox> captureKeyBoxes = new Dictionary<string, TextBox>();
        readonly Dictionary<string, TextBlock> captureKeyNotes = new Dictionary<string, TextBlock>();
        readonly Dictionary<string, Button> captureKeyOffs = new Dictionary<string, Button>();
        /// 줄 아래에 남겨 둘 알림(다른 줄에서 키를 옮겨 왔다 등). 그 줄의 키를 다시 고르면 지운다.
        readonly Dictionary<string, string> captureKeyInfo = new Dictionary<string, string>();
        string recordingMode;
        /// 방금 단축키로 정한 키. 이 키에서 손을 뗄 때까지는 단축키를 다시 걸지 않는다(누르고 있던 키가 바로 캡처를 띄우지 않게).
        Key captureHeldKey = Key.None;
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
                ReleaseHeldKey();
            };
            return new[]
            {
                TitledCard("단축키", CaptureKeySection()),
                TitledCard("화면 확대·그리기", CaptureZoomSection()),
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
                var row = CaptureKeyRow(CaptureKeys.Modes[i], CaptureKeyTips[i]);
                row.Margin = new Thickness(0, i == 0 ? 0 : 12, 0, 0);
                stack.Children.Add(row);
            }
            var prt = Theme.Note("PrtSc 키는 윈도우 캡처 도구가 쓰고 있어요. PrtSc로 바꿈 캡처를 쓰려면 윈도우 설정 → 접근성 → 키보드에서 'Print Screen 키로 화면 캡처 열기'를 끈 뒤 여기서 고르세요.", Theme.Indigo);
            prt.Margin = new Thickness(0, 18, 0, 0);
            stack.Children.Add(prt);
            RefreshCaptureKeys();
            return stack;
        }

        /// 단축키 한 줄: [이름 + 설명 + 알림] … [키 칸] [끄기]. 대신 말하기 쪽도 같은 줄을 쓴다.
        DockPanel CaptureKeyRow(string mode, string tip)
        {
            var row = new DockPanel();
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
                ToolTip = "누르고(키보드로는 Enter) 쓸 키를 함께 누르세요 · Esc 취소 · Delete 끄기"
            };
            InputMethod.SetIsInputMethodEnabled(box, false);
            System.Windows.Automation.AutomationProperties.SetName(box, CaptureUi.LabelOf(mode) + " 단축키");
            System.Windows.Automation.AutomationProperties.SetHelpText(box, "Enter를 누른 뒤 쓸 키를 함께 누르세요. Delete를 누르면 꺼요.");
            // 누르면 키를 기다린다. Tab으로 지나갈 때는 기다리지 않는다(Enter·Space를 눌러야 기다린다).
            box.PreviewMouseLeftButtonDown += delegate (object sender, MouseButtonEventArgs e)
            {
                if (!box.IsKeyboardFocused) box.Focus();
                StartRecording(mode);
                e.Handled = true;
            };
            box.LostKeyboardFocus += delegate
            {
                StopRecording(mode);
                ReleaseHeldKey();
            };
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
            off.Click += delegate { SetCaptureKey(mode, "", Key.None); };
            captureKeyOffs[mode] = off;
            right.Children.Add(off);
            DockPanel.SetDock(right, Dock.Right);
            row.Children.Add(right);

            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
            words.Children.Add(Theme.Text(CaptureUi.LabelOf(mode), 14.5, FontWeights.Bold, Theme.Ink));
            var tipText = Theme.MetaLabel(tip);
            tipText.Margin = new Thickness(0, 1, 0, 0);
            words.Children.Add(tipText);
            var note = Theme.Text("", 13, FontWeights.Bold, Theme.Coral.DeepBrush);
            note.Visibility = Visibility.Collapsed;
            note.Margin = new Thickness(0, 3, 0, 0);
            captureKeyNotes[mode] = note;
            words.Children.Add(note);
            row.Children.Add(words);
            return row;
        }

        void RefreshCaptureKeys()
        {
            foreach (var mode in CaptureKeys.All)
            {
                TextBox box;
                TextBlock note;
                if (!captureKeyBoxes.TryGetValue(mode, out box) || !captureKeyNotes.TryGetValue(mode, out note)) continue;
                if (recordingMode != mode)
                {
                    box.Text = CaptureKeys.Pretty(CaptureKeys.TextOf(mode));
                    box.Tag = "없음 · 눌러서 정하기";
                }
                // 끌 키가 없는 줄에는 [끄기]를 보이지 않는다(자리는 남겨 줄을 맞춘다)
                Button offButton;
                if (captureKeyOffs.TryGetValue(mode, out offButton)) offButton.Visibility = CaptureKeys.TextOf(mode).Length > 0 ? Visibility.Visible : Visibility.Hidden;
                if (recordingMode == mode) continue;
                string bad = Demo ? null : CaptureKeys.FailedOf(mode);
                string info;
                if (bad != null) KeyNote(mode, "다른 프로그램이 " + CaptureKeys.Pretty(bad) + "를 쓰고 있어서 이 키로는 " + (mode == "say" ? "열 수" : "찍을 수") + " 없어요. 다른 키를 골라 주세요.");
                else if (captureKeyInfo.TryGetValue(mode, out info)) KeyNote(mode, info);
                else KeyNote(mode, null);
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
            captureKeyInfo.Remove(mode);
            KeyNote(mode, null);
        }

        /// 정한 키에서 손을 뗐다(또는 칸을 떠났다): 미뤄 둔 단축키를 다시 건다
        void ReleaseHeldKey()
        {
            if (captureHeldKey == Key.None) return;
            captureHeldKey = Key.None;
            CaptureKeys.Resume();
        }

        void StopRecording(string mode)
        {
            if (recordingMode != mode) return;
            recordingMode = null;
            CaptureKeys.Resume();
            RefreshCaptureKeys();
        }

        /// 단축키 칸에서 누르거나 뗀 키. up: 뗄 때(PrtSc는 누를 때가 오지 않는다)
        void RecordKey(string mode, KeyEventArgs e, bool up)
        {
            if (TakeKey(mode, CaptureKeys.RealKey(e), Keyboard.Modifiers, up)) e.Handled = true;
        }

        /// 단축키 칸이 받은 키 하나(자동 시험도 이 길로 누른다). 이 칸이 삼켰으면 true.
        /// 기다리는 중이 아니면 Enter·Space·F2로 기다리기 시작, Delete·Backspace로 끄기만 받는다(Tab·Esc는 지나간다).
        internal bool TakeKey(string mode, Key k, ModifierKeys mods, bool up)
        {
            if (up && captureHeldKey != Key.None && k == captureHeldKey)
            {
                // 방금 정한 키에서 손을 뗐다: 이제 단축키를 다시 건다
                ReleaseHeldKey();
                return true;
            }
            if (recordingMode != mode)
            {
                if (up || mods != ModifierKeys.None) return false;
                if (k == Key.Enter || k == Key.Space || k == Key.F2)
                {
                    StartRecording(mode);
                    return true;
                }
                if (k == Key.Delete || k == Key.Back)
                {
                    SetCaptureKey(mode, "", Key.None);
                    return true;
                }
                return false;
            }
            // 기다리는 중에도 Tab은 다음 칸으로(키보드로 다니는 사람이 갇히지 않게)
            if (k == Key.Tab && (mods & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) == 0) return false;
            var box = captureKeyBoxes[mode];
            if (up)
            {
                if (k != Key.PrintScreen) return true;
            }
            else if (k == Key.PrintScreen) return true;
            if (!up && mods == ModifierKeys.None && k == Key.Escape)
            {
                StopRecording(mode);
                return true;
            }
            if (!up && mods == ModifierKeys.None && (k == Key.Delete || k == Key.Back))
            {
                SetCaptureKey(mode, "", Key.None);
                return true;
            }
            if (CaptureKeys.IsModifier(k))
            {
                box.Tag = mods == ModifierKeys.None ? "쓸 키를 함께 누르세요" : CaptureKeys.PrettyMods(mods);
                return true;
            }
            string why = CaptureKeys.Problem(mods, k);
            if (why != null)
            {
                KeyNote(mode, why);
                return true;
            }
            // 뗄 때 온 키(PrtSc)는 이미 손을 뗐으니 바로 건다
            SetCaptureKey(mode, CaptureKeys.Format(mods, k), up ? Key.None : k);
            return true;
        }

        /// mode의 단축키를 text로 정한다(""이면 끈다). 초점은 그 칸에 그대로 둔다
        /// (다음 단추로 옮기면, 확인하려고 누른 Enter가 [끄기]를 눌러 방금 정한 키가 꺼진다).
        /// held: 지금 누르고 있는 키. 그 키에서 손을 뗄 때까지 단축키 걸기를 미룬다.
        void SetCaptureKey(string mode, string text, Key held)
        {
            string moved;
            var map = CaptureKeys.With(mode, text, out moved);
            if (map == null) return;
            if (recordingMode == mode)
            {
                recordingMode = null;
                if (held != Key.None && captureHeldKey == Key.None) captureHeldKey = held;
                else CaptureKeys.Resume();
            }
            if (moved != null) captureKeyInfo[mode] = CaptureUi.LabelOf(moved) + "에 있던 키를 여기로 옮겼어요.";
            else captureKeyInfo.Remove(mode);
            s.CaptureKeys = map;
            Save();
            RefreshCaptureKeys();
        }

        // ── 시험용 ──

        /// mode 칸에 보이는 글
        internal string CaptureKeyTextForTest(string mode)
        {
            return captureKeyBoxes[mode].Text;
        }

        /// mode의 단축키 칸(시험이 마우스·키 누름을 그대로 보낸다)
        internal TextBox CaptureKeyBoxForTest(string mode)
        {
            return captureKeyBoxes[mode];
        }

        /// mode 줄의 [끄기] 단추가 보이는지
        internal bool CaptureKeyOffShownForTest(string mode)
        {
            return captureKeyOffs[mode].Visibility == Visibility.Visible;
        }

        /// mode 줄 아래에 보이는 알림 글(없으면 ""). 줄바꿈을 막으려고 끼운 보이지 않는 붙임 글자는 뺀다.
        internal string CaptureKeyNoteForTest(string mode)
        {
            var note = captureKeyNotes[mode];
            return note.Visibility == Visibility.Visible ? note.Text.Replace(((char)0x2060).ToString(), "") : "";
        }

        /// 키를 기다리는 줄(없으면 null)
        internal string RecordingForTest
        {
            get { return recordingMode; }
        }

        /// 칸을 떠났다(초점을 잃었다)
        internal void LeaveCaptureKeyForTest(string mode)
        {
            StopRecording(mode);
            ReleaseHeldKey();
        }

        /// mode 줄의 [끄기] 단추를 눌렀다
        internal void ClearCaptureKeyForTest(string mode)
        {
            SetCaptureKey(mode, "", Key.None);
        }

        // ── 화면 확대·그리기 ──

        UIElement CaptureZoomSection()
        {
            var stack = new StackPanel();
            var startRow = new DockPanel();
            var chips = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            double now = ZoomMath.StartOf(s.CaptureZoomStart);
            foreach (double z in ZoomMath.Starts)
            {
                double v = z;
                var rb = new RadioButton { Style = Theme.GetStyle("Chip"), GroupName = "captureZoomStart", Content = z.ToString("0.##", CultureInfo.InvariantCulture) + "배", Tag = Theme.Indigo, MinHeight = 40, MinWidth = 58, Margin = new Thickness(6, 0, 0, 0) };
                rb.IsChecked = Math.Abs(now - z) < 0.001;
                rb.Checked += delegate
                {
                    s.CaptureZoomStart = v;
                    Save();
                };
                chips.Children.Add(rb);
            }
            DockPanel.SetDock(chips, Dock.Right);
            startRow.Children.Add(chips);
            var startWords = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            startWords.Children.Add(Theme.Text("처음 배율", 14.5, FontWeights.Bold, Theme.Ink));
            startWords.Children.Add(Theme.MetaLabel("확대한 뒤에도 휠로 바꿔요."));
            startRow.Children.Add(startWords);
            stack.Children.Add(startRow);
            stack.Children.Add(Spaced(Theme.Switch("확대·축소를 부드럽게 움직이기", "끄면 배율이 바로 바뀌어요.", s.CaptureZoomSmooth, delegate (bool on)
            {
                s.CaptureZoomSmooth = on;
                Save();
            }), 16));
            stack.Children.Add(Spaced(Theme.Switch("확대한 그림을 부드럽게", "끄면 픽셀이 또렷한 네모로 보여요.", s.CaptureZoomSoft, delegate (bool on)
            {
                s.CaptureZoomSoft = on;
                Save();
            }), 14));
            return stack;
        }

        // ── 찍은 뒤 ──

        UIElement CaptureAfterSection()
        {
            var stack = new StackPanel();
            var grid = new UniformGrid { Columns = 2, Margin = new Thickness(-5, 0, -5, -8) };
            string[][] choices = { new[] { "both", "복사 + 결과 창" }, new[] { "copy", "복사만" }, new[] { "editor", "결과 창만" }, new[] { "pin", "복사 + 화면에 고정" } };
            foreach (var c in choices)
            {
                string id = c[0];
                var rb = new RadioButton { Style = Theme.GetStyle("Chip"), GroupName = "captureAfter", Content = c[1], Tag = Theme.Indigo, Margin = new Thickness(5, 0, 5, 8) };
                rb.IsChecked = (s.CaptureAfter ?? "both") == id;
                rb.Checked += delegate
                {
                    s.CaptureAfter = id;
                    Save();
                };
                grid.Children.Add(rb);
            }
            stack.Children.Add(grid);
            var after = Theme.MetaLabel("복사하면 붙여 넣을 곳에서 바로 Ctrl+V를 누르면 돼요. 결과 창에서는 표시·자르기를 하고 다시 복사·저장해요. 화면에 고정하면 찍은 그림이 화면 맨 위에 떠 있어서, 끌어서 옮기며 다른 창과 같이 볼 수 있어요(긴 스크롤 캡처는 결과 창으로 열어요).");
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
