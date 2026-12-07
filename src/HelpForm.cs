// 사용 설명서 창
using System;
using System.Drawing;
using System.Windows.Forms;

namespace HanEngAuto
{
    sealed class HelpForm : Form
    {
        readonly RichTextBox box = new RichTextBox();
        readonly TrayApp app;
        readonly float k;   // 이 창이 뜬 모니터의 배율
        Font fH1, fH2, fH3, fBody;
        static readonly Color Blue = Color.FromArgb(37, 99, 235);
        static readonly Color Text1 = Color.FromArgb(17, 24, 39);
        static readonly Color Text2 = Color.FromArgb(75, 85, 99);
        bool reopening;

        Font PxFont(float pt, FontStyle style = FontStyle.Regular)
        {
            return new Font("Malgun Gothic", pt * 96f / 72f * k, style, GraphicsUnit.Pixel);
        }

        /// <summary>반드시 Dpi.PerMonitor() 안에서 만들 것 (모니터별 배율 창)</summary>
        public HelpForm(TrayApp app, Point? center, Point? topLeft = null)
        {
            this.app = app;
            Point at = center ?? Cursor.Position;
            Rectangle wa = Screen.FromPoint(at).WorkingArea;
            k = Dpi.ScaleAt(at);
            fH1 = PxFont(15f, FontStyle.Bold); fH2 = PxFont(12f, FontStyle.Bold); fH3 = PxFont(10f, FontStyle.Bold); fBody = PxFont(9.75f);

            Text = AppInfo.Title + " - 사용 설명서";
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            Font = fBody;
            // 화면보다 크면 화면에 맞춤 (저해상도 대응), 크기 조절 가능
            ClientSize = new Size(Math.Min((int)(600 * k), wa.Width - 40), Math.Min((int)(720 * k), wa.Height - 60));
            MinimumSize = new Size(Math.Min((int)(420 * k), wa.Width), Math.Min((int)(400 * k), wa.Height));
            Padding = new Padding((int)(18 * k), (int)(12 * k), (int)(6 * k), (int)(12 * k));
            Location = Dpi.Place(wa, Size, topLeft);
            BackColor = Color.White;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            box.Dock = DockStyle.Fill;
            box.ReadOnly = true;
            box.BorderStyle = BorderStyle.None;
            box.BackColor = Color.White;
            box.DetectUrls = false;
            box.TabStop = false;
            Controls.Add(box);
            // 창을 먼저 만든 뒤 글을 넣음. 글을 먼저 넣으면 글상자가 창보다 먼저(배율 방식이 다른 임시 부모 아래) 만들어져서
            // 모니터별 배율 창으로 옮겨지지 못하고, 설명서가 하얀 빈 창으로 보였음
            IntPtr created = Handle;
            Build();
            box.SelectionStart = 0;
            box.ScrollToCaret();
        }

