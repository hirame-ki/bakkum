// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 화면에 고정 시험(capture 묶음의 한 부분). 고정 창은 화면 밖에 띄워 마우스·키를 그대로 넣어 보고,
// 진짜 화면에는 지어낸 무늬 그림을 1초쯤 띄워 픽셀 그대로 보이는지만 잰다(클립보드는 건드리지 않는다).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Box = System.Drawing.Rectangle;

namespace Bakkum
{
    static partial class ToolTest
    {
        /// 한 픽셀 단위의 무늬(밀리거나 흐려지면 바로 드러난다): 체크무늬 + 굵은 띠 + 대각선
        static BitmapSource PinPattern(int w, int h)
        {
            var b = new Bgra(w, h);
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int i = (y * w + x) * 4;
                    bool check = ((x + y) & 1) == 0, band = (y / 24) % 2 == 0, diag = (x - y) % 31 == 0;
                    b.P[i] = (byte)(diag ? 20 : check ? 250 : band ? 200 : 60);
                    b.P[i + 1] = (byte)(diag ? 40 : check ? 240 : 90 + x % 100);
                    b.P[i + 2] = (byte)(diag ? 230 : check ? 235 : 40 + y % 150);
                    b.P[i + 3] = 255;
                }
            }
            return b.ToBitmap();
        }

        static void CapPinChecks()
        {
            var st = AppSettings.Current;
            string folder0 = st.CaptureFolder;
            // 찍은 뒤 할 일
            bool copy, edit, save, pin;
            CaptureUi.Plan("pin", "both", false, out copy, out edit, out save, out pin);
            bool byButton = copy && !edit && !save && pin;
            CaptureUi.Plan("", "pin", true, out copy, out edit, out save, out pin);
            bool bySetting = copy && !edit && save && pin;
            CaptureUi.Plan("", "both", false, out copy, out edit, out save, out pin);
            bool usual = copy && edit && !pin;
            CaptureUi.Plan("copy", "pin", false, out copy, out edit, out save, out pin);
            Check("화면에 고정: 막대의 [고정]이나 설정의 '복사 + 화면에 고정'이면 복사하고 띄운다(결과 창은 열지 않는다)", byButton && bySetting && usual && copy && !pin && !edit, byButton + " " + bySetting + " " + usual);
            // 스크롤 캡처는 길어서 띄워 두기에 맞지 않는다: 설정이 '복사 + 화면에 고정'이어도 복사하고 결과 창을 연다
            CaptureUi.Plan("", CaptureUi.AfterFor("scroll", "pin"), false, out copy, out edit, out save, out pin);
            Check("화면에 고정: 스크롤 캡처는 '복사 + 화면에 고정'이어도 결과 창으로 연다(다른 방식·다른 설정은 그대로)", copy && edit && !pin
                && CaptureUi.AfterFor("smart", "pin") == "pin" && CaptureUi.AfterFor("full", "pin") == "pin" && CaptureUi.AfterFor("scroll", "copy") == "copy" && CaptureUi.AfterFor("scroll", "editor") == "editor", CaptureUi.AfterFor("scroll", "pin"));

            // 고르기 화면: 고른 뒤 P
            var desk = CaptureUi.DemoDesk();
            CaptureResult got = null;
            int ended = 0;
            var ses = new CaptureSession(desk, "smart", true);
            ses.Done = delegate (CaptureResult r)
            {
                got = r;
                ended++;
            };
            ses.MoveTo(new Point(700, 300));
            ses.PressAt(new Point(700, 300), 1);
            ses.ReleaseAt(new Point(700, 300), null);
            bool took = ses.HandleKey(Key.P, NoMods);
            Check("고르기 화면: 고른 뒤 P를 누르면 '화면에 고정'으로 찍는다", took && ended == 1 && got != null && got.How == "pin" && got.Region == new Box(174, 204, 952, 300), got == null ? "없음" : got.How + " " + got.Region);

            // '찍어서 고정'으로 시작했으면 Enter만 눌러도 고정으로 찍는다(설정의 '찍은 뒤'와 상관없이)
            got = null;
            ended = 0;
            ses = new CaptureSession(desk, "smart", true, "pin");
            ses.Done = delegate (CaptureResult r)
            {
                got = r;
                ended++;
            };
            ses.MoveTo(new Point(700, 300));
            ses.PressAt(new Point(700, 300), 1);
            ses.ReleaseAt(new Point(700, 300), null);
            ses.HandleKey(Key.Enter, NoMods);
            bool byStart = ended == 1 && got != null && got.How == "pin";
            got = null;
            ended = 0;
            ses = new CaptureSession(desk, "smart", true, "pin");
            ses.Done = delegate (CaptureResult r)
            {
                got = r;
                ended++;
            };
            ses.MoveTo(new Point(700, 300));
            ses.PressAt(new Point(700, 300), 1);
            ses.ReleaseAt(new Point(700, 300), null);
            ses.HandleKey(Key.C, Ctrl);
            Check("찍어서 고정으로 시작하면 Enter만 눌러도 고정으로 찍고, Ctrl+C(복사만)는 그대로 복사만 한다", byStart && ended == 1 && got != null && got.How == "copy"
                && CaptureUi.StartIds.Contains("pin") && CaptureUi.LabelOf("pin") == "찍어서 고정" && CaptureKeys.Modes.SequenceEqual(CaptureUi.StartIds), got == null ? "없음" : got.How);

            // 고정 창(화면 밖에 띄운다)
            CapturePin.CloseAll();
            var img = PinPattern(600, 300);
            BitmapSource copied = null;
            CapturePin.CopyHookForTest = delegate (BitmapSource b)
            {
                copied = b;
                return true;
            };
            st.CaptureFolder = P("capture_saved");
            // 이 PC의 배율로 띄운다(창을 옮기면 윈도우가 화면 픽셀에 맞추므로, 자리 견주기는 한 픽셀만큼 여유를 둔다)
            double dpi = MenuWindow.DpiScale(), bw = 600 / dpi, bh = 300 / dpi;
            var p = CapturePin.ForTest(img, new DateTime(2026, 12, 1, 14, 5, 32), "가정통신문 초안 - 메모장", new Rect(-20000, -20000, bw, bh), dpi);
            try
            {
                p.Show();
                PumpUi(200);
                Rect r0 = p.ImageRectForTest;
                Check("고정 창: 그림 한 픽셀이 화면 한 픽셀이 되게 띄운다(창 좌표로는 1/배율)", CapturePin.Count == 1 && Math.Abs(r0.Width - bw) < 0.01 && Math.Abs(r0.Height - bh) < 0.01 && p.ZoomForTest == 1 && p.Topmost && !p.ShowInTaskbar, (r0.Width * dpi).ToString("0.#") + "×" + (r0.Height * dpi).ToString("0.#") + "픽셀");
                // 휠: 마우스 아래(그림의 왼쪽 위에서 1/4 자리)를 그대로 두고 커진다
                var at = new Point(16 + bw / 4, 16 + bh / 4);
                p.HandleWheel(120, false, at);
                Rect r1 = p.ImageRectForTest;
                bool grew = Math.Abs(p.ZoomForTest - 1.1) < 0.001 && Math.Abs(r1.Width - bw * 1.1) < 0.01;
                bool anchored = Math.Abs((r1.X + r1.Width * 0.25) - (r0.X + bw / 4)) < 1.0 && Math.Abs((r1.Y + r1.Height * 0.25) - (r0.Y + bh / 4)) < 1.0;
                Check("고정 창: 휠을 굴리면 마우스 아래 자리는 그대로 두고 커지고, 크기를 잠깐 알려 준다", grew && anchored && p.TagForTest == "110%", p.ZoomForTest.ToString("0.000") + " · " + p.TagForTest);
                for (int i = 0; i < 60; i++) p.HandleWheel(-120, false, at);
                Rect tiny = p.ImageRectForTest;
                Check("고정 창: 아무리 줄여도 짧은 변이 24보다 작아지지 않는다", Math.Abs(tiny.Height - 24) < 0.5 && tiny.Width > 40 && tiny.Width < bw, tiny.Width.ToString("0.#") + "×" + tiny.Height.ToString("0.#"));
                for (int i = 0; i < 80; i++) p.HandleWheel(120, false, at);
                Check("고정 창: 6배까지만 커진다", Math.Abs(p.ZoomForTest - 6) < 0.001, p.ZoomForTest.ToString("0.00"));
                p.HandleWheel(-120, true, at);
                p.HandleWheel(-120, true, at);
                bool faded = Math.Abs(p.Opacity - 0.8) < 0.001 && p.TagForTest == "비침 20%";
                for (int i = 0; i < 20; i++) p.HandleWheel(-120, true, at);
                Check("고정 창: Ctrl+휠로 비쳐 보이게 하되 아주 안 보이게 되지는 않는다", faded && Math.Abs(p.Opacity - 0.2) < 0.001, p.Opacity.ToString("0.0"));
                bool one = p.HandleKey(Key.D1, NoMods);
                Rect back = p.ImageRectForTest;
                Check("고정 창: 1(또는 두 번 누르기)로 원래 크기·불투명으로 돌아온다", one && p.ZoomForTest == 1 && p.Opacity == 1 && Math.Abs(back.Width - bw) < 0.01, p.ZoomForTest + " " + p.Opacity);
                double left = p.Left, top = p.Top;
                p.HandleKey(Key.Right, NoMods);
                p.HandleKey(Key.Down, Shift);
                Check("고정 창: 방향키로 화면 한 픽셀(Shift는 열 픽셀)씩 옮긴다", Math.Abs((p.Left - left) * dpi - 1) < 0.01 && Math.Abs((p.Top - top) * dpi - 10) < 0.01, ((p.Left - left) * dpi).ToString("0.##") + "," + ((p.Top - top) * dpi).ToString("0.##") + "픽셀");
                bool plain = p.HandleKey(Key.C, NoMods), c = p.HandleKey(Key.C, Ctrl);
                Check("고정 창: Ctrl+C로 그 그림을 복사한다", !plain && c && copied == img && p.TagForTest == "복사했어요", p.TagForTest);
                bool s = p.HandleKey(Key.S, Ctrl);
                bool savedOk = s && p.LastSavedForTest != null && File.Exists(p.LastSavedForTest) && Path.GetFileName(p.LastSavedForTest).StartsWith("캡처 2026-12-01 14.05.32", StringComparison.Ordinal);
                int sw = 0, sh = 0;
                if (savedOk)
                {
                    using (var fs = File.OpenRead(p.LastSavedForTest))
                    {
                        var f = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
                        sw = f.PixelWidth;
                        sh = f.PixelHeight;
                    }
                }
                Check("고정 창: Ctrl+S로 캡처 폴더에 원래 크기 그대로 저장한다", savedOk && sw == 600 && sh == 300, (p.LastSavedForTest == null ? "없음" : Path.GetFileName(p.LastSavedForTest)) + " " + sw + "×" + sh);
                string menu = string.Join(",", p.MenuForTest());
                Check("고정 창: 오른쪽 클릭 메뉴(복사·저장·손질·원래대로·비침·닫기)", menu == "복사,캡처 폴더에 저장,결과 창에서 손질,-,원래 크기·불투명으로,불투명,비쳐 보이게 30%,비쳐 보이게 60%,-,닫기", menu);
                p.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseEnterEvent });
                bool shown = p.CloseShownForTest;
                p.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseLeaveEvent });
                Check("고정 창: 마우스를 올리면 닫기 단추가 보이고, 치우면 숨는다", shown && !p.CloseShownForTest, null);

                // 둘째 창, 모두 닫기
                var q = CapturePin.ForTest(PinPattern(200, 120), DateTime.Now, "", new Rect(-20000, -19000, 200, 120), 1);
                q.Show();
                PumpUi(100);
                bool two = CapturePin.Count == 2 && q.MenuForTest().Last() == "고정한 것 모두 닫기 (2개)" && CaptureUi.UnpinLabel() == "고정한 캡처 모두 닫기 (2개)";
                bool esc = q.HandleKey(Key.Escape, NoMods);
                PumpUi(80);
                Check("고정 창: 여러 개를 띄울 수 있고, Esc는 그 창만 닫는다", two && esc && CapturePin.Count == 1 && CapturePin.AllForTest[0] == p, CapturePin.Count + "개");
                // 큰 그림(전체 화면 캡처 크기)은 1,200만 픽셀을 넘지 않는 데까지만 커진다(투명한 창은 창 크기만큼 메모리를 쓴다)
                var big = CapturePin.ForTest(PinPattern(64, 64), DateTime.Now, "전체 화면", new Rect(-20000, -18000, 1920 / dpi, 1080 / dpi), dpi);
                for (int i = 0; i < 80; i++) big.HandleWheel(120, false, new Point(40, 40));
                Rect bigRect = big.ImageRectForTest;
                double bigPixels = bigRect.Width * dpi * bigRect.Height * dpi;
                Check("고정 창: 큰 그림은 화면 픽셀 1,200만 개까지만 커진다(1920×1080이면 2.4배쯤)", big.ZoomForTest > 2.3 && big.ZoomForTest < 2.5 && bigPixels <= 12000000 * 1.001, big.ZoomForTest.ToString("0.000") + "배 · " + (bigPixels / 1000000).ToString("0.00") + "백만 픽셀");
                big.Close();
                // 아주 긴 그림(이어 붙인 것): 화면 안에 다 보이게 줄여 띄우고, 그보다 더 줄어들지 않고, 1,200만 픽셀까지만 커진다
                var longPin = CapturePin.ForTest(PinPattern(64, 64), DateTime.Now, "아주 긴 문서", new Rect(100, 50, 600, 13333), 1.5);
                longPin.FitForTest(new Rect(0, 0, 1280, 720));
                Rect longFit = longPin.ImageRectForTest;
                double fitted = longPin.ZoomForTest;
                longPin.HandleWheel(-120, false, new Point(20, 20));
                bool noSmaller = Math.Abs(longPin.ZoomForTest - fitted) < 0.000001;
                for (int i = 0; i < 80; i++) longPin.HandleWheel(120, false, new Point(20, 20));
                Rect longBig = longPin.ImageRectForTest;
                double longPixels = longBig.Width * 1.5 * longBig.Height * 1.5;
                // 1,800만 픽셀짜리라 '원래 크기'(1)로는 못 간다: 띄울 수 있는 가장 큰 배율에 머문다
                bool cannotReset = longPin.HandleKey(Key.D1, NoMods) && Math.Abs(longPin.ZoomForTest - Math.Sqrt(12000000 / (900.0 * 19999.5))) < 0.001;
                Check("고정 창: 아주 긴 그림도 화면 안에 다 보이게 띄우고, 그보다 줄어들지 않고, 1,200만 픽셀까지만 커진다", fitted < 0.1 && longFit.Height <= 648.5 && longFit.Y >= 0 && longFit.Bottom <= 720.5 && noSmaller && longPixels <= 12000000 * 1.001 && longPixels > 11000000 && cannotReset,
                    "맞춘 배율 " + fitted.ToString("0.0000") + " · 높이 " + longFit.Height.ToString("0") + " · 가장 크게 " + (longPixels / 1000000).ToString("0.00") + "백만 픽셀");
                longPin.Close();
                // 화면 가장자리: 방향키나 줄이기로 화면 밖으로 다 나가지 않는다(지어낸 화면 1280×720)
                CapturePin.ScreenForTest = new Rect(0, 0, 1280, 720);
                var edge = CapturePin.ForTest(PinPattern(64, 64), DateTime.Now, "", new Rect(-348, 100, 400, 200), 1);
                for (int i = 0; i < 5; i++) edge.HandleKey(Key.Left, Shift);
                double inside = edge.ImageRectForTest.Right;
                edge.HandleKey(Key.Right, Shift);
                double backIn = edge.ImageRectForTest.Right;
                for (int i = 0; i < 40; i++) edge.HandleKey(Key.OemMinus, NoMods);
                Rect small = edge.ImageRectForTest;
                Check("고정 창: 방향키로 옮기거나 줄여도 화면 밖으로 다 나가지 않는다(32는 걸쳐 둔다)", Math.Abs(inside - 32) < 0.01 && Math.Abs(backIn - 42) < 0.01 && small.Height < 30 && small.Right >= small.Height - 0.01 && small.X < 0,
                    "왼쪽으로 다섯 번 뒤 " + inside.ToString("0.#") + " · 줄인 뒤 " + small.X.ToString("0.#") + "~" + small.Right.ToString("0.#"));
                edge.Close();
                CapturePin.ScreenForTest = null;
                // 화면보다 큰 그림(이어 붙인 긴 그림)은 화면 안에 들어오게 줄여서 띄운다
                var tallPin = CapturePin.ForTest(PinPattern(900, 4000), DateTime.Now, "긴 문서", new Rect(100, 50, 600, 2666.7), 1.5);
                tallPin.FitForTest(new Rect(0, 0, 1280, 720));
                Rect fit = tallPin.ImageRectForTest;
                Check("고정 창: 화면보다 큰 그림은 화면의 90% 안에 들어오게 줄여 띄운다", tallPin.ZoomForTest < 1 && fit.Height <= 720 * 0.9 + 0.5 && fit.Y >= 0 && fit.Bottom <= 720.5, tallPin.ZoomForTest.ToString("0.000") + " · " + fit.Height.ToString("0"));
                CapturePin.CloseAll();
                PumpUi(80);
                Check("고정 창: 모두 닫기(알림 영역 메뉴의 줄도 사라진다)", CapturePin.Count == 0 && CaptureUi.UnpinLabel() == null, CapturePin.Count + "개");
            }
            catch (Exception ex)
            {
                Check("고정 창을 띄워 눌러 보기", false, ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                CapturePin.CopyHookForTest = null;
                CapturePin.ScreenForTest = null;
                CapturePin.CloseAll();
                st.CaptureFolder = folder0;
            }

            // 결과 창에서 Ctrl+T: 표시를 얹은 그림 그대로 띄운다
            var ed = CaptureEditor.ForTest(new CaptureResult { Image = PinPattern(400, 300), Region = new Box(0, 0, 400, 300), Title = "시험 화면", Time = new DateTime(2026, 12, 1, 14, 5, 32), Mode = "smart", Scale = 1 });
            try
            {
                bool t = ed.HandleKey(Key.T, Ctrl);
                PumpUi(120);
                var made = CapturePin.Count == 1 ? CapturePin.AllForTest[0] : null;
                Rect size = made == null ? Rect.Empty : made.ImageRectForTest;
                // 마우스가 있는 모니터의 배율로 띄운다(그 모니터에서 그림 한 픽셀 = 화면 한 픽셀)
                Point cur = CaptureDesk.CursorNow();
                double there;
                Rect scr;
                CaptureDesk.DipOf(new Box((int)cur.X, (int)cur.Y, 1, 1), out there, out scr);
                Check("결과 창: Ctrl+T(더 보기 → 화면에 고정)로 지금 그림을 마우스가 있는 화면에 픽셀 그대로 띄운다", t && made != null && Math.Abs(size.Width * there - 400) < 1.5 && Math.Abs(size.Height * there - 300) < 1.5, CapturePin.Count + "개 · " + (size.Width * there).ToString("0.#") + "×" + (size.Height * there).ToString("0.#") + "픽셀");
            }
            catch (Exception ex)
            {
                Check("결과 창에서 화면에 고정", false, ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                CapturePin.CloseAll();
                ed.Close();
            }
        }

        /// 진짜 화면에 지어낸 무늬 그림을 고정해 1초쯤 띄워, 찍은 자리에 픽셀 그대로 보이는지와 옮긴 뒤에도 그대로인지 잰다(그림은 남기지 않는다).
        static void CapPinOnScreenChecks()
        {
            CapturePin pin = null;
            try
            {
                var layout = CaptureDesk.Layout();
                var screen = layout.FirstOrDefault(x => x.Primary) ?? layout[0];
                // 화면 왼쪽 위에서 조금 들어간, 홀수 자리(배율 125%·150%에서 창 좌표가 딱 떨어지지 않는 자리)
                var region = new Box(screen.Real.X + 61, screen.Real.Y + 93, 421, 263);
                var img = PinPattern(region.Width, region.Height);
                pin = CapturePin.Show(new CaptureResult { Image = img, Region = region, Title = "시험", Time = DateTime.Now, Mode = "smart", Scale = screen.Scale });
                PumpUi(600);
                var want = Bgra.From(img);
                // 화면의 그 자리(dx·dy만큼 밀어서)와 그림이 얼마나 같은지
                Func<Box, int, int, double> agreeAt = delegate (Box where, int dx, int dy)
                {
                    var f = CaptureDesk.GrabFrame(new Box(where.X + dx, where.Y + dy, where.Width, where.Height));
                    long same = 0;
                    for (int i = 0; i < f.Px.Length; i++)
                    {
                        int v = f.Px[i];
                        if (want.P[i * 4] == (byte)v && want.P[i * 4 + 1] == (byte)(v >> 8) && want.P[i * 4 + 2] == (byte)(v >> 16)) same++;
                    }
                    return (double)same / f.Px.Length;
                };
                Func<Box, double> agree = delegate (Box where) { return agreeAt(where, 0, 0); };
                double there = agree(region);
                string off = "";
                if (there <= 0.999)
                {
                    // 어긋났으면 어느 쪽으로 몇 픽셀인지(흐려진 것이면 어디에도 안 맞는다)
                    double best = there;
                    for (int dy = -2; dy <= 2; dy++)
                    {
                        for (int dx = -2; dx <= 2; dx++)
                        {
                            double a = agreeAt(region, dx, dy);
                            if (a > best)
                            {
                                best = a;
                                off = " · " + dx + "," + dy + "만큼 밀면 " + a.ToString("0.000");
                            }
                        }
                    }
                }
                Check("진짜 화면: 고정한 그림이 찍은 그 자리에 픽셀 그대로 보인다(배율 " + Math.Round(screen.Scale * 100) + "%)", there > 0.999, "같은 픽셀 " + there.ToString("0.00000") + off);
                // 고르기 화면이 이 창을 잡을 때: 그림자 자리를 뺀 그림만 잡는다(다시 찍으면 그 그림 그대로)
                IntPtr hwnd = new System.Windows.Interop.WindowInteropHelper(pin).Handle;
                var desk = CaptureDesk.Grab(false, null);
                var path = desk.PathAt(new Point(region.X + region.Width / 2, region.Y + region.Height / 2));
                var top = path.Count > 0 ? path[0] : null;
                bool exact = false;
                if (top != null && top.Real == region)
                {
                    var again = Bgra.From(desk.Crop(region));
                    long same = 0, all = (long)region.Width * region.Height;
                    for (int i = 0; i < all; i++)
                    {
                        if (again.P[i * 4] == want.P[i * 4] && again.P[i * 4 + 1] == want.P[i * 4 + 1] && again.P[i * 4 + 2] == want.P[i * 4 + 2]) same++;
                    }
                    exact = same > all * 0.999;
                }
                Check("진짜 화면: 고르기 화면은 고정한 그림을 그림만(그림자 자리를 빼고) 창으로 잡고, 다시 찍으면 그 그림 그대로다", top != null && top.Hwnd == hwnd && top.Real == region && exact, top == null ? "창을 못 찾음" : top.Real + " · 바라는 곳 " + region);
                // 끌어서 옮긴 것처럼 창을 옮긴다(가로 160, 세로 80픽셀)
                pin.Left += 160 / screen.Scale;
                pin.Top += 80 / screen.Scale;
                PumpUi(500);
                double moved = agree(new Box(region.X + 160, region.Y + 80, region.Width, region.Height));
                Check("진짜 화면: 옮긴 뒤에도 그 자리에 픽셀 그대로 보인다", moved > 0.999, "같은 픽셀 " + moved.ToString("0.00000"));
            }
            catch (Exception ex)
            {
                Check("진짜 화면에 고정한 그림 띄우기", false, ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                if (pin != null) pin.Close();
                CapturePin.CloseAll();
                PumpUi(120);
            }
        }

        static void CapPinPictures()
        {
            foreach (string state in new[] { "plain", "hover", "hint" })
            {
                string path = P("capture_pin_" + state + ".png");
                string s = state;
                try
                {
                    if (File.Exists(path)) File.Delete(path);
                    Cli.Snap(CapturePin.Preview(s), path, 0);
                    int pw, ph;
                    using (var fs = File.OpenRead(path))
                    {
                        var f = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
                        pw = f.PixelWidth;
                        ph = f.PixelHeight;
                    }
                    Check("창 그림 capture_pin_" + s + ".png", pw > 600 && ph > 300, pw + "×" + ph);
                }
                catch (Exception ex)
                {
                    Check("창 그림 capture_pin_" + s + ".png", false, ex.GetType().Name + ": " + ex.Message);
                }
            }
        }
    }
}
