// 한/영 자동 전환 - 트레이 앱, 설정, 키보드 후킹, IME 제어
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("한영 자동 전환")]
[assembly: AssemblyProduct("한영 자동 전환")]
[assembly: AssemblyDescription("한/영 모드를 잘못 두고 친 단어를 자동으로 고쳐 주는 입력 보조 프로그램")]
[assembly: AssemblyVersion("2.4.0.0")]
[assembly: AssemblyFileVersion("2.4.0.0")]
[assembly: AssemblyInformationalVersion("2.4.0")]

namespace HanEngAuto
{
    static class AppInfo
    {
        public const string Name = "한영 자동 전환";
        public const string Version = "2.4.0";
        public const string Title = Name + " v" + Version;
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool created;
            using (var mutex = new Mutex(true, "HanEngAuto_SingleInstance", out created))
            {
                if (!created)
                {
                    // 이미 실행 중이면 기존 창을 띄워 달라고 알림
                    Native.PostMessage((IntPtr)0xFFFF, Native.ShowMeMessage, IntPtr.Zero, IntPtr.Zero);
                    return;
                }

                // 이전 실행이 비정상 종료돼 커서가 숨겨진 채라면 되살림
                CursorHider.Restore();
                // 메모리 정리(GC)가 길게 멈추지 않는 모드: 키보드·마우스 처리가 끊기지 않게 (마우스를 따라가는 표시가 버벅이지 않게)
                System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency;
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate (object s, ThreadExceptionEventArgs e) { Paths.Write("ui: " + e.Exception); };
                AppDomain.CurrentDomain.UnhandledException += delegate { CursorHider.Restore(); };

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                bool tray = Array.Exists(args, a => a.Equals("/tray", StringComparison.OrdinalIgnoreCase));
                try { Application.Run(new TrayApp(!tray)); }
                finally { CursorHider.Restore(); }
            }
        }
    }

    static class Paths
    {
        public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HanEngAuto");
        public static readonly string Ignore = Path.Combine(Dir, "ignore.txt");
        public static readonly string UndoCounts = Path.Combine(Dir, "undo_counts.txt");
        public static readonly string Force = Path.Combine(Dir, "force.txt");
        public static readonly string Settings = Path.Combine(Dir, "settings.ini");
        public static readonly string Log = Path.Combine(Dir, "log.txt");

        public static void Write(string msg)
        {
            try { File.AppendAllText(Log, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + msg + Environment.NewLine); }
            catch { }
        }
    }

    // ───────────────────────── 설정 ─────────────────────────
    sealed class Settings
    {
        public bool Enabled = true, AutoConvert = true, AcGuard = true, FullscreenGuard = true;
        public bool CapsAuto = false;       // Caps Lock 이 켜진 뒤 n초 동안 대문자 입력이 없으면 끄기
        public int CapsSec = 5;
        public bool CapsTimer = true;       // Caps Lock 자동 끄기 중: 정한 시간이 지나면 끄기
        public bool CapsHangul = true;      // Caps Lock 자동 끄기 중: 한글 상태에서 글자를 치면 바로 끄기
        public bool WinGames = true;        // 자동 일시 정지: 윈도우가 게임으로 아는 프로그램이 앞에 있으면 멈추기
        public bool PunctTrigger = true;    // . , ? ! ; : Tab 에서도 변환
        public bool TailIgnore = true;      // 끝에 붙은 숫자/기호는 빼고 판단
        public bool Notify = false;         // 변환 알림
        public HotKey UndoHotkey = HotKey.Backspace;   // 변환 직후 누르면 되돌리기
        public HotKey ConvertHotkey = HotKey.None;     // 판단 없이 지금 바로 변환
        public HotKey SelHotkey = HotKey.None;         // 선택한 글 통째로 변환
        public int Level = 1;               // 판단 민감도 0: 신중, 1: 보통, 2: 적극
        public bool Recheck = true;         // 앞 단어 다시 검사
        public bool Preview = true;         // 입력 중 미리보기
        public bool ModeBadge = false;      // 커서 옆 한/영 표시
        public int ImeGuard = 1;            // 한국어 입력기 지키기 0: 끄기, 1: 알려 주기, 2: 자동으로 되돌리기
        public int CaretMark = 0;           // 글자 입력 위치(캐럿) 아래 한/영 표시 0: 끄기, 1: 기본(가/A), 2: 간소화(색 점)
        public bool LearnUndo = false;      // 되돌린 단어 자동 예외 추가
        public int LearnCount = 3;          // 몇 번 되돌리면 영구 저장할지
        public bool HideIdle = false;       // 마우스를 멈추면 커서 숨기기
        public int HideIdleSec = 3;
        public bool HideTyping = false;     // 키보드 입력 시 커서 숨기기
        public bool KeepMode = false;       // 창/입력칸을 옮겨도 한/영 상태 유지
        public readonly HashSet<string> Games = new HashSet<string>();

        public void Load()
        {
            try
            {
                if (!File.Exists(Paths.Settings)) return;
                string[] lines = File.ReadAllLines(Paths.Settings, Encoding.UTF8);
                bool sawUndoHotkey = Array.Exists(lines, l => l.StartsWith("undohotkey="));
                foreach (string line in lines)
                {
                    int eq = line.IndexOf('=');
                    if (eq < 0) continue;
                    string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                    bool b = v == "1";
                    int n; int.TryParse(v, out n);
                    switch (k)
                    {
                        case "enabled": Enabled = b; break;
                        case "autoconvert": AutoConvert = b; break;
                        case "capsauto": CapsAuto = b; break;
                        case "capssec": CapsSec = Math.Max(1, Math.Min(120, n)); break;
                        case "capstimer": CapsTimer = b; break;
                        case "capshangul": CapsHangul = b; break;
                        case "wingames": WinGames = b; break;
                        case "acguard": AcGuard = b; break;
                        case "fullscreenguard": FullscreenGuard = b; break;
                        case "punct": PunctTrigger = b; break;
                        case "tail": TailIgnore = b; break;
                        case "notify": Notify = b; break;
                        case "undokey":   // v1.4 이하 설정 → 새 단축키 형식으로 옮김
                            if (!sawUndoHotkey) UndoHotkey = n == 2 ? new HotKey(0x08, true, false, false) : n == 0 ? HotKey.None : HotKey.Backspace;
                            break;
                        case "undohotkey": UndoHotkey = HotKey.Parse(v); sawUndoHotkey = true; break;
                        case "converthotkey": ConvertHotkey = HotKey.Parse(v); break;
                        case "selhotkey": SelHotkey = HotKey.Parse(v); break;
                        case "level": Level = Math.Max(0, Math.Min(2, n)); break;
                        case "recheck": Recheck = b; break;
                        case "preview": Preview = b; break;
                        case "modebadge": ModeBadge = b; break;
                        case "imeguard": ImeGuard = Math.Max(0, Math.Min(2, n)); break;
                        case "caretmark": CaretMark = Math.Max(0, Math.Min(2, n)); break;
                        case "learn": LearnUndo = b; break;
                        case "learncount": LearnCount = Math.Max(1, Math.Min(10, n)); break;
                        case "hideidle": HideIdle = b; break;
                        case "hideidlesec": HideIdleSec = Math.Max(1, Math.Min(60, n)); break;
                        case "hidetyping": HideTyping = b; break;
                        case "keepmode": KeepMode = b; break;
                        case "games":
                            Games.Clear();
                            foreach (string g in v.Split(';')) { string nm = Guard.Normalize(g); if (nm.Length > 0) Games.Add(nm); }
                            break;
                    }
                }
            }
            catch (Exception ex) { Paths.Write("settings: " + ex.Message); }
        }

        public void Save()
        {
            try
            {
                var sb = new StringBuilder();
                sb.Append("enabled=").Append(B(Enabled)).Append("\r\n");
                sb.Append("autoconvert=").Append(B(AutoConvert)).Append("\r\n");
                sb.Append("capsauto=").Append(B(CapsAuto)).Append("\r\n");
                sb.Append("capssec=").Append(CapsSec).Append("\r\n");
                sb.Append("capstimer=").Append(B(CapsTimer)).Append("\r\n");
                sb.Append("capshangul=").Append(B(CapsHangul)).Append("\r\n");
                sb.Append("wingames=").Append(B(WinGames)).Append("\r\n");
                sb.Append("acguard=").Append(B(AcGuard)).Append("\r\n");
                sb.Append("fullscreenguard=").Append(B(FullscreenGuard)).Append("\r\n");
                sb.Append("punct=").Append(B(PunctTrigger)).Append("\r\n");
                sb.Append("tail=").Append(B(TailIgnore)).Append("\r\n");
                sb.Append("notify=").Append(B(Notify)).Append("\r\n");
                sb.Append("undohotkey=").Append(UndoHotkey.Serialize()).Append("\r\n");
                sb.Append("converthotkey=").Append(ConvertHotkey.Serialize()).Append("\r\n");
                sb.Append("selhotkey=").Append(SelHotkey.Serialize()).Append("\r\n");
                sb.Append("level=").Append(Level).Append("\r\n");
                sb.Append("recheck=").Append(B(Recheck)).Append("\r\n");
                sb.Append("preview=").Append(B(Preview)).Append("\r\n");
                sb.Append("modebadge=").Append(B(ModeBadge)).Append("\r\n");
                sb.Append("imeguard=").Append(ImeGuard).Append("\r\n");
                sb.Append("caretmark=").Append(CaretMark).Append("\r\n");
                sb.Append("learn=").Append(B(LearnUndo)).Append("\r\n");
                sb.Append("learncount=").Append(LearnCount).Append("\r\n");
                sb.Append("hideidle=").Append(B(HideIdle)).Append("\r\n");
                sb.Append("hideidlesec=").Append(HideIdleSec).Append("\r\n");
                sb.Append("hidetyping=").Append(B(HideTyping)).Append("\r\n");
                sb.Append("keepmode=").Append(B(KeepMode)).Append("\r\n");
                sb.Append("games=").Append(string.Join(";", Games)).Append("\r\n");
                File.WriteAllText(Paths.Settings, sb.ToString(), Encoding.UTF8);
            }
            catch (Exception ex) { Paths.Write("settings save: " + ex.Message); }
        }

        static string B(bool b) { return b ? "1" : "0"; }
    }

    // ───────────────────────── 예외 단어 ─────────────────────────
    sealed class IgnoreStore
    {
        readonly HashSet<string> set;
        DateTime stamp = DateTime.MinValue;

        public IgnoreStore(HashSet<string> set) { this.set = set; }

        public bool ReloadIfChanged()
        {
            try
            {
                if (!File.Exists(Paths.Ignore)) { Save(); return true; }
                DateTime t = File.GetLastWriteTimeUtc(Paths.Ignore);
                if (t == stamp) return false;
                stamp = t;
                lock (set)
                {
                    set.Clear();
                    foreach (string line in File.ReadAllLines(Paths.Ignore, Encoding.UTF8))
                    {
                        string w = line.Trim();
                        if (w.Length > 0 && !w.StartsWith("#")) set.Add(Normalize(w));
                    }
                }
                return true;
            }
            catch (Exception ex) { Paths.Write("ignore: " + ex.Message); return false; }
        }

        /// <summary>한글로 적었으면 자판 키로 바꿔서 저장 (안녕 → dkssud)</summary>
        public static string Normalize(string w)
        {
            return Hangul.ToKeys((w ?? "").Trim()).ToLowerInvariant();
        }

        public List<string> List()
        {
            lock (set)
            {
                var l = new List<string>(set);
                l.Sort(StringComparer.Ordinal);
                return l;
            }
        }

        public void Add(string w)
        {
            w = Normalize(w);
            if (w.Length == 0) return;
            lock (set) set.Add(w);
            Save();
        }

        public void Remove(string w)
        {
            lock (set) set.Remove(w);
            Save();
        }

        void Save()
        {
            try
            {
                var sb = new StringBuilder();
                sb.Append("# 자동 변환하지 않을 단어 (한 줄에 하나). 한글로 적어도 됩니다. 예: rock, 안녕\r\n");
                foreach (string w in List()) sb.Append(w).Append("\r\n");
                File.WriteAllText(Paths.Ignore, sb.ToString(), Encoding.UTF8);
                stamp = File.GetLastWriteTimeUtc(Paths.Ignore);
            }
            catch (Exception ex) { Paths.Write("ignore save: " + ex.Message); }
        }
    }

    // ───────────────────────── 항상 바꿀 단어 ─────────────────────────
    /// <summary>
    /// 바뀐 뒤의 모습으로 저장. "해" → 영문 상태에서 go 를 치면 해로, "dot" → 한글 상태에서 앳을 치면 dot 으로.
    /// </summary>
    sealed class ForceStore
    {
        readonly Detector d;
        readonly List<string> items = new List<string>();
        DateTime stamp = DateTime.MinValue;

        public ForceStore(Detector d) { this.d = d; }

        public static bool IsHangulTarget(string w)
        {
            foreach (char c in w) if ((c >= 0xAC00 && c <= 0xD7A3) || (c >= 0x3131 && c <= 0x318E)) return true;
            return false;
        }

        public static string Keys(string w) { return Hangul.ToKeys(w).ToLowerInvariant(); }

        public bool ReloadIfChanged()
        {
            try
            {
                if (!File.Exists(Paths.Force)) { if (stamp == DateTime.MinValue) { stamp = DateTime.MaxValue; Apply(); } return false; }
                DateTime t = File.GetLastWriteTimeUtc(Paths.Force);
                if (t == stamp) return false;
                stamp = t;
                items.Clear();
                foreach (string line in File.ReadAllLines(Paths.Force, Encoding.UTF8))
                {
                    string w = line.Trim();
                    if (w.Length > 0 && !w.StartsWith("#") && Keys(w).Length > 0 && !items.Contains(w)) items.Add(w);
                }
                Apply();
                return true;
            }
            catch (Exception ex) { Paths.Write("force: " + ex.Message); return false; }
        }

        void Apply()
        {
            lock (d.Ignore)
            {
                d.ForceHangul.Clear();
                d.ForceEnglish.Clear();
                foreach (string w in items)
                {
                    if (IsHangulTarget(w)) d.ForceHangul.Add(Keys(w));
                    else d.ForceEnglish.Add(Keys(w));
                }
            }
        }

        public List<string> List() { var l = new List<string>(items); l.Sort(StringComparer.Ordinal); return l; }

        public void Add(string w)
        {
            w = (w ?? "").Trim();
            if (!IsHangulTarget(w)) w = w.ToLowerInvariant();
            if (Keys(w).Length == 0 || items.Contains(w)) return;
            items.Add(w);
            Save();
        }

        public void Remove(string w) { items.Remove(w); Save(); }

        public bool ContainsKeys(string keys)
        {
            foreach (string w in items) if (Keys(w) == keys) return true;
            return false;
        }

        public void RemoveKeys(string keys)
        {
            if (items.RemoveAll(w => Keys(w) == keys) > 0) Save();
        }

        void Save()
        {
            try
            {
                var sb = new StringBuilder("# 항상 바꿀 단어 (바뀐 뒤의 모습으로 한 줄에 하나). 예: 해  → 영문 상태 go 를 해로 / dot → 한글 상태 앳을 dot 으로\r\n");
                foreach (string w in List()) sb.Append(w).Append("\r\n");
                File.WriteAllText(Paths.Force, sb.ToString(), Encoding.UTF8);
                stamp = File.GetLastWriteTimeUtc(Paths.Force);
            }
            catch (Exception ex) { Paths.Write("force save: " + ex.Message); }
            Apply();
        }
    }

    /// <summary>단어별 되돌린 횟수 (자동 예외 추가용)</summary>
    sealed class UndoCounter
    {
        readonly Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        public UndoCounter()
        {
            try
            {
                if (!File.Exists(Paths.UndoCounts)) return;
                foreach (string line in File.ReadAllLines(Paths.UndoCounts, Encoding.UTF8))
                {
                    string[] p = line.Split('\t');
                    int n;
                    if (p.Length == 2 && int.TryParse(p[1], out n)) counts[p[0]] = n;
                }
            }
            catch { }
        }

        public int Increment(string key)
        {
            int n;
            counts.TryGetValue(key, out n);
            counts[key] = ++n;
            Save();
            return n;
        }

        public void Remove(string key) { if (counts.Remove(key)) Save(); }

        void Save()
        {
            try
            {
                var sb = new StringBuilder();
                foreach (var kv in counts) sb.Append(kv.Key).Append('\t').Append(kv.Value).Append("\r\n");
                File.WriteAllText(Paths.UndoCounts, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }
    }

    public enum AppState { Hangul, English, NotKorean, Paused, Guarded }

    // ───────────────────────── 아이콘 그리기 ─────────────────────────
    static class Art
    {
        public static readonly Color Blue = Color.FromArgb(37, 99, 235);
        public static readonly Color Slate = Color.FromArgb(51, 65, 85);
        public static readonly Color Amber = Color.FromArgb(217, 119, 6);
        public static readonly Color Red = Color.FromArgb(220, 38, 38);
        public static readonly Color Gray = Color.FromArgb(148, 163, 184);

        public static Color StateColor(AppState s)
        {
            switch (s)
            {
                case AppState.Hangul: return Blue;
                case AppState.English: return Slate;
                case AppState.Paused: return Red;
                case AppState.Guarded: return Amber;
                default: return Gray;
            }
        }

        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// <summary>글자 외곽선을 상자 가운데에 정확히 맞춰서 채움</summary>
        public static void FillGlyph(Graphics g, string text, string font, FontStyle style, RectangleF box, float heightRatio, Brush brush)
        {
            using (var ff = new FontFamily(font))
            using (var path = new GraphicsPath())
            {
                path.AddString(text, ff, (int)style, 100f, PointF.Empty, StringFormat.GenericTypographic);
                RectangleF bb = path.GetBounds();
                if (bb.Width <= 0 || bb.Height <= 0) return;
                float s = Math.Min(box.Height * heightRatio / bb.Height, box.Width * 0.8f / bb.Width);
                using (var m = new Matrix())
                {
                    m.Translate(box.X + box.Width / 2 - (bb.X + bb.Width / 2) * s, box.Y + box.Height / 2 - (bb.Y + bb.Height / 2) * s);
                    m.Scale(s, s);
                    path.Transform(m);
                }
                g.FillPath(brush, path);
            }
        }

        /// <summary>상태 아이콘 (트레이, 설정 창 상단에 사용)</summary>
        public static void StateIcon(Graphics g, RectangleF r, AppState state, bool onDark)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            Color c = StateColor(state);
            float rad = r.Width * 0.26f;

            if (onDark)
            {
                // 진한 배경 위: 흰 사각형 + 색 글자
                using (var path = RoundRect(r, rad)) g.FillPath(Brushes.White, path);
            }
            else
            {
                using (var path = RoundRect(r, rad))
                using (var b = new LinearGradientBrush(r, ControlPaint.Light(c, 0.35f), c, 90f))
                    g.FillPath(b, path);
                using (var path = RoundRect(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), rad))
                using (var pen = new Pen(Color.FromArgb(70, 0, 0, 0), Math.Max(1f, r.Width / 24f)))
                    g.DrawPath(pen, path);
            }

            using (var fg = new SolidBrush(onDark ? c : Color.White))
            {
                float w = r.Width, h = r.Height;
                switch (state)
                {
                    case AppState.Hangul:
                        FillGlyph(g, "가", "Malgun Gothic", FontStyle.Bold, r, 0.60f, fg); break;
                    case AppState.English:
                        FillGlyph(g, "A", "Segoe UI", FontStyle.Bold, r, 0.58f, fg); break;
                    case AppState.Paused:
                    {
                        float bw = w * 0.16f, bh = h * 0.50f, gap = w * 0.12f, y = r.Y + (h - bh) / 2;
                        using (var p1 = RoundRect(new RectangleF(r.X + w / 2 - gap / 2 - bw, y, bw, bh), bw * 0.3f)) g.FillPath(fg, p1);
                        using (var p2 = RoundRect(new RectangleF(r.X + w / 2 + gap / 2, y, bw, bh), bw * 0.3f)) g.FillPath(fg, p2);
                        break;
                    }
                    case AppState.Guarded:
                    {
                        float bw = w * 0.16f;
                        using (var p1 = RoundRect(new RectangleF(r.X + (w - bw) / 2, r.Y + h * 0.20f, bw, h * 0.38f), bw * 0.4f)) g.FillPath(fg, p1);
                        g.FillEllipse(fg, r.X + (w - bw * 1.1f) / 2, r.Y + h * 0.66f, bw * 1.1f, bw * 1.1f);
                        break;
                    }
                    default:
                        using (var p1 = RoundRect(new RectangleF(r.X + w * 0.28f, r.Y + h * 0.44f, w * 0.44f, h * 0.12f), h * 0.05f)) g.FillPath(fg, p1);
                        break;
                }
            }
        }
    }

    sealed class ConvRecord
    {
        public Decision D;
        public string Tail = "";      // 끝에 붙은 숫자/기호
        public string Trigger = "";   // 변환을 일으킨 키가 입력한 글자
        public bool Undoable;
        public bool Undone;
        public bool Manual;           // "지금 바로 변환" 단축키로 바뀜
        public string Before { get { return D.Original + Tail; } }
        public string After { get { return D.Converted + Tail; } }
    }

    // ───────────────────────── 트레이 앱 ─────────────────────────
    sealed class TrayApp : ApplicationContext
    {
        public readonly Settings S = new Settings();
        public readonly Detector Detector = new Detector(Words.English(), Words.Korean());
        public readonly IgnoreStore Ignore;
        public readonly ForceStore Force;
        public readonly Engine Engine;
        public readonly List<ConvRecord> Recent = new List<ConvRecord>();
        public string GuardReason;
        public int RecentVersion, IgnoreVersion;
        public readonly Guard guard = new Guard();
        public bool CursorFeatureRunning { get { return running && (S.HideIdle || S.HideTyping); } }
        readonly CursorHider cursor = new CursorHider();
        readonly NotifyIcon tray = new NotifyIcon();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly MessageWindow msgWindow;
        readonly Control invoker = new Control();
        Toast toast, previewTip;
        ModeBadge badge;
        CaretMark caretMark;
        volatile bool caretMoved;   // 지난 확인 이후 키를 치거나 클릭함 (캐럿을 접근성 정보로 다시 찾을 때)
        MainForm form;
        HelpForm help;
        ToolStripMenuItem miPause;
        IntPtr iconHandle = IntPtr.Zero;
        AppState iconState = (AppState)(-1);
        int tick;
        bool running, cursorPending, selBusy;

        // 화면에 뭔가 띄우는 일은 "나중에" 처리: 타이머 메시지는 키 입력보다 늦게 처리되므로
        // 이 프로그램이 보낸 키 입력(변환)이 먼저 끝난 뒤에 알림 창이 뜸 (연습장처럼 이 프로그램 창에서 칠 때 중요)
        readonly Queue<MethodInvoker> later = new Queue<MethodInvoker>();
        readonly System.Windows.Forms.Timer laterTimer = new System.Windows.Forms.Timer { Interval = 15 };
        readonly System.Windows.Forms.Timer keepTimer = new System.Windows.Forms.Timer { Interval = 80 };
        string pendingPreview;
        bool previewQueued;

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string AppName = "HanEngAuto";

        public TrayApp(bool showWindow)
        {
            Directory.CreateDirectory(Paths.Dir);
            FixStartupPath();
            invoker.CreateControl();
            IntPtr dummy = invoker.Handle;
            S.Load();
            Detector.Level = S.Level;
            Ignore = new IgnoreStore(Detector.Ignore);
            Ignore.ReloadIfChanged();
            Force = new ForceStore(Detector);
            Force.ReloadIfChanged();
            Engine = new Engine(S, Detector, Ignore, new UndoCounter());

            laterTimer.Tick += delegate
            {
                laterTimer.Stop();
                while (later.Count > 0)
                {
                    MethodInvoker a = later.Dequeue();
                    try { a(); } catch (Exception ex) { Paths.Write("later: " + ex); }
                }
            };

            // 후킹 콜백 안에서는 무거운 일을 하지 않도록 UI 작업은 나중으로 미룸
            Engine.Converted += delegate (ConvRecord r) { Later(delegate { OnConverted(r); }); };
            Engine.PreviewChanged += delegate (string p)
            {
                pendingPreview = p;
                if (previewQueued) return;
                previewQueued = true;
                Later(delegate { previewQueued = false; ShowPreview(pendingPreview); });
            };
            Engine.ModeShown += delegate (int mode, bool needCaret) { Later(delegate { ShowBadge(mode, needCaret); }); };
            Engine.ImeWarning += delegate
            {
                Later(delegate
                {
                    Toasts();
                    toast.Popup("한국어 입력기가 아니에요", "Win + Space 로 '한국어'를 고르면 자동 변환이 동작합니다", Art.Amber, 3500);
                });
            };
            Engine.SelectionRequested += delegate (bool toggleIfEmpty) { Later(delegate { ConvertSelection(toggleIfEmpty); }); };
            // 클릭하고 0.08초 뒤에 바로 한/영 맞추기 확인 (0.15초 주기 타이머를 기다리지 않음)
            keepTimer.Tick += delegate { keepTimer.Stop(); if (running) { try { Engine.Tick(); } catch (Exception ex) { Paths.Write("keep: " + ex); } } };
            Engine.Clicked += delegate { keepTimer.Stop(); keepTimer.Start(); };
            Engine.OwnPopupAt = OwnPopupAt;
            Engine.Clicked += delegate { caretMoved = true; };
            Engine.Typed += delegate
            {
                caretMoved = true;
                if (S.HideTyping && running && !cursor.IsHidden && !cursorPending)
                {
                    cursorPending = true;
                    invoker.BeginInvoke((MethodInvoker)delegate { cursorPending = false; cursor.Hide(); });
                }
            };
            Engine.MouseMoved += delegate (int x, int y)
            {
                if (cursor.IsHidden && !cursorPending)
                {
                    cursorPending = true;
                    invoker.BeginInvoke((MethodInvoker)delegate { cursorPending = false; cursor.Moved(); });
                }
            };

            var menu = new ContextMenuStrip();
            menu.Items.Add(new ToolStripMenuItem(AppInfo.Title) { Enabled = false });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("설정 열기", null, delegate { ShowWindow(); }) { Font = new Font(menu.Font, FontStyle.Bold) });
            menu.Items.Add(new ToolStripMenuItem("사용 설명서", null, delegate { ShowHelp((Point?)null); }));
            miPause = new ToolStripMenuItem("일시 정지", null, delegate { SetEnabled(!S.Enabled); });
            menu.Items.Add(miPause);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("종료", null, delegate { ExitThread(); }));
            menu.Opening += delegate { miPause.Checked = !S.Enabled; };

            tray.ContextMenuStrip = menu;
            tray.MouseClick += delegate (object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) ShowWindow(); };
            tray.Visible = true;

            msgWindow = new MessageWindow(delegate { ShowWindow(); });
            SystemEvents.SessionEnding += delegate { CursorHider.Restore(); };

            timer.Interval = 150;
            timer.Tick += delegate { OnTick(); };
            timer.Start();
            OnTick();

            if (showWindow) ShowWindow();

        }

        void Later(MethodInvoker a)
        {
            later.Enqueue(a);
            laterTimer.Start();
        }

        /// <summary>창을 닫은 뒤 쓰지 않는 메모리를 Windows 에 돌려줌</summary>
        static void TrimMemory()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        public void AddIgnore(string w)
        {
            Force.RemoveKeys(IgnoreStore.Normalize(w));
            Ignore.Add(w);
            IgnoreVersion++;
        }

        public void AddForce(string w)
        {
            Ignore.Remove(ForceStore.Keys(w));
            Force.Add(w);
            IgnoreVersion++;
        }

        public AppState State
        {
            get
            {
                if (!S.Enabled) return AppState.Paused;
                if (GuardReason != null) return AppState.Guarded;
                return Engine.CachedMode == 1 ? AppState.Hangul : Engine.CachedMode == 0 ? AppState.English : AppState.NotKorean;
            }
        }

        void OnTick()
        {
            try
            {
                Detector.Level = S.Level;
                GuardReason = guard.Check(S);
                running = S.Enabled && GuardReason == null;
                Engine.SetActive(running);
                if (running) Engine.Tick();
                else { HidePopups(); }
                if (running && S.CaretMark > 0)
                {
                    if (caretMark == null || caretMark.IsDisposed) caretMark = CaretMark.Create();
                    bool moved = caretMoved; caretMoved = false;
                    caretMark.Update(S.CaretMark, Engine.CachedMode, invoker, moved);
                }
                else if (caretMark != null && !caretMark.IsDisposed) caretMark.HideNow();
                cursor.Tick(S, running);
                WatchCursorShape(running && S.ModeBadge);
                PasswordWatch.Watch(running);
                UpdateBadgeHover();
                UpdateIcon();
                if (++tick % 20 == 0)
                {
                    bool a = Ignore.ReloadIfChanged(), b = Force.ReloadIfChanged();
                    if (a || b) IgnoreVersion++;
                }
                if (form != null && !form.IsDisposed && form.Visible) form.RefreshAll();
            }
            catch (Exception ex) { Paths.Write("tick: " + ex); }
        }

        void HidePopups()
        {
            if (previewTip != null && !previewTip.IsDisposed) previewTip.HideNow();
            if (badge != null && !badge.IsDisposed) badge.EndKeep();
        }

        // ── 입력 위치 (팝업을 바꿀 단어 바로 아래에 띄우기 위함) ──
        Rectangle? anchor;
        IntPtr anchorFocus;
        DateTime anchorTime;
        string shownPreview;

        /// <summary>입력 위치를 구해서 use 호출. fresh 가 아니면 같은 입력칸에서 최근에 구한 위치를 다시 씀 (단어 시작 위치 유지)</summary>
        void WithAnchor(bool fresh, Action<Rectangle?> use)
        {
            IntPtr focus = CaretFinder.FocusWindow();
            if (!fresh && anchorFocus == focus && (DateTime.Now - anchorTime).TotalSeconds < 8) { use(anchor); return; }
            CaretFinder.Find(invoker, delegate (Rectangle? r)
            {
                anchor = r; anchorFocus = focus; anchorTime = DateTime.Now;
                use(r);
            });
        }

        // ── 마우스 커서 모양이 바뀌는 순간 알림 받기 ──
        // Windows 는 커서 모양이 바뀔 때 접근성 알림(EVENT_OBJECT_NAMECHANGE, OBJID_CURSOR)을 보냄.
        // 0.15초 주기 확인만 쓰면 I 커서가 된 뒤 표시가 늦게 뜨거나, 화살표 기준 먼 자리에 있다가 늦게 달라붙었음.
        // 다른 프로그램에 아무것도 넣지 않는 방식(OUTOFCONTEXT)이고, 자동 일시 정지 중에는 다른 후킹처럼 해제됨.
        delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint evMin, uint evMax, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
        WinEventProc cursorProc;
        IntPtr cursorHook;

        void WatchCursorShape(bool on)
        {
            if (on == (cursorHook != IntPtr.Zero)) return;
            if (on)
            {
                if (cursorProc == null) cursorProc = OnCursorShape;
                cursorHook = SetWinEventHook(0x800C, 0x800C, IntPtr.Zero, cursorProc, 0, 0, 0 /*OUTOFCONTEXT*/);
            }
            else
            {
                UnhookWinEvent(cursorHook);
                cursorHook = IntPtr.Zero;
            }
        }

        void OnCursorShape(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            if (idObject != -9 /*OBJID_CURSOR*/ || !running) return;
            try
            {
                UpdateBadgeHover();                                            // I 커서가 되면 바로 띄우고, 벗어나면 바로 숨김
            }
            catch (Exception ex) { Paths.Write("cursor: " + ex); }
        }

        /// <summary>마우스 커서가 글자 입력 모양(I)이면 한/영 표시를 마우스 옆에 계속 보여줌</summary>
        void UpdateBadgeHover()
        {
            bool want = running && S.ModeBadge && Engine.CachedMode >= 0 && !cursor.IsHidden && Caret.MouseIsIBeam();
            if (want)
            {
                if (badge == null || badge.IsDisposed) badge = ModeBadge.Start();
                badge.Popup(Engine.CachedMode == 1 ? AppState.Hangul : AppState.English, true);
            }
            else if (badge != null && !badge.IsDisposed) badge.EndKeep();
        }

        void OnConverted(ConvRecord r)
        {
            if (r.Undone) IgnoreVersion++;
            else
            {
                Recent.Insert(0, r);
                if (Recent.Count > 50) Recent.RemoveAt(Recent.Count - 1);
            }
            RecentVersion++;
            ShowPreview(null);

            if (!S.Notify) return;
            string kind = r.Manual ? "직접 변환" : r.D.Kind == ConvertKind.ToHangul ? "영 → 한" : "한 → 영";
            string main = r.Undone ? r.After + "  →  " + r.Before : r.Before + "  →  " + r.After;
            string sub = r.Undone ? "되돌림" + (Engine.LastLearnText != null ? " · " + Engine.LastLearnText : "") : kind;
            Color accent = !r.Undone && r.D.Kind == ConvertKind.ToHangul ? Art.Blue : Art.Slate;
            // 미리보기를 띄울 때 구한 위치(단어 시작) 바로 아래에 띄움
            WithAnchor(false, delegate (Rectangle? at)
            {
                Toasts();
                // X: 방금 바뀐 것을 되돌림 (되돌림 알림의 X 는 닫기만)
                Action close = r.Undone ? (Action)null : delegate
                {
                    if (!running || !Engine.UndoRecord(r))
                    {
                        Toasts();
                        toast.Popup("되돌릴 수 없어요", "그 뒤로 글자를 더 쳤거나 다른 곳을 눌렀어요", Art.Amber, 2200, at);
                    }
                };
                toast.Popup(main, sub, accent, 1600, at, close);
            });
        }

        /// <summary>알림·미리보기 창을 (없으면) 만들고, 서로 겹치지 않게 짝지음</summary>
        void Toasts()
        {
            if (toast == null || toast.IsDisposed) toast = new Toast { Text = "변환 알림" };       // 제목은 화면에 안 보임 (자동 시험이 창을 찾는 데 씀)
            if (previewTip == null || previewTip.IsDisposed) previewTip = new Toast { Text = "미리보기" };
            toast.Avoid = previewTip;
            previewTip.Avoid = toast;
        }

        /// <summary>엔진의 마우스 후킹용: 이 화면 좌표(실제 픽셀)가 떠 있는 알림·미리보기 위인지</summary>
        bool OwnPopupAt(int x, int y)
        {
            var pt = new Point(x, y);
            return (toast != null && !toast.IsDisposed && toast.IsShowing && toast.Placed.Contains(pt))
                || (previewTip != null && !previewTip.IsDisposed && previewTip.IsShowing && previewTip.Placed.Contains(pt));
        }

        void ShowPreview(string p)
        {
            if (p == null || !S.Preview || !running)
            {
                shownPreview = null;
                if (previewTip != null && !previewTip.IsDisposed) previewTip.HideNow();
                return;
            }
            bool first = shownPreview == null;   // 새 단어의 첫 미리보기면 입력 위치를 새로 구함
            shownPreview = p;
            WithAnchor(first, delegate (Rectangle? at)
            {
                if (shownPreview == null) return;   // 위치를 찾는 사이에 단어가 끝났음
                Toasts();
                previewTip.Popup("→ " + shownPreview, "Space 또는 여기를 누르면 바뀝니다 · X 는 안 바꿈", Color.FromArgb(99, 102, 241), 0, at,
                    delegate { if (running) Engine.SkipWord(); },      // X: 이 단어는 안 바꿈
                    delegate { if (running) Engine.ConvertNow(); });   // 본문: 지금 바로 바꿈
            });
        }

        void ShowBadge(int mode, bool needCaret)
        {
            if (!S.ModeBadge || !running) return;
            Rectangle caret;
            if (needCaret && !Caret.TryGet(out caret) && !Caret.MouseIsIBeam()) return;   // 입력칸이 아닌 곳을 클릭한 경우는 표시 안 함
            if (badge == null || badge.IsDisposed) badge = ModeBadge.Start();
            badge.Popup(mode == 1 ? AppState.Hangul : AppState.English, false);
        }

        // ── 선택한 글 통째로 변환 (클립보드 이용, 끝나면 원래 클립보드로 되돌림) ──
        void ConvertSelection(bool toggleIfEmpty = false)
        {
            if (selBusy || !running) return;
            selBusy = true;
            try
            {
                bool savedOk;
                DataObject saved = SaveClipboard(out savedOk);
                uint seq0 = Native.GetClipboardSequenceNumber();

                var copy = new Input();
                List<int> held = Engine.ReleaseModifiers(copy);
                copy.Down(0xA2); copy.Key(0x43); copy.Up(0xA2);   // Ctrl+C
                Engine.RestoreModifiers(copy, held);
                copy.Send();

                string text = null;
                var sw = Stopwatch.StartNew();
                // 한/영 키로 부른 경우: 선택한 글이 없으면 빨리 한/영 전환으로 넘어가야 해서 짧게 기다림 (복사는 보통 0.1초 안에 끝남)
                while (sw.ElapsedMilliseconds < (toggleIfEmpty ? 250 : 800))
                {
                    Application.DoEvents();   // 이 프로그램 창(연습장)에서 복사하는 경우도 처리되도록
                    Thread.Sleep(15);
                    if (Native.GetClipboardSequenceNumber() != seq0)
                    {
                        Thread.Sleep(30);
                        try { if (Clipboard.ContainsText()) text = Clipboard.GetText(); } catch { }
                        break;
                    }
                }

                if (Engine.TestMode) Paths.Write("sel toggleIfEmpty=" + toggleIfEmpty + " text=" + (text == null ? "null" : "'" + text + "'") + " seqChanged=" + (Native.GetClipboardSequenceNumber() != seq0));
                if (string.IsNullOrEmpty(text))
                {
                    if (savedOk) RestoreClipboard(saved);
                    if (toggleIfEmpty)
                    {
                        // 한/영 키로 불렀는데 선택한 글이 없음 → 원래 한/영 키처럼 전환만
                        Engine.UserToggledMode();   // 직접 한/영을 누른 것과 같게 처리
                        var toggle = new Input();
                        toggle.Key(0x15);
                        toggle.Send();
                        return;
                    }
                    Toasts();
                    toast.Popup("선택한 글이 없어요", "글을 드래그로 선택한 뒤 단축키를 누르세요", Art.Amber, 2200);
                    return;
                }

                bool toHangul;
                string converted = Hangul.ConvertText(text, out toHangul);
                if (converted == text) { if (savedOk) RestoreClipboard(saved); return; }

                try { Clipboard.SetDataObject(new DataObject(DataFormats.UnicodeText, converted), true, 5, 40); }
                catch (Exception ex) { Paths.Write("clipboard: " + ex.Message); if (savedOk) RestoreClipboard(saved); return; }

                var paste = new Input();
                List<int> held2 = Engine.ReleaseModifiers(paste);
                paste.Down(0xA2); paste.Key(0x56); paste.Up(0xA2);   // Ctrl+V
                int mode = Ime.GetMode(), target = toHangul ? 1 : 0;
                if (mode >= 0 && mode != target) paste.Key(0x15);    // 바꾼 언어로 한/영 전환
                Engine.RestoreModifiers(paste, held2);
                paste.Send();

                if (savedOk)
                {
                    // 붙여넣기가 끝날 시간을 준 뒤 원래 클립보드로 되돌림
                    var t = new System.Windows.Forms.Timer { Interval = 600 };
                    t.Tick += delegate { t.Stop(); t.Dispose(); RestoreClipboard(saved); };
                    t.Start();
                }

                if (S.Notify)
                {
                    string main = Shorten(text) + "  →  " + Shorten(converted);
                    string sub = "선택한 글 변환 · " + (toHangul ? "영 → 한" : "한 → 영");
                    Color accent = toHangul ? Art.Blue : Art.Slate;
                    WithAnchor(true, delegate (Rectangle? at)
                    {
                        Toasts();
                        toast.Popup(main, sub, accent, 1800, at);
                    });
                }
            }
            catch (Exception ex) { Paths.Write("selection: " + ex); }
            finally { selBusy = false; }
        }

        static string Shorten(string s)
        {
            s = s.Replace("\r", " ").Replace("\n", " ");
            return s.Length > 24 ? s.Substring(0, 24) + "…" : s;
        }

        static DataObject SaveClipboard(out bool ok)
        {
            ok = false;
            try
            {
                IDataObject d = Clipboard.GetDataObject();
                var copy = new DataObject();
                if (d != null)
                {
                    foreach (string f in d.GetFormats(false))
                    {
                        try { object o = d.GetData(f, false); if (o != null) copy.SetData(f, false, o); }
                        catch { }
                    }
                }
                ok = true;
                return copy;
            }
            catch { return null; }
        }

        static void RestoreClipboard(DataObject d)
        {
            try
            {
                if (d == null || d.GetFormats().Length == 0) Clipboard.Clear();
                else Clipboard.SetDataObject(d, true, 5, 40);
            }
            catch (Exception ex) { Paths.Write("clipboard restore: " + ex.Message); }
        }

        // ── 설정 백업 / 가져오기 ──
        static readonly string[][] BackupFiles =
        {
            new[] { "settings", Paths.Settings }, new[] { "ignore", Paths.Ignore },
            new[] { "force", Paths.Force }, new[] { "undo_counts", Paths.UndoCounts }
        };

        public void ExportSettings(IWin32Window owner)
        {
            S.Save();
            using (var dlg = new SaveFileDialog { Filter = "설정 백업 파일 (*.txt)|*.txt", FileName = "한영자동전환_설정_" + DateTime.Now.ToString("yyyyMMdd") + ".txt" })
            {
                if (dlg.ShowDialog(owner) != DialogResult.OK) return;
                var sb = new StringBuilder();
                sb.Append("# ").Append(AppInfo.Title).Append(" 설정 백업 ").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm")).Append("\r\n");
                foreach (string[] f in BackupFiles)
                {
                    sb.Append('[').Append(f[0]).Append("]\r\n");
                    if (File.Exists(f[1]))
                        foreach (string line in File.ReadAllLines(f[1], Encoding.UTF8))
                            if (!line.StartsWith("[")) sb.Append(line).Append("\r\n");
                }
                File.WriteAllText(dlg.FileName, sb.ToString(), Encoding.UTF8);
                MessageBox.Show(owner, "설정, 단어 목록, 단축키를 저장했습니다.\n" + dlg.FileName, "설정 백업", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        public void ImportSettings(IWin32Window owner)
        {
            using (var dlg = new OpenFileDialog { Filter = "설정 백업 파일 (*.txt)|*.txt|모든 파일 (*.*)|*.*" })
            {
                if (dlg.ShowDialog(owner) != DialogResult.OK) return;
                var sections = new Dictionary<string, StringBuilder>();
                StringBuilder cur = null;
                foreach (string line in File.ReadAllLines(dlg.FileName, Encoding.UTF8))
                {
                    if (line.StartsWith("[") && line.EndsWith("]")) { cur = new StringBuilder(); sections[line.Substring(1, line.Length - 2)] = cur; continue; }
                    if (cur != null) cur.Append(line).Append("\r\n");
                }
                if (!sections.ContainsKey("settings"))
                {
                    MessageBox.Show(owner, "이 프로그램의 설정 백업 파일이 아닙니다.", "설정 가져오기", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (MessageBox.Show(owner, "지금 설정과 단어 목록을 백업 파일 내용으로 바꿉니다. 계속할까요?", "설정 가져오기",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                foreach (string[] f in BackupFiles)
                {
                    StringBuilder content;
                    if (sections.TryGetValue(f[0], out content)) File.WriteAllText(f[1], content.ToString(), Encoding.UTF8);
                }
                S.Load();
                Detector.Level = S.Level;
                Ignore.ReloadIfChanged();
                Force.ReloadIfChanged();
                IgnoreVersion++;
                OnTick();
                if (form != null && !form.IsDisposed) form.Close();
                ShowWindow();
                MessageBox.Show(form, "설정을 가져왔습니다.", "설정 가져오기", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        public void ShowWindow() { ShowWindow(0, null); }

        /// <summary>설정 창 열기. 모니터별 배율 창으로 만들어서, 배율이 다른 모니터에서도 선명하게 보임</summary>
        /// <param name="topLeft">창 왼쪽 위를 둘 자리 (null 이면 center 모니터 가운데)</param>
        public void ShowWindow(int page, Point? center, Point? topLeft = null)
        {
            if (form == null || form.IsDisposed)
            {
                using (Dpi.PerMonitor())
                {
                    MainForm f = new MainForm(this, page, center, topLeft);
                    f.FormClosed += delegate { if (form == f) form = null; invoker.BeginInvoke((MethodInvoker)TrimMemory); };   // 닫으면 창을 완전히 해제
                    form = f;
                    form.Show();
                }
            }
            else form.Show();
            if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
            form.Activate();
        }

        /// <summary>창을 배율이 다른 모니터로 옮겼을 때: 그 모니터 배율로 다시 만듦</summary>
        public void ReopenWindow(int page, Point center, Point topLeft)
        {
            MainForm old = form;
            form = null;
            ShowWindow(page, center, topLeft);
            if (old != null && !old.IsDisposed) old.Close();
        }

        public void ShowHelp(Form owner) { ShowHelp((Point?)null); }

        public void ShowHelp(Point? center, Point? topLeft = null)
        {
            if (help == null || help.IsDisposed)
            {
                using (Dpi.PerMonitor())
                {
                    HelpForm h = new HelpForm(this, center, topLeft);
                    h.FormClosed += delegate { if (help == h) help = null; };
                    help = h;
                    help.Show();
                }
            }
            else help.Show();
            if (help.WindowState == FormWindowState.Minimized) help.WindowState = FormWindowState.Normal;
            help.Activate();
        }

        public void ReopenHelp(Point center, Point topLeft)
        {
            HelpForm old = help;
            help = null;
            ShowHelp(center, topLeft);
            if (old != null && !old.IsDisposed) old.Close();
        }

        public void SetEnabled(bool on)
        {
            S.Enabled = on;
            S.Save();
            OnTick();
        }

        void UpdateIcon()
        {
            AppState st = State;
            if (st == iconState) return;
            iconState = st;

            Size sz = SystemInformation.SmallIconSize;
            using (var bmp = new Bitmap(sz.Width, sz.Height))
            {
                using (var g = Graphics.FromImage(bmp))
                    Art.StateIcon(g, new RectangleF(0, 0, sz.Width, sz.Height), st, false);
                IntPtr h = bmp.GetHicon();
                Icon old = tray.Icon;
                tray.Icon = Icon.FromHandle(h);
                if (old != null) old.Dispose();
                if (iconHandle != IntPtr.Zero) Native.DestroyIcon(iconHandle);
                iconHandle = h;
            }
            string tip;
            switch (st)
            {
                case AppState.Hangul: tip = "한글"; break;
                case AppState.English: tip = "영문"; break;
                case AppState.Paused: tip = "일시 정지됨"; break;
                case AppState.Guarded: tip = "자동 일시 정지됨"; break;
                default: tip = Ime.AdminWindow ? "관리자 권한 창이라 동작 못 함" : "한국어 입력기 아님"; break;
            }
            tray.Text = AppInfo.Title + " - " + tip;
        }

        /// <summary>"Windows 시작 시 실행" 이 켜져 있으면: exe 를 옮겼거나 이름을 바꿨을 때(새 버전) 경로만 고침</summary>
        static void FixStartupPath()
        {
            try
            {
                string v;
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    v = k == null ? null : k.GetValue(AppName) as string;
                if (v == null) return;   // 꺼져 있음
                if (v.IndexOf(Application.ExecutablePath, StringComparison.OrdinalIgnoreCase) < 0)   // 경로만 고침 (Windows 에서 꺼 둔 상태는 그대로)
                    using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                        k.SetValue(AppName, "\"" + Application.ExecutablePath + "\" /tray");
            }
            catch (Exception ex) { Paths.Write("startup path: " + ex.Message); }
        }

        /// <summary>
        /// 작업 관리자 → 시작 앱 / 설정 → 앱 → 시작프로그램 에서 끈 상태가 저장되는 곳.
        /// 값의 첫 바이트가 홀수(01, 03)면 꺼짐, 짝수(02, 06)면 켜짐. Run 항목이 있어도 꺼져 있으면 Windows 가 실행하지 않음.
        /// </summary>
        const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

        static bool DisabledByWindows()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(ApprovedKey))
            {
                byte[] b = k == null ? null : k.GetValue(AppName) as byte[];
                return b != null && b.Length > 0 && (b[0] & 1) != 0;
            }
        }

        /// <summary>로그인할 때 실제로 실행되는지 (Run 항목이 있고 Windows 시작 앱 목록에서도 켜져 있음)</summary>
        public static bool IsStartup()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                if (k == null || k.GetValue(AppName) == null) return false;
            return !DisabledByWindows();
        }

        /// <summary>
        /// 시작 프로그램 등록: 레지스트리 Run 항목 하나만 씀 (일반 트레이 프로그램과 같은 방식).
        /// 사용자가 설정 창에서 켜면 Windows 시작 앱 목록의 '사용 안 함'도 '사용'으로 되돌림 (사용자가 직접 켠 것이므로).
        /// v1.9.8 까지는 예약 작업도 숨은 schtasks.exe 로 만들었는데, 키보드 후킹과 합쳐져서
        /// Windows Defender 가 악성 행동(Behavior:Win32/Execution.A!ml)으로 보고 exe 를 삭제했음 → 쓰지 않음.
        /// </summary>
        public static void SetStartup(bool on)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) k.SetValue(AppName, "\"" + Application.ExecutablePath + "\" /tray");
                else k.DeleteValue(AppName, false);
            }
            using (var k = Registry.CurrentUser.CreateSubKey(ApprovedKey))
            {
                if (on) { if (DisabledByWindows()) k.SetValue(AppName, new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary); }
                else k.DeleteValue(AppName, false);
            }
        }

        protected override void ExitThreadCore()
        {
            timer.Stop();
            laterTimer.Stop();
            Engine.SetActive(false);
            CursorHider.Restore();
            tray.Visible = false;
            tray.Dispose();
            msgWindow.DestroyHandle();
            if (toast != null && !toast.IsDisposed) toast.Dispose();
            if (previewTip != null && !previewTip.IsDisposed) previewTip.Dispose();
            if (badge != null && !badge.IsDisposed) badge.Shutdown();
            if (caretMark != null && !caretMark.IsDisposed) caretMark.Dispose();
            if (help != null && !help.IsDisposed) help.Close();
            if (form != null && !form.IsDisposed) form.Close();
            if (iconHandle != IntPtr.Zero) Native.DestroyIcon(iconHandle);
            base.ExitThreadCore();
        }
    }

    /// <summary>두 번째 실행 시 "창 띄워줘" 메시지를 받는 보이지 않는 창</summary>
    sealed class MessageWindow : NativeWindow
    {
        readonly MethodInvoker onShow;
        public MessageWindow(MethodInvoker onShow)
        {
            this.onShow = onShow;
            CreateHandle(new CreateParams { Caption = "HanEngAuto_Msg" });
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.ShowMeMessage) onShow();
            base.WndProc(ref m);
        }
    }

    /// <summary>지금 입력 중인 프로그램의 글자 커서(캐럿) 위치</summary>
    static class Caret
    {
        public static bool TryGet(out Rectangle screen)
        {
            screen = Rectangle.Empty;
            IntPtr fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;
            uint pid;
            uint tid = Native.GetWindowThreadProcessId(fg, out pid);
            var gti = new Native.GUITHREADINFO();
            gti.cbSize = Marshal.SizeOf(gti);
            if (!Native.GetGUIThreadInfo(tid, ref gti) || gti.hwndCaret == IntPtr.Zero) return false;
            var tl = new Native.POINT { X = gti.rcCaret.Left, Y = gti.rcCaret.Top };
            var br = new Native.POINT { X = gti.rcCaret.Right, Y = gti.rcCaret.Bottom };
            Native.ClientToScreen(gti.hwndCaret, ref tl);
            Native.ClientToScreen(gti.hwndCaret, ref br);
            screen = Rectangle.FromLTRB(tl.X, tl.Y, Math.Max(br.X, tl.X + 1), Math.Max(br.Y, tl.Y + 1));
            return true;
        }

        /// <summary>팝업 위치: 캐럿 아래(위가 넓으면 위), 모르면 화면 오른쪽 아래</summary>
        /// <summary>
        /// 팝업 위치: 입력 중인 글자 바로 아래(아래가 모자라면 위). 입력 위치를 모르면 마우스 커서 옆.
        /// </summary>
        /// <summary>팝업을 붙일 기준: 입력 위치(주어진 것 → 기본 캐럿), 모르면 마우스 커서 (아래쪽에 약간 여유)</summary>
        public static Rectangle Anchor(Rectangle? at)
        {
            Rectangle c;
            if (at.HasValue) return at.Value;
            if (TryGet(out c)) return c;
            Point m = Cursor.Position;
            return new Rectangle(m.X + 12, m.Y, 1, 22);
        }

        /// <summary>
        /// 팝업 위치: 기준(입력 중인 글자) 바로 아래, 아래가 모자라면 위. 그 모니터 안에서만.
        /// 반드시 Dpi.PerMonitor() 안에서 부를 것 (보조 모니터 좌표가 어긋나지 않게)
        /// </summary>
        public static Point Place(Size sz, float k, Rectangle c)
        {
            int gap = (int)(6 * k);
            var p = new Point(c.Left - (int)(10 * k), c.Bottom + gap);
            Rectangle wa = Screen.FromPoint(new Point(c.Left, c.Top)).WorkingArea;
            if (p.Y + sz.Height > wa.Bottom) p.Y = c.Top - sz.Height - gap;
            p.X = Math.Max(wa.Left, Math.Min(p.X, wa.Right - sz.Width));
            p.Y = Math.Max(wa.Top, Math.Min(p.Y, wa.Bottom - sz.Height));
            return p;
        }

        [DllImport("user32.dll")] static extern IntPtr LoadCursor(IntPtr inst, int id);
        [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CURSORINFO ci);
        [StructLayout(LayoutKind.Sequential)] struct CURSORINFO { public int cbSize, flags; public IntPtr hCursor; public Native.POINT pt; } static readonly int CiSize = Marshal.SizeOf(typeof(CURSORINFO));
        static readonly IntPtr IBeam = LoadCursor(IntPtr.Zero, 32513);

        /// <summary>마우스 커서가 글자 입력 모양(I)인지</summary>
        public static bool MouseIsIBeam()
        {
            var ci = new CURSORINFO { cbSize = CiSize };
            return GetCursorInfo(ref ci) && (ci.flags & 1) != 0 && ci.hCursor == IBeam;
        }
    }

    /// <summary>
    /// 모니터마다 배율(DPI)이 다를 때를 위한 도우미.
    /// 이 프로그램은 "시스템 배율" 기준으로 동작해서, 배율이 다른 보조 모니터의 좌표는 Windows 가 환산해 버림 →
    /// 팝업 위치 계산은 잠깐 "모니터별 배율" 모드로 바꿔서 실제 픽셀 좌표로 함.
    /// </summary>
    static class Dpi
    {
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Native.POINT pt, uint flags);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr mon, int type, out uint x, out uint y);
        static bool supported = true;

        sealed class Scope : IDisposable
        {
            readonly IntPtr old;
            public Scope(IntPtr old) { this.old = old; }
            public void Dispose() { if (old != IntPtr.Zero) try { SetThreadDpiAwarenessContext(old); } catch { } }
        }

        /// <summary>using (Dpi.PerMonitor()) { ... } 안에서는 모든 좌표가 실제 픽셀 기준</summary>
        public static IDisposable PerMonitor()
        {
            IntPtr old = IntPtr.Zero;
            if (supported)
            {
                try { old = SetThreadDpiAwarenessContext((IntPtr)(-4) /*PER_MONITOR_AWARE_V2*/); }
                catch { supported = false; }   // Windows 10 1607 이전
            }
            return new Scope(old);
        }

        /// <summary>그 점이 있는 모니터의 배율 (1.0 = 100%)</summary>
        public static float ScaleAt(Point p)
        {
            try
            {
                IntPtr mon = MonitorFromPoint(new Native.POINT { X = p.X, Y = p.Y }, 2 /*NEAREST*/);
                uint x, y;
                if (GetDpiForMonitor(mon, 0 /*EFFECTIVE*/, out x, out y) == 0 && x > 0) return x / 96f;
            }
            catch { }
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96f;
        }

        /// <summary>
        /// 새로 띄우는 창의 자리. topLeft 가 없으면 작업 영역 가운데.
        /// 있으면 그 자리 그대로 (배율이 다른 모니터로 옮겨 다시 만든 창 — 사용자가 놓은 곳에 둠).
        /// 화면 밖으로 완전히 나가 버리지만 않게 제목 표시줄이 보일 만큼만 맞춤 (작업 영역 안으로 억지로 밀어 넣으면 그것도 '순간이동'처럼 보임)
        /// </summary>
        public static Point Place(Rectangle wa, Size size, Point? topLeft)
        {
            if (topLeft == null) return new Point(wa.Left + Math.Max(0, (wa.Width - size.Width) / 2), wa.Top + Math.Max(0, (wa.Height - size.Height) / 2));
            Rectangle vs = SystemInformation.VirtualScreen;
            int keep = Math.Min(120, size.Width);
            int x = Math.Max(vs.Left - size.Width + keep, Math.Min(topLeft.Value.X, vs.Right - keep));
            int y = Math.Max(vs.Top, Math.Min(topLeft.Value.Y, vs.Bottom - 60));
            return new Point(x, y);
        }
    }

    // ───────────────────────── 알림 / 미리보기 팝업 ─────────────────────────
    /// <summary>
    /// 절대 포커스를 가져가지 않는 팝업.
    /// WinForms 의 Show()/TopMost 는 이 프로그램이 앞에 있을 때(연습장 등) 팝업을 활성화해 버려서,
    /// 변환용 키 입력이 팝업으로 가 버리는 문제가 있었음 → Windows 함수로 "활성화 없이" 직접 띄움
    /// </summary>
    class PopupForm : Form
    {
        bool shown;
        public bool IsShowing { get { return shown; } }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000000 /*NOACTIVATE*/ | 0x80 /*TOOLWINDOW*/ | 0x8 /*TOPMOST*/;
                if (ClickThrough) cp.ExStyle |= 0x20 /*TRANSPARENT: 클릭이 아래 창으로 통과*/;
                return cp;
            }
        }

        /// <summary>true 면 마우스 클릭이 팝업을 통과해 아래 창으로 감 (한/영 표시). 알림·미리보기는 X 버튼을 눌러야 해서 false</summary>
        protected virtual bool ClickThrough { get { return true; } }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x21 /*WM_MOUSEACTIVATE*/) { m.Result = (IntPtr)3 /*MA_NOACTIVATE: 눌러도 입력 중인 창의 포커스를 안 뺏음*/; return; }
            base.WndProc(ref m);
        }

        protected void ShowNoActivate() { ShowNoActivate(Location); }

        /// <summary>at 위치에 띄움. 창을 직접 옮기는 경우(한/영 표시) WinForms 가 기억한 Location 은 옛 값일 수 있어서 위치를 직접 받음</summary>
        protected void ShowNoActivate(Point at)
        {
            IntPtr h = Handle;   // 창 핸들만 만들고 보이지는 않음
            Native.SetWindowPos(h, (IntPtr)(-1), at.X, at.Y, Width, Height, 0x10 /*NOACTIVATE*/ | 0x40 /*SHOWWINDOW*/);
            Native.ShowWindow(h, 4 /*SW_SHOWNOACTIVATE*/);
            shown = true;
        }

        public void HideNow()
        {
            if (!shown || !IsHandleCreated) return;
            Native.ShowWindow(Handle, 0 /*SW_HIDE*/);
            shown = false;
        }
    }

    /// <summary>
    /// 변환 알림 / 입력 중 미리보기. 오른쪽 위 X 버튼(onClose), 본문 클릭(onBody) 을 받음.
    /// 클릭해도 입력 중인 창의 포커스는 그대로 (WS_EX_NOACTIVATE + MA_NOACTIVATE).
    /// Avoid: 같이 떠 있을 수 있는 다른 팝업 — 겹치면 그 아래(모자라면 위)로 비켜서 띄움.
    /// </summary>
    sealed class Toast : PopupForm
    {
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        Font fMain, fSub;
        string main = "", sub = "";
        Color accent;
        Size regionSize;
        float k = 0f;   // 지금 띄운 모니터의 배율 (모니터마다 다를 수 있음)
        Action onClose, onBody;
        int hideMs;     // 0 이면 계속 보임
        bool hoverX, hovering;

        /// <summary>겹치지 않게 비켜 줄 다른 팝업</summary>
        public Toast Avoid;
        /// <summary>마지막으로 띄운 자리 (실제 픽셀 좌표)</summary>
        public Rectangle Placed { get; private set; }

        protected override bool ClickThrough { get { return false; } }

        public Toast()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(17, 24, 39);
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
            timer.Tick += delegate { timer.Stop(); HideNow(); };
        }

        /// <summary>모니터 배율에 맞춰 글꼴을 픽셀 단위로 다시 만듦</summary>
        void UseScale(float scale)
        {
            if (Math.Abs(scale - k) < 0.01f && fMain != null) return;
            k = scale;
            if (fMain != null) { fMain.Dispose(); fSub.Dispose(); }
            fMain = new Font("Malgun Gothic", 14f * k, FontStyle.Bold, GraphicsUnit.Pixel);   // 10.5pt
            fSub = new Font("Malgun Gothic", 11f * k, GraphicsUnit.Pixel);                     // 8.25pt
            regionSize = Size.Empty;
        }

        int XSize { get { return (int)(20 * k); } }
        Rectangle XRect { get { int s = XSize, m = (int)(4 * k); return new Rectangle(Width - s - m, m, s, s); } }

        /// <param name="ms">보여줄 시간. 0 이면 HideNow() 할 때까지 계속</param>
        /// <param name="at">입력 위치 (null 이면 기본 캐럿 → 마우스 옆)</param>
        /// <param name="close">X 를 눌렀을 때 할 일 (null 이면 닫기만)</param>
        /// <param name="body">본문을 눌렀을 때 할 일 (null 이면 아무것도 안 함)</param>
        public void Popup(string mainText, string subText, Color accentColor, int ms, Rectangle? at = null, Action close = null, Action body = null)
        {
            using (Dpi.PerMonitor())   // 보조 모니터에서도 좌표가 어긋나지 않게 실제 픽셀 좌표로 계산
            {
                main = mainText; sub = subText; accent = accentColor;
                onClose = close; onBody = body;
                Rectangle anchor = Caret.Anchor(at);
                UseScale(Dpi.ScaleAt(anchor.Location));
                Size m1 = TextRenderer.MeasureText(main, fMain);
                Size m2 = TextRenderer.MeasureText(sub, fSub);
                int w = Math.Max(m1.Width, m2.Width) + (int)(30 * k) + XSize;   // 오른쪽에 X 자리
                int h = Math.Max(m1.Height + m2.Height + (int)(14 * k), XSize + (int)(8 * k));
                Size = new Size(w, h);

                if (Size != regionSize)   // 크기가 같으면 둥근 모서리 영역을 다시 만들지 않음
                {
                    regionSize = Size;
                    IntPtr rgn = Native.CreateRoundRectRgn(0, 0, w + 1, h + 1, (int)(12 * k), (int)(12 * k));
                    Region old = Region;
                    Region = Region.FromHrgn(rgn);
                    Native.DeleteObject(rgn);
                    if (old != null) old.Dispose();
                }

                Point p = Caret.Place(Size, k, anchor);
                // 다른 팝업(변환 알림 ↔ 미리보기)과 겹치면 그 아래로, 아래가 모자라면 위로 비킴
                if (Avoid != null && !Avoid.IsDisposed && Avoid.IsShowing && Avoid.Placed.IntersectsWith(new Rectangle(p, Size)))
                {
                    Rectangle o = Avoid.Placed;
                    int gap = (int)(4 * k);
                    Rectangle wa = Screen.FromPoint(o.Location).WorkingArea;
                    if (o.Bottom + gap + h <= wa.Bottom) p.Y = o.Bottom + gap;
                    else if (o.Top - gap - h >= wa.Top) p.Y = o.Top - gap - h;
                    else p.X = o.Right + gap <= wa.Right - w ? o.Right + gap : Math.Max(wa.Left, o.Left - gap - w);   // 위아래 다 모자라면 옆으로
                }
                Location = p;
                Placed = new Rectangle(p, Size);
                hoverX = false;
                Cursor = onBody != null ? Cursors.Hand : Cursors.Default;
                Invalidate();
                ShowNoActivate(p);
                hideMs = ms;
                timer.Stop();
                if (ms > 0 && !hovering) { timer.Interval = ms; timer.Start(); }
            }
        }

        public new void HideNow()
        {
            timer.Stop();
            hovering = false;
            base.HideNow();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hovering = true;
            timer.Stop();   // 마우스를 올려 둔 동안은 사라지지 않음 (X 를 누를 시간)
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hovering = false;
            if (hoverX) { hoverX = false; Invalidate(); }
            if (hideMs > 0 && IsShowing) { timer.Interval = 1200; timer.Start(); }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            bool x = XRect.Contains(e.Location);
            if (x != hoverX) { hoverX = x; Invalidate(); }
            Cursor = x || onBody != null ? Cursors.Hand : Cursors.Default;
            base.OnMouseMove(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Left) return;
            Action a = XRect.Contains(e.Location) ? onClose : onBody;
            if (!XRect.Contains(e.Location) && a == null) return;   // 본문 클릭에 할 일이 없으면 그대로 둠
            HideNow();
            if (a != null) a();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            using (var b = new SolidBrush(accent)) g.FillRectangle(b, 0, 0, (int)(4 * k), Height);
            int x = (int)(16 * k), y = (int)(6 * k);
            TextRenderer.DrawText(g, main, fMain, new Point(x, y), Color.White);
            TextRenderer.DrawText(g, sub, fSub, new Point(x + 1, y + TextRenderer.MeasureText(main, fMain).Height), Color.FromArgb(156, 163, 175));

            // X 버튼 (마우스를 올리면 동그란 바탕)
            Rectangle r = XRect;
            var old = g.SmoothingMode;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            if (hoverX) using (var hb = new SolidBrush(Color.FromArgb(55, 65, 81))) g.FillEllipse(hb, r);
            float c = r.Width * 0.3f;
            using (var pen = new Pen(hoverX ? Color.White : Color.FromArgb(156, 163, 175), Math.Max(1.5f, 1.6f * k)))
            {
                g.DrawLine(pen, r.Left + c, r.Top + c, r.Right - c, r.Bottom - c);
                g.DrawLine(pen, r.Right - c, r.Top + c, r.Left + c, r.Bottom - c);
            }
            g.SmoothingMode = old;
        }
    }

    /// <summary>
    /// 마우스 커서를 따라다니는 "가" / "A" 표시.
    /// 픽셀마다 투명도를 주는 창(레이어드 창)이라 둥근 테두리가 매끄럽게 보임.
    /// 따라가기: 화면이 한 장 그려질 때마다(DwmFlush) 딱 한 번 마우스 위치를 읽어 옮김 → 모니터 주사율(60~240Hz) 그대로 부드럽게.
    ///   (예전: 마우스 이벤트마다 옮기되 7ms 에 한 번으로 제한 → 165Hz 모니터(6.1ms)에서 프레임 5장 중 1장을 건너뛰어 끊겨 보였음)
    /// 이 창은 자기 전용 스레드에서 돎 → 프로그램의 화면 스레드가 다른 일(입력 위치 찾기 등)로 바빠도 안 멈춤.
    /// 바깥에서 부르는 Popup / EndKeep / Shutdown 은 어느 스레드에서 불러도 됨.
    /// </summary>
    sealed class ModeBadge : PopupForm
    {
        readonly System.Windows.Forms.Timer hideTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        AppState state = (AppState)(-1);
        float drawnScale;
        volatile bool persistent;   // 글자 입력 커서(I) 위에 있는 동안 계속 보임
        volatile bool alive = true;

        /// <summary>따라갈 위치 (실제 픽셀 좌표). 시험할 때 가짜 위치로 바꿀 수 있음</summary>
        public static Func<Point> PointerSource = delegate { return Cursor.Position; };

        [DllImport("dwmapi.dll")] static extern int DwmFlush();
        [DllImport("user32.dll")] static extern uint MsgWaitForMultipleObjectsEx(uint n, IntPtr handles, uint ms, uint wake, uint flags);
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);

        /// <summary>전용 스레드를 띄워 그 안에서 창을 만들고 돌려줌</summary>
        public static ModeBadge Start()
        {
            ModeBadge made = null;
            var ready = new ManualResetEvent(false);
            var t = new Thread(delegate ()
            {
                try { SetThreadDpiAwarenessContext((IntPtr)(-4)); } catch { }   // 이 스레드는 늘 실제 픽셀 좌표로 (창도 모니터별 배율로 만들어짐)
                made = new ModeBadge();
                IntPtr h = made.Handle;   // 이 스레드가 창 주인이 되도록 여기서 만듦
                ready.Set();
                made.Loop();
            }) { IsBackground = true, Name = "ModeBadge" };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            ready.WaitOne();
            ready.Close();
            return made;
        }

        ModeBadge()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            hideTimer.Tick += delegate { hideTimer.Stop(); if (!persistent) HideNow(); };
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x80000 /*WS_EX_LAYERED*/;
                return cp;
            }
        }

        /// <summary>
        /// 이 스레드의 할 일: 보이는 동안은 화면 한 장마다 위치를 맞추고, 숨어 있으면 메시지(Popup 요청 등)가 올 때까지 잠.
        /// </summary>
        void Loop()
        {
            while (alive)
            {
                if (IsShowing)
                {
                    long t0 = Stopwatch.GetTimestamp();
                    // 화면 합성이 꺼진 환경(원격 등)이거나, 그릴 게 없어서 바로 돌아오면 잠깐 쉼 (안 그러면 CPU 를 계속 씀)
                    if (DwmFlush() != 0 || Stopwatch.GetTimestamp() - t0 < Stopwatch.Frequency / 1000) Thread.Sleep(4);
                    Application.DoEvents();
                    if (alive && IsShowing) FrameMove();
                }
                else
                {
                    MsgWaitForMultipleObjectsEx(0, IntPtr.Zero, 0xFFFFFFFF, 0x4FF /*QS_ALLINPUT*/, 0x4 /*MWMO_INPUTAVAILABLE*/);
                    Application.DoEvents();
                }
            }
            hideTimer.Dispose();
            if (!IsDisposed) Dispose();
        }

        /// <summary>창과 전용 스레드를 끝냄</summary>
        public void Shutdown()
        {
            if (!IsHandleCreated || IsDisposed) return;
            try { BeginInvoke((MethodInvoker)delegate { alive = false; HideNow(); }); } catch (InvalidOperationException) { }
        }

        // 위치 계산에 쓰는 기억값 (커서 모양이나 모니터가 바뀔 때만 다시 계산)
        IntPtr placedCursor;
        Rectangle placedMonitor, placedWork;
        Rectangle cursorBox;      // 지금 커서에서 실제로 보이는 영역 (마우스 위치 기준)
        Point pos;                // 지금 창 위치

        [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CURSORINFO ci);
        [StructLayout(LayoutKind.Sequential)] struct CURSORINFO { public int cbSize, flags; public IntPtr hCursor; public Native.POINT pt; } static readonly int CiSize = Marshal.SizeOf(typeof(CURSORINFO));

        /// <param name="keep">true 면 EndKeep() 할 때까지 계속, false 면 1초 뒤 사라짐</param>
        public void Popup(AppState st, bool keep)
        {
            if (InvokeRequired) { try { BeginInvoke((MethodInvoker)delegate { Popup(st, keep); }); } catch (InvalidOperationException) { } return; }
            if (keep) persistent = true;
            else { hideTimer.Stop(); hideTimer.Start(); }
            Point m = PointerSource();
            if (st != state || Math.Abs(Dpi.ScaleAt(m) - drawnScale) > 0.01f) Redraw(st, m);
            else ApplyMove(Place(m.X, m.Y));
            // 숨겨져 있던 창은 "마지막으로 숨긴 자리"에서 나타났다가 다음 프레임에 달라붙었음 → 계산한 자리에 바로 띄움
            if (!IsShowing) ShowNoActivate(pos);
        }

        /// <summary>모양(가/A)이나 크기(모니터 배율)가 바뀜 → 다시 그림</summary>
        void Redraw(AppState st, Point m)
        {
            state = st;
            drawnScale = Dpi.ScaleAt(m);
            int s = (int)Math.Round(24 * drawnScale);
            Size = new Size(s, s);
            placedCursor = IntPtr.Zero;   // 크기가 바뀌었으니 위치도 다시 계산
            Render(Place(m.X, m.Y));
        }

        /// <summary>글자 입력 커서에서 벗어남 → 잠깐 보이는 중이 아니면 숨김</summary>
        public void EndKeep()
        {
            if (InvokeRequired) { try { BeginInvoke((MethodInvoker)EndKeep); } catch (InvalidOperationException) { } return; }
            if (!persistent) return;
            persistent = false;
            if (!hideTimer.Enabled) HideNow();
        }

        /// <summary>화면 한 장마다: 마우스 위치와 커서 모양(화살표 ↔ I)을 읽어 자리를 맞춤. 안 움직였으면 아무것도 안 함</summary>
        void FrameMove()
        {
            Point m = PointerSource();
            if (!placedMonitor.Contains(m) && Math.Abs(Dpi.ScaleAt(m) - drawnScale) > 0.01f) { Redraw(state, m); return; }   // 배율이 다른 모니터로 넘어감
            ApplyMove(Place(m.X, m.Y));
        }

        /// <summary>
        /// 위치: 지금 마우스 커서 그림(화살표, I, 손 등)에서 실제로 보이는 부분의 오른쪽 아래 모서리 바로 바깥.
        /// 커서마다 크기와 기준점이 다르고, 포인터 크기 설정에 따라서도 달라서 직접 잰 값을 씀.
        /// </summary>
        Point Place(int x, int y)
        {
            var ci = new CURSORINFO { cbSize = CiSize };
            IntPtr cur = GetCursorInfo(ref ci) ? ci.hCursor : IntPtr.Zero;
            if (cur != placedCursor || !placedMonitor.Contains(x, y))
            {
                placedCursor = cur;
                cursorBox = CursorShape.VisibleBox(drawnScale);
                Screen scr = Screen.FromPoint(new Point(x, y));
                placedMonitor = scr.Bounds;
                placedWork = scr.WorkingArea;
            }
            int gap = (int)(2 * drawnScale);
            var p = new Point(x + cursorBox.Right - (int)(4 * drawnScale), y + cursorBox.Bottom + gap);
            if (p.X + Width > placedWork.Right) p.X = x + cursorBox.Left - Width;          // 화면 오른쪽 끝이면 커서 왼쪽 아래
            if (p.Y + Height > placedWork.Bottom) p.Y = y + cursorBox.Top - Height - gap;  // 화면 아래 끝이면 커서 위쪽
            p.X = Math.Max(placedWork.Left, p.X);
            p.Y = Math.Max(placedWork.Top, p.Y);
            return p;
        }

        [DllImport("user32.dll", EntryPoint = "UpdateLayeredWindow")]
        static extern bool MoveLayered(IntPtr hwnd, IntPtr hdcDst, ref Native.POINT pptDst, IntPtr psize, IntPtr hdcSrc, IntPtr pptSrc, int crKey, IntPtr pblend, int flags);

        void ApplyMove(Point p)
        {
            if (p == pos) return;
            pos = p;
            // 레이어드 창은 위치만 바꾸는 UpdateLayeredWindow 가 SetWindowPos 보다 약 2.5배 가벼움
            var pt = new Native.POINT { X = p.X, Y = p.Y };
            if (!MoveLayered(Handle, IntPtr.Zero, ref pt, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero, 0))
                Native.SetWindowPos(Handle, IntPtr.Zero, p.X, p.Y, 0, 0, 0x1 /*NOSIZE*/ | 0x4 /*NOZORDER*/ | 0x10 /*NOACTIVATE*/ | 0x200 /*NOOWNERZORDER*/);
        }

        /// <summary>그림을 투명도(알파) 그대로 창에 올림</summary>
        void Render(Point at)
        {
            IntPtr h = Handle;
            int s = Width;
            using (var bmp = new Bitmap(s, s, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Transparent);
                    Art.StateIcon(g, new RectangleF(0.5f, 0.5f, s - 1f, s - 1f), state, false);
                }
                IntPtr screen = Native.GetDC(IntPtr.Zero);
                IntPtr mem = Native.CreateCompatibleDC(screen);
                IntPtr hbmp = bmp.GetHbitmap(Color.FromArgb(0));
                IntPtr old = Native.SelectObject(mem, hbmp);
                try
                {
                    var size = new Native.SIZE { cx = s, cy = s };
                    var src = new Native.POINT();
                    var dst = new Native.POINT { X = at.X, Y = at.Y };
                    var blend = new Native.BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = 255, AlphaFormat = 1 /*AC_SRC_ALPHA*/ };
                    Native.UpdateLayeredWindow(h, screen, ref dst, ref size, mem, ref src, 0, ref blend, 2 /*ULW_ALPHA*/);
                    pos = at;
                }
                finally
                {
                    Native.SelectObject(mem, old);
                    Native.DeleteObject(hbmp);
                    Native.DeleteDC(mem);
                    Native.ReleaseDC(IntPtr.Zero, screen);
                }
            }
        }
    }

    /// <summary>
    /// 글자 입력 위치(캐럿) 오른쪽 아래에 붙는 작은 한/영 표시. 기본: 가/A 아이콘, 간소화: 색 점 (한글 파랑, 영문 주황).
    /// 클릭이 통과하고 포커스를 안 가져감. 0.15초마다 캐럿을 따라감.
    /// 캐럿 위치는 기본 캐럿 → 접근성 정보(MSAA/UIA) 순으로 찾고, 못 찾는 앱에서는 숨김.
    /// </summary>
    sealed class CaretMark : PopupForm
    {
        int style = -1, mode = -1;
        float scale;
        bool finding;            // 접근성 정보로 캐럿을 찾는 중 (겹쳐서 묻지 않음)
        Rectangle? caret;        // 마지막으로 찾은 캐럿 (실제 픽셀)
        IntPtr caretFocus;
        DateTime logged;   // 자동 시험(HANENG_TEST=1)일 때만 상태를 기록

        CaretMark()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
        }

        public static CaretMark Create()
        {
            using (Dpi.PerMonitor()) { var m = new CaretMark(); IntPtr h = m.Handle; return m; }   // 모니터별 배율 창으로 만들어 실제 픽셀 좌표를 그대로 씀
        }

        protected override CreateParams CreateParams
        {
            get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x80000 /*WS_EX_LAYERED*/; return cp; }
        }

        /// <param name="st">0 이면 숨김, 1 기본, 2 간소화</param>
        /// <param name="typed">지난 확인 이후 키를 치거나 클릭함</param>
        public void Update(int st, int md, Control invoker, bool typed)
        {
            if (st == 0 || md < 0 || PasswordWatch.InPassword) { HideNow(); caret = null; return; }
            IntPtr focus = CaretFinder.FocusWindow();
            bool newField = focus != caretFocus;
            if (newField) { caret = null; caretFocus = focus; }
            Rectangle sys;
            bool found;
            using (Dpi.PerMonitor()) found = Caret.TryGet(out sys);   // 기본 캐럿: 바로 읽힘 (메모장·워드 등)
            if (found) caret = sys;
            else if ((typed || newField) && !finding)
            {
                // 기본 캐럿이 없는 앱(브라우저 등)은 접근성 정보로 찾음 — 느리고 상대 앱을 무겁게 할 수 있어서 키를 치거나 칸이 바뀔 때만
                finding = true;
                CaretFinder.Find(invoker, delegate (Rectangle? r) { finding = false; if (CaretFinder.FocusWindow() == caretFocus) caret = r; });
            }
            if (Engine.TestMode && (DateTime.Now - logged).TotalMilliseconds > 500) { logged = DateTime.Now; Paths.Write("caretmark st=" + st + " md=" + md + " sys=" + found + " caret=" + caret + " finding=" + finding); }
            if (caret == null) { HideNow(); return; }
            using (Dpi.PerMonitor())
            {
                Rectangle c = caret.Value;
                float k = Dpi.ScaleAt(new Point(c.Left, c.Top));
                if (st != style || md != mode || Math.Abs(k - scale) > 0.01f) { style = st; mode = md; scale = k; Draw(); }
                Rectangle wa = Screen.FromPoint(new Point(c.Left, c.Top)).WorkingArea;
                var p = new Point(c.Right + (int)(2 * k), c.Bottom - Height / 3);
                if (p.Y + Height > wa.Bottom) p.Y = c.Top - Height;       // 화면 아래 끝이면 캐럿 위로
                if (p.X + Width > wa.Right) p.X = c.Left - Width - 2;     // 오른쪽 끝이면 캐럿 왼쪽
                p.X = Math.Max(wa.Left, p.X); p.Y = Math.Max(wa.Top, p.Y);
                if (!IsShowing || p != Location || newField)   // 칸·창이 바뀌면 맨 위로 다시 올림 (나중에 뜬 '항상 위' 창에 가려지지 않게)
                {
                    Location = p;
                    ShowNoActivate(p);
                }
            }
        }

        void Draw()
        {
            int s = (int)Math.Round((style == 1 ? 18 : 9) * scale);
            Size = new Size(s, s);
            using (var bmp = new Bitmap(s, s, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    if (style == 1) Art.StateIcon(g, new RectangleF(0.5f, 0.5f, s - 1f, s - 1f), mode == 1 ? AppState.Hangul : AppState.English, false);
                    else
                        using (var b = new SolidBrush(Color.FromArgb(230, mode == 1 ? Art.Blue : Art.Amber)))
                        using (var pen = new Pen(Color.FromArgb(200, Color.White), Math.Max(1f, scale)))
                        {
                            g.FillEllipse(b, 1f, 1f, s - 2f, s - 2f);
                            g.DrawEllipse(pen, 1f, 1f, s - 2f, s - 2f);   // 어두운 배경에서도 보이게 흰 테두리
                        }
                }
                IntPtr screen = Native.GetDC(IntPtr.Zero), mem = Native.CreateCompatibleDC(screen), hbmp = bmp.GetHbitmap(Color.FromArgb(0));
                IntPtr old = Native.SelectObject(mem, hbmp);
                try
                {
                    var size = new Native.SIZE { cx = s, cy = s };
                    var src = new Native.POINT();
                    var dst = new Native.POINT { X = Location.X, Y = Location.Y };
                    var blend = new Native.BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
                    Native.UpdateLayeredWindow(Handle, screen, ref dst, ref size, mem, ref src, 0, ref blend, 2 /*ULW_ALPHA*/);
                }
                finally { Native.SelectObject(mem, old); Native.DeleteObject(hbmp); Native.DeleteDC(mem); Native.ReleaseDC(IntPtr.Zero, screen); }
            }
        }
    }

    /// <summary>지금 마우스 커서 그림에서 실제로 보이는 영역 (커서마다 한 번만 계산해서 기억)</summary>
    static class CursorShape
    {
        [StructLayout(LayoutKind.Sequential)] struct ICONINFO { public bool fIcon; public int xHotspot, yHotspot; public IntPtr hbmMask, hbmColor; }
        [StructLayout(LayoutKind.Sequential)] struct CURSORINFO { public int cbSize, flags; public IntPtr hCursor; public Native.POINT pt; } static readonly int CiSize = Marshal.SizeOf(typeof(CURSORINFO));
        [StructLayout(LayoutKind.Sequential)] struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public IntPtr bmBits; }
        [StructLayout(LayoutKind.Sequential)] struct BITMAPINFOHEADER { public int biSize, biWidth, biHeight; public short biPlanes, biBitCount; public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant; }
        [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CURSORINFO ci);
        [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr h, out ICONINFO ii);
        [DllImport("gdi32.dll")] static extern int GetObject(IntPtr h, int size, out BITMAP bm);
        [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, [Out] byte[] bits, ref BITMAPINFOHEADER bi, uint usage);

        // 커서마다 (보이는 영역, 그림 폭) 을 기억
        static readonly Dictionary<IntPtr, KeyValuePair<Rectangle, int>> cache = new Dictionary<IntPtr, KeyValuePair<Rectangle, int>>();
        static int baseSize = -1;          // 설정의 마우스 포인터 크기 (기본 32)
        static DateTime baseRead;

        static CursorShape()
        {
            // 사용자가 포인터 크기를 바꾸면 다시 잼
            SystemEvents.UserPreferenceChanged += delegate { lock (cache) { cache.Clear(); baseSize = -1; } };   // 한/영 표시 스레드와 동시에 쓰지 않게 잠금
        }

        /// <summary>
        /// 화면에 실제로 그려지는 크기: 설정의 포인터 크기(CursorBaseSize) × 모니터 배율.
        /// 포인터 크기를 키우면 Windows 가 그림을 확대해서 그리는데, 커서 그림 자체는 작은 원본이라 그대로 재면 실제보다 작게 나옴.
        /// </summary>
        static int DrawnSize(float scale)
        {
            if (baseSize < 0 || (DateTime.Now - baseRead).TotalSeconds > 5)
            {
                baseRead = DateTime.Now;
                baseSize = 32;
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Cursors"))
                    {
                        object v = k == null ? null : k.GetValue("CursorBaseSize");
                        if (v is int && (int)v >= 16 && (int)v <= 512) baseSize = (int)v;
                    }
                }
                catch { }
            }
            return (int)Math.Round(baseSize * scale);
        }

        public static Rectangle VisibleBox(float scale)
        {
            lock (cache) return VisibleBoxLocked(scale);
        }

        static Rectangle VisibleBoxLocked(float scale)
        {
            var ci = new CURSORINFO { cbSize = CiSize };
            KeyValuePair<Rectangle, int> m;
            if (GetCursorInfo(ref ci) && ci.hCursor != IntPtr.Zero)
            {
                if (!cache.TryGetValue(ci.hCursor, out m))
                {
                    int bmpW;
                    Rectangle measured = Measure(ci.hCursor, out bmpW);
                    m = new KeyValuePair<Rectangle, int>(measured, bmpW);
                    if (cache.Count > 64) cache.Clear();
                    cache[ci.hCursor] = m;
                }
                if (!m.Key.IsEmpty)
                {
                    // 그림 크기 → 화면에 그려지는 크기로 확대 (작게 그려지는 경우는 그대로)
                    float f = Math.Max(1f, DrawnSize(scale) / (float)Math.Max(1, m.Value));
                    Rectangle b = m.Key;
                    return Rectangle.FromLTRB((int)Math.Floor(b.Left * f), (int)Math.Floor(b.Top * f), (int)Math.Ceiling(b.Right * f), (int)Math.Ceiling(b.Bottom * f));
                }
            }
            int s = DrawnSize(scale);   // 모르면 일반 화살표 모양으로 가정
            return new Rectangle(0, 0, s * 2 / 3, s);
        }

        static Rectangle Measure(IntPtr hCursor, out int bmpWidth)
        {
            bmpWidth = 32;
            ICONINFO ii;
            if (!GetIconInfo(hCursor, out ii)) return Rectangle.Empty;
            try
            {
                BITMAP bm;
                if (ii.hbmMask == IntPtr.Zero || GetObject(ii.hbmMask, Marshal.SizeOf(typeof(BITMAP)), out bm) == 0) return Rectangle.Empty;
                bool mono = ii.hbmColor == IntPtr.Zero;   // 흑백 커서는 마스크가 위(AND)/아래(XOR) 두 장
                int w = bm.bmWidth, h = mono ? bm.bmHeight / 2 : bm.bmHeight;
                bmpWidth = w;
                int[] mask = ReadPixels(ii.hbmMask, w, bm.bmHeight);
                int[] color = mono ? null : ReadPixels(ii.hbmColor, w, h);
                bool anyAlpha = false;
                if (color != null) foreach (int px in color) if (((px >> 24) & 0xFF) != 0) { anyAlpha = true; break; }

                int minX = w, minY = h, maxX = -1, maxY = -1;
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        bool andBit = (mask[y * w + x] & 0xFFFFFF) != 0;   // 흰색 = 투명/반전
                        bool visible;
                        if (mono) visible = !andBit || (mask[(y + h) * w + x] & 0xFFFFFF) != 0;   // 그려지거나 반전되는 점 (I 커서는 반전)
                        else if (anyAlpha) visible = ((color[y * w + x] >> 24) & 0xFF) > 16;
                        else visible = !andBit;
                        if (!visible) continue;
                        if (x < minX) minX = x; if (x > maxX) maxX = x;
                        if (y < minY) minY = y; if (y > maxY) maxY = y;
                    }
                if (maxX < 0) return Rectangle.Empty;
                return Rectangle.FromLTRB(minX - ii.xHotspot, minY - ii.yHotspot, maxX + 1 - ii.xHotspot, maxY + 1 - ii.yHotspot);
            }
            finally
            {
                if (ii.hbmMask != IntPtr.Zero) Native.DeleteObject(ii.hbmMask);
                if (ii.hbmColor != IntPtr.Zero) Native.DeleteObject(ii.hbmColor);
            }
        }

        static int[] ReadPixels(IntPtr hbm, int w, int h)
        {
            var bi = new BITMAPINFOHEADER { biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER)), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
            var bytes = new byte[w * h * 4];
            IntPtr dc = Native.GetDC(IntPtr.Zero);
            try { GetDIBits(dc, hbm, 0, (uint)h, bytes, ref bi, 0); }
            finally { Native.ReleaseDC(IntPtr.Zero, dc); }
            var px = new int[w * h];
            Buffer.BlockCopy(bytes, 0, px, 0, bytes.Length);
            return px;
        }
    }

    // ───────────────────────── 마우스 커서 숨기기 ─────────────────────────
    sealed class CursorHider
    {
        static readonly uint[] Ids = { 32512, 32513, 32514, 32515, 32516, 32642, 32643, 32644, 32645, 32646, 32648, 32649, 32650, 32651, 32671, 32672 };
        bool hidden;
        public bool IsHidden { get { return hidden; } }
        Native.POINT lastPos;
        DateTime lastMove = DateTime.Now;

        public void Tick(Settings s, bool allowed)
        {
            // 일시 정지 / 자동 일시 정지 중이거나 기능이 꺼져 있으면 커서를 되살리고 아무것도 하지 않음
            if (!allowed || (!s.HideIdle && !s.HideTyping)) { if (hidden) Show(); return; }

            Native.POINT p;
            Native.GetCursorPos(out p);
            if (p.X != lastPos.X || p.Y != lastPos.Y) { lastPos = p; Moved(); }
            if (s.HideIdle && !hidden && (DateTime.Now - lastMove).TotalSeconds >= s.HideIdleSec) Hide();
        }

        public void Moved()
        {
            lastMove = DateTime.Now;
            if (hidden) Show();
        }

        public void Hide()
        {
            if (hidden) return;
            int w = Native.GetSystemMetrics(13), h = Native.GetSystemMetrics(14);
            int bytes = ((w + 15) / 16) * 2 * h;
            byte[] and = new byte[bytes], xor = new byte[bytes];
            for (int i = 0; i < bytes; i++) and[i] = 0xFF;   // 완전 투명
            IntPtr inst = Native.GetModuleHandle(null);
            foreach (uint id in Ids)
            {
                IntPtr c = Native.CreateCursor(inst, 0, 0, w, h, and, xor);   // SetSystemCursor 가 핸들을 가져가므로 매번 새로 만듦
                if (c != IntPtr.Zero && !Native.SetSystemCursor(c, id)) Native.DestroyCursor(c);
            }
            hidden = true;
        }

        public void Show()
        {
            Restore();
            hidden = false;
        }

        /// <summary>사용자의 원래 커서 테마로 되돌림</summary>
        public static void Restore()
        {
            Native.SystemParametersInfo(0x57 /*SPI_SETCURSORS*/, 0, IntPtr.Zero, 0);
        }
    }

    // ───────────────────────── 입력 처리 엔진 ─────────────────────────
    sealed class Engine
    {
        public int CachedMode = -1;          // -1: 한국어 IME 아님, 0: 영문, 1: 한글
        public string LastLearnText;         // 마지막 되돌리기의 학습 결과 설명
        public event Action<ConvRecord> Converted;
        public event Action Typed;
        public event Action<int, int> MouseMoved;     // 마우스 위치 (모니터별 실제 픽셀 좌표 — 저수준 후킹이 주는 값)
        public event Action<string> PreviewChanged;   // 입력 중 미리보기 (null 이면 숨김)
        public event Action<bool> SelectionRequested; // "선택한 글 변환" 단축키 (true: 한/영 키로 불림 → 선택한 글이 없으면 한/영만 전환)
        public event Action<int, bool> ModeShown;     // 커서 옆 한/영 표시 (모드, 입력칸에 있을 때만 보일지)
        public event Action ImeWarning;               // 한국어 입력기가 아닌 창

        readonly Settings S;
        readonly Detector detector;
        readonly IgnoreStore ignore;
        readonly UndoCounter undoCounter;
        readonly List<Stroke> buffer = new List<Stroke>();
        readonly StringBuilder tail = new StringBuilder();
        bool dirty;
        int wordMode = -1;
        ConvRecord last;
        int swallowUpVk;
        int verifyTarget = -1;
        DateTime verifyAt;
        IntPtr lastForeground, lastFocus;
        int lastMode = -1;              // 사용자가 마지막으로 쓰던 한/영 상태
        bool clickPending, hangulKeyPressed;
        DateTime clickAt;
        bool capsWasOn;                 // Caps Lock 자동 끄기용
        DateTime capsActiveAt;
        int tapVk;                      // 지금 눌려 있는 Shift/Ctrl/Alt (다른 키 없이 떼면 "탭")
        readonly List<PrevWord> history = new List<PrevWord>();   // 띄어쓰기로 끝났지만 안 바뀐 바로 앞 단어들 (최대 MaxRecheck 개)
        const int MaxRecheck = 4;   // 짧은 단어가 여러 개 이어질 수 있음 (sk sms tjdnfdp tkfdk → 나 는 서울에 살아)
        bool justSpaced;                // 방금 띄어쓰기를 쳤음 ("지금 바로 변환" 으로 앞 단어를 바꿀 수 있음)
        string preview;                 // 지금 보여주는 미리보기
        int shownMode = -1;             // 커서 옆 표시용
        bool imeGuardDone;              // 이 창에서 한국어 입력기 지키기를 이미 했는지
        volatile bool inputSeen;        // 지난 확인 이후 키보드/클릭 입력이 있었는지 (없으면 한/영 상태를 다시 묻지 않음)
        int idleTicks;

        sealed class PrevWord { public List<Stroke> Keys; public string Tail; public int Mode; public List<int> Segs; }
        readonly List<int> segs = new List<int> { 0 };   // 한글 상태: 화면에서 서로 이어지지 않는 글자 조각의 시작 위치
        bool composeClosed;             // 한글 상태: 조합 중인 글자가 없음 (Backspace 로 다 지움) → 다음 자모는 새 글자

        IntPtr kbHook, msHook;
        readonly Native.HookProc kbProc, msProc;       // GC 방지용으로 필드에 보관

        const int VK_BACK = 0x08, VK_TAB = 0x09, VK_RETURN = 0x0D, VK_SPACE = 0x20, VK_CAPITAL = 0x14, VK_HANGUL = 0x15;
        const int VK_LSHIFT = 0xA0, VK_RSHIFT = 0xA1, VK_LCONTROL = 0xA2, VK_RCONTROL = 0xA3;

        public Engine(Settings s, Detector d, IgnoreStore ignore, UndoCounter counter)
        {
            S = s; detector = d; this.ignore = ignore; undoCounter = counter;
            kbProc = KeyboardProc;
            msProc = MouseProc;
        }

        public bool Active { get { return kbHook != IntPtr.Zero; } }
        public static readonly bool TestMode = Environment.GetEnvironmentVariable("HANENG_TEST") == "1";

        /// <summary>false 면 후킹을 완전히 해제 (자동 일시 정지/일시 정지)</summary>
        public void SetActive(bool on)
        {
            if (on == Active) return;
            if (on)
            {
                IntPtr mod = Native.GetModuleHandle(null);
                kbHook = Native.SetWindowsHookEx(13 /*WH_KEYBOARD_LL*/, kbProc, mod, 0);
                msHook = Native.SetWindowsHookEx(14 /*WH_MOUSE_LL*/, msProc, mod, 0);
                if (kbHook == IntPtr.Zero) Paths.Write("키보드 후킹 실패: " + Marshal.GetLastWin32Error());
            }
            else
            {
                if (kbHook != IntPtr.Zero) Native.UnhookWindowsHookEx(kbHook);
                if (msHook != IntPtr.Zero) Native.UnhookWindowsHookEx(msHook);
                kbHook = msHook = IntPtr.Zero;
                swallowUpVk = 0;
                verifyTarget = -1;
                CachedMode = -1;
                lastMode = -1;
                shownMode = -1;
                clickPending = hangulKeyPressed = false;
            }
            capsWasOn = false;   // 다시 켜지면 Caps Lock 시간을 처음부터 셈 (게임 끝나자마자 꺼지지 않게)
            Reset();
        }

        public void Reset()
        {
            ClearWord();
            tail.Length = 0;
            dirty = false;
            last = null;
            history.Clear();
            justSpaced = false;
            SetPreview(null);
        }

        void SetPreview(string p)
        {
            if (p == preview) return;
            preview = p;
            if (PreviewChanged != null) PreviewChanged(p);
        }

        /// <summary>지금 치는 단어를 Space 로 끝내면 어떻게 바뀔지 미리 계산</summary>
        void UpdatePreview()
        {
            if (!S.Preview || !S.AutoConvert || dirty || skipWord || buffer.Count == 0 || wordMode < 0) { SetPreview(null); return; }
            Decision d;
            lock (detector.Ignore) d = detector.Decide(buffer, wordMode == 1, segs);
            SetPreview(d.Kind == ConvertKind.None ? null : d.Converted + tail);
        }

        // 활성 상태일 때 150ms 마다 호출
        public void Tick()
        {
            // Caps Lock: 켜진 뒤(또는 마지막 대문자 입력 뒤) 정해진 시간이 지나면 자동으로 끔
            bool caps = Native.CapsLockOn();
            if (caps && !capsWasOn) capsActiveAt = DateTime.Now;
            capsWasOn = caps;
            if (S.CapsAuto && S.CapsTimer && caps && (DateTime.Now - capsActiveAt).TotalSeconds >= S.CapsSec)
            {
                Input.PressCapsLock();
                capsWasOn = false;
            }

            IntPtr fg = Native.GetForegroundWindow();
            bool fgChanged = fg != lastForeground;
            if (fgChanged) { lastForeground = fg; imeGuardDone = false; Reset(); }

            // 최적화: 한/영 상태는 키·클릭·창 전환·변환으로만 바뀜 → 아무 입력도 없으면 다른 프로그램에 묻지 않음 (1초에 한 번만 확인)
            if (!fgChanged && !inputSeen && verifyTarget < 0 && !clickPending && DateTime.Now >= settleUntil && ++idleTicks < 7) return;
            idleTicks = 0;
            inputSeen = false;

            IntPtr focus;
            int mode = Ime.GetMode(out focus);
            if (verifyTarget >= 0 && DateTime.Now >= verifyAt)
            {
                // 한/영 키 주입이 안 먹힌 프로그램이면 IME 메시지로 직접 전환
                if (mode >= 0 && mode != verifyTarget && Ime.SetMode(verifyTarget == 1)) mode = verifyTarget;
                verifyTarget = -1;
            }
            bool moved;
            mode = KeepModeAcrossFields(focus, mode, out moved);
            CachedMode = mode;

            // 커서 옆 한/영 표시: 한/영이 바뀌었거나, 다른 입력칸으로 옮겼을 때 (변환 직후는 알림이 대신함)
            if (S.ModeBadge && mode >= 0 && verifyTarget < 0 && ModeShown != null)
            {
                if (shownMode >= 0 && mode != shownMode) ModeShown(mode, false);
                else if (moved) ModeShown(mode, true);
            }
            if (mode >= 0) shownMode = mode;

            // 한국어 입력기 지키기: 창마다 한 번만 (사용자가 일부러 바꾼 건 다시 건드리지 않음)
            if (S.ImeGuard > 0 && !imeGuardDone && mode < 0 && fg != IntPtr.Zero)
            {
                uint pid;
                uint tid = Native.GetWindowThreadProcessId(fg, out pid);
                if ((Native.GetKeyboardLayout(tid).ToInt64() & 0xFFFF) != 0x0412)
                {
                    IntPtr kor = Ime.KoreanLayout();
                    if (kor != IntPtr.Zero)
                    {
                        imeGuardDone = true;
                        if (S.ImeGuard == 2) Native.PostMessage(focus != IntPtr.Zero ? focus : fg, 0x50 /*WM_INPUTLANGCHANGEREQUEST*/, IntPtr.Zero, kor);
                        else if (ImeWarning != null) ImeWarning();
                    }
                }
            }
        }

        /// <summary>
        /// Windows 는 입력칸마다 한/영 상태를 따로 기억해서, 다른 입력칸을 클릭하거나 창을 바꾸면
        /// 한/영이 바뀐 것처럼 보임. 켜져 있으면 사용자가 마지막으로 쓰던 상태로 맞춰 줌.
        /// </summary>
        int KeepModeAcrossFields(IntPtr focus, int mode, out bool moved)
        {
            moved = false;
            keepInjected = false;
            if (clickPending && (DateTime.Now - clickAt).TotalMilliseconds < 60) return mode;   // 클릭 후 입력칸이 바뀔 시간을 잠깐 기다림

            moved = focus != lastFocus || clickPending;
            if (PasswordWatch.InPassword)
            {
                // 비밀번호 칸은 브라우저 등이 영어로 고정하기도 함 → 건드리지 않고, 그 상태를 "마지막으로 쓰던 모드"로 기억하지도 않음
                lastFocus = focus;
                clickPending = false;
                hangulKeyPressed = false;
                return mode;
            }
            DateTime now = DateTime.Now;
            bool userToggled = hangulKeyPressed || verifyTarget >= 0;
            if (moved) settleUntil = now.AddMilliseconds(ModeRule.SettleMs);
            if (userToggled) settleUntil = DateTime.MinValue;   // 사용자가 직접 바꿨으면 그 뒤로는 되돌리지 않음
            // 옮긴 순간뿐 아니라 조금 뒤에 창이 스스로 영어로 되돌려도(브라우저·메신저 등) 마지막으로 쓰던 상태로 다시 맞춤
            if (ModeRule.ShouldRestore(S.KeepMode, moved, now < settleUntil, userToggled, lastMode, mode))
            {
                bool ok = Ime.SetMode(lastMode == 1) && Ime.GetMode() == lastMode;
                if (!ok) { var seq = new Input(); seq.Key(VK_HANGUL); seq.Send(); keepInjected = true; }
                mode = lastMode;
            }
            lastFocus = focus;
            clickPending = false;
            hangulKeyPressed = false;
            if (mode >= 0) lastMode = mode;
            return mode;
        }

        bool keepInjected;   // 한/영 맞추기를 메시지로 못 해서 한/영 키를 보냈음 (비동기)
        DateTime settleUntil;  // 창을 옮긴 뒤 한/영을 계속 지켜보는 시간

        /// <summary>
        /// 새 단어의 첫 글자를 누른 순간: 다른 입력칸으로 옮겼으면 한/영을 지금 바로 맞춤.
        /// 저수준 후킹은 키가 프로그램에 전달되기 전에 불리므로, 여기서 맞추면 첫 글자부터 맞는 모드로 입력됨.
        /// </summary>
        /// <returns>true 면 한/영 키를 보내서 맞췄음 → 호출한 쪽이 이 글자를 한/영 키 뒤에 다시 보내야 함</returns>
        bool KeepModeNow()
        {
            if (!S.KeepMode || lastMode < 0) return false;
            if (!clickPending && DateTime.Now >= settleUntil && CaretFinder.FocusWindow() == lastFocus) return false;   // 같은 입력칸에서 계속 치는 중
            clickAt = DateTime.MinValue;   // 이미 입력칸이 정해졌으니 기다리지 않음
            IntPtr focus;
            int mode = Ime.GetMode(out focus);
            bool moved;
            CachedMode = KeepModeAcrossFields(focus, mode, out moved);
            return keepInjected;
        }

        /// <summary>클릭 직후 잠깐 뒤에 한/영 맞추기를 바로 확인하도록 트레이 쪽에 알림</summary>
        public event Action Clicked;
        /// <summary>이 화면 좌표(실제 픽셀)가 이 프로그램의 알림·미리보기 위인지 — 그 클릭은 입력 상태를 지우지 않음</summary>
        public Func<int, int, bool> OwnPopupAt;
        bool skipWord;   // 미리보기의 X 를 눌러, 지금 치는 단어는 안 바꿈

        IntPtr KeyboardProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && Active)
            {
                // KBDLLHOOKSTRUCT: vkCode(0), scanCode(4), flags(8), time(12), dwExtraInfo(16) — 구조체 복사 없이 바로 읽음
                int msg = wParam.ToInt32();
                int vk = Marshal.ReadInt32(lParam, 0);
                bool injected = (Marshal.ReadInt32(lParam, 8) & 0x10) != 0;
                // 자동 테스트용: HANENG_TEST=1 로 실행하면 이 프로그램이 보낸 것이 아닌 가짜 키 입력도 실제 입력처럼 처리
                if (injected && TestMode && Marshal.ReadIntPtr(lParam, 16) != Input.Tag) injected = false;

                if (!injected && !KeyCapture.Capturing)   // 설정 창에서 단축키를 입력받는 중이면 아무것도 안 함
                {
                    inputSeen = true;
                    if (vk == VK_HANGUL)
                    {
                        bool eat = false;
                        try { eat = OnHangulKey(msg == 0x100 || msg == 0x104); }
                        catch (Exception ex) { Paths.Write("hangul: " + ex); Reset(); }
                        if (eat) return (IntPtr)1;
                    }
                    if (msg == 0x101 || msg == 0x105)   // key up
                    {
                        if (swallowUpVk == vk) { swallowUpVk = 0; return (IntPtr)1; }
                        if (tapVk == vk)   // Shift/Ctrl/Alt 하나만 눌렀다 뗌 → 그 키로 지정된 단축키
                        {
                            tapVk = 0;
                            bool swallowUp = false;
                            try { swallowUp = OnModifierTap(vk); }
                            catch (Exception ex) { Paths.Write("tap: " + ex); Reset(); }
                            if (swallowUp) return (IntPtr)1;   // Alt 는 위에서 직접 뗐음
                        }
                    }
                    else if (msg == 0x100 || msg == 0x104)   // key down
                    {
                        bool swallow = false;
                        try { swallow = OnKeyDown(vk); }
                        catch (Exception ex) { Paths.Write("key: " + ex); Reset(); }
                        if (swallow) { swallowUpVk = vk; return (IntPtr)1; }
                        if (swallowUpVk == vk) swallowUpVk = 0;
                    }
                }
            }
            return Native.CallNextHookEx(kbHook, nCode, wParam, lParam);
        }

        IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                int msg = wParam.ToInt32();
                if ((msg == 0x201 || msg == 0x204 || msg == 0x207)   // 클릭 = 커서 이동
                    && !(OwnPopupAt != null && OwnPopupAt(Marshal.ReadInt32(lParam, 0), Marshal.ReadInt32(lParam, 4))))   // 알림·미리보기 클릭은 입력 위치가 안 바뀜
                {
                    inputSeen = true;
                    Reset();
                    if (!clickPending) { clickPending = true; clickAt = DateTime.Now; }
                    if (Clicked != null) Clicked();
                }
                if (MouseMoved != null && (msg == 0x200 || msg == 0x201 || msg == 0x204 || msg == 0x207 || msg == 0x20A))
                    MouseMoved(Marshal.ReadInt32(lParam, 0), Marshal.ReadInt32(lParam, 4));   // MSLLHOOKSTRUCT.pt
            }
            return Native.CallNextHookEx(msHook, nCode, wParam, lParam);
        }

        static bool Matches(HotKey hk, int vk, bool ctrl, bool alt, bool shift)
        {
            return !hk.IsNone && !hk.IsModifierOnly && !hk.IsHangulKey && hk.Vk == vk && hk.Ctrl == ctrl && hk.Alt == alt && hk.Shift == shift;
        }

        bool CanUndo { get { return buffer.Count == 0 && tail.Length == 0 && last != null && last.Undoable; } }

        /// <param name="toggleIfEmpty">한/영 키로 부른 경우: 선택한 글이 없으면 원래대로 한/영만 전환</param>
        void RequestSelection(bool toggleIfEmpty = false)
        {
            Reset();
            if (SelectionRequested != null) SelectionRequested(toggleIfEmpty);
        }

        /// <summary>단축키가 이 "혼자 누른 키"(Shift/Ctrl/Alt, 한/영)에 해당하는지. 한/영 키는 오른쪽 Alt 로도 들어올 수 있음</summary>
        static bool TapMatches(HotKey hk, int vk)
        {
            if (hk.IsNone) return false;
            if (hk.IsHangulKey) return vk == 0xA5 || vk == VK_HANGUL;
            return hk.IsModifierOnly && hk.Vk == vk;
        }

        /// <summary>
        /// 같은 키에 여러 기능이 지정돼 있을 수 있음 → 지금 할 수 있는 것 하나만: 되돌리기 → 지금 바로 변환 → 선택한 글 변환.
        /// 할 일이 없으면 false (키를 원래대로 통과시킴: 한/영 키면 그냥 한/영 전환).
        /// prefix: 동작 전에 먼저 보낼 키 (Alt 를 혼자 눌렀다 뗀 경우 메뉴가 열리지 않게 하는 키)
        /// </summary>
        bool RunTapHotkeys(int vk, Input prefix)
        {
            bool undo = TapMatches(S.UndoHotkey, vk) && CanUndo;
            bool conv = !undo && TapMatches(S.ConvertHotkey, vk) && ManualConvert(true);
            bool sel = !undo && !conv && TapMatches(S.SelHotkey, vk);
            if (TestMode) Paths.Write("tap " + vk.ToString("X2") + " undo=" + undo + " conv=" + conv + " sel=" + sel + " buf=" + buffer.Count + " justSpaced=" + justSpaced + " hist=" + history.Count + " mode=" + Ime.GetMode() + " wordMode=" + wordMode);
            if (!undo && !conv && !sel) return false;
            if (prefix != null) prefix.Send();
            ignoreHeldVk = vk;   // 지금 떼는 중인 키는 "누르고 있는 키"로 치지 않음 (다시 눌러 놓으면 키가 눌린 채로 남음)
            try
            {
                if (undo) Undo();
                else if (conv) ManualConvert();
                else RequestSelection(vk == VK_HANGUL || vk == 0xA5);
            }
            finally { ignoreHeldVk = 0; }
            return true;
        }

        [ThreadStatic] static int ignoreHeldVk;

        /// <summary>Shift/Ctrl/Alt 하나만 눌렀다 뗀 경우 (예: 오른쪽 Ctrl 을 단축키로 지정). true 면 뗀 키를 삼킴</summary>
        bool OnModifierTap(int vk)
        {
            if (PasswordWatch.InPassword) return false;
            bool isAlt = vk == 0xA4 || vk == 0xA5;
            Input prefix = null;
            if (isAlt)
            {
                // Alt 를 혼자 눌렀다 떼면 프로그램 메뉴가 열려서 뒤에 보내는 키가 메뉴로 감 → 빈 키를 끼우고 Alt 를 직접 뗌
                prefix = new Input();
                prefix.Key(0xE8);
                prefix.Up(vk);
            }
            return RunTapHotkeys(vk, prefix) && isAlt;
        }

        // 한/영 키는 "뗌"이 제대로 오지 않음 (뗄 때도 "누름"으로 오거나 아예 안 옴) → 뗌을 기다리지 않고 시간으로 구분:
        // 단축키로 쓴 누름 직후 0.35초 안에 오는 한/영 신호(뗌, 반복)는 같은 누름으로 보고 삼킴
        bool hangulSwallowing;
        long hangulLastTicks;
        static readonly long HangulGapTicks = Stopwatch.Frequency * 350 / 1000;

        /// <returns>true 면 이 한/영 키 신호를 삼킴</returns>
        bool OnHangulKey(bool down)
        {
            long now = Stopwatch.GetTimestamp();
            bool samePress = hangulSwallowing && now - hangulLastTicks < HangulGapTicks;
            hangulLastTicks = now;
            if (samePress) return true;
            hangulSwallowing = false;
            if (!down || PasswordWatch.InPassword) return false;
            if (Native.Down(0x11) || Native.Down(0x10) || Native.Down(0x5B) || Native.Down(0x5C)) return false;
            hangulSwallowing = RunTapHotkeys(VK_HANGUL, null);
            return hangulSwallowing;
        }

        /// <summary>선택한 글이 없어서 한/영 키를 원래대로 전환해 줌 → 사용자가 직접 바꾼 것으로 침 (한/영 유지 기능이 되돌리지 않게)</summary>
        public void UserToggledMode() { hangulKeyPressed = true; verifyTarget = -1; }

        /// <returns>true 면 이 키 입력을 삼킴</returns>
        bool OnKeyDown(int vk)
        {
            // Shift/Ctrl/Alt 만 누른 순간에는 아무것도 지우지 않음 (Ctrl+Backspace 같은 조합을 위해)
            if (vk >= 0xA0 && vk <= 0xA5) { if (tapVk != vk) tapVk = vk; return false; }
            if (vk == 0x10 || vk == 0x11 || vk == 0x12) return false;
            tapVk = 0;

            bool ctrl = Native.Down(0x11), alt = Native.Down(0x12), win = Native.Down(0x5B) || Native.Down(0x5C);
            bool shift = Native.Down(0x10);

            if (vk == VK_HANGUL)
            {
                hangulKeyPressed = true;   // 사용자가 직접 한/영 전환 (단축키로 쓴 경우는 KeyboardProc 에서 이미 처리)
                verifyTarget = -1;         // 변환 직후 0.3초 안에 직접 한/영을 눌렀으면 "변환한 모드로 맞추기" 확인이 그걸 되돌리지 않게
            }

            // 비밀번호 칸: 친 글자를 기억하지도, 바꾸지도, 미리 보여 주지도 않음 (단축키도 원래 키로 통과)
            if (PasswordWatch.InPassword) { Reset(); return false; }

            // 사용자가 지정한 단축키
            if (!win)
            {
                if (Matches(S.UndoHotkey, vk, ctrl, alt, shift) && CanUndo) { Undo(); return true; }
                if (Matches(S.ConvertHotkey, vk, ctrl, alt, shift) && ManualConvert()) return true;
                if (Matches(S.SelHotkey, vk, ctrl, alt, shift)) { RequestSelection(); return true; }
            }
            justSpaced = false;   // "띄어쓴 직후" 상태는 다른 키를 누르면 끝남

            if (ctrl || alt || win || vk == 0x5B || vk == 0x5C)
            {
                Reset();
                return false;
            }

            if (Typed != null) Typed();

            if (vk >= 0x41 && vk <= 0x5A)
            {
                if (tail.Length > 0) dirty = true;   // a1b 처럼 숫자 뒤에 글자가 또 오면 변환하지 않음
                bool resend = false;
                if (buffer.Count == 0)
                {
                    resend = KeepModeNow();          // 다른 입력칸으로 옮겼으면 첫 글자가 전달되기 전에 한/영을 맞춤
                    wordMode = resend ? CachedMode : Ime.GetMode();
                    dirty = wordMode < 0;
                    if (wordMode >= 0) CachedMode = wordMode;
                }
                bool capsOn = Native.CapsLockOn();
                // 한글 상태에서 Caps Lock 이 켜져 있으면 한글 대신 영어 대문자가 찍힘 → 이 글자를 보내기 전에 Caps Lock 을 끄고 다시 보냄
                bool capsOff = capsOn && S.CapsAuto && S.CapsHangul && wordMode == 1;
                if (capsOff) { capsOn = false; capsWasOn = false; }
                if (capsOn && !shift) capsActiveAt = DateTime.Now;   // 대문자를 치는 중이면 Caps Lock 자동 끄기 시간을 늦춤
                if (wordMode == 1 && composeClosed) { segs.Add(buffer.Count); composeClosed = false; }   // 확정된 글자 뒤의 새 글자
                buffer.Add(new Stroke((char)('a' + vk - 0x41), shift, capsOn));
                if (buffer.Count > 100) dirty = true;
                last = null;
                UpdatePreview();
                if (resend || capsOff)
                {
                    // 한/영 키(또는 Caps Lock)를 보냈으므로 이 글자는 그 뒤에 다시 보내야 바뀐 상태로 입력됨
                    var again = new Input();
                    if (capsOff) again.Key(VK_CAPITAL);
                    again.Key(vk);
                    again.Send();
                    return true;
                }
                return false;
            }

            if (vk == VK_BACK)
            {
                last = null;
                if (tail.Length > 0) tail.Length--;
                else if (buffer.Count > 0) Backspace();
                else history.Clear();   // 띄어쓰기를 지움 → 앞 단어와 이어지지 않음
                UpdatePreview();
                return false;
            }

            string trig = TriggerText(vk, shift);
            if (trig != null)
            {
                bool converted = false;
                if (S.AutoConvert && buffer.Count > 0 && !dirty) converted = TryConvert(vk, trig);
                if (!converted)
                {
                    last = null;
                    if (trig == " " && buffer.Count > 0 && !dirty && !skipWord && wordMode >= 0)
                    {
                        // 안 바뀐 단어는 기억: 다음 단어가 바뀔 때 다시 검사하고, "지금 바로 변환" 으로도 바꿀 수 있음
                        history.Add(new PrevWord { Keys = new List<Stroke>(buffer), Tail = tail.ToString(), Mode = wordMode, Segs = new List<int>(segs) });
                        if (history.Count > MaxRecheck) history.RemoveAt(0);
                        justSpaced = true;
                    }
                    else history.Clear();
                }
                ClearWord();
                tail.Length = 0;
                dirty = false;
                SetPreview(null);
                return converted;
            }

            char tc = TailChar(vk, shift);
            if (tc != '\0' && S.TailIgnore && buffer.Count > 0)
            {
                tail.Append(tc);
                last = null;
                UpdatePreview();
                return false;
            }

            // 그 밖의 숫자, 기호, 방향키, 한/영 키 등은 단어 경계
            Reset();
            return false;
        }

        string TriggerText(int vk, bool shift)
        {
            if (vk == VK_SPACE) return " ";
            if (vk == VK_RETURN) return "\r";
            if (!S.PunctTrigger) return null;
            if (vk == VK_TAB) return "\t";
            if (vk == 0xBE && !shift) return ".";
            if (vk == 0xBC && !shift) return ",";
            if (vk == 0xBF && shift) return "?";
            if (vk == 0x31 && shift) return "!";
            if (vk == 0xBA) return shift ? ":" : ";";
            if (vk == 0x30 && shift) return ")";                // 닫는 괄호: (dkssud) → (안녕)
            if (vk == 0xDD) return shift ? "}" : "]";
            return null;
        }

        static char TailChar(int vk, bool shift)
        {
            if (vk >= 0x30 && vk <= 0x39 && !shift) return (char)('0' + vk - 0x30);
            if (vk >= 0x60 && vk <= 0x69) return (char)('0' + vk - 0x60);
            if (vk == 0x36 && shift) return '^';
            if (vk == 0xC0 && shift) return '~';
            return '\0';
        }

        void ClearWord()
        {
            buffer.Clear();
            segs.Clear();
            segs.Add(0);
            composeClosed = false;
            skipWord = false;
        }

        /// <summary>미리보기의 X: 지금 치는 단어는 Space 를 쳐도 안 바꿈 (앞 단어 다시 검사에도 안 씀)</summary>
        public void SkipWord()
        {
            if (buffer.Count == 0) return;
            skipWord = true;
            SetPreview(null);
        }

        /// <summary>미리보기 본문 클릭: Space 를 기다리지 않고 지금 치는 단어를 미리보기대로 바로 바꿈</summary>
        public bool ConvertNow()
        {
            if (buffer.Count == 0 || dirty || skipWord) return false;
            bool ok = TryConvert(0, "");
            if (!ok) return false;
            ClearWord();
            tail.Length = 0;
            dirty = false;
            justSpaced = false;
            return true;
        }

        /// <summary>변환 알림의 X: 그 변환이 마지막 변환이고 그 뒤로 아무것도 안 쳤으면 되돌림</summary>
        public bool UndoRecord(ConvRecord r)
        {
            if (r == null || r != last || !CanUndo) return false;
            Undo(true);   // X 로 되돌릴 때는 띄어쓰기를 남김 (Backspace 로 되돌릴 때만 지움)
            return true;
        }

        /// <summary>
        /// Backspace 를 한글 입력기와 똑같이 따라감:
        ///  - 조합 중인 글자가 있으면 자모 하나만 지워짐 (안 → 아). 그 앞 글자들은 이때 확정됨
        ///  - 조합 중인 글자가 없으면 확정된 글자 하나가 통째로 지워짐
        ///  - 확정된 글자 뒤에 새로 치는 자모는 앞 글자와 합쳐지지 않음 (segs 로 경계를 기억)
        /// </summary>
        void Backspace()
        {
            if (wordMode == 0) { buffer.RemoveAt(buffer.Count - 1); return; }

            int segStart = segs[segs.Count - 1];
            List<Stroke> seg = buffer.GetRange(segStart, buffer.Count - segStart);
            int last = Hangul.LastSyllableStart(seg);   // 마지막 글자가 시작되는 위치 (조각 안에서)
            if (!composeClosed)
            {
                if (last > 0) { segs.Add(segStart + last); segStart += last; }   // 앞 글자들은 확정됨 → 조각을 나눔
                buffer.RemoveAt(buffer.Count - 1);
                if (buffer.Count == segStart)                                     // 조합 중인 글자를 다 지움
                {
                    if (segs.Count > 1) segs.RemoveAt(segs.Count - 1);
                    composeClosed = true;
                }
            }
            else
            {
                buffer.RemoveRange(segStart + last, seg.Count - last);            // 확정된 글자 하나 통째로
                if (buffer.Count == segStart && segs.Count > 1) segs.RemoveAt(segs.Count - 1);
            }
            if (buffer.Count == 0) { ClearWord(); dirty = false; }
        }

        bool TryConvert(int triggerVk, string trig)
        {
            if (skipWord) return false;
            int mode = Ime.GetMode();
            if (mode < 0 || mode != wordMode) return false;

            Decision d;
            lock (detector.Ignore) d = detector.Decide(buffer, mode == 1, segs);
            if (d.Kind == ConvertKind.None) return false;

            string t = tail.ToString();

            // 앞 단어 다시 검사: 이 단어가 바뀌었으니 바로 앞의 안 바뀐 단어(최대 4개)도 기준을 낮춰서 다시 봄 (rk dkssud → 가 안녕)
            var before = new StringBuilder();
            var after = new StringBuilder();
            int extraDelete = 0;
            if (S.Recheck && !d.Mixed)   // 'ai가' 처럼 일부만 바꾼 단어는 앞 단어를 다시 보지 않음 (앞 단어 판단 기준이 안 맞음)
            {
                var picked = new List<KeyValuePair<PrevWord, Decision>>();
                lock (detector.Ignore)
                {
                    for (int i = history.Count - 1; i >= 0; i--)
                    {
                        PrevWord p = history[i];
                        if (p.Mode != mode) break;
                        bool ok = d.Kind == ConvertKind.ToHangul ? detector.LooksKoreanInContext(p.Keys) : detector.LooksEnglishInContext(p.Keys);
                        Decision pd = ok ? detector.Flip(p.Keys, mode == 1, p.Segs) : null;
                        if (pd == null) break;
                        picked.Insert(0, new KeyValuePair<PrevWord, Decision>(p, pd));
                    }
                }
                foreach (var kv in picked)
                {
                    extraDelete += kv.Value.DisplayedLength + kv.Key.Tail.Length + 1;
                    before.Append(kv.Value.Original).Append(kv.Key.Tail).Append(' ');
                    after.Append(kv.Value.Converted).Append(kv.Key.Tail).Append(' ');
                }
            }

            bool ls = Native.Down(VK_LSHIFT), rs = Native.Down(VK_RSHIFT);
            bool keyTrigger = trig == " " || trig == "\r" || trig == "\t";

            var seq = new Input();
            if (ls) seq.Up(VK_LSHIFT);                       // Shift 를 누른 채면 잠시 뗌 (Shift+Space 한/영 전환 방지)
            if (rs) seq.Up(VK_RSHIFT);
            seq.Key(VK_SPACE);                                // 조합 중인 글자 확정
            seq.Key(VK_BACK, d.DisplayedLength + t.Length + 1 + extraDelete);
            seq.Text(after + d.Converted + t);
            if (keyTrigger) seq.Key(triggerVk); else seq.Text(trig);
            if (!d.SameMode) seq.Key(VK_HANGUL);              // 한/영 전환 (한글 상태에서 친 '먀가' → 'ai가' 는 계속 한글이라 안 바꿈)
            if (ls) seq.Down(VK_LSHIFT);
            if (rs) seq.Down(VK_RSHIFT);
            seq.Send();

            if (extraDelete > 0)
                d = new Decision { Kind = d.Kind, Converted = after + d.Converted, Original = before + d.Original, DisplayedLength = d.DisplayedLength, KeyString = d.KeyString, Forced = d.Forced, Mixed = d.Mixed, SameMode = d.SameMode };

            history.Clear();
            SetPreview(null);
            verifyTarget = d.Kind == ConvertKind.ToHangul ? 1 : 0;
            verifyAt = DateTime.Now.AddMilliseconds(300);
            CachedMode = verifyTarget;
            last = new ConvRecord { D = d, Tail = t, Trigger = trig, Undoable = trig != "\r" && trig != "\t" };
            if (Converted != null) Converted(last);
            return true;
        }

        static readonly int[] ModifierVks = { VK_LSHIFT, VK_RSHIFT, VK_LCONTROL, VK_RCONTROL, 0xA4, 0xA5 };

        /// <summary>
        /// 단축키를 누르느라 Ctrl/Alt/Shift 를 누르고 있으면, 키 주입이 Ctrl+Backspace(단어 지우기)처럼
        /// 다르게 동작하므로 잠시 뗐다가 끝나고 다시 누른 상태로 돌려놓음
        /// </summary>
        public static List<int> ReleaseModifiers(Input seq)
        {
            var held = new List<int>();
            foreach (int m in ModifierVks) if (m != ignoreHeldVk && Native.Down(m)) held.Add(m);
            if (held.Contains(0xA4) || held.Contains(0xA5)) seq.Key(0xE8);   // Alt 를 뗄 때 메뉴가 열리지 않게 빈 키를 끼움
            foreach (int m in held) seq.Up(m);
            return held;
        }

        public static void RestoreModifiers(Input seq, List<int> held) { foreach (int m in held) seq.Down(m); }

        /// <summary>"지금 바로 변환" 단축키: 판단 없이 지금 치던 단어(또는 방금 띄어쓴 단어)를 반대로 바꿈</summary>
        /// <param name="check">true 면 바꿀 수 있는지만 알려 주고 아무것도 안 함</param>
        bool ManualConvert(bool check = false)
        {
            List<Stroke> keys;
            List<int> flipSegs;
            string t, after;
            int mode = Ime.GetMode();
            if (buffer.Count > 0)
            {
                if (dirty || mode < 0 || mode != wordMode) return false;
                keys = new List<Stroke>(buffer); t = tail.ToString(); after = ""; flipSegs = new List<int>(segs);
            }
            else if (justSpaced && history.Count > 0)
            {
                PrevWord p = history[history.Count - 1];
                if (mode < 0 || mode != p.Mode) return false;
                keys = p.Keys; t = p.Tail; after = " "; flipSegs = p.Segs;
            }
            else return false;

            Decision d = detector.Flip(keys, mode == 1, flipSegs);
            if (d == null) return false;
            if (check) return true;

            var seq = new Input();
            List<int> held = ReleaseModifiers(seq);
            seq.Key(VK_SPACE);                                                   // 조합 중인 글자 확정
            seq.Key(VK_BACK, d.DisplayedLength + t.Length + after.Length + 1);
            seq.Text(d.Converted + t + after);
            seq.Key(VK_HANGUL);
            RestoreModifiers(seq, held);
            seq.Send();

            ClearWord();
            tail.Length = 0;
            dirty = false;
            history.Clear();
            justSpaced = false;
            SetPreview(null);
            verifyTarget = d.Kind == ConvertKind.ToHangul ? 1 : 0;
            verifyAt = DateTime.Now.AddMilliseconds(300);
            CachedMode = verifyTarget;
            last = new ConvRecord { D = d, Tail = t, Trigger = after, Undoable = true, Manual = true };
            if (Converted != null) Converted(last);
            return true;
        }

        /// <param name="keepSpace">true 면 변환 뒤 띄어쓰기를 남김 (알림의 X). Backspace 로 되돌릴 땐 그 Backspace 가 띄어쓰기를 지운 셈이라 false</param>
        void Undo(bool keepSpace = false)
        {
            ConvRecord r = last;
            last = null;

            var seq = new Input();
            List<int> held = ReleaseModifiers(seq);
            seq.Key(VK_BACK, r.D.Converted.Length + r.Tail.Length + r.Trigger.Length);
            seq.Text(r.D.Original + r.Tail + (r.Trigger == " " && !keepSpace ? "" : r.Trigger));
            if (!r.D.SameMode) seq.Key(VK_HANGUL);
            RestoreModifiers(seq, held);
            seq.Send();

            verifyTarget = r.D.SameMode ? 1 : r.D.Kind == ConvertKind.ToHangul ? 0 : 1;
            verifyAt = DateTime.Now.AddMilliseconds(300);
            CachedMode = verifyTarget;

            LastLearnText = null;
            if (S.LearnUndo && !r.D.Forced)   // 직접 바꾼 것/항상 바꿀 단어는 학습하지 않음
            {
                int n = undoCounter.Increment(r.D.KeyString);
                if (n >= S.LearnCount)
                {
                    ignore.Add(r.D.KeyString);
                    undoCounter.Remove(r.D.KeyString);
                    LastLearnText = "예외 단어로 저장됨";
                }
                else
                {
                    lock (detector.Ignore) detector.SessionIgnore.Add(r.D.KeyString);
                    LastLearnText = "이번 실행 동안 안 바꿈 (" + n + "/" + S.LearnCount + ")";
                }
            }

            r.Undone = true;
            if (Converted != null) Converted(r);
        }
    }

    // ───────────────────────── IME 상태 ─────────────────────────
    static class Ime
    {
        const int WM_IME_CONTROL = 0x283;
        const int IMC_GETCONVERSIONMODE = 0x1, IMC_SETCONVERSIONMODE = 0x2;

        static readonly int GtiSize = Marshal.SizeOf(typeof(Native.GUITHREADINFO));

        static IntPtr ImeWindow(out IntPtr focus)
        {
            focus = IntPtr.Zero;
            IntPtr fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero) return IntPtr.Zero;
            uint pid;
            uint tid = Native.GetWindowThreadProcessId(fg, out pid);
            long hkl = Native.GetKeyboardLayout(tid).ToInt64();
            focus = fg;
            if ((hkl & 0xFFFF) != 0x0412) return IntPtr.Zero;   // 한국어 키보드가 아님
            // 설정·계산기 같은 UWP 앱과 시작 메뉴 검색은 바깥 틀만 보여서 늘 "영문"으로 읽힘 → 모름으로 처리 (그 가짜 영문을 기억해 다른 창까지 영어로 바꾸던 문제)
            var cls = new StringBuilder(64);
            Native.GetClassName(fg, cls, cls.Capacity);
            if (cls.ToString() == "ApplicationFrameWindow" || cls.ToString() == "Windows.UI.Core.CoreWindow") return IntPtr.Zero;

            var gti = new Native.GUITHREADINFO();
            gti.cbSize = GtiSize;
            if (Native.GetGUIThreadInfo(tid, ref gti) && gti.hwndFocus != IntPtr.Zero) focus = gti.hwndFocus;
            return Native.ImmGetDefaultIMEWnd(focus);
        }

        static IntPtr ImeWindow() { IntPtr f; return ImeWindow(out f); }

        public static int GetMode() { IntPtr f; return GetMode(out f); }

        /// <returns>-1: 알 수 없음/한국어 아님, 0: 영문, 1: 한글. focus: 키보드 입력을 받는 창</returns>
        public static int GetMode(out IntPtr focus)
        {
            IntPtr ime = ImeWindow(out focus);
            if (ime == IntPtr.Zero) { AdminWindow = false; return -1; }
            IntPtr result;
            if (Native.SendMessageTimeout(ime, WM_IME_CONTROL, (IntPtr)IMC_GETCONVERSIONMODE, IntPtr.Zero, 0x2 /*SMTO_ABORTIFHUNG*/, 100, out result) == IntPtr.Zero)
            {
                AdminWindow = Marshal.GetLastWin32Error() == 5;   // ERROR_ACCESS_DENIED
                return -1;
            }
            AdminWindow = false;
            return (result.ToInt64() & 1) != 0 ? 1 : 0;
        }

        /// <summary>
        /// 마지막으로 확인한 창이 관리자 권한으로 실행된 프로그램이라 Windows 가 막았음 (예: '관리자 권한으로 실행'이 켜진 디스코드).
        /// 이런 창에는 키 입력을 보지도 보내지도 못하므로 이 프로그램도 관리자 권한으로 실행해야 함.
        /// </summary>
        public static volatile bool AdminWindow;

        /// <summary>설치된 한국어 키보드 (없으면 0)</summary>
        public static IntPtr KoreanLayout()
        {
            var list = new IntPtr[16];
            int n = Native.GetKeyboardLayoutList(list.Length, list);
            for (int i = 0; i < n; i++) if ((list[i].ToInt64() & 0xFFFF) == 0x0412) return list[i];
            return IntPtr.Zero;
        }

        public static bool SetMode(bool hangul)
        {
            IntPtr ime = ImeWindow();
            if (ime == IntPtr.Zero) return false;
            IntPtr cur;
            if (Native.SendMessageTimeout(ime, WM_IME_CONTROL, (IntPtr)IMC_GETCONVERSIONMODE, IntPtr.Zero, 0x2, 100, out cur) == IntPtr.Zero)
                return false;
            long mode = hangul ? (cur.ToInt64() | 1) : (cur.ToInt64() & ~1L);
            IntPtr r;
            return Native.SendMessageTimeout(ime, WM_IME_CONTROL, (IntPtr)IMC_SETCONVERSIONMODE, (IntPtr)mode, 0x2, 100, out r) != IntPtr.Zero;
        }
    }

    // ───────────────────────── 키 입력 주입 ─────────────────────────
    sealed class Input
    {
        public static readonly IntPtr Tag = (IntPtr)0x48454E47;   // 'HENG'
        readonly List<Native.INPUT> list = new List<Native.INPUT>();

        public void Key(int vk, int times = 1)
        {
            for (int i = 0; i < times; i++) { Down(vk); Up(vk); }
        }

        public void Down(int vk) { list.Add(Make((ushort)vk, (ushort)Native.MapVirtualKey((uint)vk, 0), Ext(vk))); }
        public void Up(int vk) { list.Add(Make((ushort)vk, (ushort)Native.MapVirtualKey((uint)vk, 0), 0x2 /*KEYUP*/ | Ext(vk))); }

        /// <summary>
        /// 오른쪽 Ctrl/Alt, Windows 키, 방향키 등은 "확장 키" 표시가 있어야 그 키로 인식됨.
        /// 없으면 오른쪽 Alt 를 떼는 신호가 왼쪽 Alt 를 떼는 것으로 처리되어 오른쪽 Alt 가 눌린 채로 남았음
        /// </summary>
        static uint Ext(int vk)
        {
            bool ext = vk == 0xA3 || vk == 0xA5 || vk == 0x5B || vk == 0x5C || (vk >= 0x21 && vk <= 0x28) || vk == 0x2D || vk == 0x2E || vk == 0x6F || vk == 0x90;
            return ext ? 0x1u /*EXTENDEDKEY*/ : 0u;
        }

        public void Text(string s)
        {
            foreach (char c in s)
            {
                list.Add(Make(0, c, 0x4 /*UNICODE*/));
                list.Add(Make(0, c, 0x4 | 0x2));
            }
        }

        public void Send()
        {
            Native.INPUT[] arr = list.ToArray();
            Native.SendInput((uint)arr.Length, arr, Marshal.SizeOf(typeof(Native.INPUT)));
        }

        public static void PressCapsLock()
        {
            var i = new Input();
            i.Key(0x14);
            i.Send();
        }

        static Native.INPUT Make(ushort vk, ushort scan, uint flags)
        {
            var inp = new Native.INPUT { type = 1 };
            inp.U.ki = new Native.KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = flags, dwExtraInfo = Tag };
            return inp;
        }
    }

    // ───────────────────────── Win32 ─────────────────────────
    static class Native
    {
        public delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

        public static readonly int ShowMeMessage = RegisterWindowMessage("HanEngAuto_ShowWindow");

        [StructLayout(LayoutKind.Sequential)]
        public struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr dwExtraInfo; }

        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }

        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

        [StructLayout(LayoutKind.Explicit)]
        public struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }

        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT { public uint type; public InputUnion U; }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left, Top, Right, Bottom;
            public Rectangle ToRectangle() { return Rectangle.FromLTRB(Left, Top, Right, Bottom); }
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        public struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

        [StructLayout(LayoutKind.Sequential)]
        public struct GUITHREADINFO
        {
            public int cbSize; public uint flags;
            public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret;
            public RECT rcCaret;
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, HookProc fn, IntPtr hMod, uint threadId);
        [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] public static extern short GetKeyState(int vk);
        [DllImport("user32.dll")] public static extern uint SendInput(uint n, Native.INPUT[] inputs, int size);
        [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint code, uint mapType);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] public static extern IntPtr GetKeyboardLayout(uint threadId);
        [DllImport("user32.dll")] public static extern bool GetGUIThreadInfo(uint threadId, ref GUITHREADINFO info);
        [DllImport("imm32.dll")] public static extern IntPtr ImmGetDefaultIMEWnd(IntPtr hwnd);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SendMessageTimeout(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, int flags, int timeout, out IntPtr result);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessage(string name);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr hwnd, StringBuilder sb, int max);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] public static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFO mi);
        [DllImport("user32.dll", EntryPoint = "GetWindowLong")] static extern int GetWindowLong32(IntPtr hwnd, int idx);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")] static extern IntPtr GetWindowLong64(IntPtr hwnd, int idx);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr hwnd, ref POINT p);
        [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")] public static extern IntPtr CreateCursor(IntPtr inst, int x, int y, int w, int h, byte[] andPlane, byte[] xorPlane);
        [DllImport("user32.dll")] public static extern bool DestroyCursor(IntPtr c);
        [DllImport("user32.dll")] public static extern bool SetSystemCursor(IntPtr c, uint id);
        [DllImport("user32.dll")] public static extern bool SystemParametersInfo(uint action, uint param, IntPtr pv, uint winIni);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateRoundRectRgn(int l, int t, int r, int b, int w, int h);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr h);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
        [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int cx, cy; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
        [DllImport("user32.dll")] public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int flags);
        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
        [DllImport("kernel32.dll")] public static extern bool SetProcessWorkingSetSize(IntPtr proc, IntPtr min, IntPtr max);
        [DllImport("user32.dll")] public static extern int GetKeyboardLayoutList(int n, [Out] IntPtr[] list);
        [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct PROCESSENTRY32W
        {
            public uint dwSize, cntUsage, th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public uint th32ModuleID, cntThreads, th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
        }
        [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern bool Process32FirstW(IntPtr snap, ref PROCESSENTRY32W pe);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern bool Process32NextW(IntPtr snap, ref PROCESSENTRY32W pe);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);

        public static IntPtr GetWindowLongPtr(IntPtr hwnd, int idx)
        {
            return IntPtr.Size == 8 ? GetWindowLong64(hwnd, idx) : (IntPtr)GetWindowLong32(hwnd, idx);
        }

        public static bool Down(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }
        public static bool CapsLockOn() { return (GetKeyState(0x14) & 1) != 0; }
    }
}
