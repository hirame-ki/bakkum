# Bakkum test runner: runs the built-in test suites WITHOUT opening the program window.
#
#   powershell -ExecutionPolicy Bypass -File .\tools\run_tests.ps1 -Dir C:\bakkum-test
#   powershell -ExecutionPolicy Bypass -File .\tools\run_tests.ps1 -Dir C:\bakkum-test -Suites net,ai
#
# - Each suite runs in its own PowerShell process that loads build\Bakkum.exe through reflection.
#   No new Bakkum.exe process starts, and the app's settings and logs go to a temporary folder
#   (deleted afterwards) instead of %APPDATA%\Bakkum.
# - -Dir is a folder made only for tests. Suites write result files into it.
#   Never use a folder that holds real school or student files.
# - The default suites make their own test files (patterned video, beeps, invented documents) and need
#   nothing in -Dir: video, record, proxyquick, phone, update, look (styles and the usage signal, fake server on this PC),
#   videoui (the video editor window only, shown off screen: + buttons, bottom buttons, the collapsible sections and
#   jump row of the right panel, the blend modes and soft edge of the small picture, the speed curve; a quick subset of video,
#   pictures are left in videojob),
#   videomatte (the video editor's keep-only-the-person switch for the small picture: the mask math, the cache file,
#   computing in the background, stop and resume, drawing, export and the panel run with a fake person finder on an
#   invented video; the real model runs only when -Dir\video_matte\ holds rvm_mobilenetv3_fp32.onnx, on a person drawn
#   on the spot. No internet),
#   web (HTML slides as they look: invented slide decks shot with this PC's Edge or Chrome, no internet; a folder
#   named web_extra in -Dir, if present, is also converted so real decks can be checked by eye),
#   webdoc (HTML to PDF for ordinary web documents: printed by the browser with selectable text; a large deck file,
#   an inner scrolling pane, sticky headers, a wide table, dark pages, a document with its own print styles;
#   pages are left as pictures in webdoc\pages, and web_extra is converted here too),
#   capture (screen capture: selection math on a made-up desktop, shortcut keys, marks, the recent list and the
#   result window; scrolling capture stitched from a made-up long page and from a small test window shown on the real
#   screen for a few seconds; it saves pictures of its windows as capture_*.png in -Dir. The real screen is only measured, never saved.
#   On a PC with a monitor whose scale differs from the main one, it also covers that monitor for under a second with the
#   selection window over a made-up pattern and saves that as capture_sharp_monitor.png, to check nothing is blurred).
#   dpi (screen scale: the scale math and putting windows at pixel positions for a monitor with another scale;
#   windows are created but never shown. Not in the default set; capture already runs it).
#   draw (marks on a pinned capture: the shared marking part checked without windows, the pin's tool bar on a window
#   placed far off screen with a made-up screen for the bar; no clipboard, no global hot keys; saves draw_*.png in -Dir).
#   say (speak-for-me: settings, the phrase list rules, the shortcut table and the sound cache, then the small window
#   placed far off screen: number keys, the text box, [+], delete and Esc. Making and playing sound are swapped for fakes,
#   so it never plays a sound; with a Korean Windows voice it only checks that a WAV file is made. Saves say_*.png in -Dir).
#   scroll (only the scrolling-capture math from the capture suite: made-up pages, no window, no real screen, no browser.
#   Not in the default set; capture already runs it).
#   scrolllab (scrolling-capture lab, not in the default set: made-up pages, then, if -Dir\lab.txt exists, each of its lines
#   "name page.html os-scale page-zoom width height by|wheel|smooth [1=real time]" opens that page (in -Dir) in this PC's
#   Edge or Chrome with no window, scrolls it down, stitches it and saves lab_<name>_out.png and lab_<name>_truth.png in -Dir).
#   capturewheel (scrolling capture driven by real mouse-wheel input on a small test window: it takes the mouse pointer for
#   about four seconds, so run it only when nobody is using the PC. Not in the default set).
#   captureai (the capture AI tools, background removal and upscaling: the math and the download-and-verify path run with
#   no files; the real models run only when -Dir\capture_ai\ holds isnet-general-use.onnx and realesr-general-x4v3.pth,
#   on pictures drawn on the spot. No internet. Not in the default set).
#   exportspeed (how fast the video editor exports: makes a 20-second 1080p video, exports it five ways and prints the
#   time each stage took per frame. Heavy on the GPU and not a pass/fail check of speed. Not in the default set).
#   exportsize (how big the video editor's exports are next to the source: makes two 12-second 1080p sources, a lightly
#   compressed lesson screen and a busy one, re-exports them at 1 to 3 times the source bitrate and at the old rule with
#   both encoders, and prints size and PSNR; then checks a planned export stays near the source size. Heavy. Not in the
#   default set. The arithmetic alone runs in video).
#   photocut (Photo -> remove background on dropped photos: menu, the download question, many photos, stop, EXIF
#   orientation, transparent PNG and a 48MP photo, with a fake mask in place of the model. Never downloads or runs the real model).
# - net is the AI connection test (/selftest-net): OpenRouter and ChatGPT sign-in, refresh and sign-out,
#   Claude Code and the Antigravity CLI, against fakes on this PC (tools\mock_ai.py, tools\mock_claude.py,
#   tools\mock_agy.py).
#   Nothing goes to the internet. Needs Python 3 with the cryptography package (pip install cryptography).
# - These read sample files that must be put in -Dir first (the owner hands them over as a test-materials
#   folder): photo, pdf, doc, format, media, ai (clear.png, scan.pdf, tbl.pdf), whisper / whisperturbo
#   (whisper_onnx\ model files and whisper_test\ recording), voice (supertonic\ = the Supertonic 3 files,
#   about 383 MB; with whisper_onnx\base\ it also checks that Whisper understands the voice; about 1.5 GB of memory).
# - Need more than files: hancom and lecturehancom (Hancom Office), camreal (turns the real webcam on),
#   ai (Python 3; it talks to tools\mock_claude.py, a fake Claude Code), whisperturbo (about 3 GB of
#   memory), proxy (slow: makes a 2-minute 1080p video), office (MS Office or Hancom Office: makes its own
#   old .xls/.cell/.ppt files and converts them to .xlsx/.csv/.pptx; no sample files needed),
#   tohwp (Hancom Office: makes its own invented Word/RTF/ODT/PDF/TXT files and converts them to HWP/HWPX;
#   no sample files needed; without Hancom Office it only checks the menu and the message),
#   hncfind (finding and starting Hancom Office when the usual way is blocked: checks the search order against
#   a fake registry, then, with Hancom Office, blocks the usual way on purpose and starts Hangul, Hancell and
#   Hanshow through the registry, the known class ID and 32-bit activation; writes nothing to the registry).
# - Suites run one after another, never at the same time (video suites are heavy on the GPU).
# - Each suite process turns on per-monitor DPI before anything else, the same way Bakkum's own Main does
#   (Bakkum.DpiMode.Enable), so windows are placed and drawn as in the real program. -SystemDpi skips that and
#   runs the suites the old way (one scale for the whole program), which is what Bakkum falls back to on old Windows.
# - The full output of each suite is saved as <Dir>\result_<suite>.txt (UTF-8).
param(
    [string[]]$Suites = @("video,videomatte,record,proxyquick,phone,update,look,web,capture,draw,say,photocut"),
    [string]$Dir = "",
    [string]$Exe = "",
    [string]$Inner = "",
    [string]$Data = "",
    [int]$Port = 0,
    [switch]$SystemDpi
)
$root = Split-Path -Parent $PSScriptRoot
if ($Exe -eq "") { $Exe = Join-Path $root "build\Bakkum.exe" }

