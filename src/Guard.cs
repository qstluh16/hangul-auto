// 자동 일시 정지: 안티치트/지정한 프로그램/전체 화면 프로그램이 감지되면 프로그램 전체를 멈춤 (후킹 해제)
//
// 안전 원칙
//  - 게임 프로세스를 열지 않음 (OpenProcess 없음). 프로세스 이름은 시스템 스냅샷 목록에서만 읽음
//  - 게임 메모리 읽기/쓰기, DLL 주입, 드라이버 사용 없음
//  - 감지되는 동안에는 키보드/마우스 후킹을 아예 해제하고, 키 입력 주입·IME 메시지·커서 숨기기도 하지 않음
//  - 감지가 풀리면 자동으로 다시 켜짐
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace HanEngAuto
{
    sealed class Guard
    {
        // 소문자, .exe 제외
        static readonly Dictionary<string, string> AntiCheat = new Dictionary<string, string>
        {
            {"vgc", "Riot Vanguard"},
            {"easyanticheat", "EasyAntiCheat"},
            {"easyanticheat_eos", "EasyAntiCheat"},
            {"eac_launcher", "EasyAntiCheat"},
            {"beservice", "BattlEye"},
            {"beservice_x64", "BattlEye"},
            {"faceitservice", "FACEIT"},
            {"faceit", "FACEIT"},
            {"eaanticheat.gameservice", "EA AntiCheat"},
            {"eaanticheat.gameservicelauncher", "EA AntiCheat"},
            {"gamemon", "nProtect GameGuard"},
            {"gamemon64", "nProtect GameGuard"},
            {"gamemon.des", "nProtect GameGuard"},
            {"gamemon64.des", "nProtect GameGuard"},
            {"blackcipher", "BlackCipher (넥슨)"},
            {"blackcipher64", "BlackCipher (넥슨)"},
            {"blackcipher.aes", "BlackCipher (넥슨)"},
            {"blackcipher64.aes", "BlackCipher (넥슨)"},
            {"sguard64", "ACE (Tencent)"},
            {"sguardsvc64", "ACE (Tencent)"},
            {"pnkbstra", "PunkBuster"},
            {"pnkbstrb", "PunkBuster"},
            {"x3.xem", "XIGNCODE3"},
            {"xxd-0.xem", "XIGNCODE3"},
        };

        readonly Dictionary<uint, string> pidNames = new Dictionary<uint, string>();
        readonly uint ownPid = (uint)Process.GetCurrentProcess().Id;
        DateTime lastScan = DateTime.MinValue;
        string acFound;

        IntPtr fsWindow;            // 전체 화면 판정 캐시
        bool fsResult;
        DateTime fsCheckedAt;

        public DateTime TestUntil = DateTime.MinValue;   // "보호 동작 시험" 버튼용

        // ── 윈도우가 게임으로 아는 프로그램 ──
        // 윈도우 게임 바(Game DVR)는 게임으로 판단한 프로그램을 HKCU\System\GameConfigStore\Children 에 기억함 (MatchedExeFullPath).
        // 레지스트리를 읽기만 함 (게임 프로세스를 열지 않음). 1분에 한 번 다시 읽어서 새로 설치한 게임도 따라감.
        // 공식 문서에 나온 키는 아님 (윈도우 게임 바가 내부적으로 쓰는 키) → 없거나 모양이 달라도 오류 없이 빈 목록으로 넘어감.
        //   이 컴퓨터에서 직접 확인: 게임 38개가 기억돼 있음. 이름만 같은 일반 프로그램이 걸리지 않게 아래 이름은 뺌.
        static readonly HashSet<string> TooGeneric = new HashSet<string>
        {
            "java", "javaw", "python", "pythonw", "node", "electron", "explorer", "cmd", "powershell", "pwsh", "conhost",
            "chrome", "msedge", "firefox", "brave", "whale", "opera", "steam", "steamwebhelper", "discord", "applicationframehost",
            "dllhost", "rundll32", "game", "launcher", "start", "setup", "unitycrashhandler64", "crashreportclient",
        };
        static HashSet<string> winGames = new HashSet<string>();
        static DateTime winGamesRead = DateTime.MinValue;

        /// <summary>윈도우가 게임으로 아는 실행 파일 이름 (소문자, .exe 제외). 1분마다 다시 읽음</summary>
        public static HashSet<string> WinGames()
        {
            if ((DateTime.Now - winGamesRead).TotalSeconds < 60) return winGames;
            winGamesRead = DateTime.Now;
            var set = new HashSet<string>();
            try
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore\Children"))
                {
                    if (key != null)
                        foreach (string sub in key.GetSubKeyNames())
                            using (var k = key.OpenSubKey(sub))
                            {
                                string path = k == null ? null : k.GetValue("MatchedExeFullPath") as string;
                                if (string.IsNullOrEmpty(path)) continue;
                                string n = Normalize(System.IO.Path.GetFileName(path));
                                if (n.Length > 0 && !TooGeneric.Contains(n)) set.Add(n);
                            }
                }
            }
            catch (Exception ex) { Paths.Write("wingames: " + ex.Message); }
            winGames = set;
            return set;
        }

        public static string Normalize(string name)
        {
            name = (name ?? "").Trim().ToLowerInvariant();
            if (name.EndsWith(".exe")) name = name.Substring(0, name.Length - 4);
            return name;
        }

        /// <param name="keepNames">직접 지정한 게임이 있을 때만 프로세스 이름표를 만듦 (없으면 안티치트 이름만 확인)</param>
        void Scan(bool keepNames = true)
        {
            lastScan = DateTime.Now;
            pidNames.Clear();
            acFound = null;

            IntPtr snap = Native.CreateToolhelp32Snapshot(0x2 /*TH32CS_SNAPPROCESS*/, 0);
            if (snap == IntPtr.Zero || snap == (IntPtr)(-1)) return;
            try
            {
                var pe = new Native.PROCESSENTRY32W();
                pe.dwSize = (uint)Marshal.SizeOf(typeof(Native.PROCESSENTRY32W));
                if (!Native.Process32FirstW(snap, ref pe)) return;
                do
                {
                    string n = Normalize(pe.szExeFile);
                    if (keepNames) pidNames[pe.th32ProcessID] = n;
                    string label;
                    if (acFound == null && AntiCheat.TryGetValue(n, out label)) acFound = label + " (" + n + ")";
                } while (Native.Process32NextW(snap, ref pe));
            }
            finally { Native.CloseHandle(snap); }
        }

        /// <returns>멈춰야 하는 이유. 문제 없으면 null</returns>
        public string Check(Settings s)
        {
            if (DateTime.Now < TestUntil) return "보호 동작 시험 중 (" + Math.Ceiling((TestUntil - DateTime.Now).TotalSeconds) + "초 뒤 자동으로 다시 켜짐)";

            // 프로세스 목록은 필요할 때만, 3초마다 읽음 (한 번에 약 3ms)
            bool needNames = s.Games.Count > 0 || s.WinGames;   // 앞에 있는 창의 프로그램 이름이 필요한지
            bool needScan = s.AcGuard || needNames;
            if (needScan && (DateTime.Now - lastScan).TotalSeconds >= 3) Scan(needNames);

            if (s.AcGuard && acFound != null) return "안티치트 감지: " + acFound;

            IntPtr fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero) return null;
            uint pid;
            Native.GetWindowThreadProcessId(fg, out pid);
            if (pid == ownPid) return null;

            string name = null;
            if (needScan)
            {
                if (!pidNames.TryGetValue(pid, out name) && needNames)
                {
                    Scan();   // 방금 실행된 게임이면 바로 다시 읽음
                    pidNames.TryGetValue(pid, out name);
                }
                if (name != null && s.Games.Contains(name)) return "지정한 프로그램 실행 중: " + name + ".exe";
                if (name != null && s.WinGames && WinGames().Contains(name)) return "게임 실행 중 (윈도우가 게임으로 앎): " + name + ".exe";
            }

            if (s.FullscreenGuard)
            {
                // 같은 창이면 1초에 한 번만 다시 계산
                if (fg != fsWindow || (DateTime.Now - fsCheckedAt).TotalMilliseconds >= 1000)
                {
                    fsWindow = fg;
                    fsCheckedAt = DateTime.Now;
                    fsResult = IsFullscreen(fg);
                }
                if (fsResult) return "전체 화면 프로그램" + (name != null ? ": " + name + ".exe" : "");
            }
            return null;
        }

        static bool IsFullscreen(IntPtr hwnd)
        {
            var cls = new StringBuilder(64);
            Native.GetClassName(hwnd, cls, cls.Capacity);
            string c = cls.ToString();
            if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd") return false;

            long style = Native.GetWindowLongPtr(hwnd, -16 /*GWL_STYLE*/).ToInt64();
            const long WS_CAPTION = 0x00C00000;
            if ((style & WS_CAPTION) == WS_CAPTION) return false;   // 제목 표시줄이 있는 일반 창

            Native.RECT r;
            if (!Native.GetWindowRect(hwnd, out r)) return false;
            var mi = new Native.MONITORINFO();
            mi.cbSize = Marshal.SizeOf(mi);
            if (!Native.GetMonitorInfo(Native.MonitorFromWindow(hwnd, 2), ref mi)) return false;
            return r.Left <= mi.rcMonitor.Left && r.Top <= mi.rcMonitor.Top &&
                   r.Right >= mi.rcMonitor.Right && r.Bottom >= mi.rcMonitor.Bottom;
        }
    }
}
