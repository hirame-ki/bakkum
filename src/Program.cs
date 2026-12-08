// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 프로그램이 맨 처음 들어오는 곳. WPF를 하나도 건드리기 전에 화면 배율 방식(모니터별 배율)을 정하고, 나머지는 App에 넘긴다.
// WPF는 처음 불릴 때 프로세스의 배율 방식을 '주 화면 배율 하나'로 굳히므로, 그보다 먼저 정해야 한다.
// 그래서 이 클래스는 WPF 형식을 쓰지 않고, App을 부르는 일도 따로 떼어 둔다(JIT가 Main을 옮길 때 WPF를 미리 불러오지 않게).
using System;
using System.Runtime.CompilerServices;

namespace Bakkum
{
    static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            DpiMode.Enable();
            return Go(args);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int Go(string[] args)
        {
            return App.Begin(args);
        }
    }
}