if ($Inner -ne "") {
    # One suite inside this process.
    $ErrorActionPreference = 'Stop'
    try { [Console]::OutputEncoding = [Text.Encoding]::UTF8 } catch { }
    # The tests find tools\mock_claude.py from the current folder (the process one, not only PowerShell's).
    Set-Location $root
    [Environment]::CurrentDirectory = $root
    $asm = [Reflection.Assembly]::LoadFrom($Exe)
    # Before WPF is loaded: the same first step as Bakkum's Main.
    $perMonitor = $false
    if (-not $SystemDpi) {
        $perMonitor = $asm.GetType('Bakkum.DpiMode').GetMethod('Enable', [Reflection.BindingFlags]'Static,Public,NonPublic').Invoke($null, @())
    }
    Write-Output ('dpi mode: ' + $(if ($perMonitor) { 'per-monitor' } else { 'system (one scale)' }))
    $mgr = New-Object System.AppDomainManager
    [System.AppDomainManager].GetField('m_entryAssembly', [Reflection.BindingFlags]'Instance,NonPublic').SetValue($mgr, $asm)
    [AppDomain].GetField('_domainManager', [Reflection.BindingFlags]'Instance,NonPublic').SetValue([AppDomain]::CurrentDomain, $mgr)
    New-Item -ItemType Directory -Force $Data | Out-Null
    $asm.GetType('Bakkum.AppInfo').GetField('DataDirOverride', [Reflection.BindingFlags]'Static,Public,NonPublic').SetValue($null, $Data)
    if ($Inner -eq "net") {
        # SelfTest keeps its own temporary settings folder and only accepts 127.0.0.1 addresses.
        $run = $asm.GetType('Bakkum.SelfTest').GetMethod('Run', [Reflection.BindingFlags]'Static,Public,NonPublic')
        $code = $run.Invoke($null, @(, [string[]]@('/selftest-net', [string]$Port)))
    }
    else {
        $run = $asm.GetType('Bakkum.ToolTest').GetMethod('Run', [Reflection.BindingFlags]'Static,Public,NonPublic')
        $code = $run.Invoke($null, @(, [string[]]@('/selftest-tools', $Dir, $Inner)))
    }
    Write-Output ('exit ' + $code)
    [Console]::Out.Flush()
    # Like Bakkum's own Main: end at once. A process that used the Windows PDF engine can spin in its exit cleanup.
    [System.Diagnostics.Process]::GetCurrentProcess().Kill()
}

