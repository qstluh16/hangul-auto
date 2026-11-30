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

        public static void Find(Control invoker, Action<Rectangle?> done)
        {
            Rectangle r;
            bool found;
            using (Dpi.PerMonitor()) found = Caret.TryGet(out r);   // 실제 픽셀 좌표 (보조 모니터 대응)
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
                    try { res = FromMsaa(focus); } catch { }
                    if (res == null) { try { res = Uia.Caret(); } catch { } }
                }
                try { invoker.BeginInvoke(done, res); } catch { }
            });
        }

        static Rectangle? FromMsaa(IntPtr hwnd)
        {
            object o;
            if (AccessibleObjectFromWindow(hwnd, 0xFFFFFFF8 /*OBJID_CARET*/, ref IID_IAccessible, out o) != 0 || o == null) return null;
            try
            {
                var acc = o as Accessibility.IAccessible;
                if (acc == null) return null;
                int l, t, w, h;
                acc.accLocation(out l, out t, out w, out h, 0 /*CHILDID_SELF*/);
                if ((w <= 0 && h <= 0) || (l == 0 && t == 0)) return null;
                return new Rectangle(l, t, Math.Max(1, w), Math.Max(1, h));
            }
            finally { Marshal.ReleaseComObject(o); }
        }

        /// <summary>UI Automation 은 처음 쓸 때만 불러옴 (안 쓰면 메모리를 차지하지 않음)</summary>
        static class Uia
        {
            public static Rectangle? Caret()
            {
                AutomationElement el = AutomationElement.FocusedElement;
                if (el == null) return null;
                object p;
                if (el.TryGetCurrentPattern(TextPattern.Pattern, out p))
                {
                    TextPatternRange[] sel = ((TextPattern)p).GetSelection();
                    if (sel != null && sel.Length > 0)
                    {
                        System.Windows.Rect[] rects = sel[0].GetBoundingRectangles();
                        if (rects.Length == 0)
                        {
                            // 글동 커서는 폭이 0 이라 영역이 안 나옴 → 바로 앞 글동의 오른쪽 끝을 캐럿으로 봄
                            TextPatternRange c = sel[0].Clone();
                            c.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -1);
                            rects = c.GetBoundingRectangles();
                        }
                        if (rects.Length > 0)
                        {
                            System.Windows.Rect rr = rects[rects.Length - 1];
                            return new Rectangle((int)rr.Right, (int)rr.Top, 1, (int)Math.Max(1, rr.Height));
                        }
                    }
                }
                // 글동 위치를 못 주는 입력칸이면 그 칸의 아래 왼쪽
                System.Windows.Rect b = el.Current.BoundingRectangle;
                if (!b.IsEmpty && b.Width > 0 && b.Height > 0 && b.Height < 400)
                    return new Rectangle((int)b.Left + 6, (int)b.Top, 1, (int)b.Height);
                return null;
            }
        }
    }
}
