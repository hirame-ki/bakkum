// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 스크롤 캡처 시험(capture 묶음의 한 부분). 지어낸 긴 쪽을 화면 높이만큼씩 보여 주는 가짜 창을 내리며 찍어,
// 이어 붙인 그림이 그 쪽과 픽셀 하나까지 같은지 본다. 여기서는 진짜 화면도 진짜 휠도 쓰지 않는다.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Box = System.Drawing.Rectangle;

namespace Bakkum
{
    static partial class ToolTest
    {
        /// 지어낸 긴 쪽과 그것을 보여 주는 가짜 창(머리말·바닥글·스크롤 막대·떠 있는 단추·마우스 올린 줄을 켤 수 있다)
        sealed class FakeScroll
        {
            public const int White = unchecked((int)0xFFFFFFFF), Track = unchecked((int)0xFFE9E9EE), Thumb = unchecked((int)0xFF8A8F98), Glow = unchecked((int)0xFFFFF3BF);
            public const int BarW = 16, ThumbLen = 60, ButtonSide = 40;
            public readonly int W, H, PageH;
            public readonly int[] Page;
            /// 지금 맨 윗줄과, 부드럽게 내려갈 때의 목표 줄
            public int Scroll, Target;
            public int Header, Footer;
            /// 머리말 바탕을 쪽 바탕과 같은 흰색으로(글자만 진하다), 그 아래 이만큼의 줄에 옅은 그림자(아래 내용이 비쳐 보인다)
            public bool WhiteHeader;
            public int Shadow;
            public bool Bar, Button, Hover, Frozen, Smooth, Accel, Gif;
            public int HoverY = -1, Step = 100, Wheels, GifTick;
            /// 내린 뒤 이만큼의 화면 읽기 동안은 글이 조금 다르게 그려진다(흐릿하게 먼저 그리고 고치는 프로그램 흉내)
            public int BlurShots;
            int blurLeft;
            uint seed;
            /// 표의 줄마다 글이 다른지(아니면 30픽셀마다 똑같은 줄이 되풀이된다)
            readonly bool variedTable;

            public FakeScroll(int w, int h, int pageH, int seedValue, int blankFrom, int blankTo) : this(w, h, pageH, seedValue, blankFrom, blankTo, false)
            {
            }

            public FakeScroll(int w, int h, int pageH, int seedValue, int blankFrom, int blankTo, bool variedTable)
            {
                this.variedTable = variedTable;
                W = w;
                H = h;
                PageH = pageH;
                seed = (uint)seedValue;
                Page = new int[w * pageH];
                for (int i = 0; i < Page.Length; i++) Page[i] = White;
                int a = pageH * 28 / 100, b = pageH * 34 / 100, c = pageH * 46 / 100;
                Lines(0, a);
                for (int y = a; y < b; y++)
                {
                    for (int x = 0; x < w; x++) Page[y * w + x] = unchecked((int)0xFFD0EBFF);
                }
                Table(b, c);
                if (blankTo > blankFrom)
                {
                    Lines(c, blankFrom);
                    Lines(blankTo, pageH);
                }
                else Lines(c, pageH);
            }

            int Next(int n)
            {
                seed = seed * 1664525 + 1013904223;
                return (int)((seed >> 8) % (uint)n);
            }

            /// 글 줄처럼 보이는 것: 줄마다 낱말 덩어리, 덩어리 안은 픽셀마다 다르다(줄 하나하나가 서로 달라야 자리를 찾는다)
            void Lines(int y0, int y1)
            {
                int y = y0 + 10;
                while (y + 14 < y1)
                {
                    int x = 16;
                    while (x < W - 100)
                    {
                        int len = 20 + Next(60);
                        for (int yy = 0; yy < 14; yy++)
                        {
                            for (int xx = 0; xx < len; xx++)
                            {
                                if (Next(3) == 0) continue;
                                int g = Next(0x60);
                                Page[(y + yy) * W + x + xx] = unchecked((int)0xFF000000) | (g << 16) | (g << 8) | g;
                            }
                        }
                        x += len + 8 + Next(20);
                    }
                    y += 22 + Next(6);
                }
            }

            /// 같은 줄이 30픽셀마다 되풀이되는 표(어느 줄에 대도 맞는 내용)
            void Table(int y0, int y1)
            {
                const int line = unchecked((int)0xFFADB5BD), ink = unchecked((int)0xFF343A40);
                for (int y = y0; y < y1; y++)
                {
                    int r = (y - y0) % 30;
                    for (int x = 0; x < W; x++)
                    {
                        int v = White;
                        int salt = variedTable ? (int)(((uint)((y - y0) / 30 + 1) * 2654435761u) >> 20) % 5 : 0;
                        if (r == 0 || x == 60 || x == 200 || x == 340) v = line;
                        else if (r >= 10 && r < 20 && x > 70 && x < 180 && ((x * 7 + r * 3 + salt) % 5) < 2) v = ink;
                        Page[y * W + x] = v;
                    }
                }
            }

            public int MaxScroll
            {
                get { return PageH - H; }
            }

            public void Wheel(int n)
            {
                Wheels++;
                if (Frozen) return;
                blurLeft = BlurShots;
                int d = Accel ? n * Math.Abs(n) * Step : n * Step;
                int to = Math.Max(0, Math.Min(MaxScroll, (Smooth ? Target : Scroll) + d));
                if (Smooth) Target = to;
                else Scroll = Target = to;
            }

            /// 손으로 내리기(줄 수만큼)
            public void Move(int d)
            {
                Scroll = Target = Math.Max(0, Math.Min(MaxScroll, Scroll + d));
            }

            int ThumbTop()
            {
                int trackTop = Header + 14, trackLen = H - Footer - 14 - trackTop;
                return trackTop + (int)((long)(trackLen - ThumbLen) * Scroll / Math.Max(1, MaxScroll));
            }

            void DrawBar(int[] px, int w, int x0)
            {
                const int arrow = unchecked((int)0xFF555555);
                int ty = ThumbTop();
                for (int y = Header; y < H - Footer; y++)
                {
                    for (int x = x0; x < x0 + BarW; x++)
                    {
                        int v = Track;
                        bool inner = x >= x0 + 4 && x < x0 + 12;
                        if (inner && ((y >= Header + 2 && y < Header + 12) || (y >= H - Footer - 12 && y < H - Footer - 2)) && (x + y) % 2 == 0) v = arrow;
                        if (inner && y >= ty && y < ty + ThumbLen) v = Thumb;
                        px[y * w + x] = v;
                    }
                }
            }

            int ButtonLeft
            {
                get { return W - (Bar ? BarW : 0) - 60; }
            }

            int ButtonTop
            {
                get { return H - Footer - 60; }
            }

            public ScrollFrame Shot()
            {
                if (Smooth && Scroll != Target)
                {
                    int left = Target - Scroll, go = left / 3;
                    if (go == 0) go = left > 0 ? 1 : -1;
                    Scroll += go;
                }
                if (Gif) GifTick++;
                var f = Render();
                if (blurLeft > 0)
                {
                    blurLeft--;
                    for (int i = 0; i < f.Px.Length; i++)
                    {
                        if (f.Px[i] != White) f.Px[i] ^= 0x00010101;
                    }
                }
                return f;
            }