# Starts tools\mock_ai.py on a free 127.0.0.1 port and waits until it answers. Returns the process, or $null.
function Start-FakeServer([ref]$portOut) {
    $l = New-Object System.Net.Sockets.TcpListener([System.Net.IPAddress]::Loopback, 0)
    $l.Start()
    $p = $l.LocalEndpoint.Port
    $l.Stop()
    $script = Join-Path $root "tools\mock_ai.py"
    try {
        $proc = Start-Process python -ArgumentList @("-I", ('"' + $script + '"'), $p) -WindowStyle Hidden -PassThru
    }
    catch {
        return $null
    }
    for ($i = 0; $i -lt 50; $i++) {
        if ($proc.HasExited) { return $null }
        try {
            $c = New-Object System.Net.Sockets.TcpClient
            $c.Connect("127.0.0.1", $p)
            $c.Close()
            $portOut.Value = $p
            return $proc
        }
        catch {
            Start-Sleep -Milliseconds 200
        }
    }
    Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
    return $null
}

if (-not (Test-Path $Exe)) {
    Write-Output ("Build first (powershell -ExecutionPolicy Bypass -File .\build.ps1): " + $Exe)
    exit 2
}
if ($Dir -eq "") {
    Write-Output "Give a test folder, for example: -Dir C:\bakkum-test"
    exit 2
}
New-Item -ItemType Directory -Force $Dir | Out-Null
$Dir = (Resolve-Path $Dir).Path
$Exe = (Resolve-Path $Exe).Path
$oldEncoding = $null
try { $oldEncoding = [Console]::OutputEncoding; [Console]::OutputEncoding = [Text.Encoding]::UTF8 } catch { }
$bad = 0
try {
    foreach ($suite in (($Suites -join ",").Split(","))) {
        $suite = $suite.Trim().ToLowerInvariant()
        if ($suite -eq "") { continue }
        $server = $null
        $netPort = 0
        if ($suite -eq "net") {
            $server = Start-FakeServer ([ref]$netPort)
            if ($server -eq $null) {
                $bad++
                Write-Output "[net] the fake AI server (tools\mock_ai.py) did not start. Python 3 and its cryptography package are needed: pip install cryptography"
                continue
            }
        }
        $data = Join-Path $env:TEMP ("bakkum-test-" + [guid]::NewGuid().ToString("N").Substring(0, 8))
        $out = Join-Path $Dir ("result_" + $suite + ".txt")
        $sw = [Diagnostics.Stopwatch]::StartNew()
        try {
            $more = @()
            if ($SystemDpi) { $more = @('-SystemDpi') }
            powershell -STA -NoProfile -ExecutionPolicy Bypass -File $PSCommandPath -Inner $suite -Dir $Dir -Exe $Exe -Data $data -Port $netPort @more 2>$null | Out-File $out -Encoding utf8
        }
        finally {
            if ($server -ne $null) { Stop-Process -Id $server.Id -Force -ErrorAction SilentlyContinue }
        }
        $sw.Stop()
        Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue
        $lines = @(Get-Content $out -Encoding utf8)
        $end = -1
        for ($i = $lines.Count - 1; $i -ge 0; $i--) { if ($lines[$i] -match '^exit (\d+)$') { $end = $i; break } }
        $secs = [math]::Round($sw.Elapsed.TotalSeconds)
        if ($end -lt 1) {
            $bad++
            Write-Output ("[" + $suite + "] no result (" + $secs + " s) - see " + $out)
            continue
        }
        if ($lines[$end] -ne 'exit 0') { $bad++ }
        Write-Output ("[" + $suite + "] " + $lines[$end - 1] + "  (" + $secs + " s)")
        $lines | Where-Object { $_ -match '^\s+FAIL ' } | ForEach-Object { Write-Output $_ }
    }
}
finally {
    if ($oldEncoding -ne $null) { try { [Console]::OutputEncoding = $oldEncoding } catch { } }
}
if ($bad -gt 0) { exit 1 }
exit 0
