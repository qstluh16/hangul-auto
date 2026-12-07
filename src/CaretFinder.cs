// 입력 중인 위치(글동 커서) 찾기
//  1) Windows 기본 캐럿 (메모장, 대부분의 일반 프로그램) — 빠름
//  2) 접근성(MSAA) 캐럿 — 크롬/엣지/브레이브 등 브라우저, 화면 확대기가 쓰는 방식
//  3) UI Automation 텍스트 커서 — 화면 읽기 프로그램이 쓰는 방식 (일렉트론 앱 등)
//  4) 지금 입력칸의 아래 왼쪽
// 2~4 는 다른 프로그램에 물어보는 것이라 시간이 걸릴 수 있어서 백그라운드에서 처리
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using System.Windows.Forms;

namespace HanEngAuto
{
    /// <summary>
    /// 지금 입력칸이 비밀번호 칸인지 알아 둠 (비밀번호 칸에서는 변환·미리보기·되돌리기를 모두 하지 않음).
    /// 입력칸이 바뀔 때마다 Windows 가 보내는 접근성 알림(EVENT_OBJECT_FOCUS)을 받아서, 그 칸이 "보호된(비밀번호) 칸"인지 물어봄.
    ///  - 일반 Windows 입력칸: ES_PASSWORD 스타일 (바로 확인)
    ///  - 브라우저(크롬/엣지/파이어폭스), WPF, 새 Windows 앱: 접근성 상태 STATE_SYSTEM_PROTECTED
    /// 물어보는 건 다른 프로그램과 통신이라 백그라운드에서. 다른 프로그램에 아무것도 넣지 않는 방식(OUTOFCONTEXT)이고, 임임 보호 중에는 해제됨.
    /// </summary>
    static class PasswordWatch
    {
        /// <summary>지금 입력칸이 비밀번호 칸 (키보드 후킹에서 바로 읽음)</summary>
        public static volatile bool InPassword;

        delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint evMin, uint evMax, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("oleacc.dll")] static extern int AccessibleObjectFromEvent(IntPtr hwnd, int idObject, int idChild, [MarshalAs(UnmanagedType.Interface)] out Accessibility.IAccessible acc, [MarshalAs(UnmanagedType.Struct)] out object child);

        static WinEventProc proc;
        static IntPtr hook;
        static int generation;   // 확인하는 사이에 입력칸이 또 바뀌었으면 옛 결과는 버림

        public static void Watch(bool on)
        {
            if (on == (hook != IntPtr.Zero)) return;
            if (on)
            {
                if (proc == null) proc = OnFocus;
                hook = SetWinEventHook(0x8005 /*EVENT_OBJECT_FOCUS*/, 0x8005, IntPtr.Zero, proc, 0, 0, 0 /*OUTOFCONTEXT*/);
                CheckNow();   // 켜는 순간 이미 비밀번호 칸에 있을 수 있음
            }
            else
            {
                UnhookWinEvent(hook);
                hook = IntPtr.Zero;
                Interlocked.Increment(ref generation);
                InPassword = false;
            }
        }

        static void OnFocus(IntPtr h, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            Check(hwnd, idObject, idChild);
        }

        /// <summary>지금 키보드 입력을 받는 창 기준으로 한 번 확인</summary>
        public static void CheckNow()
        {
            IntPtr f = CaretFinder.FocusWindow();
            if (f != IntPtr.Zero) Check(f, -4 /*OBJID_CLIENT*/, 0);
        }