        /// <summary>배율이 다른 모니터로 옮기면 그 배율로 다시 만들어서 띄움. 끌어서 옮기는 중이면 놓은 자리에 (MainForm 과 같음)</summary>
        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case 0x0231: /*WM_ENTERSIZEMOVE*/ moving = true; break;
                case 0x0232: /*WM_EXITSIZEMOVE*/
                    moving = false;
                    if (dpiPending && !reopening)
                    {
                        dpiPending = false;
                        Rectangle b = Bounds;
                        if (Math.Abs(Dpi.ScaleAt(new Point(b.Left + b.Width / 2, b.Top + b.Height / 2)) - k) > 0.01f) Reopen(b);
                    }
                    break;
                case 0x02E0: /*WM_DPICHANGED*/
                    if (reopening) return;
                    if (moving) { dpiPending = true; return; }
                    Reopen(((Native.RECT)System.Runtime.InteropServices.Marshal.PtrToStructure(m.LParam, typeof(Native.RECT))).ToRectangle());
                    return;
            }
            base.WndProc(ref m);
        }
        bool moving, dpiPending;

        void Reopen(Rectangle r)
        {
            reopening = true;
            var center = new Point(r.Left + r.Width / 2, r.Top + r.Height / 2);
            var topLeft = r.Location;
            BeginInvoke((MethodInvoker)delegate { app.ReopenHelp(center, topLeft); });
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            box.SelectionStart = 0;   // 화면에 뜬 뒤에 맨 위로 (띄우기 전에 하면 중간부터 보였음)
            box.SelectionLength = 0;
            box.ScrollToCaret();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            foreach (Font f in new[] { fH1, fH2, fH3, fBody }) if (f != null) f.Dispose();
        }

        void Add(string text, Font f, Color c, int indent = 0, int after = 0)
        {
            box.SelectionStart = box.TextLength;
            box.SelectionFont = f;
            box.SelectionColor = c;
            box.SelectionIndent = (int)(indent * k);
            box.SelectionHangingIndent = indent > 0 ? (int)(14 * k) : 0;
            box.AppendText(text + "\n" + (after > 0 ? new string('\n', after) : ""));
        }

        void H1(string t) { Add(t, fH1, Blue, 0, 0); }
        void H2(string t) { Add("", fBody, Text1); Add(t, fH2, Text1); }
        void H3(string t) { Add(t, fH3, Text1); }
        void P(string t) { Add(t, fBody, Text2); }
        void B(string t) { Add("•  " + t, fBody, Text2, 12); }
        void Gap() { Add("", fBody, Text2); }

        void Build()
        {
            H1("한영 자동 전환 사용 설명서");
            P("한/영 모드를 잘못 둔 채 타이핑했을 때 단어를 자동으로 고쳐 주는 프로그램입니다. Windows 의 모든 프로그램(메모장, 브라우저, 카카오톡 등)에서 동작합니다.");

            H2("1. 기본 사용법");
            B("영문 상태에서 'dkssud' 처럼 치고 Space(또는 Enter, . , ? !)를 누르면 '안녕'으로 바뀌고 한글 모드로 바뀝니다.");
            B("한글 상태에서 'ㅗ디ㅣㅐ' 처럼 치고 Space 를 누르면 'hello'로 바뀌고 영문 모드로 바뀝니다.");
            B("잘못 바뀌었으면 바로 되돌리기 키(기본 Backspace)를 누르세요. 원래 글자와 원래 모드로 돌아갑니다.");
            B("자동으로 안 바뀌는 단어는 '지금 바로 변환' 키로 직접 바꿀 수 있습니다. (단축키 탭에서 지정)");
            B("이미 친 문장 전체가 잘못됐으면 드래그로 선택하고 '선택한 글 변환' 키를 누르세요.");
            B("띄어쓰기 없이 바꾸고 싶으면(스피드 퀴즈 답 등) Space 대신 Enter 를 누르세요. 바꾼 뒤 그대로 Enter 가 입력됩니다.");

            H2("2. 트레이 아이콘");
            B("가 (파랑): 지금 한글 모드 · A (진회색): 지금 영문 모드");
            B("! (주황): 자동 일시 정지됨 — 안티치트·전체 화면·지정한 프로그램이 감지되어 완전히 멈춤 · II (빨강): 일시 정지");
            B("- (회색): 한국어 입력기가 아닌 창이라 동작하지 않음");
            B("아이콘을 클릭하면 설정 창, 오른쪽 클릭하면 메뉴(일시 정지, 사용 설명서, 종료)가 열립니다. 설정 창을 닫아도 트레이에서 계속 동작합니다.");

            H2("3. 설정 - 변환 탭");
            H3("자동 한/영 변환");
            P("이 기능 전체를 켜고 끕니다. 꺼도 단축키, Caps Lock, 커서 숨기기 같은 다른 기능은 동작합니다.");
            H3("판단 민감도");
            B("신중: 확실할 때만 바꿉니다. 한 글자 단어(아, 네)는 바꾸지 않고, 한글 상태에서는 영어 단어 목록에 있는 단어만 영어로 바꿉니다.");
            B("보통 (기본): 대부분의 경우에 알맞습니다.");
            B("적극: 애매해도 바꿉니다. 드문 글자, 짧은 단어도 바꿉니다. 잘못 바뀌는 일이 늘 수 있습니다.");
            H3("끝에 붙은 숫자·기호는 빼고 판단");
            P("dkssud123, dkssud~ 처럼 단어 끝의 숫자와 ~ ^ 는 그대로 두고 앞부분만 판단합니다. (→ 안녕123)");
            H3("앞 단어도 다시 검사");
            P("단어가 바뀌면 바로 앞의 안 바뀐 단어(최대 4개)도 기준을 낮춰서 다시 봅니다. 예: 'rk dkssud' 에서 'rk' 는 한 글자라 안 바뀌었다가, 다음 단어가 '안녕'으로 바뀔 때 '가'로 같이 바뀝니다. 한글 상태에서 'go to school' 을 쳤다면 '해 새' 도 'go to' 로 같이 바뀝니다. 띄어쓰기로 이어진 단어만 보고, 문장부호를 치거나 띄어쓰기를 지우거나 클릭하면 거기서 끊깁니다.");
            H3("입력칸을 옮겨도 한/영 유지");
            P("Windows 는 입력칸마다 한/영 상태를 따로 기억해서, 다른 칸을 클릭만 해도 한/영이 바뀐 것처럼 보입니다. 켜 두면 마지막에 쓰던 상태로 맞춥니다. 창을 옮긴 뒤 1.5초 동안은, 한/영 키를 누르지 않았는데 창이 스스로 영어로 되돌려도(브라우저·메신저에서 흔함) 다시 맞춥니다. '마지막에 쓰던 상태'는 실제로 글자를 치거나 한/영 키를 누른 곳에서만 기억합니다(버튼·목록·웹 페이지 빈 곳은 늘 영어로 읽혀서 기억하지 않음).");
            P("설정·계산기 같은 Windows 기본 앱(UWP)과 시작 메뉴 검색은 한/영 상태를 바깥에서 읽을 수 없어서 건드리지 않습니다. 그 창에서는 한/영 유지·자동 변환·입력 위치 표시가 동작하지 않습니다.");
            H3("한국어 입력기 지키기");
            P("이 프로그램은 '한국어(Microsoft 입력기)'에서만 동작합니다. Windows 가 영어(미국) 자판 같은 다른 입력기로 바꿔 버렸을 때:");
            B("끄기: 아무것도 하지 않습니다.");
            B("알려 주기 (기본): 창마다 한 번 '한국어 입력기가 아니에요' 알림을 띄웁니다. Win + Space 로 한국어를 고르면 됩니다.");
            B("자동으로 되돌리기: 창마다 한 번 한국어 입력기로 바꿉니다. 그 창에서 다시 다른 입력기로 바꾸면 그대로 둡니다.");
            H3("Windows 시작 시 실행");
            P("로그인하면 트레이에서 조용히 시작합니다. Windows 시작 프로그램 목록에 등록합니다. 작업 관리자 → 시작 앱(또는 설정 → 앱 → 시작프로그램)에서 '사용 안 함'으로 바뀌면 이 스위치도 꺼진 것으로 보이고, 여기서 다시 켜면 그 목록에서도 '사용'으로 돌아갑니다. 등록하는 것은 받은 exe 가 아니라 %LOCALAPPDATA%\\HanEngAuto 에 둔 사본이라, 받은 exe 를 옮기거나 지우거나 새 버전으로 바꿔도 로그인 때 실행됩니다(사본은 마지막으로 연 버전으로 새로 고침).");
            H3("관리자 권한으로 실행");
            P("관리자 권한으로 실행된 프로그램(예: '관리자 권한으로 실행'을 켠 디스코드·게임 런처) 창에서는 Windows 가 막아서 이 프로그램이 동작하지 못합니다. 켜면 관리자 권한으로 실행해서 그런 창에서도 동작합니다. 실행할 때마다(로그인 때 자동 실행 포함) Windows 확인 창이 뜨고, '아니요'를 누르면 일반 권한으로 실행됩니다.");
            H3("창을 닫아도 트레이에서 계속 실행");
            P("켜져 있으면(기본) 설정 창을 닫아도 화면 오른쪽 아래 트레이에서 계속 동작합니다. 끄면 설정 창을 닫을 때 프로그램도 완전히 종료됩니다. 트레이 아이콘 오른쪽 클릭 → 종료로도 끌 수 있습니다.");

            H2("4. 설정 - 단축키 탭");
            H3("단축키 지정 방법 (게임 키 설정과 같은 방식)");
            B("기능마다 단축키를 여러 개 등록할 수 있습니다. 예: '지금 바로 변환' 에 Ctrl + Shift + Z 와 Alt + Z 를 함께.");
            B("'+ 추가' 칸을 클릭하면 '키를 누르세요'로 바뀝니다. 그때 쓰고 싶은 키나 조합을 누르면 바로 등록됩니다.");
            B("등록된 키를 클릭하면 다른 키로 바꿀 수 있고, 옆의 빨간 '삭제' 버튼은 그 키를 지웁니다. 키를 입력받는 중에 창의 빈 곳을 클릭하면 취소됩니다 (Esc 도 키로 지정할 수 있습니다).");
            B("Ctrl + Backspace, Alt + Q, F2, Pause, 한자 키처럼 조합이나 키 하나를 쓸 수 있습니다.");
            B("Shift·Ctrl·Alt 를 하나만 눌렀다 떼면 그 키 하나로 지정됩니다. (예: 오른쪽 Ctrl) 다른 키와 함께 누를 때는 동작하지 않습니다.");
            B("글자·숫자·Space·Enter 처럼 입력에 쓰는 키는 Ctrl 이나 Alt 와 함께만 지정할 수 있습니다.");
            B("한/영 키(오른쪽 Alt)도 지정할 수 있습니다. 바꿀 단어가 있으면 그 기능을 하고, 할 일이 없으면 평소처럼 한/영만 전환합니다. 예: '지금 바로 변환' 을 한/영 키로 두면, dkssud 를 친 직후 한/영 키를 누를 때 '안녕'으로 바뀌고, 그 밖에는 그냥 한/영 키입니다.");
            B("여러 기능에 같은 키를 지정해도 됩니다. 누르면 그때 할 수 있는 것 하나만 합니다: 되돌리기(방금 바뀐 단어가 있을 때) → 지금 바로 변환(바꿀 단어가 있을 때) → 선택한 글 변환. 단, 선택한 글 변환은 Ctrl+C 로 글을 가져오므로, 선택한 글이 없을 때 줄 전체를 복사하는 프로그램(VS Code 등)에서는 그 줄이 바뀔 수 있습니다.");
            H3("자동 변환 키");
            P("이 키를 치면 방금 친 단어를 검사해서 고칩니다. 기본은 Space 와 Enter 입니다. 다른 키를 더하거나 빼도 됩니다. F2, Ctrl + Enter 처럼 글자를 입력하지 않는 키는 단어를 고친 뒤 그 키를 그대로 보냅니다 (예: 채팅창에서 Ctrl + Enter 로 보내기 전에 고치기).");
            H3("문장부호·Tab 에서도 변환");
            P("문장부호나 Tab 을 칠 때도 고칩니다. 기본은 . , ? ! ; : 와 닫는 괄호 ) ] }, Tab 입니다. (예: dkssud? → 안녕?, (dkssud) → (안녕)) 모두 지우면 이 기능이 꺼집니다.");
            H3("자동 변환 취소 키");
            P("단어를 치는 중에 누르면 그 단어는 친 그대로 두고, 다음에 Space 를 쳐도 바꾸지 않습니다. 기본은 Esc 입니다. Esc 는 원래 기능(창 닫기 등)도 그대로 하고, 다른 키로 지정하면 그 키는 이 기능에만 씁니다.");
            H3("지금 바로 변환 키");
            P("치던 단어, 또는 방금 띄어쓴 단어를 판단 없이 반대로 바꿉니다. 영어 단어 목록에 없는 단어도 바꿀 수 있습니다. 예: 한글 상태에서 'ㅑㅔㅁㅇ' → 키 → 'ipad'");
            H3("선택한 글 변환 키");
            P("드래그로 선택한 글을 통째로 바꿉니다. 한글이 섞여 있으면 한글 → 영문 자판, 없으면 영문 → 한글로 바꿉니다. 숫자·기호·띄어쓰기는 그대로 둡니다. 잠깐 클립보드를 쓰지만 끝나면 원래 클립보드 내용으로 되돌립니다.");
            H3("되돌리기 키");
            P("변환 직후에 누르면 원래 글자와 원래 한/영 모드로 돌아갑니다. Enter·Tab 으로 바뀐 경우는 되돌릴 수 없습니다(이미 보냈을 수 있어서).");
            H3("되돌린 단어 자동으로 예외 추가 / 저장할 횟수");
            P("켜면 되돌린 단어는 이번 실행 동안 다시 바꾸지 않고, 같은 단어를 정해 둔 횟수만큼 되돌리면 '바꾸지 않을 단어'로 영구 저장합니다. 기본은 꺼져 있습니다.");
            H3("연습장");
            P("변환과 단축키를 시험해 볼 수 있는 입력칸입니다.");

            H2("5. 설정 - 표시 탭");
            H3("변환 알림");
            P("바뀔 때 바꾼 단어 바로 아래에 'dkssud → 안녕' 을 잠깐 보여줍니다. 입력 위치를 알려 주지 않는 프로그램에서는 마우스 커서 옆에 뜹니다. 오른쪽 위 X 를 누르면 방금 바뀐 것을 되돌립니다(띄어쓰기는 그대로). 그 뒤로 글자를 더 쳤으면 되돌리지 않습니다. 마우스를 올려 두면 사라지지 않습니다.");
            H3("입력 중 미리보기");
            P("단어를 치는 동안, Space 를 누르면 어떻게 바뀔지 치고 있는 단어 바로 아래에 미리 보여줍니다. 바뀌지 않을 단어면 나타나지 않습니다. 미리보기를 누르면 Space 를 치지 않아도 바로 바뀌고, 오른쪽 위 X 를 누르면 지금 치는 단어는 Space 를 쳐도 바뀌지 않습니다. 변환 알림과 동시에 뜨면 겹치지 않게 아래(자리가 없으면 위)에 뜹니다.");
            H3("입력 위치 옆 한/영 표시");
            P("글자를 치는 자리(깜빡이는 I 커서) 바로 아래에 지금 상태를 계속 보여줍니다. 기본은 '한' / 'A' 아이콘, 간소화는 작은 색 점(한글 파랑 · 영문 회색), 맥 스타일은 맥처럼 작은 둥근 상자에 '한' / 'A' 입니다. 클릭은 아래로 통과해서 입력·선택을 방해하지 않습니다.");
            B("타자를 치면 맥처럼 끌려가듯 부드럽게 따라가고(0.15초 정도), 한/영이 바뀌면 바로 바뀝니다.");
            B("변환 알림이나 입력 중 미리보기와 겹치면 캐럿 위로 비키고, 위도 겹치면 그동안 잠깐 숨습니다.");
            B("메모장·워드 같은 일반 프로그램은 입력 위치를 바로 알 수 있습니다. 브라우저 등은 글자를 치거나 클릭할 때 접근성 정보로 다시 찾습니다(계속 물으면 그 프로그램이 느려질 수 있어서).");
            B("입력 위치를 알려 주지 않는 프로그램(게임, 일부 Windows 기본 앱, 터미널 등)과 비밀번호 칸에서는 보이지 않습니다.");
            H3("최근 변환 기록");
            P("버튼을 눌러야 보입니다. 잘못 바뀐 단어를 골라 '앞으로 바꾸지 않기'를 누르면 바꾸지 않을 단어에 추가됩니다.");

            H2("6. 설정 - 단어 목록 탭");
            H3("바꾸지 않을 단어 (예외)");
            P("자동으로 바꾸지 않습니다. 남길 단어를 그대로 적으면 목록에 '넵 ×→ spq'(빨간 X 화살표: 넵을 spq 로 바꾸지 않음)처럼 보입니다. 영어로 남길 단어(rock)와 한글로 남길 단어(안녕) 모두 넣을 수 있습니다. 같은 키를 누르면 영문으로는 dkssud, 한글로는 안녕이 되므로 둘은 같은 단어로 취급됩니다.");
            H3("항상 바꿀 단어");
            P("원래는 안 바뀌던 단어를 바뀌게 합니다. 치는 모습 그대로 적으세요. dot 을 넣으면 영문 상태에서 dot 을 쳐도 앳으로, go 를 넣으면 go 가 해로 바뀝니다. 목록에는 'dot → 앳' 처럼 치는 모습 → 바뀐 뒤 모습이 화살표로 보입니다. 같은 단어는 두 목록 중 한 곳에만 들어갑니다.");

            H2("7. 설정 - 키보드·마우스 탭");
            H3("Caps Lock 자동으로 끄기");
            P("Caps Lock 을 자동으로 끕니다(기본 꺼짐). 켜면 아래 두 가지를 따로 켜고 끌 수 있습니다.");
            B("시간이 지나면 끄기 (기본 켜짐): Caps Lock 이 켜진 뒤 정해진 시간(기본 5초) 동안 대문자를 치지 않으면 끕니다. 대문자를 칠 때마다 시간을 다시 셉니다.");
            B("한글을 치면 끄기 (기본 켜짐): 한글 상태인데 Caps Lock 이 켜져 있으면 글자가 영어 대문자로 찍힙니다. 이때 글자를 치면 Caps Lock 을 바로 끄고 그 글자는 한글로 들어갑니다. 영문 상태에서는 끄지 않습니다.");
            H3("마우스를 멈추면 / 키보드 입력 시 커서 숨기기");
            P("마우스를 정해진 시간 동안 움직이지 않거나 글자를 치기 시작하면 마우스 커서를 숨깁니다. 마우스를 움직이거나 클릭하면 바로 다시 나타납니다. 게임·그림 프로그램처럼 직접 커서를 그리는 프로그램에서는 숨겨지지 않을 수 있습니다.");

            H2("8. 설정 - 자동 일시 정지 탭");
            P("키보드 후킹과 키 입력 보내기는 매크로 프로그램도 쓰는 방식이라 일부 안티치트가 싫어할 수 있습니다. 그래서 아래 경우에는 후킹을 완전히 해제해 프로그램을 끈 것과 같은 상태가 됩니다. 감지가 풀리면 3~4초 안에 자동으로 다시 켜집니다.");
            B("안티치트 감지 시 완전히 멈추기 (권장): Vanguard, EasyAntiCheat, BattlEye, FACEIT, nProtect, BlackCipher, XIGNCODE 등이 실행 중일 때");
            B("전체 화면 프로그램에서 멈추기: 제목 표시줄 없이 화면 전체를 덮는 창(게임 등)이 앞에 있을 때");
            B("윈도우가 아는 게임에서 멈추기 (기본 켜짐): 윈도우 게임 바가 게임으로 기억해 둔 프로그램이 앞에 있을 때. 따로 적지 않아도 됩니다. 탭에 지금 몇 개를 아는지 나옵니다.");
            B("직접 지정할 프로그램: 실행 파일 이름(예: MapleStory.exe)을 적어 두면 그 프로그램이 앞에 있을 때. '실행 중에서 고르기' 를 누르면 지금 켜져 있는 프로그램 목록에서 체크해서 넣을 수 있습니다(그 게임을 먼저 실행해 두세요).");
            P("탭 위쪽에서 지금 후킹이 실제로 켜졌는지/해제됐는지 볼 수 있고, '시험 (5초)' 버튼으로 멈췄다가 다시 켜지는 걸 확인할 수 있습니다. 이 프로그램은 게임 프로세스를 열거나 메모리를 읽고 쓰지 않으며, DLL 주입이나 드라이버를 쓰지 않습니다. 그래도 100% 보장은 할 수 없으니 안티치트가 있는 게임을 할 때 걱정되면 트레이에서 종료하세요.");

            H2("9. 위쪽 버튼");
            B("사용 설명서: 이 창을 엽니다.");
            B("백업·복원: 설정, 단어 목록, 단축키를 파일 하나로 저장하거나, 저장한 파일에서 가져옵니다. 다른 PC 로 옮길 때 쓰세요.");
            B("오른쪽 스위치: 프로그램 전체를 켜고 끕니다(일시 정지).");

            H2("10. 자주 묻는 질문");
            H3("자동으로 안 바뀌어요");
            B("트레이 아이콘이 '-' 면 한국어 입력기가 아닌 창입니다. Win + Space 로 한국어를 고르세요.");
            B("관리자 권한으로 실행된 프로그램 안에서는 Windows 가 막아서 동작하지 않습니다(트레이 아이콘에 마우스를 올리면 '관리자 권한 창'이라고 나옴). 그 프로그램의 '관리자 권한으로 실행'을 끄거나(실행 파일 → 속성 → 호환성), 이 프로그램도 관리자 권한으로 실행하세요. 디스코드는 게임 오버레이 때문에 이 옵션이 켜져 있는 경우가 있습니다.");
            B("영어 단어 목록에 있는 단어(go, the 등)는 영문 상태에서 한글로 바꾸지 않습니다. '항상 바꿀 단어'에 넣거나 '지금 바로 변환' 키를 쓰세요.");
            B("단어 중간에 Backspace 로 앞 글자까지 지웠거나, 숫자·기호가 섞이면 안전을 위해 바꾸지 않습니다.");
            H3("잘못 바뀌어요");
            B("바로 되돌리기 키를 누르고, 자주 그러는 단어는 '바꾸지 않을 단어'에 넣으세요.");
            B("전체적으로 너무 자주 바뀌면 판단 민감도를 '신중'으로 바꾸세요.");
            H3("게임할 때 괜찮나요?");
            B("자동 일시 정지 탭의 기능이 켜져 있으면 안티치트나 전체 화면 프로그램이 감지될 때 후킹을 완전히 해제합니다. 윈도우가 게임으로 아는 프로그램도 자동으로 멈춥니다. 그래도 안 멈추는 게임은 '직접 지정할 프로그램'의 '실행 중에서 고르기'로 넣어 두세요.");
            H3("비밀번호 칸에서는요?");
            B("비밀번호 칸(글자가 ●로 가려지는 칸)에서는 변환·미리보기·되돌리기·단축키를 모두 하지 않고, 친 글자를 기억하지도 않습니다. 일반 Windows 입력칸과 브라우저(크롬·엣지·파이어폭스 등)의 비밀번호 칸을 알아봅니다.");
            B("비밀번호 칸이라고 알려 주지 않는 일부 프로그램에서는 알아보지 못할 수 있습니다. 그런 곳에서 비밀번호가 바뀌면 트레이에서 잠깐 일시 정지하세요.");
            H3("백신(Windows 보안)이 프로그램을 지웠어요");
            B("키보드 후킹과 키 입력 보내기는 키로거·매크로도 쓰는 방식이라 오탐이 날 수 있습니다. Windows 보안 → 바이러스 및 위협 방지 → 보호 기록에서 이 프로그램 항목을 열고 '작업 → 복원'을 누르세요. 이 프로그램은 인터넷에 연결하지 않고, 입력한 내용을 저장하거나 보내지 않습니다.");
            Gap();
        }
    }
}
