// SPDX-License-Identifier: GPL-3.0-only
// Bakkum - Copyright (C) 2026 hirame.ki, moonsune.zip - additional terms under GPL-3.0 section 7 apply, see NOTICE.txt
// 설정을 %APPDATA%\Bakkum\settings.json 에 둔다. API 키는 윈도우 사용자 암호화(DPAPI)로 감싸 저장한다.
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace Bakkum
{
    public class AppSettings
    {
        /// index(색인, 기본) · fan(부채) · wave(물결) · honeycomb(벌집)
        public string MenuShape { get; set; }
        /// Shift · Ctrl · Q · Off
        public string TriggerKey { get; set; }
        /// 탐색기가 아닌 프로그램에서 끌 때도 메뉴를 띄울지
        public bool AnySource { get; set; }
        public bool StartWithWindows { get; set; }
        public bool RevealResult { get; set; }
        /// none · claude-code · chatgpt · antigravity · gemini-key · openrouter
        public string AiProvider { get; set; }
        public string GeminiKeyProtected { get; set; }
        public string ClaudePath { get; set; }
        /// Claude Code가 구독이 아닌 '쓴 만큼 요금' 방식으로 로그인돼 있어도 쓸지(선생님이 직접 켜야 함)
        public bool ClaudeAllowMetered { get; set; }
        /// Antigravity CLI가 개인 구글 계정 요금제로 로그인돼 있는지 확인하지 못해도 쓸지(선생님이 직접 켜야 함)
        public bool AgyAllowMetered { get; set; }
        public string OpenRouterKeyProtected { get; set; }
        /// 지난번에 잘 읽은 OpenRouter 무료 모델(다음에 먼저 써 봄)
        public string OpenRouterLastModel { get; set; }
        /// OpenRouter에서 보낸 내용을 기록·학습하지 않는 곳으로만 보낼지(무료 모델이 줄어듦)
        public bool OpenRouterNoTraining { get; set; }
        /// 메뉴 칸 순서(할 일 이름). 없는 칸은 기본 순서로 뒤에 붙는다.
        public System.Collections.Generic.List<string> SlotOrder { get; set; }
        /// 메뉴에서 숨긴 칸
        public System.Collections.Generic.List<string> HiddenSlots { get; set; }
        /// 칸마다 쓴 횟수(자주 쓰는 칸 앞으로)
        public System.Collections.Generic.Dictionary<string, int> SlotUsage { get; set; }
        /// 자주 쓰는 칸을 저절로 앞으로
        public bool AutoOrder { get; set; }
        /// 즐겨찾기: "칸/고를거리" 최대 3개. 첫 화면에 바로 나온다.
        public System.Collections.Generic.List<string> Favorites { get; set; }
        /// 처음 쓸 때 사용법을 보여 줬는지
        public bool GuideShown { get; set; }
        /// 새 버전 알림 받기
        public bool CheckUpdates { get; set; }
        /// 마지막으로 새 버전을 확인한 때(yyyy-MM-dd)
        public string LastUpdateCheck { get; set; }
        /// 앱 목록 등록을 시도한 버전(버전마다 한 번만 시도한다)
        public string AppListTried { get; set; }
        /// 지난번에 고른 화면 녹화 영역: full · area
        public string RecordArea { get; set; }
        /// 지난번에 고른 화면 녹화 소리: none · mic · computer · both
        public string RecordSound { get; set; }
        /// 지난번에 고른 화면 녹화 웹캠: none · cam
        public string RecordCam { get; set; }
        /// 지난번에 고른 화면 녹화 영역 비율: free · 16:9 · 9:16 · 1:1 · 4:5 · 4:3 · 3:4
        public string RecordRatio { get; set; }
        /// 화면 캡처 단축키: 방식 이름(smart · area · window · unit · full · fixed · scroll · pin · zoom · draw · last · delay · history, 그리고 대신 말하기 say) → "Ctrl+Shift+X" 같은 글. 빈 글이면 끔.
        public System.Collections.Generic.Dictionary<string, string> CaptureKeys { get; set; }
        /// 캡처한 뒤: both(복사 + 결과 창) · copy(복사만) · editor(결과 창만)
        public string CaptureAfter { get; set; }
        /// 끌기를 마치거나 칸을 누르면 확인 없이 바로 찍기
        public bool CaptureQuick { get; set; }
        /// 마우스 포인터도 같이 찍기
        public bool CaptureCursor { get; set; }
        /// 고를 때 확대경 보이기
        public bool CaptureMagnifier { get; set; }
        /// 찍을 때마다 파일로도 저장
        public bool CaptureAutoSave { get; set; }
        /// 캡처 저장 폴더(빈 글이면 사진 폴더\바꿈 캡처)
        public string CaptureFolder { get; set; }
        /// 캡처 저장 형식: png · jpg
        public string CaptureFormat { get; set; }
        /// 최근 캡처 목록(이 PC에만, 최근 100개) 남기기
        public bool CaptureHistory { get; set; }
        /// 크기 지정 캡처의 크기(실제 픽셀)
        public int CaptureFixedW { get; set; }
        public int CaptureFixedH { get; set; }
        /// 시간 두고 캡처할 때 기다릴 초
        public int CaptureDelay { get; set; }
        /// 지난번에 찍은 곳 "x,y,w,h"(실제 픽셀)
        public string CaptureLast { get; set; }
        /// 전체 화면 캡처에 모든 모니터를 한 장으로
        public bool CaptureAllScreens { get; set; }
        /// 스크롤 캡처: 저절로 내리며 찍을지(끄면 내가 내리는 대로 따라 찍는다). 찍는 중에 막대에서 바꾼 것을 기억한다.
        public bool CaptureScrollAuto { get; set; }
        /// 결과 창에서 지난번에 쓴 색(0xRRGGBB)과 굵기 단계(1~5)
        public uint CaptureInk { get; set; }
        public int CaptureStroke { get; set; }
        /// 화면 확대: 처음 배율(1.25 · 1.5 · 1.75 · 2 · 3 · 4), 확대·축소를 부드럽게 움직이기, 확대한 그림을 부드럽게(끄면 픽셀이 또렷한 네모로)
        public double CaptureZoomStart { get; set; }
        public bool CaptureZoomSmooth { get; set; }
        public bool CaptureZoomSoft { get; set; }
        /// 대신 말하기: 문장 목록. null이면 한 번도 저장한 적 없음(처음 문장 다섯 개), 빈 목록이면 다 지운 것.
        public System.Collections.Generic.List<string> SayPhrases { get; set; }
        /// 대신 말하기 목소리: 빈 글이면 윈도우 한국어 목소리, "st:F1" 꼴이면 받아 둔 자연스러운 목소리
        public string SayVoice { get; set; }
        /// 화면 스타일(Look.Styles의 Id). 바꾸면 다시 켤 때 보인다.
        public string UiStyle { get; set; }
        /// 색감(Look.Moods의 Id). 빈 값이면 기본 색감
        public string UiMood { get; set; }
        /// 이용자 수 알리기를 껐는지(기본은 켬)
        public bool UsageOff { get; set; }
        /// 이용 신호에 쓰는 임의 번호. 처음 보낼 때 만들고, 알리기를 끄면 남긴 문서와 함께 지운다.
        public string InstallId { get; set; }
        /// 이용 신호를 마지막으로 보낸 날(yyyy-MM-dd)
        public string UsageSent { get; set; }

        public AppSettings()
        {
            SlotOrder = new System.Collections.Generic.List<string>();
            HiddenSlots = new System.Collections.Generic.List<string>();
            SlotUsage = new System.Collections.Generic.Dictionary<string, int>();
            AutoOrder = false;
            Favorites = new System.Collections.Generic.List<string>();
            GuideShown = false;
            CheckUpdates = true;
            LastUpdateCheck = "";
            AppListTried = "";
            RecordArea = "full";
            RecordSound = "none";
            RecordCam = "none";
            RecordRatio = "free";
            CaptureKeys = new System.Collections.Generic.Dictionary<string, string> { { "smart", Bakkum.CaptureKeys.DefaultSmart } };
            CaptureAfter = "both";
            CaptureQuick = false;
            CaptureCursor = false;
            CaptureMagnifier = true;
            CaptureAutoSave = false;
            CaptureFolder = "";
            CaptureFormat = "png";
            CaptureHistory = true;
            CaptureFixedW = 800;
            CaptureFixedH = 600;
            CaptureDelay = 3;
            CaptureLast = "";
            CaptureAllScreens = false;
            CaptureScrollAuto = true;
            CaptureInk = 0xF03E3E;
            CaptureStroke = 3;
            CaptureZoomStart = 2;
            CaptureZoomSmooth = true;
            CaptureZoomSoft = true;
            SayPhrases = null;
            SayVoice = "";
            UiStyle = "paper";
            UiMood = "";
            UsageOff = false;
            InstallId = "";
            UsageSent = "";
            ClaudeAllowMetered = false;
            MenuShape = "index";
            TriggerKey = "Shift";
            AnySource = false;
            StartWithWindows = true;
            RevealResult = false;
            AiProvider = "none";
            GeminiKeyProtected = "";
            ClaudePath = "";
            OpenRouterKeyProtected = "";
            OpenRouterLastModel = "";
            OpenRouterNoTraining = false;
        }

        [ScriptIgnore]
        public string GeminiKey
        {
            get { return Unprotect(GeminiKeyProtected); }
            set { GeminiKeyProtected = string.IsNullOrEmpty(value) ? "" : Protect(value.Trim()); }
        }

        [ScriptIgnore]
        public string OpenRouterKey
        {
            get { return Unprotect(OpenRouterKeyProtected); }
            set { OpenRouterKeyProtected = string.IsNullOrEmpty(value) ? "" : Protect(value.Trim()); }
        }

        static string FilePath
        {
            get { return Path.Combine(AppInfo.DataDir, "settings.json"); }
        }

        static AppSettings current;

        public static AppSettings Current
        {
            get
            {
                if (current == null) current = Load();
                return current;
            }
        }

        public static event Action Changed;

        static AppSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var s = new JavaScriptSerializer().Deserialize<AppSettings>(File.ReadAllText(FilePath, Encoding.UTF8));
                    if (s != null) return s;
                }
            }
            catch (Exception ex)
            {
                Log.Write("설정 읽기 실패: " + ex.GetType().Name);
            }
            return new AppSettings();
        }

        public void Save()
        {
            SaveQuietly();
            var h = Changed;
            if (h != null) h();
        }

        /// 알림 없이 파일에만 쓴다(작업 중 다른 스레드에서 작은 값을 기억할 때).
        public void SaveQuietly()
        {
            lock (SaveGate)
            {
                try
                {
                    string json = new JavaScriptSerializer().Serialize(this);
                    string tmp = FilePath + ".tmp";
                    File.WriteAllText(tmp, json, new UTF8Encoding(false));
                    if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
                    else File.Move(tmp, FilePath);
                }
                catch (Exception ex)
                {
                    Log.Write("설정 저장 실패: " + ex.GetType().Name);
                }
            }
        }

        static readonly object SaveGate = new object();

        static readonly byte[] Entropy = Encoding.UTF8.GetBytes("bakkum-v1");

        public static string Protect(string plain)
        {
            byte[] data = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(data);
        }

        public static string Unprotect(string blob)
        {
            if (string.IsNullOrEmpty(blob)) return "";
            try
            {
                byte[] data = ProtectedData.Unprotect(Convert.FromBase64String(blob), Entropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(data);
            }
            catch
            {
                return "";
            }
        }
    }
}