            ScrollFrame Render()
            {
                var px = new int[W * H];
                Array.Copy(Page, Scroll * W, px, 0, W * H);
                if (Gif)
                {
                    // 움직이는 그림: 화면의 정해진 자리에서 찍을 때마다 무늬가 바뀐다
                    for (int y = 100; y < 180; y++)
                    {
                        for (int x = 40; x < 200; x++) px[y * W + x] = unchecked((int)0xFF000000) | (((x + GifTick * 13) % 200) << 16) | (((y * 3 + GifTick * 7) % 200) << 8) | 0x40;
                    }
                }
                int contentW = W - (Bar ? BarW : 0);
                if (Hover && HoverY >= 0)
                {
                    for (int y = Math.Max(0, HoverY - 12); y < Math.Min(H, HoverY + 12); y++)
                    {
                        for (int x = 0; x < contentW; x++)
                        {
                            if (px[y * W + x] == White) px[y * W + x] = Glow;
                        }
                    }
                }
                if (Bar) DrawBar(px, W, W - BarW);
                for (int y = 0; y < Header; y++)
                {
                    for (int x = 0; x < W; x++)
                    {
                        if (!WhiteHeader) px[y * W + x] = ((x / 7 + y) % 5 == 0) ? unchecked((int)0xFFE7F5FF) : unchecked((int)0xFF2B3A67);
                        else px[y * W + x] = y >= Header / 3 && y < Header * 2 / 3 && x >= 4 && x < W / 3 && (x * 7 + y * 3) % 5 < 2 ? unchecked((int)0xFF222222) : White;
                    }
                }
                for (int y = Header; y < Math.Min(H, Header + Shadow); y++)
                {
                    // 반투명한 검은 그림자: 아래 픽셀의 밝기를 줄마다 덜 줄인다
                    int keep = 256 - 48 * (Header + Shadow - y) / Shadow;
                    for (int x = 0; x < W; x++)
                    {
                        int v = px[y * W + x];
                        int r = ((v >> 16) & 255) * keep >> 8, g = ((v >> 8) & 255) * keep >> 8, b = (v & 255) * keep >> 8;
                        px[y * W + x] = unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
                    }
                }
                for (int y = H - Footer; y < H; y++)
                {
                    for (int x = 0; x < W; x++) px[y * W + x] = ((x / 5 + y) % 4 == 0) ? unchecked((int)0xFFDDDDDD) : unchecked((int)0xFF444444);
                }
                if (Button)
                {
                    for (int y = 0; y < ButtonSide; y++)
                    {
                        for (int x = 0; x < ButtonSide; x++)
                        {
                            bool cross = Math.Abs(x - ButtonSide / 2) < 3 || Math.Abs(y - ButtonSide / 2) < 3;
                            px[(ButtonTop + y) * W + ButtonLeft + x] = cross ? unchecked((int)0xFFFFFFFF) : unchecked((int)0xFFF76707);
                        }
                    }
                }
                var f = new ScrollFrame(W, H, px);
                if (Hover && HoverY >= 0)
                {
                    f.Hover0 = HoverY - 30;
                    f.Hover1 = HoverY + 30;
                }
                return f;
            }

            /// 찍는 곳 밖에 있는 스크롤 막대(찍는 곳을 둘러싼 창)
            public ScrollFrame AroundShot()
            {
                var px = new int[BarW * H];
                DrawBar(px, BarW, 0);
                return new ScrollFrame(BarW, H, px);
            }

            /// from 줄에서 to 줄까지 내리며 찍었을 때 나와야 할 긴 그림(줄 수 = to - from + H):
            /// 쪽의 내용 그대로, 머리말은 맨 위에 한 번, 바닥글과 떠 있는 단추는 맨 아래에 한 번, 마우스 올린 줄 표시는 없음,
            /// 스크롤 막대의 손잡이가 지나는 세로 줄은 위 절반은 첫 화면·아래 절반은 끝 화면 그대로이고 그 사이는 막대 바탕색.
            public int[] Expected(int from, int to)
            {
                int total = to - from + H;
                var e = new int[W * total];
                Array.Copy(Page, from * W, e, 0, W * total);
                int keepScroll = Scroll, keepTarget = Target;
                bool keepHover = Hover;
                Hover = false;
                Scroll = Target = from;
                var first = Render();
                Scroll = Target = to;
                var end = Render();
                Scroll = keepScroll;
                Target = keepTarget;
                Hover = keepHover;
                if (Bar)
                {
                    for (int r = 0; r < total; r++)
                    {
                        for (int x = W - BarW; x < W; x++)
                        {
                            bool inner = x >= W - BarW + 4 && x < W - BarW + 12;
                            int v = Track;
                            if (inner && r < H / 2) v = first.Px[r * W + x];
                            else if (inner && r >= total - H + H / 2) v = end.Px[(r - (total - H)) * W + x];
                            e[r * W + x] = v;
                        }
                    }
                }
                for (int y = 0; y < Header + Shadow; y++) Array.Copy(first.Px, y * W, e, y * W, W);
                for (int y = H - Footer; y < H; y++) Array.Copy(end.Px, y * W, e, (total - H + y) * W, W);
                if (Button)
                {
                    for (int y = ButtonTop; y < ButtonTop + ButtonSide; y++) Array.Copy(end.Px, y * W + ButtonLeft, e, (total - H + y) * W + ButtonLeft, ButtonSide);
                }
                return e;
            }
        }

        /// 이어 붙인 그림이 바란 것과 같으면 null, 아니면 어디가 다른지
        static string ScrollDiff(Bgra got, int[] want, int w)
        {
            if (got == null) return "그림 없음";
            if (got.W != w || (long)got.H * w != want.Length) return "크기 " + got.W + "×" + got.H + " (바란 것 " + w + "×" + (want.Length / w) + ")";
            var px = new int[want.Length];
            Buffer.BlockCopy(got.P, 0, px, 0, want.Length * 4);
            int bad = 0, firstAt = -1;
            for (int i = 0; i < px.Length; i++)
            {
                if (px[i] == want[i]) continue;
                bad++;
                if (firstAt < 0) firstAt = i;
            }
            if (bad == 0) return null;
            return "다른 픽셀 " + bad + "개 · 첫 자리 x=" + (firstAt % w) + " y=" + (firstAt / w) + " (" + px[firstAt].ToString("X8") + " ≠ " + want[firstAt].ToString("X8") + ")";
        }

        /// 가짜 창에서 스크롤 캡처를 돌린다(30ms마다 한 번). 걸린 가짜 시간(ms)을 돌려준다.
        static long ScrollDrive(ScrollRun run, Action<long> each, int limitMs)
        {
            long now = 0;
            run.Start(now);
            while (!run.Done && now < limitMs)
            {
                now += 30;
                if (each != null) each(now);
                run.Tick(now);
            }
            return now;
        }

        static ScrollRun ScrollAuto(FakeScroll fake)
        {
            return new ScrollRun(fake.Shot, fake.Wheel, true);
        }

        /// 한 일의 기록(틀렸을 때 까닭을 찾으려고 보여 준다)
        static string ScrollLog(ScrollRun run)
        {
            return " · [" + string.Join(" ", run.LogForTest.Take(70)) + (run.LogForTest.Count > 70 ? " …" : "") + "]";
        }