        static void Check(IntPtr hwnd, int idObject, int idChild)
        {
            int gen = Interlocked.Increment(ref generation);
            // 일반 Windows 입력칸은 창 스타일만 보면 바로 앎 (빠름)
            if (hwnd != IntPtr.Zero && (GetWindowLong(hwnd, -16 /*GWL_STYLE*/) & 0x20 /*ES_PASSWORD*/) != 0 && IsEditClass(hwnd)) { InPassword = true; return; }
            InPassword = false;
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool pw = false;
                try
                {
                    Accessibility.IAccessible acc; object child;
                    if (AccessibleObjectFromEvent(hwnd, idObject, idChild, out acc, out child) == 0 && acc != null)
                    {
                        object state = acc.get_accState(child ?? 0);
                        pw = state is int && (((int)state) & 0x20000000 /*STATE_SYSTEM_PROTECTED*/) != 0;
                        Marshal.ReleaseComObject(acc);
                    }
                }
                catch { }
                if (gen == Volatile.Read(ref generation)) InPassword = pw;
            });
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder sb, int n);

        /// <summary>ES_PASSWORD(0x20) 는 입력칸이 아닌 창에서는 다른 뜻이라 입력칸 종류인지 확인</summary>
        static bool IsEditClass(IntPtr hwnd)
        {
            var sb = new System.Text.StringBuilder(64);
            GetClassName(hwnd, sb, 64);
            string c = sb.ToString();
            return c.IndexOf("Edit", StringComparison.OrdinalIgnoreCase) >= 0;   // Edit, RichEdit20W, WindowsForms10.EDIT... 등
        }
    }

    static class CaretFinder
    {
        [DllImport("oleacc.dll")]
        static extern int AccessibleObjectFromWindow(IntPtr hwnd, uint objectId, ref Guid iid, [Out, MarshalAs(UnmanagedType.IUnknown)] out object obj);
        static Guid IID_IAccessible = new Guid("618736E0-3C3D-11CF-810C-00AA00389B71");

        /// <summary>지금 키보드 입력을 받는 창</summary>
        public static IntPtr FocusWindow()
        {
            IntPtr fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero) return IntPtr.Zero;
            uint pid;
            uint tid = Native.GetWindowThreadProcessId(fg, out pid);
            var gti = new Native.GUITHREADINFO();
            gti.cbSize = Marshal.SizeOf(gti);
            if (Native.GetGUIThreadInfo(tid, ref gti) && gti.hwndFocus != IntPtr.Zero) return gti.hwndFocus;
            return fg;
        }

        /// <summary>
        /// 캐럿 위치를 찾아서 done 을 UI 스레드에서 호출 (못 찾으면 null).
        /// 기본 캐럿이 있으면 바로, 아니면 백그라운드에서 접근성 정보로 찾음.
        /// </summary>
        static readonly uint OwnPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;

        /// <param name="strict">캐럿이 분명할 때만 (입력 위치 표시용): 숨긴 캐럿·입력칸이 아닌 요소·칸 테두리로 짐작한 자리는 버림</param>
        public static void Find(Control invoker, Action<Rectangle?> done, bool strict = false)
        {
            Rectangle r;
            bool found, hiddenSys = false;
            using (Dpi.PerMonitor())
            {
                found = Caret.TryGet(out r, strict);   // 실제 픽셀 좌표 (보조 모니터 대응)
                if (!found && strict) hiddenSys = Caret.TryGet(out r);   // 안 보이는 기본 캐럿만 있음 (Qt 등)
            }
            if (found) { done(r); return; }

            IntPtr focus = FocusWindow();
            uint pid;
            Native.GetWindowThreadProcessId(focus, out pid);
            if (focus == IntPtr.Zero || pid == OwnPid) { done(null); return; }   // 이 프로그램 창은 기본 캐럿으로 충분

            ThreadPool.QueueUserWorkItem(delegate
            {
                Rectangle? res = null;
                using (Dpi.PerMonitor())
                {
                    Rectangle? m = null, u = null;
                    try { m = FromMsaa(focus, strict); } catch { }
                    try { u = Uia.Caret(strict || (m != null && !hiddenSys)); } catch { }
                    // 숨긴 기본 캐럿이 있으면(Qt·크롬 계열) MSAA 가 그 자리를 줄 수 있어 혼자서는 안 씀 — UIA 와 같은 자리일 때 보정에만
                    if (hiddenSys) res = u.HasValue ? CaretMath.Refine(u.Value, m) : (Rectangle?)null;
                    else res = m.HasValue ? CaretMath.Refine(m.Value, u) : u;
                }
                try { invoker.BeginInvoke(done, res); } catch { }
            });
        }

        /// <param name="strict">안 보이는 캐럿은 버림. 측정: 크롬 계열은 입력칸 밖을 클릭한 뒤에도 옛 캐럿 자리를 주지만 상태에 STATE_SYSTEM_INVISIBLE 이 붙음 (입력칸 안이면 0)</param>
        static Rectangle? FromMsaa(IntPtr hwnd, bool strict)
        {
            object o;
            if (AccessibleObjectFromWindow(hwnd, 0xFFFFFFF8 /*OBJID_CARET*/, ref IID_IAccessible, out o) != 0 || o == null) return null;
            try
            {
                var acc = o as Accessibility.IAccessible;
                if (acc == null) return null;
                if (strict)
                {
                    object st = acc.get_accState(0);
                    if (!(st is int) || (((int)st) & 0x8000 /*STATE_SYSTEM_INVISIBLE*/) != 0) return null;
                }
                int l, t, w, h;
                acc.accLocation(out l, out t, out w, out h, 0 /*CHILDID_SELF*/);
                if ((w <= 0 && h <= 0) || (l == 0 && t == 0)) return null;
                return new Rectangle(l, t, Math.Max(1, w), Math.Max(1, h));
            }
            finally { Marshal.ReleaseComObject(o); }
        }

        /// <summary>지금 포커스된 입력칸의 화면 영역(실제 픽셀)을 백그라운드에서 물어서 done 을 UI 스레드에서 호출 (모르면 null)</summary>
        public static void FocusBounds(Control invoker, Action<Rectangle?> done)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                Rectangle? r = null;
                using (Dpi.PerMonitor()) { try { r = Uia.FocusBounds(); } catch { } }
                try { invoker.BeginInvoke(done, r); } catch { }
            });
        }

        /// <summary>UI Automation 은 처음 쓸 때만 불러옴 (안 쓰면 메모리를 차지하지 않음)</summary>
        static class Uia
        {
            public static Rectangle? FocusBounds()
            {
                AutomationElement el = AutomationElement.FocusedElement;
                if (el == null) return null;
                System.Windows.Rect b = el.Current.BoundingRectangle;   // (Qt 는 글꼴 크기 정보를 주지 않아서 칸 영역을 씀)
                if (b.IsEmpty || b.Width <= 0 || b.Height <= 0) return null;
                return new Rectangle((int)b.Left, (int)b.Top, (int)b.Width, (int)b.Height);
            }

            public static Rectangle? Caret(bool strict)
            {
                AutomationElement el = AutomationElement.FocusedElement;
                if (el == null || (strict && !Editable(el))) return null;   // 버튼·목록·카드·읽기 전용 페이지 등 글을 칠 수 없는 곳엔 캐럿이 없음
                object p;
                if (el.TryGetCurrentPattern(TextPattern.Pattern, out p))
                {
                    TextPatternRange[] sel = ((TextPattern)p).GetSelection();
                    if (sel != null && sel.Length > 0)
                    {
                        System.Windows.Rect[] rects = Valid(sel[0].GetBoundingRectangles());
                        if (rects.Length == 0)
                        {
                            // 글동 커서는 폭이 0 이라 영역이 안 나옴 → 바로 앞 글동의 오른쪽 끝을 캐럿으로 봄
                            TextPatternRange c = sel[0].Clone();
                            c.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -1);
                            rects = Valid(c.GetBoundingRectangles());
                        }
                        if (rects.Length > 0)
                        {
                            System.Windows.Rect rr = rects[rects.Length - 1];
                            // 접힌 선택(크롬 계열은 캐럿 자리에 폭 1 영역을 줌)은 왼쪽 끝이 캐럿, 앞 글자 영역이면 오른쪽 끝
                            return new Rectangle((int)(rr.Width <= 1.5 ? rr.Left : rr.Right), (int)rr.Top, 1, (int)Math.Max(1, rr.Height));
                        }
                    }
                }
                if (strict) return null;   // 글자 위치를 모르면 짐작해서 표시하지 않음
                // 글동 위치를 못 주는 입력칸이면 그 칸의 아래 왼쪽
                System.Windows.Rect b = el.Current.BoundingRectangle;
                if (!b.IsEmpty && b.Width > 0 && b.Height > 0 && b.Height < 400)
                    return new Rectangle((int)b.Left + 6, (int)b.Top, 1, (int)b.Height);
                return null;
            }

            /// <summary>egui(크래프트 애니띵 등)는 캐럿 영역을 NaN 으로 줄 때가 많음 → 정수로 바꾸면 화면 밖 좌표가 되어 표시가 사라지거나 깜빡였음</summary>
            static System.Windows.Rect[] Valid(System.Windows.Rect[] rs)
            {
                return Array.FindAll(rs ?? new System.Windows.Rect[0], r => !r.IsEmpty
                    && !double.IsNaN(r.Left) && !double.IsNaN(r.Top) && !double.IsNaN(r.Width) && !double.IsNaN(r.Height)
                    && !double.IsInfinity(r.Left) && !double.IsInfinity(r.Top) && !double.IsInfinity(r.Width) && !double.IsInfinity(r.Height)
                    && Math.Abs(r.Left) < 100000 && Math.Abs(r.Top) < 100000);
            }

            /// <summary>
            /// 글을 칠 수 있는 칸: 입력칸·문서 종류이고 읽기 전용이 아님.
            /// (Qt 는 목록 항목·카드도 '값 바꿀 수 있음'으로 알려서 그것만으로는 판단하지 않음)
            /// </summary>
            static bool Editable(AutomationElement el)
            {
                ControlType t = el.Current.ControlType;
                if (t != ControlType.Edit && t != ControlType.Document) return false;
                object v;
                return !el.TryGetCurrentPattern(ValuePattern.Pattern, out v) || !((ValuePattern)v).Current.IsReadOnly;
            }
        }
    }
}
