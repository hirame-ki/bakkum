// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 화면 캡처의 입구와 출구: 단축키·메뉴·알림 영역에서 시작하고, 찍은 그림을 설정대로 복사·저장·결과 창·최근 목록으로 보낸다.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Box = System.Drawing.Rectangle;

namespace Bakkum
{
    public static class CaptureUi
    {
        /// 시작 방식: 새 캡처 · 직접 지정 · 창 · 단위 영역 · 전체 화면 · 크기 지정 · 스크롤 캡처 · 찍어서 고정 · 화면 확대 · 화면에 그리기 · 지난 영역 · 시간 두고 · 캡처 목록
        public static readonly string[] StartIds = { "smart", "area", "window", "unit", "full", "fixed", "scroll", "pin", "zoom", "draw", "last", "delay", "history" };
        public static readonly string[] StartLabels = { "새 캡처", "직접 지정", "창", "단위 영역", "전체 화면", "크기 지정", "스크롤 캡처", "찍어서 고정", "화면 확대", "화면에 그리기", "지난 영역 다시", "시간 두고 캡처", "캡처 목록" };

        static CaptureSession session;
        static CaptureCountdown countdown;
        static bool busy;

        static Hue Paper
        {
            get { return Theme.HueOf("record"); }
        }

        /// 고르는 중이거나 기다리는 중인지
        public static bool Busy
        {
            get { return busy; }
        }

        public static string LabelOf(string id)
        {
            int i = Array.IndexOf(StartIds, id);
            if (i < 0 && id == "say") return SayWindow.Label;
            return i >= 0 ? StartLabels[i] : id;
        }

        /// 단축키에서: 누른 순간의 화면을 바로 얼린다
        public static void Start(string mode)
        {
            Start(mode, 0, null);
        }

        /// 메뉴·알림 영역에서: 메뉴가 화면에서 사라진 뒤에 얼린다
        public static void StartSoon(string mode)
        {
            Start(mode, 220, null);
        }