        static void CapScrollChecks()
        {
            // ── 두 장 견주기 ──
            var page = new FakeScroll(480, 600, 5200, 7, 0, 0);
            var f0 = page.Shot();
            Check("스크롤: 같은 화면은 그대로로 본다", ScrollMatch.Analyze(f0, page.Shot(), 0).Kind == "same", null);
            page.Move(100);
            var f1 = page.Shot();
            var m = ScrollMatch.Analyze(f0, f1, 0);
            Check("스크롤: 100줄 내린 것을 찾는다", m.Kind == "moved" && m.Dy == 100 && m.Score > 0.99, m.Kind + " " + m.Dy + " " + m.Score.ToString("0.00"));
            m = ScrollMatch.Analyze(f1, f0, 0);
            Check("스크롤: 위로 올린 것도 찾는다", m.Kind == "moved" && m.Dy == -100, m.Kind + " " + m.Dy);
            page.Move(237);
            var f2 = page.Shot();
            m = ScrollMatch.Analyze(f1, f2, 0);
            Check("스크롤: 어중간한 줄 수(237)도 정확히 찾는다", m.Kind == "moved" && m.Dy == 237, m.Kind + " " + m.Dy);
            page.Move(600);
            m = ScrollMatch.Analyze(f2, page.Shot(), 0);
            Check("스크롤: 화면 높이만큼 건너뛰면(겹치는 곳이 없으면) 모른다고 한다", m.Kind == "lost", m.Kind + " " + m.Dy);
            // 깜박이는 커서: 몇 줄만 바뀐 것은 움직인 것이 아니다
            var caret = new int[f0.Px.Length];
            Array.Copy(f0.Px, caret, caret.Length);
            for (int y = 300; y < 312; y++) caret[y * 480 + 200] = unchecked((int)0xFF000000);
            m = ScrollMatch.Analyze(f0, new ScrollFrame(480, 600, caret), 0);
            Check("스크롤: 깜박이는 커서처럼 몇 줄만 바뀐 것은 그대로로 본다", m.Kind == "same" && m.Band == 12, m.Kind + " 바뀐 줄 " + m.Band);
            // 같은 줄이 되풀이되는 표: 30줄마다 맞으므로 예상 걸음에 가까운 것을 고른다
            int tableTop = 5200 * 34 / 100;
            page.Scroll = page.Target = tableTop;
            var t0 = page.Shot();
            page.Move(90);
            var t1 = page.Shot();
            m = ScrollMatch.Analyze(t0, t1, 90);
            var noHint = ScrollMatch.Analyze(t0, t1, 0);
            Check("스크롤: 같은 줄이 되풀이되는 표에서는 예상 걸음에 가까운 쪽을 고른다", m.Kind == "moved" && m.Dy == 90 && noHint.Kind == "moved" && noHint.Dy > 0 && noHint.Dy % 30 == 0, m.Dy + " · 예상 없이 " + noHint.Dy);
            // 움직이는 그림: 내용은 그대로
            page.Scroll = page.Target = 0;
            page.Gif = true;
            var g0 = page.Shot();
            var g1 = page.Shot();
            m = ScrollMatch.Analyze(g0, g1, 0);
            Check("스크롤: 그림만 움직이고 글이 제자리면 내려가지 않은 것으로 본다", m.Kind == "same" && m.Animated, m.Kind + " " + m.Animated);
            page.Move(100);
            m = ScrollMatch.Analyze(g1, page.Shot(), 0);
            Check("스크롤: 움직이는 그림이 있어도 내린 줄 수를 찾는다", m.Kind == "moved" && m.Dy == 100, m.Kind + " " + m.Dy + " " + m.Score.ToString("0.00"));
            page.Gif = false;

            // ── 저절로 내리며 찍기 ──
            var plain = new FakeScroll(480, 600, 5200, 11, 0, 0);
            var run = ScrollAuto(plain);
            long took = ScrollDrive(run, null, 120000);
            var img = run.Done ? run.Stitch.Finish() : null;
            string diff = ScrollDiff(img, plain.Expected(0, plain.MaxScroll), 480);
            Check("스크롤 캡처: 끝까지 저절로 내려 찍은 그림이 쪽 전체와 픽셀까지 같다", run.Why == "end" && diff == null, run.Why + " · " + (diff ?? "같음") + " · 장 " + run.Stitch.Keys + " · " + took + "ms");
            Check("스크롤 캡처: 한 걸음을 넉넉히 겹치게 잡는다(휠 여러 칸, 화면의 절반 아래)", run.MaxSentForTest >= 2 && run.MaxSentForTest * plain.Step <= 300 && run.Stitch.Keys <= 30, "한 번에 " + run.MaxSentForTest + "칸까지 · 장 " + run.Stitch.Keys);

            // 부드럽게 내려가는 창(한 번에 조금씩 움직인다)
            var smooth = new FakeScroll(480, 600, 4000, 12, 0, 0) { Smooth = true };
            run = ScrollAuto(smooth);
            ScrollDrive(run, null, 240000);
            diff = ScrollDiff(run.Done ? run.Stitch.Finish() : null, smooth.Expected(0, smooth.MaxScroll), 480);
            Check("스크롤 캡처: 부드럽게 내려가는 창은 멈출 때까지 기다렸다가 찍는다", run.Why == "end" && diff == null, run.Why + " · " + (diff == null ? "같음" : diff + ScrollLog(run)));

            // 중간에서 시작하면 거기서부터
            var mid = new FakeScroll(480, 600, 4000, 13, 0, 0);
            mid.Scroll = mid.Target = 1234;
            run = ScrollAuto(mid);
            ScrollDrive(run, null, 120000);
            diff = ScrollDiff(run.Done ? run.Stitch.Finish() : null, mid.Expected(1234, mid.MaxScroll), 480);
            Check("스크롤 캡처: 중간에서 시작하면 그 자리부터 끝까지 찍는다", run.Why == "end" && diff == null, run.Why + " · " + (diff == null ? "같음" : diff + ScrollLog(run)));

            // 화면에 붙어 있는 것들
            var busy = new FakeScroll(480, 600, 5200, 14, 0, 0) { Header = 48, Footer = 30, Bar = true, Button = true, HoverY = 240 };
            run = ScrollAuto(busy);
            ScrollDrive(run, delegate { busy.Hover = true; }, 120000);
            img = run.Done ? run.Stitch.Finish() : null;
            diff = ScrollDiff(img, busy.Expected(0, busy.MaxScroll), 480);
            Check("스크롤 캡처: 머리말은 맨 위에, 바닥글·떠 있는 단추는 맨 아래에 한 번만, 스크롤 막대·마우스 올린 줄은 깨끗하게", run.Why == "end" && diff == null, run.Why + " · " + (diff == null ? "같음" : diff + ScrollLog(run)));

            // 흰 바탕 머리말(글자만 진하다)과 그 아래 옅은 그림자: 이음매마다 머리말 글자·그림자 띠가 끼지 않는다.
            // 브라우저에서 찾은 것(배율 100%에서도 난다): 늘 뒤 장이 덮어쓰면 뒤 장 맨 위의 머리말이 앞 장의 깨끗한 내용을 덮었다.
            var white = new FakeScroll(480, 600, 5200, 21, 0, 0) { Header = 48, WhiteHeader = true, Shadow = 8 };
            run = ScrollAuto(white);
            ScrollDrive(run, null, 120000);
            img = run.Done ? run.Stitch.Finish() : null;
            diff = ScrollDiff(img, white.Expected(0, white.MaxScroll), 480);
            Check("스크롤 캡처: 흰 바탕 머리말·그림자는 맨 위에 한 번만, 이음매마다 끼어들지 않는다", run.Why == "end" && diff == null, run.Why + " · " + (diff == null ? "같음" : diff + ScrollLog(run)));

            // 낮은 곳(130줄)이 찍는 곳보다 높은 한 가지 색 띠를 지난다: 휠을 보내도 화면이 같았던 걸음을 잊지 않는다(잊으면 40줄이 빠졌다)
            var low = new FakeScroll(400, 130, 3000, 34, 0, 0) { Step = 40 };
            run = ScrollAuto(low);
            ScrollDrive(run, null, 300000);
            img = run.Done ? run.Stitch.Finish() : null;
            diff = ScrollDiff(img, low.Expected(0, low.MaxScroll), 400);
            Check("스크롤 캡처: 낮은 곳이 한 가지 색 띠를 지나도 줄이 빠지지 않는다", run.Why == "end" && diff == null, run.Why + " · " + (diff == null ? "같음" : diff + ScrollLog(run)));

            // 머리말이 처음에는 없다가 내리면 붙는 쪽: 결과에는 머리말이 없어야 한다(쪽의 진짜 맨 위가 보인다)
            var sticky = new FakeScroll(480, 600, 4000, 15, 0, 0);
            run = new ScrollRun(delegate
            {
                sticky.Header = sticky.Scroll > 0 ? 48 : 0;
                return sticky.Shot();
            }, sticky.Wheel, true);
            ScrollDrive(run, null, 120000);
            sticky.Header = 0;
            diff = ScrollDiff(run.Done ? run.Stitch.Finish() : null, sticky.Expected(0, sticky.MaxScroll), 480);
            Check("스크롤 캡처: 내리면 나타나 붙는 머리말은 결과에 끼어들지 않는다", run.Why == "end" && diff == null, run.Why + " · " + (diff == null ? "같음" : diff + ScrollLog(run)));

            // 화면보다 긴 빈 곳
            var gapBar = new FakeScroll(480, 600, 6000, 16, 3000, 4300) { Bar = true };
            run = ScrollAuto(gapBar);
            ScrollDrive(run, null, 120000);
            diff = ScrollDiff(run.Done ? run.Stitch.Finish() : null, gapBar.Expected(0, gapBar.MaxScroll), 480);
            Check("스크롤 캡처: 화면보다 긴 빈 곳도 스크롤 막대가 움직이면 지난 걸음만큼 내려간 것으로 잇는다", run.Why == "end" && diff == null, run.Why + " · " + (diff == null ? "같음" : diff + ScrollLog(run)));
            var gapAround = new FakeScroll(480, 600, 6000, 16, 3000, 4300);
            run = ScrollAuto(gapAround);
            run.Around = gapAround.AroundShot;
            ScrollDrive(run, null, 120000);
            diff = ScrollDiff(run.Done ? run.Stitch.Finish() : null, gapAround.Expected(0, gapAround.MaxScroll), 480);
            Check("스크롤 캡처: 찍는 곳 밖의 스크롤 막대가 움직이면 빈 곳을 지나는 것으로 보고 잇는다", run.Why == "end" && diff == null, run.Why + " · " + (diff == null ? "같음" : diff + ScrollLog(run)));
            var gapBlind = new FakeScroll(480, 600, 6000, 16, 3000, 4300);
            run = ScrollAuto(gapBlind);
            ScrollDrive(run, null, 120000);
            img = run.Done ? run.Stitch.Finish() : null;
            bool prefix = img != null && img.H >= 3000 && img.H < 6000 && ScrollDiff(img, gapBlind.Expected(0, img.H - 600), 480) == null;
            Check("스크롤 캡처: 움직임을 알 길이 없는 긴 빈 곳에서는 거기까지만 찍고 끝낸다(찍은 데까지는 정확하다)", run.Why == "end" && prefix, run.Why + " · 높이 " + (img == null ? 0 : img.H));

            // 내리자마자는 흐릿하게 그리고 조금 뒤 또렷하게 고치는 프로그램
            var blurry = new FakeScroll(480, 600, 4000, 26, 0, 0) { BlurShots = 5 };
            run = ScrollAuto(blurry);
            ScrollDrive(run, null, 240000);
            diff = ScrollDiff(run.Done ? run.Stitch.Finish() : null, blurry.Expected(0, blurry.MaxScroll), 480);
            Check("스크롤 캡처: 내리자마자 흐릿하게 그렸다가 고치는 창은 또렷해진 화면으로 잇는다(되올리지 않는다)", run.Why == "end" && diff == null && !run.LogForTest.Contains("back") && run.LogForTest.Contains("lost"), run.Why + " · " + (diff == null ? "같음" : diff + ScrollLog(run)));
            // 같은 자리에서 픽셀만 조금 달라진 화면
            var redraw = new FakeScroll(480, 600, 4000, 27, 0, 0);
            redraw.Scroll = redraw.Target = 500;
            var r0 = redraw.Shot();
            var again = new int[r0.Px.Length];
            for (int i = 0; i < again.Length; i++) again[i] = r0.Px[i] == FakeScroll.White ? r0.Px[i] : r0.Px[i] ^ 0x00020202;
            var st2 = new ScrollStitch(r0);
            var redrawn = st2.Track(new ScrollFrame(480, 600, again), 0, true);
            redraw.Move(150);
            var after = redraw.Shot();
            for (int i = 0; i < after.Px.Length; i++)
            {
                if (after.Px[i] != FakeScroll.White) after.Px[i] ^= 0x00020202;
            }
            var next = st2.Track(after, 0, true);
            Check("스크롤 캡처: 같은 자리에서 화면만 다시 그려지면 길을 잃지 않고, 새로 그려진 화면에서 이어 간다", redrawn.Kind == "same" && redrawn.Redrawn && next.Kind == "moved" && next.Dy == 150 && st2.Height == 750, redrawn.Kind + " " + redrawn.Redrawn + " · " + next.Kind + " " + next.Dy);
            redraw.Move(900);
            Check("스크롤 캡처: 멀리 건너뛴 화면은 같은 자리로 보지 않는다", !ScrollMatch.SamePlace(after, redraw.Shot()), null);

            // 끝에서 그림이 움직여도 끝난 줄 안다
            var gifEnd = new FakeScroll(480, 600, 3000, 17, 0, 0);
            run = new ScrollRun(delegate
            {
                gifEnd.Gif = gifEnd.Scroll == gifEnd.MaxScroll;
                return gifEnd.Shot();
            }, gifEnd.Wheel, true);
            ScrollDrive(run, null, 120000);
            Check("스크롤 캡처: 끝에 닿은 뒤 그림만 움직여도 끝난 것을 안다", run.Why == "end" && run.Stitch.Height == 3000, run.Why + " · 높이 " + run.Stitch.Height);

            // 너무 길면 멈춘다
            var longPage = new FakeScroll(480, 600, 9000, 18, 0, 0);
            run = ScrollAuto(longPage);
            run.MaxRows = 3000;
            ScrollDrive(run, null, 120000);
            img = run.Done ? run.Stitch.Finish() : null;
            Check("스크롤 캡처: 정한 길이에 닿으면 멈춘다(찍은 데까지는 정확하다)", run.Why == "long" && img != null && img.H >= 3000 && img.H < 3600 && ScrollDiff(img, longPage.Expected(0, img.H - 600), 480) == null, run.Why + " · 높이 " + (img == null ? 0 : img.H));

            // 사용자가 멈춘다
            var stopPage = new FakeScroll(480, 600, 9000, 19, 0, 0);
            run = ScrollAuto(stopPage);
            var stopRun = run;
            ScrollDrive(run, delegate (long now) { if (now >= 1500) stopRun.Stop(); }, 120000);
            img = run.Stitch.Finish();
            Check("스크롤 캡처: 멈추면 그때까지 찍은 것으로 끝낸다", run.Why == "stop" && img.H > 600 && img.H < 9000 && ScrollDiff(img, stopPage.Expected(0, img.H - 600), 480) == null, run.Why + " · 높이 " + img.H);

            // 한 번에 너무 많이 내려가는 창(휠 칸 수의 제곱만큼 내려간다): 되올리고 한 칸씩 다시 간다
            var accel = new FakeScroll(480, 600, 6000, 20, 0, 0) { Accel = true, Step = 80 };
            run = ScrollAuto(accel);
            ScrollDrive(run, null, 240000);
            diff = ScrollDiff(run.Done ? run.Stitch.Finish() : null, accel.Expected(0, accel.MaxScroll), 480);
            Check("스크롤 캡처: 한 번에 너무 많이 내려가 놓치면 되올리고 한 칸씩 다시 간다", run.Why == "end" && diff == null && run.LogForTest.Contains("back"), run.Why + " · " + (diff == null ? "같음" : diff + ScrollLog(run)) + " · 한 번에 " + run.MaxSentForTest + "칸까지");

            // 휠로 안 내려가는 창 → 손으로
            var frozen = new FakeScroll(480, 600, 4000, 21, 0, 0, true) { Frozen = true };
            run = ScrollAuto(frozen);
            var frozenRun = run;
            int[] hand = { 37, 120, 5, 260, 199, 80, 310, 1, 150 };
            int handAt = 0;
            string frozenNote = null;
            ScrollDrive(run, delegate (long now)
            {
                if (frozenRun.Auto) return;
                if (frozenNote == null) frozenNote = frozenRun.Note;
                // 손으로 내리기: 150ms마다 한 번씩 서로 다른 줄 수로
                if (now % 150 != 0) return;
                if (frozen.Scroll >= frozen.MaxScroll)
                {
                    if (now % 600 == 0) frozenRun.Stop();
                    return;
                }
                frozen.Move(hand[handAt++ % hand.Length]);
            }, 240000);
            diff = ScrollDiff(run.Stitch.Finish(), frozen.Expected(0, frozen.MaxScroll), 480);
            Check("스크롤 캡처: 휠로 안 내려가는 창은 알리고, 손으로 내리는 대로 따라 찍는다", !run.Auto && frozen.Wheels == 2 && run.Why == "stop" && diff == null, "휠 " + frozen.Wheels + "번 · " + run.Why + " · " + (diff == null ? "같음" : diff + ScrollLog(run)));
            Check("스크롤 캡처: 안 내려가는 창이면 직접 내리라고 알린다", frozenNote != null && frozenNote.Contains("직접 내려"), frozenNote);

            // 손으로: 아래로 갔다가 처음보다 위로
            var both = new FakeScroll(480, 600, 4000, 22, 0, 0, true);
            both.Scroll = both.Target = 1500;
            run = new ScrollRun(both.Shot, both.Wheel, false);
            var bothRun = run;
            int[] path = { 120, 200, 90, -150, -300, -280, -200, -90, 60, 250, 300, 280 };
            int pathAt = 0;
            ScrollDrive(run, delegate (long now)
            {
                if (now % 150 != 0) return;
                if (pathAt < path.Length) both.Move(path[pathAt++]);
                else if (now % 600 == 0) bothRun.Stop();
            }, 60000);
            // 지나간 자리: 1500 → 1910 → 890 → 1780
            diff = ScrollDiff(run.Stitch.Finish(), both.Expected(890, 1910), 480);
            Check("스크롤 캡처: 손으로 올렸다 내렸다 해도 지나간 데를 모두 한 장으로 잇는다", run.Why == "stop" && both.Wheels == 0 && diff == null, run.Why + " · " + (diff == null ? "같음" : diff + ScrollLog(run)));

            // 손으로 너무 빨리
            var fast = new FakeScroll(480, 600, 6000, 23, 0, 0);
            run = new ScrollRun(fast.Shot, fast.Wheel, false);
            var fastRun = run;
            string fastNote = null;
            bool cleared = false;
            ScrollDrive(run, delegate (long now)
            {
                if (now == 300) fast.Move(200);
                if (now == 600) fast.Move(1500);
                if (now == 900) fastNote = fastRun.Note;
                if (now == 930) fast.Move(-1400);
                if (now == 1200) cleared = fastRun.Note == "" && !fastRun.Lost;
                if (now == 1230) fast.Move(250);
                if (now == 1500) fastRun.Stop();
            }, 60000);
            diff = ScrollDiff(run.Stitch.Finish(), fast.Expected(0, 550), 480);
            Check("스크롤 캡처: 손으로 너무 빨리 내리면 알리고, 되돌아오면 이어서 찍는다", fastNote != null && fastNote.Contains("천천히") && cleared && diff == null, (fastNote ?? "알림 없음") + " · " + cleared + " · " + (diff ?? "같음"));

            // 너무 낮은 곳(휠 한 칸이 화면보다 많이 내려간다)
            var tiny = new FakeScroll(480, 60, 3000, 24, 0, 0);
            run = ScrollAuto(tiny);
            ScrollDrive(run, null, 60000);
            img = run.Stitch.Finish();
            Check("스크롤 캡처: 겹칠 수 없을 만큼 낮은 곳은 이어 붙이지 않고 그만둔다(처음 화면은 남는다)", run.Why == "lost" && img.H == 60, run.Why + " · 높이 " + img.H);

            // 걸리는 시간(진짜 크기의 장)
            var big = new FakeScroll(1500, 900, 4000, 25, 0, 0);
            var b0 = big.Shot();
            big.Move(360);
            var b1 = big.Shot();
            var sw = Stopwatch.StartNew();
            m = ScrollMatch.Analyze(b0, b1, 0);
            long matchMs = sw.ElapsedMilliseconds;
            sw.Restart();
            var stitch = new ScrollStitch(b0);
            stitch.Track(b1, 0, true);
            big.Move(360);
            stitch.Track(big.Shot(), 360, true);
            long stitchMs = sw.ElapsedMilliseconds;
            Check("스크롤 캡처: 1500×900 장 하나를 견주고 옮기는 데 오래 걸리지 않는다", m.Kind == "moved" && m.Dy == 360 && matchMs < 1500 && stitchMs < 3000, "견주기 " + matchMs + "ms · 두 장 옮기기 " + stitchMs + "ms");
        }
        // ── 고르기 화면·막대·결과 창 ──

        static void CapScrollUiChecks()
        {
            var st = AppSettings.Current;
            st.CaptureQuick = false;
            Check("스크롤 캡처가 시작 방식·고르기 방식·단축키 방식에 모두 들어 있다",
                CaptureUi.StartIds.Contains("scroll") && CaptureUi.LabelOf("scroll") == "스크롤 캡처" && CaptureKeys.Modes.SequenceEqual(CaptureUi.StartIds)
                && CaptureSession.ModeIds.SequenceEqual(CaptureSelect.Modes) && CaptureSession.ModeLabels.Length == CaptureSession.ModeIds.Length && CaptureSelect.Known("scroll") == "scroll" && CaptureKeys.TextOf("scroll") == "",
                string.Join(",", CaptureUi.StartIds));

            // 예시 화면(1920×1080, 150%): '가정통신문 초안 - 메모장' 창(150,120 1000×700, 안에 칸 174,204 952×300)
            var desk = CaptureUi.DemoDesk();
            CaptureResult got = null;
            int ended = 0, askedN = 0;
            var asked = new Box();
            Action<CaptureResult> done = delegate (CaptureResult r)
            {
                got = r;
                ended++;
            };
            Action<Box> scroll = delegate (Box r)
            {
                asked = r;
                askedN++;
            };
            var ses = new CaptureSession(desk, "scroll", true) { Done = done, Scroll = scroll };
            ses.MoveTo(new Point(700, 300));
            Check("스크롤 방식: 마우스 아래 칸을 잡는다", ses.Select.Mode == "scroll" && ses.Select.Hover != null && ses.Select.Hover.Value.Real == new Box(174, 204, 952, 300), CapPartText(ses.Select.Hover));
            ses.PressAt(new Point(700, 300), 1);
            ses.ReleaseAt(new Point(700, 300), null);
            Check("스크롤 방식: 칸을 누르면 그 칸을 내려 가며 찍으러 간다(그 자리에서 찍고 끝내지 않는다)", askedN == 1 && asked == new Box(174, 204, 952, 300) && ended == 0 && got == null && !ses.HandleKey(Key.Enter, NoMods), asked.ToString());

            askedN = 0;
            ses = new CaptureSession(desk, "scroll", true) { Done = done, Scroll = scroll };
            ses.PressAt(new Point(400, 300), 1);
            ses.MoveTo(new Point(900, 800));
            ses.ReleaseAt(new Point(900, 800), null);
            Check("스크롤 방식: 끌어서 그린 곳도 내려 가며 찍는다", askedN == 1 && asked.Width > 400 && asked.Height > 400 && ended == 0, asked.ToString());

            // 새 캡처에서 고른 뒤 S
            askedN = 0;
            ses = new CaptureSession(desk, "smart", true) { Done = done, Scroll = scroll };
            ses.PressAt(new Point(400, 300), 1);
            ses.MoveTo(new Point(900, 360));
            ses.ReleaseAt(new Point(900, 360), null);
            bool low = ses.Select.Chosen != null && ses.Select.Chosen.Value.Height < CaptureScrollUi.MinH;
            bool took = ses.HandleKey(Key.S, NoMods);
            Check("너무 낮은 곳은 스크롤 캡처로 넘어가지 않고 고른 채로 남는다", low && took && askedN == 0 && ended == 0 && ses.Select.Phase == CapturePhase.Adjust, CapR(ses.Select.Chosen));
            for (int i = 0; i < 9; i++) ses.HandleKey(Key.Down, Ctrl | Shift);
            Box want = CaptureSelect.ToBox(ses.Select.Chosen.Value);
            ses.HandleKey(Key.S, NoMods);
            Check("새 캡처로 고른 뒤 S를 누르면 그곳을 내려 가며 찍으러 간다", askedN == 1 && asked == want && want.Height >= CaptureScrollUi.MinH && ended == 0, asked.ToString());

            // 받는 쪽이 없으면(그림 확인) 아무 일도 없다
            ses = new CaptureSession(desk, "scroll", true) { Done = done };
            ses.MoveTo(new Point(700, 300));
            ses.PressAt(new Point(700, 300), 1);
            ses.ReleaseAt(new Point(700, 300), null);
            Check("받는 쪽이 없으면 스크롤 방식은 고르기만 하고 끝나지 않는다", ended == 0 && ses.Select.Phase == CapturePhase.Adjust, null);
            ses.Cancel();

            // 떠 있는 막대
            Check("휠 굴리기 입력을 윈도우가 받아 준다(0칸을 보내 본다: 아무것도 움직이지 않는다)", CaptureScrollUi.Wheel(0), null);
            var bar = (CaptureScrollBar)CaptureScrollUi.Preview("auto");
            try
            {
                CapShowAway(bar);
                var buttons = bar.ButtonsForTest;
                string names = string.Join(",", buttons.Select(b => b.Content as string));
                Check("스크롤 캡처 막대: 저절로 내릴 때 [직접 내리기]·[취소]·[끝내기]가 모두 눌린다", names == "직접 내리기,취소,끝내기" && buttons.All(b => b.IsEnabled && CapHits(bar, b)) && bar.StateForTest.Contains("찍는 중") && bar.HintForTest.Contains("Esc"), names + " · " + bar.StateForTest);
                bar.Set("직접 내리며 찍는 중", "1,240 × 3,860", "너무 빨리 내렸어요. 조금 올렸다가 천천히 내려 주세요.", false, false);
                PumpUi(80);
                Check("스크롤 캡처 막대: 직접 내릴 때는 [저절로 내리기]로 바뀌고 안내를 보여 준다", (buttons[0].Content as string) == "저절로 내리기" && bar.HintForTest.Contains("천천히") && buttons.All(b => CapHits(bar, b)), bar.HintForTest);
                bar.Set("이어 붙이는 중…", "1,240 × 8,420", "", true, true);
                Check("스크롤 캡처 막대: 이어 붙이는 동안에는 단추가 쉰다", buttons.All(b => !b.IsEnabled) && bar.HintForTest == "", bar.StateForTest);
            }
            catch (Exception ex)
            {
                Check("스크롤 캡처 막대를 띄워 보기", false, ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                bar.Close();
            }

            // 결과 창: 아주 긴 그림은 가로를 맞춰 보여 준다
            var tall = new Bgra(900, 9000);
            for (int i = 0; i < tall.P.Length; i += 4)
            {
                int y = i / 4 / 900;
                tall.P[i] = (byte)(y % 256);
                tall.P[i + 1] = (byte)(y / 40 % 256);
                tall.P[i + 2] = 200;
                tall.P[i + 3] = 255;
            }
            var tallPic = tall.ToBitmap();
            var thumb = CaptureStore.ThumbSource(tallPic);
            var small = CaptureStore.ThumbSource(CapGradient(400, 300));
            Check("캡처 목록의 그림: 아주 긴 그림은 위쪽만 쓴다(통째로 줄이면 가는 띠가 된다)", thumb.PixelWidth == 900 && thumb.PixelHeight == 1440 && small.PixelWidth == 400 && small.PixelHeight == 300, thumb.PixelWidth + "×" + thumb.PixelHeight);
            var ed = CaptureEditor.ForTest(new CaptureResult { Image = tallPic, Region = new Box(0, 0, 900, 600), Title = "긴 문서", Time = new DateTime(2026, 12, 1, 10, 0, 0), Mode = "scroll", Scale = 1.25 });
            try
            {
                CapShowAway(ed);
                PumpUi(200);
                double zoom = ed.ZoomForTest;
                Check("결과 창: 아주 긴 그림은 가로를 맞추고 세로로 넘겨 본다(한눈에 다 넣어 깨알만 하게 하지 않는다)", zoom > 0.3 && ed.CanScrollDownForTest && !ed.CanScrollAcrossForTest, "확대 " + zoom.ToString("0.00"));
            }
            catch (Exception ex)
            {
                Check("결과 창에 긴 그림 담기", false, ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                ed.Close();
            }
        }

        /// 화면 왼쪽 위에 띄울 스크롤 시험 창(테두리 없음, 맨 위). 줄마다 글이 다르고 색 띠가 섞여 있다.
        /// 창 높이 380·내용 높이 2400(창 좌표)이라 배율 125%·150%·175%에서 끝 자리가 정수 픽셀이다.
        static Window ScrollTestWindow(bool withBar, bool activate, out ScrollViewer host)
        {
            host = new ScrollViewer
            {
                VerticalScrollBarVisibility = withBar ? ScrollBarVisibility.Visible : ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Background = Brushes.White,
                Focusable = false
            };
            var stack = new StackPanel { Margin = new Thickness(18, 10, 18, 10) };
            for (int i = 1; i <= 90; i++)
            {
                if (i % 9 == 0) stack.Children.Add(new Border { Height = 34, Margin = new Thickness(0, 6, 0, 6), CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Color.FromRgb((byte)(40 + i * 2), (byte)(200 - i * 2), (byte)(120 + i))) });
                stack.Children.Add(new TextBlock
                {
                    Text = i + "번째 줄 · 가정통신문 " + (i * 37 % 100) + "호 · 스크롤 캡처 시험 " + new string((char)('가' + i * 28 % 300), 3),
                    FontSize = 13 + i % 4,
                    Margin = new Thickness(0, 3, 0, 3),
                    FontFamily = Theme.Font,
                    Foreground = Theme.Ink
                });
            }
            host.Content = new Grid { Height = 2400, ClipToBounds = true, VerticalAlignment = VerticalAlignment.Top, Children = { stack } };
            stack.VerticalAlignment = VerticalAlignment.Top;
            var area = SystemParameters.WorkArea;
            var w = new Window
            {
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                ShowActivated = activate,
                Topmost = true,
                Width = 440,
                Height = 380,
                Left = area.Left + 24,
                Top = area.Top + 24,
                Content = host,
                UseLayoutRounding = true,
                SnapsToDevicePixels = true,
                Title = "스크롤 캡처 시험 · " + AppInfo.Name
            };
            TextOptions.SetTextFormattingMode(w, TextFormattingMode.Display);
            w.Show();
            return w;
        }

        /// 시험 창의 스크롤되는 곳이 화면에서 차지하는 자리(실제 픽셀)
        static Box ScrollTestRegion(ScrollViewer host)
        {
            Point tl = host.PointToScreen(new Point(0, 0)), br = host.PointToScreen(new Point(host.ActualWidth, host.ActualHeight));
            return new Box((int)Math.Round(tl.X), (int)Math.Round(tl.Y), (int)Math.Round(br.X - tl.X), (int)Math.Round(br.Y - tl.Y));
        }

        /// 이어 붙인 그림이 화면과 같은지: 세 군데로 되돌아가 화면을 다시 읽어 그 자리와 견준다(오른쪽 skip 픽셀은 빼고). 같은 픽셀의 몫을 돌려준다.
        static double ScrollAgree(ScrollViewer view, Box region, double scale, double max, Bgra img, int skip)
        {
            long same = 0, total = 0;
            foreach (double part in new[] { 0.0, 0.48, 1.0 })
            {
                double off = Math.Floor(max * part / 4) * 4;
                view.ScrollToVerticalOffset(off);
                PumpUi(260);
                var f = CaptureDesk.GrabFrame(region);
                int top = (int)Math.Round(off * scale);
                for (int y = 0; y < f.H && top + y < img.H; y++)
                {
                    for (int x = 0; x < f.W - skip; x++)
                    {
                        long i = ((long)(top + y) * img.W + x) * 4;
                        int v = f.Px[y * f.W + x];
                        total++;
                        if (img.P[i] == (byte)v && img.P[i + 1] == (byte)(v >> 8) && img.P[i + 2] == (byte)(v >> 16)) same++;
                    }
                }
            }
            return total == 0 ? 0 : (double)same / total;
        }

        /// 바꿈이 실제로 쓰는 길(CaptureScrollUi.Start: 테두리·막대·화면 읽기·이어 붙이기·결과 넘기기)을 진짜 화면에서 끝까지 돌린다.
        /// auto가 아니면 휠을 보내지 않고 시험 창을 직접 내린다(직접 내리며 찍기). auto면 진짜 휠 입력을 보낸다(마우스 포인터가 시험 창으로 간다).
        static void ScrollRealRun(bool auto)
        {
            var st = AppSettings.Current;
            bool auto0 = st.CaptureScrollAuto;
            Window w = null;
            string name = auto ? "진짜 휠 입력으로 스크롤 캡처" : "진짜 화면에서 직접 내리며 찍기";
            try
            {
                ScrollViewer host;
                w = ScrollTestWindow(true, auto, out host);
                if (auto) w.Activate();
                PumpUi(600);
                Box region = ScrollTestRegion(host);
                double scale = region.Height / host.ActualHeight, max = host.ScrollableHeight;
                var desk = CaptureDesk.Grab(false, null);
                Point cursor0 = CaptureDesk.CursorNow();
                st.CaptureScrollAuto = auto;
                CaptureResult got = null;
                bool ended = false;
                var clock = Stopwatch.StartNew();
                CaptureScrollUi.Start(desk, region, delegate (CaptureResult r)
                {
                    got = r;
                    ended = true;
                });
                bool active = CaptureScrollUi.Active;
                long strayedAt = -1;
                if (auto)
                {
                    // 다른 것이 마우스를 찍는 곳 밖으로 옮기면 바꿈은 쉬면서 기다린다(그렇게 만든 것이다). 4초 넘게 쉬면 이 시험은 그만둔다.
                    Pump(delegate
                    {
                        if (ended) return true;
                        if (!CaptureScrollUi.PausedForTest) strayedAt = -1;
                        else if (strayedAt < 0) strayedAt = clock.ElapsedMilliseconds;
                        else if (clock.ElapsedMilliseconds - strayedAt > 4000) return true;
                        return false;
                    }, 60000);
                    if (!ended && strayedAt >= 0)
                    {
                        Check(name + ": 마우스 포인터가 찍는 곳에 머문다(다른 것이 마우스를 옮기면 끝까지 볼 수 없다. PC를 쓰지 않을 때 다시 돌린다)", false,
                            "쉬기 전까지 내려간 자리 " + host.VerticalOffset.ToString("0.#") + "/" + max.ToString("0.#") + " · 포인터 " + CaptureDesk.CursorNow());
                        return;
                    }
                }
                else
                {
                    // 0.6초 뒤부터 0.2초마다 120(창 좌표)씩 내리고, 끝에 닿아 화면이 멈추면 [끝내기]
                    PumpUi(700);
                    var view = host;
                    while (view.VerticalOffset < max - 0.5 && clock.ElapsedMilliseconds < 30000)
                    {
                        view.ScrollToVerticalOffset(Math.Min(max, view.VerticalOffset + 120));
                        PumpUi(200);
                    }
                    PumpUi(400);
                    CaptureScrollUi.StopNow();
                    Pump(delegate { return ended; }, 20000);
                }
                long took = clock.ElapsedMilliseconds;
                Point cursor1 = CaptureDesk.CursorNow();
                int wantH = region.Height + (int)Math.Round(max * scale);
                bool whole = ended && got != null && got.Mode == "scroll" && got.Image.PixelWidth == region.Width && got.Image.PixelHeight == wantH && got.Region == region;
                Check(name + ": 끝까지 찍어 한 장으로 넘겨준다(배율 " + Math.Round(scale * 100) + "%)", active && whole && !CaptureScrollUi.Active,
                    (got == null ? (ended ? "그림 없음" : "안 끝남") : got.Image.PixelWidth + "×" + got.Image.PixelHeight) + " (바란 높이 " + wantH + ") · " + took + "ms");
                if (auto)
                {
                    Check(name + ": 창이 정말 끝까지 내려갔고, 마우스 포인터를 처음 자리로 돌려놓는다", Math.Abs(host.VerticalOffset - max) < 0.5 && Math.Abs(cursor1.X - cursor0.X) <= 2 && Math.Abs(cursor1.Y - cursor0.Y) <= 2,
                        "내린 자리 " + host.VerticalOffset.ToString("0.#") + "/" + max.ToString("0.#") + " · 포인터 " + cursor0 + " → " + cursor1);
                }
                if (!whole) return;
                int barW = (int)Math.Ceiling(SystemParameters.VerticalScrollBarWidth * scale) + 2;
                double share = ScrollAgree(host, region, scale, max, Bgra.From(got.Image), barW);
                Check(name + ": 이어 붙인 그림이 그 자리의 화면과 픽셀까지 같다(테두리·막대가 찍히지 않았다)", share > 0.9995, "같은 픽셀 " + share.ToString("0.00000"));
            }
            catch (Exception ex)
            {
                Check(name, false, ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                CaptureScrollUi.Cancel();
                st.CaptureScrollAuto = auto0;
                if (w != null) w.Close();
                PumpUi(150);
            }
        }

        /// capturewheel 묶음: 진짜 휠 입력으로 스크롤 캡처를 끝까지(마우스 포인터를 몇 초 가져간다)
        static void CaptureWheelTests()
        {
            Cli.Print("[화면 캡처: 진짜 휠 입력으로 스크롤 캡처]");
            ScrollRealRun(true);
        }

        /// 진짜 화면에 스크롤되는 시험 창을 몇 초 띄워(포커스는 건드리지 않는다) 진짜 화면 읽기로 내려 가며 찍어 본다.
        /// 휠은 보내지 않고 시험 창의 스크롤 자리를 직접 옮긴다(작업자의 마우스와 다른 창을 건드리지 않는다). 그림은 남기지 않는다.
        static void CapScrollOnScreenChecks()
        {
            foreach (bool withBar in new[] { false, true })
            {
                Window w = null;
                try
                {
                    ScrollViewer host;
                    w = ScrollTestWindow(withBar, false, out host);
                    PumpUi(500);
                    Box region = ScrollTestRegion(host);
                    double scale = region.Height / host.ActualHeight;
                    // 휠 한 칸에 40(창 좌표)씩: 배율 125%·150%·175%에서 모두 정수 픽셀이다. 끝도 그 배수에서 멈춘다.
                    const int step = 40;
                    double max = Math.Floor(host.ScrollableHeight / step) * step;
                    var view = host;
                    var run = new ScrollRun(delegate { return CaptureDesk.GrabFrame(region); }, delegate (int n) { view.ScrollToVerticalOffset(Math.Max(0, Math.Min(max, view.VerticalOffset + n * step))); }, true);
                    var clock = Stopwatch.StartNew();
                    run.Start(0);
                    while (!run.Done && clock.ElapsedMilliseconds < 40000)
                    {
                        PumpUi(30);
                        run.Tick(clock.ElapsedMilliseconds);
                    }
                    long took = clock.ElapsedMilliseconds;
                    string name = withBar ? "진짜 화면(스크롤 막대가 보이는 창)" : "진짜 화면";
                    if (!run.Done || run.Stitch == null)
                    {
                        Check(name + "에서 내려 가며 찍기가 끝난다", false, "40초 안에 안 끝남" + ScrollLog(run));
                        continue;
                    }
                    int keys = run.Stitch.Keys;
                    var img = run.Stitch.Finish();
                    int wantH = region.Height + (int)Math.Round(max * scale);
                    Check(name + "에서 끝까지 내려 가며 찍는다(배율 " + Math.Round(scale * 100) + "%)", run.Why == "end" && img.H == wantH && img.W == region.Width, run.Why + " · " + img.W + "×" + img.H + " (바란 높이 " + wantH + ") · 장 " + keys + " · " + took + "ms" + (img.H == wantH ? "" : ScrollLog(run)));
                    if (img.H != wantH) continue;
                    // 세 군데로 되돌아가 화면을 다시 읽어, 이어 붙인 그림의 그 자리와 견준다(막대가 있으면 막대 줄은 빼고)
                    int barW = withBar ? (int)Math.Ceiling(SystemParameters.VerticalScrollBarWidth * scale) + 2 : 0;
                    double share = ScrollAgree(view, region, scale, max, img, barW);
                    Check(name + ": 이어 붙인 그림이 그 자리의 화면과 픽셀까지 같다", share > 0.9995, "같은 픽셀 " + share.ToString("0.00000"));
                    if (withBar)
                    {
                        // 막대의 손잡이가 지나는 줄: 가운데(첫 화면의 아래 절반과 끝 화면의 위 절반 사이)는 한 가지 색이어야 한다
                        int x = img.W - barW / 2 - 1, y0 = region.Height, y1 = img.H - region.Height;
                        var colors = new HashSet<int>();
                        for (int y = y0; y < y1; y++)
                        {
                            long i = ((long)y * img.W + x) * 4;
                            colors.Add(img.P[i] | (img.P[i + 1] << 8) | (img.P[i + 2] << 16));
                        }
                        Check(name + ": 스크롤 막대의 손잡이가 그림 가운데에 줄줄이 찍히지 않는다", y1 > y0 && colors.Count == 1, "가운데 줄의 색 " + colors.Count + "가지");
                    }
                }
                catch (Exception ex)
                {
                    Check("진짜 화면에서 내려 가며 찍기", false, ex.GetType().Name + ": " + ex.Message);
                }
                finally
                {
                    if (w != null) w.Close();
                    PumpUi(120);
                }
            }
            ScrollRealRun(false);
        }

        /// 진짜 브라우저가 그린 긴 쪽(붙어 있는 머리말, 떠 있는 단추, 글·표·색 상자)
        static string ScrollPageHtml(int mainHeight)
        {
            var sb = new StringBuilder();
            sb.Append("<!doctype html><html lang=\"ko\"><head><meta charset=\"utf-8\"><title>스크롤 캡처 시험</title><style>");
            sb.Append("*{box-sizing:border-box}html,body{margin:0;padding:0;background:#fff;color:#222;font-family:'Malgun Gothic','맑은 고딕',sans-serif}");
            sb.Append("header{position:sticky;top:0;height:56px;background:#2b3a67;color:#fff;display:flex;align-items:center;padding:0 20px;font-weight:bold;z-index:5}");
            sb.Append("#top{position:fixed;right:24px;bottom:24px;width:52px;height:52px;border-radius:26px;background:#f76707;color:#fff;display:flex;align-items:center;justify-content:center;font-weight:bold;font-size:13px;z-index:6}");
            sb.Append("main{padding:16px 24px;height:" + mainHeight + "px;overflow:hidden}p{margin:0 0 12px;line-height:1.6;font-size:15px}");
            sb.Append(".box{height:90px;border-radius:12px;margin:14px 0}table{border-collapse:collapse;width:100%;margin:14px 0}td{border:1px solid #adb5bd;padding:6px 10px;font-size:14px}");
            sb.Append("</style></head><body><header>가정통신문 모음 · 스크롤 캡처 시험</header><main>");
            string[] words = { "현장 체험 학습", "학부모 상담 주간", "방과 후 수업", "급식 안내", "독서 행사", "체육 대회", "진로 탐색", "안전 교육" };
            for (int i = 1; i <= 60; i++)
            {
                if (i % 7 == 0) sb.Append("<div class=\"box\" style=\"background:linear-gradient(90deg,hsl(" + (i * 23 % 360) + ",70%,80%),hsl(" + (i * 61 % 360) + ",70%,70%))\"></div>");
                if (i % 11 == 0)
                {
                    sb.Append("<table>");
                    for (int r = 1; r <= 5; r++) sb.Append("<tr><td>" + (i * 10 + r) + "번</td><td>" + words[(i + r) % words.Length] + "</td><td>" + ((i * 37 + r * 13) % 100) + "명</td></tr>");
                    sb.Append("</table>");
                }
                sb.Append("<p>" + i + "번째 알림. " + words[i % words.Length] + " 일정은 " + (i % 12 + 1) + "월 " + (i * 7 % 28 + 1) + "일이에요. ");
                for (int k = 0; k < i % 4; k++) sb.Append(words[(i + k * 3) % words.Length] + "도 함께 살펴봐 주세요. ");
                sb.Append("</p>");
            }
            sb.Append("</main><div id=\"top\">TOP</div></body></html>");
            return sb.ToString();
        }

        static ScrollFrame ScrollFrameOfPng(byte[] png)
        {
            using (var ms = new MemoryStream(png))
            {
                var b = Bgra.From(BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0]);
                return ScrollFrame.FromBgra(b.W, b.H, b.P);
            }
        }

        /// PC에 깔린 브라우저를 창 없이 켜서(HTML 슬라이드를 바꿀 때와 같은 방식) 긴 쪽을 내려 가며 찍어 본다.
        /// 브라우저가 화면에 그리는 글·표·색이 내릴 때마다 픽셀까지 같은지, 붙어 있는 머리말·떠 있는 단추가 한 번만 남는지 본다.
        /// 견줄 그림은 브라우저에게 '쪽 전체를 한 장으로' 달라고 해서 받은 것이다.
        static void CapScrollBrowserChecks()
        {
            if (!WebShot.Available)
            {
                Cli.Print("       참고: 브라우저가 없어서 브라우저가 그린 쪽을 이어 붙여 보는 확인은 건너뜀");
                return;
            }
            WebShot web = null;
            try
            {
                web = WebShot.Open(null);
            }
            catch (Exception ex)
            {
                Cli.Print("       참고: 브라우저를 창 없이 켜지 못해서(" + ex.GetType().Name + ") 브라우저가 그린 쪽을 이어 붙여 보는 확인은 건너뜀");
                return;
            }
            string step = "";
            try
            {
                const int viewW = 820, viewH = 640;
                // 쪽 높이가 4의 배수면 배율 125%·150%에서 끝 자리가 정수 픽셀이다. 2907은 끝 자리가 반 픽셀에 걸리는 쪽.
                foreach (int mainH in new[] { 2904, 2907 })
                {
                    string html = P("capture_scroll_page_" + mainH + ".html");
                    File.WriteAllText(html, ScrollPageHtml(mainH), new UTF8Encoding(false));
                    foreach (double scale in new[] { 1.0, 1.25, 1.5 })
                    {
                        if (mainH == 2907 && scale == 1.0) continue;
                        step = "쪽 열기";
                        web.SetViewport(viewW, viewH, scale);
                        web.Navigate(new Uri(html).AbsoluteUri, 300, 20000);
                        // 쪽을 연 뒤에는 브라우저의 시계를 흐르게 둔다. 멈춰 둔 채 잇달아 찍으면, PC가 바쁠 때 화면 그림을 끝내 못 받는 일이 있었다(2026-12-01).
                        web.Call("Emulation.setVirtualTimePolicy", "{\"policy\":\"advance\",\"budget\":3600000}");
                        step = "쪽 높이 묻기";
                        int docH = int.Parse(web.Eval("String(document.documentElement.scrollHeight)", 8000));
                        ScrollFrame cached = null;
                        string at = null;
                        int shots = 0;
                        var browser = web;
                        Func<ScrollFrame> grab = delegate
                        {
                            // 내린 자리가 그대로면 다시 찍지 않는다(브라우저 그림 한 장이 0.1초쯤 걸린다)
                            step = "내린 자리 묻기(" + shots + "장 찍음)";
                            string y = browser.Eval("String(window.scrollY)", 8000);
                            if (cached == null || y != at)
                            {
                                step = "화면 찍기(" + shots + "장 찍음, 자리 " + y + ")";
                                cached = ScrollFrameOfPng(browser.Screenshot(true));
                                at = y;
                                shots++;
                            }
                            return cached;
                        };
                        var run = new ScrollRun(grab, delegate (int n)
                        {
                            step = "내리기";
                            browser.Eval("window.scrollBy(0," + (100 * n) + "); String(window.scrollY)", 8000);
                        }, true);
                        var clock = Stopwatch.StartNew();
                        long now = 0;
                        run.Start(0);
                        while (!run.Done && now < 900000)
                        {
                            now += 30;
                            run.Tick(now);
                        }
                        var img = run.Stitch.Finish();
                        int wantW = (int)Math.Round(viewW * scale), wantH = (int)Math.Round(docH * scale);
                        string name = "브라우저가 그린 쪽(배율 " + Math.Round(scale * 100) + "%, 높이 " + docH + ")";
                        bool sized = run.Why == "end" && img.W == wantW && Math.Abs(img.H - wantH) <= 1;
                        Check(name + "을 끝까지 내려 가며 찍는다", sized, run.Why + " · " + img.W + "×" + img.H + " (바란 것 " + wantW + "×" + wantH + ") · 찍은 장 " + shots + " · " + clock.ElapsedMilliseconds + "ms" + (sized ? "" : ScrollLog(run)));
                        if (!sized) continue;
                        // 창을 쪽 높이만큼 길게 만들어 한 번에 찍은 그림과 견준다(붙어 있는 머리말은 맨 위에, 떠 있는 단추는 맨 아래에 한 번만 있다)
                        step = "세로로 긴 창으로 한 번에 찍기";
                        web.SetViewport(viewW, docH, scale);
                        web.Eval("window.scrollTo(0,0); String(window.scrollY)", 8000);
                        ScrollFrame whole;
                        try
                        {
                            whole = ScrollFrameOfPng(web.Screenshot(false));
                        }
                        catch (Exception ex)
                        {
                            Cli.Print("       참고: 세로로 긴 창의 그림을 받지 못해(" + ex.GetType().Name + ") 견주기는 건너뜀");
                            continue;
                        }
                        if (whole.W != img.W || Math.Abs(whole.H - img.H) > 1)
                        {
                            Cli.Print("       참고: 세로로 긴 창의 그림 크기가 달라(" + whole.W + "×" + whole.H + ") 견주기는 건너뜀");
                            continue;
                        }
                        int rows = Math.Min(whole.H, img.H);
                        long same = 0, total = (long)rows * img.W;
                        int firstBad = -1;
                        for (int y = 0; y < rows; y++)
                        {
                            for (int x = 0; x < img.W; x++)
                            {
                                long i = ((long)y * img.W + x) * 4;
                                int v = whole.Px[y * whole.W + x];
                                if (img.P[i] == (byte)v && img.P[i + 1] == (byte)(v >> 8) && img.P[i + 2] == (byte)(v >> 16)) same++;
                                else if (firstBad < 0) firstBad = y;
                            }
                        }
                        double share = (double)same / total;
                        Check(name + ": 이어 붙인 그림이 세로로 긴 창으로 한 번에 찍은 그림과 같다(머리말·떠 있는 단추는 한 번만)", share > 0.999, "같은 픽셀 " + share.ToString("0.00000") + (firstBad < 0 ? "" : " · 처음 다른 줄 " + firstBad));
                    }
                }
            }
            catch (TimeoutException ex)
            {
                // 브라우저가 제때 답하지 않은 것은 이 PC의 사정이다(이어 붙이기가 틀린 것은 위의 확인이 잡는다)
                Cli.Print("       참고: 브라우저가 제때 답하지 않아(" + ex.Message + ", 하던 일: " + step + ") 브라우저가 그린 쪽의 남은 확인은 건너뜀");
            }
            catch (WebShotException ex)
            {
                Cli.Print("       참고: 브라우저가 도중에 멈춰서(" + ex.Message + ", 하던 일: " + step + ") 브라우저가 그린 쪽의 남은 확인은 건너뜀");
            }
            catch (Exception ex)
            {
                Check("브라우저가 그린 쪽을 내려 가며 찍기", false, ex.GetType().Name + ": " + ex.Message + " · 하던 일: " + step);
            }
            finally
            {
                web.Dispose();
            }
        }

        static void CapScrollPictures()
        {
            foreach (string state in new[] { "auto", "manual", "busy" })
            {
                string path = P("capture_scroll_" + state + ".png");
                string s = state;
                try
                {
                    if (File.Exists(path)) File.Delete(path);
                    Cli.Snap(CaptureScrollUi.Preview(s), path, 0);
                    int pw, ph;
                    using (var fs = File.OpenRead(path))
                    {
                        var f = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
                        pw = f.PixelWidth;
                        ph = f.PixelHeight;
                    }
                    Check("창 그림 capture_scroll_" + s + ".png", pw > 500 && ph > 100, pw + "×" + ph);
                }
                catch (Exception ex)
                {
                    Check("창 그림 capture_scroll_" + s + ".png", false, ex.GetType().Name + ": " + ex.Message);
                }
            }
        }
    }
}