        /// wait: 얼리기 전에 기다릴 시간(ms). from: 이 캡처를 연 결과 창(찍으면 그 창에 담는다).
        internal static void Start(string mode, int wait, CaptureEditor from)
        {
            if (mode == "history")
            {
                CaptureHistoryWindow.Open();
                return;
            }
            // 화면 확대·그리기 중에는 단축키가 그 창으로 간다(같은 키 = 끝내기, 확대 중 그리기 키 = 그리기로)
            if (CaptureZoom.Active && CaptureZoom.TakeHotkey(mode)) return;
            if (mode == "zoom" || mode == "draw")
            {
                // 캡처할 곳을 고르는 중·녹화를 준비하는 중에는 덮지 않는다
                if (ZoomBlocked())
                {
                    if (from != null) from.Reveal();
                    return;
                }
                if (wait <= 0)
                {
                    CaptureZoom.Start(mode);
                    return;
                }
                // 메뉴·알림 영역에서: 메뉴가 화면에서 사라진 뒤에 얼린다
                var later = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(wait) };
                later.Tick += delegate
                {
                    later.Stop();
                    // 기다리는 동안 캡처·녹화 준비가 시작됐거나 확대가 이미 떠 있으면 하지 않는다
                    if (ZoomBlocked() || CaptureZoom.Active) return;
                    CaptureZoom.Start(mode);
                };
                later.Start();
                return;
            }
            if (RecordUi.Active && !RecordUi.Recording)
            {
                // 녹화할 곳을 고르는 화면과 겹치지 않게
                App.Notify("화면 캡처", "화면 녹화를 준비하는 중이에요. 녹화 창을 닫은 뒤 다시 찍어 주세요.", false);
                if (from != null) from.Reveal();
                return;
            }
            if (busy)
            {
                // 스크롤 캡처 중에 다시 부르면(단축키를 한 번 더 누르면) 여기까지 찍고 끝낸다
                if (CaptureScrollUi.Active)
                {
                    CaptureScrollUi.StopNow();
                    return;
                }
                // 이미 고르는 중: 덮는 창을 다시 앞으로
                if (session != null)
                {
                    foreach (var o in session.Overlays) o.Activate();
                }
                // 결과 창에서 [새 캡처]를 눌러 숨겼던 창은 다시 보인다
                if (from != null) from.Reveal();
                return;
            }
            busy = true;
            if (mode == "delay")
            {
                int seconds = AppSettings.Current.CaptureDelay;
                if (seconds < 1 || seconds > 30) seconds = 3;
                countdown = new CaptureCountdown(seconds);
                countdown.Done = delegate (bool go)
                {
                    countdown = null;
                    if (!go)
                    {
                        busy = false;
                        if (from != null) from.Reveal();
                        return;
                    }
                    Begin("smart", from);
                };
                countdown.Show();
                return;
            }
            if (wait <= 0)
            {
                Begin(mode, from);
                return;
            }
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(wait) };
            t.Tick += delegate
            {
                t.Stop();
                Begin(mode, from);
            };
            t.Start();
        }

        /// 화면 확대·그리기를 지금 열면 안 되는지(캡처할 곳을 고르는 중 · 녹화를 준비하는 중)
        internal static bool ZoomBlocked()
        {
            return busy || (RecordUi.Active && !RecordUi.Recording);
        }

        static void Begin(string mode, CaptureEditor from)
        {
            var s = AppSettings.Current;
            CaptureDesk desk;
            try
            {
                desk = CaptureDesk.Grab(s.CaptureCursor, null);
            }
            catch (Exception ex)
            {
                busy = false;
                Log.Write("화면 캡처 얼리기 실패: " + ex.GetType().Name + " " + ex.Message);
                App.Notify("화면 캡처", ex is UserFacingException ? ex.Message : "화면을 읽지 못했어요. 잠시 뒤에 다시 해 주세요.", true);
                if (from != null) from.Reveal();
                return;
            }
            if (mode == "full")
            {
                Box r = s.CaptureAllScreens ? desk.Bounds : desk.ScreenAt(desk.Cursor).Real;
                busy = false;
                Deliver(Result(desk, r, "full"), from);
                return;
            }
            if (mode == "last")
            {
                Box b;
                if (TryParseBox(s.CaptureLast, out b))
                {
                    Box r = Box.Intersect(b, desk.Bounds);
                    if (r.Width > 0 && r.Height > 0)
                    {
                        busy = false;
                        Deliver(Result(desk, r, "last"), from);
                        return;
                    }
                }
                App.Notify("화면 캡처", "지난번에 찍은 곳이 없어서 새로 골라요.", false);
                mode = "smart";
            }
            try
            {
                // 찍어서 고정: 새 캡처처럼 고르고, 찍으면 설정과 상관없이 화면에 고정한다
                session = mode == "pin" ? new CaptureSession(desk, "smart", false, "pin") : new CaptureSession(desk, mode, false);
                session.Done = delegate (CaptureResult r)
                {
                    session = null;
                    busy = false;
                    if (r != null) Deliver(r, from);
                    else if (from != null) from.Reveal();
                };
                session.Scroll = delegate (Box where)
                {
                    // 고르기 화면은 닫혔고, 이제 진짜 화면을 내려 가며 찍는다. 끝날 때까지 다른 캡처는 시작하지 않는다.
                    session = null;
                    CaptureScrollUi.Start(desk, where, delegate (CaptureResult r)
                    {
                        busy = false;
                        if (r != null) Deliver(r, from);
                        else if (from != null) from.Reveal();
                    });
                };
                session.Record = delegate (Box where, Box monitor)
                {
                    // 고르기 화면은 닫혔다. 캡처는 끝났고, 여기서부터는 화면 녹화가 맡는다.
                    session = null;
                    busy = false;
                    RecordUi.StartAt(where, monitor, delegate (bool started)
                    {
                        if (from == null) return;
                        // [새 캡처]로 숨겼던 결과 창: 녹화를 시작했으면 찍히지 않게 작업 표시줄로 내려 두고, 그만뒀으면 다시 보인다
                        if (started) from.RevealMinimized();
                        else from.Reveal();
                    });
                };
                session.Show();
            }
            catch (Exception ex)
            {
                session = null;
                busy = false;
                Log.Write("화면 캡처 고르기 창 실패: " + ex.GetType().Name + " " + ex.Message);
                App.Notify("화면 캡처", "캡처 화면을 열지 못했어요. 다시 해 주세요.", true);
                if (from != null) from.Reveal();
            }
        }

        static CaptureResult Result(CaptureDesk desk, Box r, string mode)
        {
            return new CaptureResult
            {
                Image = desk.Crop(r),
                Region = r,
                Title = desk.TitleAt(new Point(r.X + r.Width / 2, r.Y + r.Height / 2)),
                Time = desk.Time,
                Mode = mode,
                Scale = desk.ScreenAt(new Point(r.X + r.Width / 2, r.Y + r.Height / 2)).Scale
            };
        }

        /// 찍은 뒤 할 일을 정한다. how: 고르기 막대에서 고른 것("" = 설정대로 · copy · save · edit · pin),
        /// after: 설정의 '찍은 뒤'(both · copy · editor · pin), autoSave: 찍을 때마다 파일로도 저장.
        internal static void Plan(string how, string after, bool autoSave, out bool copy, out bool edit, out bool save)
        {
            bool pin;
            Plan(how, after, autoSave, out copy, out edit, out save, out pin);
        }

        /// pin: 화면에 고정한다(복사도 한다. 결과 창은 열지 않는다).
        internal static void Plan(string how, string after, bool autoSave, out bool copy, out bool edit, out bool save, out bool pin)
        {
            how = how ?? "";
            pin = how == "pin" || (how == "" && after == "pin");
            copy = how == "copy" || how == "pin" || (how == "" && after != "editor");
            edit = how == "edit" || (how == "" && after != "copy" && after != "pin");
            save = how == "save" || (how == "" && autoSave);
        }

        /// 그 방식으로 찍었을 때 쓸 '찍은 뒤'. 스크롤 캡처는 길어서 화면에 띄워 두기에 맞지 않으니,
        /// '복사 + 화면에 고정'이어도 복사하고 결과 창을 연다(결과 창의 더 보기에서 고정할 수 있다).
        internal static string AfterFor(string mode, string after)
        {
            return mode == "scroll" && after == "pin" ? "both" : after;
        }

        /// 알림 영역 메뉴의 '고정한 캡처 모두 닫기' 줄(고정한 것이 없으면 null). 화면 밖으로 밀려나 못 찾는 그림도 여기서 닫는다.
        internal static string UnpinLabel()
        {
            int n = CapturePin.Count;
            return n > 0 ? "고정한 캡처 모두 닫기 (" + n + "개)" : null;
        }

        /// 찍은 그림을 설정대로 보낸다: 지난 영역 기억 → 최근 목록 → (파일 저장) → (복사) → (결과 창 또는 알림)
        internal static void Deliver(CaptureResult r, CaptureEditor from)
        {
            var s = AppSettings.Current;
            bool copy, edit, save, pin;
            Plan(r.How, AfterFor(r.Mode, s.CaptureAfter), s.CaptureAutoSave, out copy, out edit, out save, out pin);
            s.CaptureLast = FormatBox(r.Region);
            s.SaveQuietly();
            if (s.CaptureHistory) CaptureStore.Add(r);
            if (r.How == "text")
            {
                ReadAndCopy(r, from);
                return;
            }
            string saved = null;
            if (save)
            {
                try
                {
                    saved = SaveToFolder(r.Image, r.Time);
                }
                catch (Exception ex)
                {
                    Log.Write("캡처 저장 실패: " + ex.GetType().Name);
                    App.Notify("화면 캡처", ex is UserFacingException ? ex.Message : "캡처를 파일로 저장하지 못했어요. 저장 폴더를 확인해 주세요.", true);
                }
            }
            bool copied = false;
            if (copy)
            {
                copied = Copy(r.Image);
                if (!copied) App.Notify("화면 캡처", pin ? "다른 프로그램이 클립보드를 쓰고 있어서 복사하지 못했어요. 고정한 그림을 오른쪽 클릭해 [복사]를 눌러 주세요." : "다른 프로그램이 클립보드를 쓰고 있어서 복사하지 못했어요. 결과 창의 [복사]를 다시 눌러 주세요.", true);
            }
            if (pin)
            {
                // 그림이 화면에 떠 있는 것이 곧 알림이다(따로 알리지 않는다)
                try
                {
                    CapturePin.Show(r);
                }
                catch (Exception ex)
                {
                    Log.Write("화면에 고정 실패: " + ex.GetType().Name);
                    App.Notify("화면 캡처", "그림을 화면에 띄우지 못했어요." + (copied ? " 복사는 했어요." : ""), true);
                }
                if (from != null) from.Reveal();
                return;
            }
            if (edit)
            {
                CaptureEditor.Open(r, from, copied);
                return;
            }
            if (from != null) from.Reveal();
            string size = r.Region.Width + " × " + r.Region.Height;
            if (copied)
            {
                var result = r;
                Toast.ShowOffer("캡처를 복사했어요", size + " · 붙여 넣을 곳에서 Ctrl+V를 누르세요." + (saved != null ? " 파일로도 저장했어요." : ""), "편집", delegate { CaptureEditor.Open(result, null, true); });
            }
            else if (saved != null)
            {
                string path = saved;
                Toast.ShowOffer("캡처를 저장했어요", Path.GetFileName(path), "폴더 열기", delegate { Util.Reveal(path); });
            }
        }

        // ── 복사·저장 ──

        /// 클립보드에 그림으로 넣는다(그림 + PNG). 다른 프로그램이 클립보드를 잡고 있으면 몇 번 다시 해 본다.
        internal static bool Copy(BitmapSource img)
        {
            DataObject data;
            try
            {
                data = new DataObject();
                data.SetImage(Opaque(img));
                // 오피스·한글·브라우저는 PNG를 먼저 읽는다(색이 정확하고 투명한 곳이 남는다)
                data.SetData("PNG", new MemoryStream(PhotoRender.Encode(img, "png", 0)), false);
            }
            catch (Exception ex)
            {
                Log.Write("캡처 복사 준비 실패: " + ex.GetType().Name);
                return false;
            }
            for (int i = 0; i < 6; i++)
            {
                try
                {
                    Clipboard.SetDataObject(data, true);
                    return true;
                }
                catch (ExternalException)
                {
                    Thread.Sleep(80);
                }
            }
            Log.Write("캡처 복사 실패: 클립보드를 열지 못함");
            return false;
        }

        /// 시험에서만: 바꿈 메뉴를 여는 대신 파일 목록을 받을 곳
        internal static Action<List<string>> MenuSink;

        /// 저장해 둔 캡처 파일들로 바꿈 메뉴를 연다(마우스 자리에). 결과는 메뉴가 늘 하던 대로 그 파일들 옆(캡처 폴더)에 생긴다.
        internal static void SendToMenu(List<string> files)
        {
            if (MenuSink != null)
            {
                MenuSink(files);
                return;
            }
            App.ShowMenuForFiles(files);
        }

        /// 시험에서만: 진짜 클립보드 대신 글자를 받을 곳(시험이 사용자의 클립보드를 덮어쓰지 않게)
        internal static Action<string> TextSink;

        /// 클립보드에 글자로 넣는다
        internal static bool CopyText(string text)
        {
            if (TextSink != null)
            {
                TextSink(text);
                return true;
            }
            for (int i = 0; i < 6; i++)
            {
                try
                {
                    Clipboard.SetDataObject(text ?? "", true);
                    return true;
                }
                catch (ExternalException)
                {
                    Thread.Sleep(80);
                }
            }
            Log.Write("글자 복사 실패: 클립보드를 열지 못함");
            return false;
        }

        /// 오래 걸리는 일(글자 읽기·얼굴 찾기)을 다른 스레드에서 하고, 끝나면 화면 스레드에서 done(결과, 오류 문장)을 부른다.
        /// 오류 문장은 사용자에게 보일 말이다(UserFacingException의 말, 아니면 fallback).
        internal static void InBackground<T>(Func<T> work, string fallback, Action<T, string> done)
        {
            var ui = Dispatcher.CurrentDispatcher;
            var t = new Thread(delegate ()
            {
                T result = default(T);
                string error = null;
                try
                {
                    result = work();
                }
                catch (UserFacingException ex)
                {
                    error = ex.Message;
                }
                catch (Exception ex)
                {
                    Log.Write("캡처 뒤 작업 실패: " + ex.GetType().Name + " 0x" + ex.HResult.ToString("X8"));
                    error = fallback;
                }
                ui.BeginInvoke(new Action(delegate { done(result, error); }));
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        /// 고르기 화면의 [글자]: 찍은 곳의 글자를 읽어 바로 복사한다(그림은 복사하지 않는다)
        static void ReadAndCopy(CaptureResult r, CaptureEditor from)
        {
            var img = r.Image;
            Toast.ShowMessage("글자를 읽는 중이에요", r.Region.Width + " × " + r.Region.Height, false);
            InBackground(delegate { return CaptureRead.TextOf(CaptureRead.Lines(img)); }, "글자를 읽지 못했어요. 다시 해 주세요.", delegate (string text, string error)
            {
                if (from != null) from.Reveal();
                if (error != null)
                {
                    App.Notify("글자 뽑기", error, true);
                    return;
                }
                TextRead(r, text);
            });
        }

        /// 읽은 글자를 복사하고 알린다. 복사했으면 true.
        internal static bool TextRead(CaptureResult r, string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                var shot = r;
                Toast.ShowOffer("글자를 찾지 못했어요", "글자가 또렷이 보이게 조금 넓게 골라 다시 해 보세요.", "그림 보기", delegate { CaptureEditor.Open(shot, null, false); });
                return false;
            }
            if (!CopyText(text))
            {
                App.Notify("글자 뽑기", "다른 프로그램이 클립보드를 쓰고 있어서 복사하지 못했어요. 다시 해 주세요.", true);
                return false;
            }
            string all = text;
            string first = text.Replace("\r", "").Split('\n')[0].Trim();
            if (first.Length > 34) first = first.Substring(0, 34) + "…";
            Toast.ShowOffer("글자 " + CaptureRead.LineCount(text) + "줄을 복사했어요", first + " · Ctrl+V로 붙여 넣으세요.", "고치기", delegate { CaptureTextWindow.Open(null, all, true); });
            return true;
        }

        /// 투명한 곳이 있으면 흰 바탕을 깐다(일반 그림 붙여 넣기는 투명을 모른다)
        static BitmapSource Opaque(BitmapSource img)
        {
            if (!Imaging.MayHaveAlpha(img)) return img;
            var b = Bgra.From(img);
            bool any = false;
            for (int i = 3; i < b.P.Length; i += 4)
            {
                if (b.P[i] == 255) continue;
                any = true;
                break;
            }
            if (!any) return img;
            return Imaging.Flatten(img);
        }

        /// 캡처 저장 폴더(없으면 만든다)
        public static string Folder()
        {
            string dir = AppSettings.Current.CaptureFolder;
            if (string.IsNullOrEmpty(dir)) dir = DefaultFolder();
            Directory.CreateDirectory(dir);
            return dir;
        }

        public static string DefaultFolder()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), AppInfo.Name + " 캡처");
        }

        /// 파일 이름: 캡처 2026-11-30 14.05.32.png
        internal static string FileName(DateTime t, string ext)
        {
            return "캡처 " + t.ToString("yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture) + ext;
        }

        internal static string SaveToFolder(BitmapSource img, DateTime t)
        {
            string fmt = AppSettings.Current.CaptureFormat == "jpg" ? "jpg" : "png";
            string path = Util.UniquePath(Path.Combine(Folder(), FileName(t, "." + fmt)));
            File.WriteAllBytes(path, Encode(img, fmt));
            return path;
        }

        internal static byte[] Encode(BitmapSource img, string fmt)
        {
            if (fmt == "jpg") return Imaging.Encode(Imaging.Flatten(img), "jpg", 92);
            if (fmt == "bmp") return Imaging.Encode(img, "bmp", 0);
            if (fmt == "webp") return PhotoRender.Encode(img, "webp", 0);
            return PhotoRender.Encode(img, "png", 0);
        }

        /// 끌어서 넣을 파일 자리(캐시\capture\drag). 한 시간 지난 것은 치운다.
        internal static string DragPath(DateTime t)
        {
            string dir = Path.Combine(AppInfo.CacheDir, "capture", "drag");
            Directory.CreateDirectory(dir);
            try
            {
                foreach (var f in Directory.GetFiles(dir))
                {
                    if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddHours(-1)) File.Delete(f);
                }
            }
            catch (Exception ex)
            {
                Log.Write("캡처 끌기 폴더 치우기 실패: " + ex.GetType().Name);
            }
            return Util.UniquePath(Path.Combine(dir, FileName(t, ".png")));
        }

        /// 끌어서 넣을 PNG 파일을 만든다(한글·PPT·카톡·탐색기는 파일로 받는다)
        internal static string DragFile(BitmapSource img, DateTime t)
        {
            string path = DragPath(t);
            File.WriteAllBytes(path, PhotoRender.Encode(img, "png", 0));
            return path;
        }

        /// 그 방식의 단축키 글(없으면 "")
        internal static string KeyOf(string mode)
        {
            return CaptureKeys.TextOf(mode);
        }

        // ── 지난 영역 ──

        internal static string FormatBox(Box b)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3}", b.X, b.Y, b.Width, b.Height);
        }

        internal static bool TryParseBox(string text, out Box b)
        {
            b = Box.Empty;
            if (string.IsNullOrEmpty(text)) return false;
            var p = text.Split(',');
            if (p.Length != 4) return false;
            int x, y, w, h;
            if (!int.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out x) || !int.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out y)
                || !int.TryParse(p[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out w) || !int.TryParse(p[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out h)) return false;
            if (w < 1 || h < 1) return false;
            b = new Box(x, y, w, h);
            return true;
        }

        // ── 끝낼 때 ──

        public static void StopForQuit()
        {
            if (countdown != null) countdown.Cancel();
            if (session != null) session.Cancel();
            CaptureScrollUi.Cancel();
            CapturePin.CloseAll();
            CaptureZoom.StopForQuit();
        }

        // ── 그림 확인 ──

        /// 그림 확인용 가짜 화면(1920×1080, 150% 배율): 바탕 + 창 두 개(제목 줄·글 줄·단추)
        internal static CaptureDesk DemoDesk()
        {
            int w = 1920, h = 1080;
            var dv = new DrawingVisual();
            var win1 = new Rect(150, 120, 1000, 700);
            var win2 = new Rect(980, 420, 760, 520);
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(new LinearGradientBrush(Theme.Hex(0x8EC5FC), Theme.Hex(0xE0C3FC), 45), null, new Rect(0, 0, w, h));
                DemoWindow(dc, win1, "가정통신문 초안 - 메모장", 9);
                DemoWindow(dc, win2, "학급 시간표", 6);
                dc.DrawRectangle(Theme.Frozen(Theme.Hex(0xF3F3F3)), null, new Rect(0, h - 72, w, 72));
            }
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            var px = new byte[w * h * 4];
            rtb.CopyPixels(px, w * 4, 0);
            var desk = CaptureDesk.Fake(new List<Box> { new Box(0, 0, w, h) }, new List<byte[]> { px }, 1.5);
            var a = new CaptureWin { Hwnd = new IntPtr(2), Real = Box2(win2), Raw = Box2(win2), Title = "학급 시간표", Class = "Demo" };
            a.Kids.Add(new CaptureWin { Hwnd = new IntPtr(3), Real = new Box((int)win2.X + 24, (int)win2.Y + 84, (int)win2.Width - 48, 180), Parent = a, Class = "Demo" });
            var b = new CaptureWin { Hwnd = new IntPtr(1), Real = Box2(win1), Raw = Box2(win1), Title = "가정통신문 초안 - 메모장", Class = "Demo" };
            b.Kids.Add(new CaptureWin { Hwnd = new IntPtr(4), Real = new Box((int)win1.X + 24, (int)win1.Y + 84, (int)win1.Width - 48, 300), Parent = b, Class = "Demo" });
            desk.Windows.Add(a);
            desk.Windows.Add(b);
            desk.Windows.Add(new CaptureWin { Hwnd = new IntPtr(5), Real = new Box(0, h - 72, w, 72), Raw = new Box(0, h - 72, w, 72), Title = "", Class = "Shell_TrayWnd" });
            return desk;
        }

        static Box Box2(Rect r)
        {
            return new Box((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height);
        }

        static void DemoWindow(DrawingContext dc, Rect r, string title, int lines)
        {
            dc.DrawRoundedRectangle(Brushes.White, new Pen(Theme.Frozen(Theme.Hex(0xD0D0D0)), 1), r, 10, 10);
            dc.DrawRectangle(Theme.Frozen(Theme.Hex(0xF5F5F7)), null, new Rect(r.X + 1, r.Y + 1, r.Width - 2, 52));
            var ft = new FormattedText(title, CultureInfo.GetCultureInfo("ko-KR"), FlowDirection.LeftToRight, new Typeface(Theme.Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 22, Theme.Ink, 1.0);
            dc.DrawText(ft, new Point(r.X + 24, r.Y + 13));
            for (int i = 0; i < lines; i++)
            {
                double y = r.Y + 96 + i * 46;
                if (y > r.Bottom - 40) break;
                dc.DrawRoundedRectangle(Theme.Frozen(Theme.Hex(0xE4E7EC)), null, new Rect(r.X + 40, y, (r.Width - 80) * (i % 3 == 2 ? 0.6 : 0.92), 16), 8, 8);
            }
            dc.DrawRoundedRectangle(Theme.Frozen(Theme.Hex(0x4C6EF5)), null, new Rect(r.Right - 180, r.Bottom - 70, 140, 44), 10, 10);
        }

        /// state: pick(칸 위에 마우스) · window(창 방식) · adjust(고른 뒤) · fixed(크기 지정) · area(직접 지정) · scroll(스크롤 방식)
        public static Window PreviewOverlay(string state)
        {
            var desk = DemoDesk();
            string mode = state == "fixed" ? "fixed" : state == "area" ? "area" : state == "window" ? "window" : state == "scroll" ? "scroll" : "smart";
            var s = new CaptureSession(desk, mode, true);
            if (state == "adjust") s.PreviewAt(new Point(700, 500), "adjust", new Rect(174, 204, 952, 300));
            else s.PreviewAt(new Point(700, 300), "pick", null);
            return s.Overlays[0];
        }
    }

    /// 시간 두고 캡처: 오른쪽 아래의 작은 초 세기. 찍히지 않고, 다른 창의 포커스를 빼앗지 않는다(메뉴를 펼쳐 둔 채 기다린다).
    sealed class CaptureCountdown : Window
    {
        readonly TextBlock digit;
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        int left;
        bool finished;

        public Action<bool> Done;

        public CaptureCountdown(int seconds)
        {
            left = seconds;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            SizeToContent = SizeToContent.WidthAndHeight;
            Title = "시간 두고 캡처 · " + AppInfo.Name;
            FontFamily = Theme.Font;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            Cursor = Cursors.Hand;
            var hue = Theme.HueOf("record");
            digit = Theme.Text(left.ToString(CultureInfo.InvariantCulture), 30, FontWeights.Bold, Theme.Ink);
            digit.HorizontalAlignment = HorizontalAlignment.Center;
            digit.VerticalAlignment = VerticalAlignment.Center;
            var circle = new Grid { Width = 56, Height = 56 };
            circle.Children.Add(new Border { Background = hue.VividBrush, CornerRadius = new CornerRadius(28) });
            circle.Children.Add(digit);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(circle);
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 4, 0) };
            words.Children.Add(Theme.Text("초 뒤에 캡처해요", 14.5, FontWeights.Bold, Theme.Ink));
            words.Children.Add(Theme.MetaLabel("메뉴를 펼쳐 두세요 · 누르면 취소"));
            row.Children.Add(words);
            var card = Theme.Card(row, 14);
            card.Margin = new Thickness(16);
            Content = card;
            MouseLeftButtonDown += delegate { End(false); };
            timer.Tick += delegate
            {
                left--;
                if (left <= 0)
                {
                    End(true);
                    return;
                }
                digit.Text = left.ToString(CultureInfo.InvariantCulture);
                digit.BeginAnimation(OpacityProperty, new DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(180)));
            };
            SourceInitialized += delegate { ScreenArea.Float(this, false); };
            Loaded += delegate
            {
                var area = SystemParameters.WorkArea;
                Left = area.Right - ActualWidth - 8;
                Top = area.Bottom - ActualHeight - 8;
                timer.Start();
            };
        }

        public void Cancel()
        {
            End(false);
        }

        void End(bool go)
        {
            if (finished) return;
            finished = true;
            timer.Stop();
            var h = Done;
            Close();
            if (h == null) return;
            if (!go)
            {
                h(false);
                return;
            }
            // 이 창이 화면에서 사라진 뒤에 찍는다
            var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            wait.Tick += delegate
            {
                wait.Stop();
                h(true);
            };
            wait.Start();
        }
    }
}
