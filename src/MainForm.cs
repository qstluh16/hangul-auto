// 설정 창 UI
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace HanEngAuto
{
    /// <summary>둥근 on/off 스위치</summary>
    sealed class Toggle : Control
    {
        bool on;
        public Color OnColor = Art.Blue;
        public Color OffColor = Color.FromArgb(203, 213, 225);
        public event EventHandler CheckedChanged;

        public Toggle()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Size = new Size(46, 26);
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        public bool Checked
        {
            get { return on; }
            set { if (on == value) return; on = value; Invalidate(); if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty); }
        }

        /// <summary>이벤트 없이 값만 맞춤</summary>
        public void Set(bool value) { if (on != value) { on = value; Invalidate(); } }

        protected override void OnClick(EventArgs e) { Focus(); Checked = !Checked; base.OnClick(e); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space) Checked = !Checked; base.OnKeyDown(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        // 부모 배경(그라데이션 등)을 그대로 비치게 함
        /// <summary>부모의 바탕만 그리는 함수 (있으면 부모 전체 대신 이것만 그림 → 부모 글자가 비쳐 그려지는 문제 방지)</summary>
        public Action<Graphics> BackgroundPainter;

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (Parent == null) { base.OnPaintBackground(e); return; }
            GraphicsState st = e.Graphics.Save();
            e.Graphics.TranslateTransform(-Left, -Top);
            if (BackgroundPainter != null) { BackgroundPainter(e.Graphics); e.Graphics.Restore(st); return; }
            var pe = new PaintEventArgs(e.Graphics, new Rectangle(Left, Top, Width, Height));
            InvokePaintBackground(Parent, pe);
            InvokePaint(Parent, pe);
            e.Graphics.Restore(st);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float h = Height - 2, w = Width - 2;
            using (var path = new GraphicsPath())
            {
                path.AddArc(1, 1, h, h, 90, 180);
                path.AddArc(1 + w - h, 1, h, h, 270, 180);
                path.CloseFigure();
                using (var b = new SolidBrush(Enabled ? (on ? OnColor : OffColor) : Color.FromArgb(226, 232, 240))) g.FillPath(b, path);
                if (Focused) using (var p = new Pen(Color.FromArgb(120, OnColor), 1.5f)) g.DrawPath(p, path);
            }
            float k = h - 6;
            float x = on ? 1 + w - k - 3 : 4;
            using (var shadow = new SolidBrush(Color.FromArgb(40, 0, 0, 0))) g.FillEllipse(shadow, x, 4.5f, k, k);
            g.FillEllipse(Brushes.White, x, 4, k, k);
        }
    }

    sealed class MainForm : Form
    {
        static readonly Color Bg = Color.FromArgb(246, 247, 249);
        static readonly Color CardBg = Color.White;
        static readonly Color Text1 = Color.FromArgb(17, 24, 39);
        static readonly Color Text2 = Color.FromArgb(100, 116, 139);
        static readonly Color LineC = Color.FromArgb(229, 231, 235);
        static readonly Color Green = Color.FromArgb(22, 163, 74);

        const int W = 540, H = 720, PageTop = 136;
        readonly TrayApp app;
        float k = 1f;   // 화면 배율 (DPI / 96)

        // 글꼴은 창이 뜬 모니터의 배율에 맞춰 픽셀 단위로 만듦 (모니터마다 배율이 달라도 글자가 칸에 맞음)
        Font fBase, fBold, fSmall, fTitle, fVer, fInput, fWord;
        public int CurrentPage;

        Font PxFont(float pt, FontStyle style = FontStyle.Regular)
        {
            return new Font("Malgun Gothic", pt * 96f / 72f * k, style, GraphicsUnit.Pixel);
        }

        Panel header;
        Toggle tMaster, tConvert, tTail, tNotify, tCaps, tKeep, tStartup, tAdmin, tCloseTray, tLearn, tHideIdle, tHideTyping, tAc, tFs, tRecheck, tPreview, tCapsTimer, tCapsHangul, tWinGames;
        ComboBox cbLevel, cbImeGuard, cbCaretMark;
        Label lblDiag;
        TextBox txtForce;
        ListBox lstForce;
        readonly List<string> forceItems = new List<string>();
        KeyList klUndo, klConvert, klSel, klTrigger, klCancel, klPunct;
        NumericUpDown numLearn, numIdle, numCaps;
        readonly List<Label> navs = new List<Label>();
        readonly List<Panel> pages = new List<Panel>();
        Panel navLine;
        Label lblGuard, lblGuardDetail;
        Panel guardDot;
        TextBox txtGames, txtWord;
        ListBox lstRecent, lstIgnore;
        readonly List<string> ignoreKeys = new List<string>();
        int shownRecent = -1, shownIgnore = -1;
        AppState shownState = (AppState)(-1);
        string shownReason = "";
        bool loading;

        /// <summary>
        /// 반드시 Dpi.PerMonitor() 안에서 만들 것 → 창이 "모니터별 배율" 창이 되어 어느 모니터에서도 선명하게 보임.
        /// </summary>
        /// <param name="page">처음 보여줄 탭</param>
        /// <param name="center">이 점이 있는 모니터 가운데에 띄움 (null 이면 마우스가 있는 모니터)</param>
        /// <param name="topLeft">있으면 가운데 대신 창 왼쪽 위를 여기에 (모니터를 옮겨 다시 만들 때)</param>
        public MainForm(TrayApp app, int page = 0, Point? center = null, Point? topLeft = null)
        {
            this.app = app;
            Point at = center ?? Cursor.Position;
            Rectangle wa = Screen.FromPoint(at).WorkingArea;
            k = Dpi.ScaleAt(at);
            fBase = PxFont(9f); fBold = PxFont(9.5f, FontStyle.Bold); fSmall = PxFont(8.25f);
            fTitle = PxFont(14f, FontStyle.Bold); fVer = PxFont(8.25f, FontStyle.Bold); fInput = PxFont(11f); fWord = PxFont(10f);

            AutoScaleMode = AutoScaleMode.None;   // 배치는 96dpi 기준으로 하고 아래에서 직접 확대
            Text = AppInfo.Title;
            Font = fBase;
            BackColor = Bg;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.Manual;
            ClientSize = new Size(W, H);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            BuildHeader();
            BuildNav(new[] { "변환", "단축키", "표시", "단어 목록", "키보드·마우스", "자동 일시 정지" });
            pages.Add(BuildConvertPage());
            pages.Add(BuildHotkeyPage());
            pages.Add(BuildDisplayPage());
            pages.Add(BuildWordsPage());
            pages.Add(BuildMousePage());
            pages.Add(BuildGamePage());
            foreach (var p in pages) Controls.Add(p);

            if (k != 1f) Scale(new SizeF(k, k));

            // 화면이 작으면(저해상도 노트북 등) 창을 화면 안에 맞추고 스크롤로 봄
            Size full = ClientSize;
            int frameW = Width - ClientSize.Width, frameH = Height - ClientSize.Height;
            if (full.Width + frameW > wa.Width || full.Height + frameH > wa.Height)
            {
                AutoScroll = true;
                AutoScrollMinSize = full;
                ClientSize = new Size(Math.Min(full.Width + SystemInformation.VerticalScrollBarWidth, wa.Width - frameW),
                                      Math.Min(full.Height, wa.Height - frameH));
            }
            Location = Dpi.Place(wa, Size, topLeft);

            SelectPage(Math.Max(0, Math.Min(page, pages.Count - 1)));
            LoadValues();
            RefreshAll();
        }

        /// <summary>
        /// 배율이 다른 모니터로 옮기면 그 배율로 다시 만들어서 띄움 (같은 탭, 같은 자리).
        /// 끌어서 옮기는 중이면 놓을 때까지 기다렸다가 놓은 자리에 다시 만듦
        /// (전에는 경계를 넘는 순간 다시 만들면서 그 모니터 가운데로 옮겨 가 '순간이동'했음)
        /// </summary>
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
                        // 끄는 도중 원래 모니터로 되돌아왔으면 다시 만들 필요 없음
                        Rectangle b = Bounds;
                        if (Math.Abs(Dpi.ScaleAt(new Point(b.Left + b.Width / 2, b.Top + b.Height / 2)) - k) > 0.01f) Reopen(b);
                    }
                    break;
                case 0x02E0: /*WM_DPICHANGED*/
                    if (reopening) return;
                    if (moving) { dpiPending = true; return; }   // 끄는 동안은 크기를 그대로 두고 따라오게 함
                    Reopen(((Native.RECT)Marshal.PtrToStructure(m.LParam, typeof(Native.RECT))).ToRectangle());
                    return;
            }
            base.WndProc(ref m);
        }
        bool reopening, moving, dpiPending;

        void Reopen(Rectangle r)
        {
            reopening = true;
            var center = new Point(r.Left + r.Width / 2, r.Top + r.Height / 2);
            var topLeft = r.Location;
            int page = CurrentPage;
            BeginInvoke((MethodInvoker)delegate { app.ReopenWindow(page, center, topLeft); });
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            foreach (Font f in new[] { fBase, fBold, fSmall, fTitle, fVer, fInput, fWord }) if (f != null) f.Dispose();
        }

        void LoadValues()
        {
            loading = true;
            Settings s = app.S;
            tConvert.Set(s.AutoConvert);
            tTail.Set(s.TailIgnore);
            tNotify.Set(s.Notify);
            tCaps.Set(s.CapsAuto);
            tCapsTimer.Set(s.CapsTimer);
            tCapsHangul.Set(s.CapsHangul);
            numCaps.Value = s.CapsSec;
            UpdateCapsEnabled();
            tKeep.Set(s.KeepMode);
            tStartup.Set(TrayApp.IsStartup());
            tAdmin.Set(s.RunAsAdmin);
            tCloseTray.Set(s.CloseToTray);
            klUndo.Keys = s.UndoKeys;
            klConvert.Keys = s.ConvertKeys;
            klSel.Keys = s.SelKeys;
            klTrigger.Keys = s.TriggerKeys;
            klCancel.Keys = s.CancelKeys;
            klPunct.Keys = s.PunctKeys;
            cbLevel.SelectedIndex = s.Level;
            cbImeGuard.SelectedIndex = s.ImeGuard;
            cbCaretMark.SelectedIndex = s.CaretMark;
            tRecheck.Set(s.Recheck);
            tPreview.Set(s.Preview);
            tLearn.Set(s.LearnUndo);
            numLearn.Value = s.LearnCount;
            numLearn.Enabled = s.LearnUndo;
            tHideIdle.Set(s.HideIdle);
            numIdle.Value = s.HideIdleSec;
            numIdle.Enabled = s.HideIdle;
            tHideTyping.Set(s.HideTyping);
            tAc.Set(s.AcGuard);
            tFs.Set(s.FullscreenGuard);
            tWinGames.Set(s.WinGames);
            var games = new List<string>(s.Games);
            games.Sort();
            txtGames.Text = string.Join("\r\n", games.ConvertAll(g => g + ".exe"));
            loading = false;
        }

        void Save() { if (!loading) app.S.Save(); }

        // 창을 닫으면 창만 해제되고 프로그램은 트레이에서 계속 동작 (메모리 절약)

        // ── 헤더 ──
        void BuildHeader()
        {
            header = new DoubleBufferedPanel { Location = new Point(0, 0), Size = new Size(W, 92) };
            header.Paint += PaintHeader;
            Controls.Add(header);

            tMaster = new Toggle { Location = new Point(W - 70, 33), OnColor = Green, OffColor = Color.FromArgb(120, 255, 255, 255), BackgroundPainter = PaintHeaderBackground };
            tMaster.CheckedChanged += delegate { if (!loading) app.SetEnabled(tMaster.Checked); RefreshAll(); };
            header.Controls.Add(tMaster);

            var btnHelp = new HeaderButton { BackgroundPainter = PaintHeaderBackground, Text = "사용 설명서", Location = new Point(W - 192, 14), Size = new Size(108, 28), Font = fBase };
            btnHelp.Click += delegate { app.ShowHelp(this); };
            header.Controls.Add(btnHelp);
            var btnBackup = new HeaderButton { BackgroundPainter = PaintHeaderBackground, Text = "백업·복원 ▾", Location = new Point(W - 192, 50), Size = new Size(108, 28), Font = fBase };
            var backupMenu = new ContextMenuStrip();
            backupMenu.Items.Add(new ToolStripMenuItem("설정 내보내기 (백업)...", null, delegate { app.ExportSettings(this); }));
            backupMenu.Items.Add(new ToolStripMenuItem("설정 가져오기 (복원)...", null, delegate { app.ImportSettings(this); }));
            btnBackup.Click += delegate { backupMenu.Show(btnBackup, new Point(0, btnBackup.Height)); };
            header.Controls.Add(btnBackup);
        }

        /// <summary>헤더의 그라데이션 바탕만 그림 (위에 놓인 버튼·스위치가 비쳐 보이게 할 때 사용)</summary>
        void PaintHeaderBackground(Graphics g)
        {
            Color bg = Art.StateColor(app.State);
            using (var b = new LinearGradientBrush(header.ClientRectangle, ControlPaint.Light(bg, 0.15f), ControlPaint.Dark(bg, 0.12f), 0f))
                g.FillRectangle(b, header.ClientRectangle);
        }

        void PaintHeader(object sender, PaintEventArgs e)
        {
            AppState st = app.State;
            Color bg = Art.StateColor(st);
            string status;
            switch (st)
            {
                case AppState.Hangul: status = "동작 중 · 지금 한글 모드"; break;
                case AppState.English: status = "동작 중 · 지금 영문 모드"; break;
                case AppState.Paused: status = "일시 정지됨 · 오른쪽 스위치로 켜세요"; break;
                case AppState.Guarded: status = "자동 일시 정지됨 (완전히 멈춤)"; break;
                default: status = Ime.AdminWindow ? "대기 중 · 관리자 권한으로 실행된 창이라 동작할 수 없음" : "대기 중 · 한국어 입력기가 아닌 창"; break;
            }
            Graphics g = e.Graphics;
            PaintHeaderBackground(g);
            Art.StateIcon(g, new RectangleF(20 * k, 20 * k, 52 * k, 52 * k), st, true);

            TextRenderer.DrawText(g, AppInfo.Name, fTitle, new Point((int)(84 * k), (int)(18 * k)), Color.White);
            Size ts = TextRenderer.MeasureText(AppInfo.Name, fTitle);
            string ver = "v" + AppInfo.Version;
            Size vs = TextRenderer.MeasureText(ver, fVer);
            var vr = new Rectangle((int)(84 * k) + ts.Width, (int)(18 * k) + (ts.Height - vs.Height) / 2 + (int)(2 * k), vs.Width + (int)(4 * k), vs.Height);
            using (var vp = Art.RoundRect(vr, vr.Height / 2f))
            using (var vb = new SolidBrush(Color.FromArgb(50, 255, 255, 255))) g.FillPath(vb, vp);
            TextRenderer.DrawText(g, ver, fVer, vr, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

            TextRenderer.DrawText(g, status, fBase, new Point((int)(86 * k), (int)(52 * k)), Color.FromArgb(230, 255, 255, 255));
        }

        // ── 탭 ──
        void BuildNav(string[] names)
        {
            var nav = new Panel { Location = new Point(0, 92), Size = new Size(W, 44), BackColor = CardBg };
            nav.Paint += delegate (object s, PaintEventArgs e) { using (var p = new Pen(LineC)) e.Graphics.DrawLine(p, 0, nav.Height - 1, nav.Width, nav.Height - 1); };
            int x = 10;
            for (int i = 0; i < names.Length; i++)
            {
                int idx = i;
                int w = (int)(TextRenderer.MeasureText(names[i], fBold).Width / k) + 28;   // 나중에 Scale 로 확대되므로 96dpi 기준으로
                var l = new Label
                {
                    Text = names[i], AutoSize = false, TextAlign = ContentAlignment.MiddleCenter,
                    Location = new Point(x, 0), Size = new Size(w, 42), Cursor = Cursors.Hand, Font = fBold
                };
                l.Click += delegate { SelectPage(idx); };
                nav.Controls.Add(l);
                navs.Add(l);
                x += w + 2;
            }
            navLine = new Panel { BackColor = Art.Blue, Height = 3 };
            nav.Controls.Add(navLine);
            navLine.BringToFront();
            Controls.Add(nav);
        }

        void SelectPage(int idx)
        {
            CurrentPage = idx;
            using (Dpi.PerMonitor())   // 이 탭의 컨트롤들이 처음 만들어질 때도 모니터별 배율로
                for (int i = 0; i < pages.Count; i++) pages[i].Visible = i == idx;
            for (int i = 0; i < navs.Count; i++) navs[i].ForeColor = i == idx ? Art.Blue : Text2;
            int pad = (int)(12 * k);
            navLine.Bounds = new Rectangle(navs[idx].Left + pad, navs[idx].Bottom - (int)(1 * k), navs[idx].Width - pad * 2, Math.Max(2, (int)(3 * k)));
            if (idx == 2 || idx == 3) { shownIgnore = shownRecent = -1; RefreshAll(); }
        }

        Panel NewPage()
        {
            return new Panel { Location = new Point(0, PageTop), Size = new Size(W, H - PageTop), BackColor = Bg, Visible = false };
        }

        Panel Card(Control parent, int y, int h)
        {
            var c = new Panel { Location = new Point(16, y), Size = new Size(W - 32, h), BackColor = CardBg };
            c.Paint += delegate (object s, PaintEventArgs e) { using (var p = new Pen(LineC)) e.Graphics.DrawRectangle(p, 0, 0, c.Width - 1, c.Height - 1); };
            parent.Controls.Add(c);
            return c;
        }

        Label Lbl(Control parent, string text, Font f, Color c, int x, int y, int w, int h)
        {
            var l = new Label { Text = text, Font = f, ForeColor = c, Location = new Point(x, y), Size = new Size(w, h), BackColor = Color.Transparent };
            parent.Controls.Add(l);
            return l;
        }

        /// <summary>제목 + 설명 + 오른쪽 컨트롤(스위치/선택상자/숫자) 한 줄</summary>
        T Row<T>(Panel card, int y, int h, string title, string desc, T right, bool lastRow) where T : Control
        {
            int rightW = right.Width + 24;
            Lbl(card, title, fBold, Text1, 16, y + 10, card.Width - rightW - 16, 22);
            Lbl(card, desc, fSmall, Text2, 16, y + 31, card.Width - rightW - 16, h - 33);
            right.Location = new Point(card.Width - right.Width - 18, y + (h - right.Height) / 2);
            card.Controls.Add(right);
            if (!lastRow)
                card.Controls.Add(new Panel { Location = new Point(16, y + h - 1), Size = new Size(card.Width - 32, 1), BackColor = LineC });
            return right;
        }

        Toggle NewToggle() { return new Toggle { BackColor = CardBg }; }

        /// <returns>쓸 수 없는 키면 안내 문구, 괜찮으면 null</returns>
        /// <param name="which">0: 되돌리기, 1: 지금 바로 변환, 2: 선택한 글 변환, 3: 자동 변환 키, 4: 자동 변환 취소 키, 5: 문장부호 변환 키</param>
        string CheckHotkey(HotKey hk, int which)
        {
            bool plain = !hk.Ctrl && !hk.Alt;
            bool letterOrDigit = (hk.Vk >= 0x30 && hk.Vk <= 0x39) || (hk.Vk >= 0x41 && hk.Vk <= 0x5A);
            if (which >= 3)
            {
                if (hk.IsModifierOnly || hk.IsHangulKey) return "Shift·Ctrl·Alt 하나만, 또는 한/영 키는 이 기능의 키로 쓸 수 없습니다.";
                if (plain && hk.Vk == 0x08) return "Backspace 만으로는 쓸 수 없습니다 (글자를 지울 수 없게 됩니다). Ctrl 이나 Alt 와 함께 지정해 주세요.";
                if (plain && !hk.Shift && letterOrDigit) return "글자·숫자 키는 Ctrl 이나 Alt 와 함께 지정해 주세요.";
                if (plain && hk.Vk >= 0x41 && hk.Vk <= 0x5A) return "글자 키는 Ctrl 이나 Alt 와 함께 지정해 주세요.";
                if (which == 4 && plain && HotKey.IsTypingKey(hk.Vk)) return "입력에 쓰는 키는 Ctrl 이나 Alt 와 함께 지정해 주세요 (그 글자를 칠 수 없게 됩니다).";
                return null;
            }
            if (plain && HotKey.IsTypingKey(hk.Vk))
                return "글자·숫자·Space·Enter 처럼 입력에 쓰는 키는 Ctrl 이나 Alt 와 함께 지정해 주세요.";
            if (which != 0 && plain && hk.Vk == 0x08)
                return "Backspace 만으로는 이 기능의 키로 쓸 수 없습니다 (글자를 지울 수 없게 됩니다). Ctrl 이나 Alt 와 함께 지정해 주세요.";
            // 여러 기능에 같은 키를 지정해도 됨: 누르면 그때 할 수 있는 것 하나만 (되돌리기 → 지금 바로 변환 → 선택한 글 변환)
            return null;
        }

        NumericUpDown NewNumber(int min, int max)
        {
            return new NumericUpDown { Minimum = min, Maximum = max, Width = 64, TextAlign = HorizontalAlignment.Center, Font = fBase };
        }

        // ── 변환 ──
        Panel BuildConvertPage()
        {
            Panel p = NewPage();
            p.AutoScroll = true;   // 줄이 창 높이를 넘어서 이 탭만 스크롤 (창을 키우면 작은 화면에서 넘침)
            const int RH = 66;
            Panel card = Card(p, 16, RH * 9);
            card.Width -= 18;   // 세로 스크롤 막대 자리 (가로 스크롤 막대가 생기지 않게)
            tConvert = Row(card, 0, RH, "자동 한/영 변환", "dkssud → 안녕, ㅗ디ㅣㅐ → hello 처럼 모드를 잘못 두고 친 단어를 고칩니다.", NewToggle(), false);
            cbLevel = NewCombo(new[] { "신중", "보통", "적극" });
            Row(card, RH, RH, "판단 민감도", "신중: 확실할 때만 · 보통: 기본 · 적극: 애매해도 바꿈 (잘못 바뀌는 일이 늘 수 있음)", cbLevel, false);
            tTail = Row(card, RH * 2, RH, "끝에 붙은 숫자·기호는 빼고 판단", "dkssud123, dkssud~ 처럼 끝의 숫자와 ~ ^ 는 그대로 두고 앞부분만 고칩니다.", NewToggle(), false);
            tRecheck = Row(card, RH * 3, RH, "앞 단어도 다시 검사", "단어가 바뀌면 바로 앞의 안 바뀐 단어(최대 4개)도 다시 봅니다. (rk dkssud → 가 안녕)", NewToggle(), false);
            tKeep = Row(card, RH * 4, RH, "입력칸을 옮겨도 한/영 유지", "다른 입력칸을 클릭해도 마지막에 쓰던 한/영 상태로 맞춥니다.", NewToggle(), false);
            cbImeGuard = NewCombo(new[] { "끄기", "알려 주기", "자동으로 되돌리기" });
            Row(card, RH * 5, RH, "한국어 입력기 지키기", "Windows 가 영어(미국) 자판 등으로 바꿔 버렸을 때 알려 주거나 한국어로 되돌립니다.", cbImeGuard, false);
            tStartup = Row(card, RH * 6, RH, "Windows 시작 시 실행", "로그인하면 트레이에서 조용히 시작합니다.", NewToggle(), false);
            tAdmin = Row(card, RH * 7, RH, "관리자 권한으로 실행", "관리자 권한으로 실행된 프로그램 창에서도 동작합니다. 실행할 때마다 Windows 확인 창이 뜹니다.", NewToggle(), false);
            tCloseTray = Row(card, RH * 8, RH, "창을 닫아도 트레이에서 계속 실행", "끄면 이 설정 창을 닫을 때 프로그램도 완전히 종료됩니다.", NewToggle(), true);

            tConvert.CheckedChanged += delegate { app.S.AutoConvert = tConvert.Checked; Save(); };
            cbLevel.SelectedIndexChanged += delegate { app.S.Level = cbLevel.SelectedIndex; app.Detector.Level = app.S.Level; Save(); };
            tTail.CheckedChanged += delegate { app.S.TailIgnore = tTail.Checked; Save(); };
            tRecheck.CheckedChanged += delegate { app.S.Recheck = tRecheck.Checked; Save(); };
            tKeep.CheckedChanged += delegate { app.S.KeepMode = tKeep.Checked; Save(); };
            cbImeGuard.SelectedIndexChanged += delegate { app.S.ImeGuard = cbImeGuard.SelectedIndex; Save(); };
            // 레지스트리 쓰기라 빠르지만 창·키보드 처리가 멈추지 않게 백그라운드에서
            tStartup.CheckedChanged += delegate { if (!loading) { bool on = tStartup.Checked; System.Threading.ThreadPool.QueueUserWorkItem(delegate { try { TrayApp.SetStartup(on); } catch (Exception ex) { Paths.Write("startup: " + ex.Message); } }); } };

            tCloseTray.CheckedChanged += delegate { app.S.CloseToTray = tCloseTray.Checked; Save(); };
            tAdmin.CheckedChanged += delegate
            {
                if (loading) return;
                app.S.RunAsAdmin = tAdmin.Checked; Save();
                if (tAdmin.Checked && !Elevation.IsAdmin)
                {
                    if (MessageBox.Show(this, "지금 관리자 권한으로 다시 시작할까요?\n(Windows 확인 창이 뜹니다. '아니요'를 누르면 다음 실행부터 적용됩니다.)", AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes
                        && !app.RestartElevated())
                        MessageBox.Show(this, "Windows 확인 창에서 취소되어 지금은 일반 권한으로 계속 실행합니다.", AppInfo.Name);
                }
                else if (!tAdmin.Checked && Elevation.IsAdmin)
                    MessageBox.Show(this, "다음에 실행할 때부터 일반 권한으로 실행됩니다.", AppInfo.Name);
            };

            Lbl(p, "각 설정이 하는 일은 위쪽 '사용 설명서'에 자세히 나와 있습니다.", fSmall, Text2, 18, 16 + RH * 9 + 12, W - 36, 20);
            return p;
        }

        ComboBox NewCombo(string[] items)
        {
            var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150, Font = fBase };
            c.Items.AddRange(items);
            return c;
        }

        // ── 단축키 ──
        Panel BuildHotkeyPage()
        {
            Panel p = NewPage();
            p.AutoScroll = true;   // 키를 많이 넣으면 길어짐
            const int RH = 66;
            Panel card = Card(p, 16, 100);
            card.Width -= 18;   // 세로 스크롤 막대 자리
            int listW = card.Width - 32;
            klTrigger = new KeyList(fBase, CardBg, listW);
            klPunct = new KeyList(fBase, CardBg, listW);
            klCancel = new KeyList(fBase, CardBg, listW);
            klConvert = new KeyList(fBase, CardBg, listW);
            klSel = new KeyList(fBase, CardBg, listW);
            klUndo = new KeyList(fBase, CardBg, listW);
            var rows = new List<Tuple<string, string, KeyList>>
            {
                Tuple.Create("자동 변환 키", "이 키를 치면 방금 친 단어를 검사해서 고칩니다. 기본: Space, Enter", klTrigger),
                Tuple.Create("문장부호·Tab 에서도 변환", "문장부호나 Tab 을 칠 때도 고칩니다. 모두 지우면 이 기능이 꺼집니다. 기본: . , ? ! ; : ) ] } Tab", klPunct),
                Tuple.Create("자동 변환 취소 키", "단어를 치는 중에 누르면 그 단어는 친 그대로 두고 바꾸지 않습니다. 기본: Esc", klCancel),
                Tuple.Create("지금 바로 변환 키", "치던 단어나 방금 띄어쓴 단어를 판단 없이 반대로 바꿉니다.", klConvert),
                Tuple.Create("선택한 글 변환 키", "드래그로 선택한 글을 통째로 한↔영 바꿉니다.", klSel),
                Tuple.Create("되돌리기 키", "변환 직후 누르면 원래 글자와 모드로 돌아갑니다. 기본: Backspace", klUndo),
            };
            var titles = new List<Label>();
            var descs = new List<Label>();
            var lines = new List<Panel>();
            foreach (var r in rows)
            {
                titles.Add(Lbl(card, r.Item1, fBold, Text1, 16, 0, listW, 22));
                descs.Add(Lbl(card, r.Item2, fSmall, Text2, 16, 0, listW, 36));
                card.Controls.Add(r.Item3);
                var line = new Panel { Size = new Size(listW, 1), BackColor = LineC, Left = 16 };
                card.Controls.Add(line);
                lines.Add(line);
            }
            Panel learnCard = Card(p, 0, RH * 2);
            learnCard.Width -= 18;
            tLearn = Row(learnCard, 0, RH, "되돌린 단어 자동으로 예외 추가", "되돌린 단어는 이번 실행 동안 안 바꾸고, 아래 횟수만큼 되돌리면 예외로 저장합니다.", NewToggle(), false);
            numLearn = Row(learnCard, RH, RH, "예외 단어로 저장할 횟수", "같은 단어를 이 횟수만큼 되돌리면 영구 저장합니다. (1~10회)", NewNumber(1, 10), true);
            Label lblPractice = Lbl(p, "연습장 — 변환과 단축키를 여기서 시험해 보세요", fBold, Text1, 18, 0, card.Width - 4, 22);
            Label lblPracticeEx = Lbl(p, "예: 영문 상태로 dkssudgktpdy 를 치고 Space · 친 글을 선택하고 '선택한 글 변환' 키", fSmall, Text2, 18, 0, card.Width - 4, 18);
            var practice = new TextBox
            {
                Left = 16, Size = new Size(card.Width, 110), Multiline = true,
                ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.FixedSingle, Font = fInput, AcceptsReturn = true
            };
            p.Controls.Add(practice);

            // 키를 넣고 빼면 목록 높이가 바뀌므로 줄 위치를 다시 계산
            Action layout = delegate
            {
                int scroll = p.AutoScrollPosition.Y;   // 스크롤된 상태에서도 위치가 어긋나지 않게
                float sc = titles[0].Height / 22f;     // 창을 화면 배율만큼 키운 뒤에 다시 계산할 때도 같은 간격 (만들 때 22px 였던 제목 높이로 배율을 알아냄)
                Func<int, int> S = v => (int)Math.Round(v * sc);
                int y = 0;
                for (int i = 0; i < rows.Count; i++)
                {
                    titles[i].Top = y + S(10);
                    descs[i].Top = y + S(32);
                    rows[i].Item3.Location = new Point(S(16), y + S(70));
                    y += S(70) + rows[i].Item3.Height + S(8);
                    lines[i].Top = y - 1;
                    lines[i].Visible = i < rows.Count - 1;
                }
                card.Height = y;
                card.Invalidate();
                learnCard.Top = card.Bottom + S(14);
                lblPractice.Top = learnCard.Bottom + S(14);
                lblPracticeEx.Top = lblPractice.Bottom;
                practice.Top = lblPracticeEx.Bottom + S(4);
                p.AutoScrollMinSize = new Size(0, practice.Bottom - scroll + S(16));
            };
            int which = 3;
            foreach (KeyList kl in new[] { klTrigger, klPunct, klCancel, klConvert, klSel, klUndo })
            {
                int w = kl == klConvert ? 1 : kl == klSel ? 2 : kl == klUndo ? 0 : which++;
                kl.Validate = hk => CheckHotkey(hk, w);
                kl.SizeChanged += delegate { layout(); };
            }
            klTrigger.Changed += delegate { app.S.TriggerKeys = klTrigger.Keys; Save(); };
            klPunct.Changed += delegate { app.S.PunctKeys = klPunct.Keys; Save(); };
            klCancel.Changed += delegate { app.S.CancelKeys = klCancel.Keys; Save(); };
            klConvert.Changed += delegate { app.S.ConvertKeys = klConvert.Keys; Save(); };
            klSel.Changed += delegate { app.S.SelKeys = klSel.Keys; Save(); };
            klUndo.Changed += delegate { app.S.UndoKeys = klUndo.Keys; Save(); };
            tLearn.CheckedChanged += delegate { app.S.LearnUndo = tLearn.Checked; numLearn.Enabled = tLearn.Checked; Save(); };
            numLearn.ValueChanged += delegate { app.S.LearnCount = (int)numLearn.Value; Save(); };
            layout();
            return p;
        }

        // ── 표시 ──
        Panel BuildDisplayPage()
        {
            Panel p = NewPage();
            const int RH = 66;
            Panel card = Card(p, 16, RH * 3);
            tNotify = Row(card, 0, RH, "변환 알림", "바뀔 때 입력 위치 근처에 'dkssud → 안녕' 을 잠깐 보여줍니다. X 를 누르면 되돌립니다.", NewToggle(), false);
            tPreview = Row(card, RH, RH, "입력 중 미리보기", "단어를 치는 동안 Space 를 누르면 어떻게 바뀔지 미리 보여줍니다. 누르면 바로 바뀌고, X 를 누르면 안 바뀝니다.", NewToggle(), false);
            cbCaretMark = NewCombo(new[] { "끄기", "기본 (한 / A)", "간소화 (색 점)", "맥 스타일 (한 / A)" });
            Row(card, RH * 2, RH, "입력 위치 옆 한/영 표시", "글자를 치는 자리(깜빡이는 I 커서) 바로 아래에 '한'/'A', 색 점(한글 파랑 · 영문 회색), 또는 맥처럼 작은 둥근 상자('한'/'A')를 보여줍니다.", cbCaretMark, true);
            cbCaretMark.SelectedIndexChanged += delegate { app.S.CaretMark = cbCaretMark.SelectedIndex; Save(); };
            tNotify.CheckedChanged += delegate { app.S.Notify = tNotify.Checked; Save(); };
            tPreview.CheckedChanged += delegate { app.S.Preview = tPreview.Checked; Save(); };

            // 최근 변환 기록은 버튼을 눌러야 보임 (창을 열 때마다 다시 숨겨짐)
            int y = 16 + RH * 3 + 16;
            var btnShow = FlatButton("최근 변환 기록 보기", 16, y, 180);
            p.Controls.Add(btnShow);
            int listH = H - PageTop - (y + 38) - 50;
            lstRecent = new ListBox { Location = new Point(16, y + 38), Size = new Size(W - 32, listH), BorderStyle = BorderStyle.FixedSingle, IntegralHeight = false, Visible = false };
            p.Controls.Add(lstRecent);
            var btnToIgnore = FlatButton("선택한 단어는 앞으로 바꾸지 않기", 16, H - PageTop - 42, 240);
            btnToIgnore.Visible = false;
            btnToIgnore.Click += delegate
            {
                int i = lstRecent.SelectedIndex;
                if (i < 0 || i >= app.Recent.Count) return;
                app.AddIgnore(app.Recent[i].D.Original);   // 남기려던 모습 그대로 (목록에 '딮기 ⥇ elvrl' 처럼 보임)
                RefreshAll();
            };
            p.Controls.Add(btnToIgnore);
            btnShow.Click += delegate
            {
                bool show = !lstRecent.Visible;
                lstRecent.Visible = btnToIgnore.Visible = show;
                btnShow.Text = show ? "최근 변환 기록 숨기기" : "최근 변환 기록 보기";
                shownRecent = -1;
                if (!show) lstRecent.Items.Clear();
                RefreshAll();
            };
            return p;
        }

        // ── 단어 목록 ──
        Panel BuildWordsPage()
        {
            Panel p = NewPage();
            int half = (H - PageTop) / 2;

            // 바꾸지 않을 단어
            Lbl(p, "바꾸지 않을 단어 (예외)", fBold, Text1, 18, 14, W - 36, 22);
            Lbl(p, "남길 단어를 그대로 적으세요. 목록의 빨간 X 화살표('넵 ×→ spq')는 넵을 spq 로 바꾸지 않는다는 뜻입니다. 영어(rock)·한글(안녕) 모두 됩니다.",
                fSmall, Text2, 18, 36, W - 36, 34);
            lstIgnore = new ListBox { Location = new Point(16, 72), Size = new Size(W - 32, half - 72 - 44), BorderStyle = BorderStyle.FixedSingle, IntegralHeight = false };
            ArrowList(lstIgnore, true);
            p.Controls.Add(lstIgnore);
            txtWord = WordInput(p, lstIgnore, half - 38, delegate { AddIgnoreFromBox(); }, delegate
            {
                int i = lstIgnore.SelectedIndex;
                if (i < 0 || i >= ignoreKeys.Count) return;
                app.Ignore.Remove(ignoreKeys[i]);
                app.IgnoreVersion++;
                RefreshAll();
            });

            // 항상 바꿀 단어
            int y = half + 8;
            Lbl(p, "항상 바꿀 단어", fBold, Text1, 18, y, W - 36, 22);
            Lbl(p, "원래는 안 바뀌던 단어를 바뀌게 합니다. 치는 모습 그대로 적으세요. dot 을 넣으면 목록에 'dot → 앳' 으로 보이고, 영문 상태에서 dot 을 치면 앳으로 바뀝니다.",
                fSmall, Text2, 18, y + 22, W - 36, 34);
            lstForce = new ListBox { Location = new Point(16, y + 58), Size = new Size(W - 32, (H - PageTop) - (y + 58) - 46), BorderStyle = BorderStyle.FixedSingle, IntegralHeight = false };
            ArrowList(lstForce, false);
            p.Controls.Add(lstForce);
            txtForce = WordInput(p, lstForce, H - PageTop - 40, delegate { AddForceFromBox(); }, delegate
            {
                int i = lstForce.SelectedIndex;
                if (i < 0 || i >= forceItems.Count) return;
                app.Force.Remove(forceItems[i]);
                app.IgnoreVersion++;
                RefreshAll();
            });
            foreach (Control c in p.Controls)   // 제목·설명 글자를 눌러도 선택 풀기
                if (c is Label) c.MouseDown += delegate { lstIgnore.ClearSelected(); lstForce.ClearSelected(); };
            return p;
        }

        /// <summary>
        /// '적은 단어 \t 짝 단어' 항목을 가운데 화살표와 함께 그림. 화살표는 글꼴에 없을 수 있어서 직접 그림.
        /// blocked: 바꾸지 않을 단어 → 빨간 화살표에 X (⥇), 아니면 파란 화살표 (→)
        /// </summary>
        void ArrowList(ListBox lb, bool blocked)
        {
            lb.DrawMode = DrawMode.OwnerDrawFixed;
            lb.ItemHeight = lb.Font.Height + (int)(8 * k);
            lb.DrawItem += delegate (object s, DrawItemEventArgs e)
            {
                if (e.Index < 0) return;
                e.DrawBackground();
                bool sel = (e.State & DrawItemState.Selected) != 0;
                string[] part = lb.Items[e.Index].ToString().Split('\t');
                var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
                Rectangle b = e.Bounds;
                int x = b.Left + (int)(8 * k);
                Size left = TextRenderer.MeasureText(e.Graphics, part[0], e.Font, b.Size, flags);
                TextRenderer.DrawText(e.Graphics, part[0], e.Font, new Rectangle(x, b.Top, left.Width + 2, b.Height), sel ? e.ForeColor : Text1, flags);
                if (part.Length < 2) return;
                float ax = x + left.Width + 10 * k, aw = 26 * k, my = b.Top + b.Height / 2f;
                Color ac = sel ? e.ForeColor : blocked ? Color.FromArgb(220, 38, 38) : Color.FromArgb(37, 99, 235);
                var old = e.Graphics.SmoothingMode;
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var pen = new Pen(ac, Math.Max(1.5f, 1.8f * k)))
                {
                    pen.StartCap = pen.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                    float hs = 5 * k;
                    e.Graphics.DrawLine(pen, ax, my, ax + aw, my);
                    e.Graphics.DrawLine(pen, ax + aw - hs, my - hs, ax + aw, my);
                    e.Graphics.DrawLine(pen, ax + aw - hs, my + hs, ax + aw, my);
                    if (blocked)   // 화살표 가운데에 X: 바뀌지 않음
                    {
                        float cx = ax + aw / 2 - 1 * k, xs = 4 * k;
                        e.Graphics.DrawLine(pen, cx - xs, my - xs, cx + xs, my + xs);
                        e.Graphics.DrawLine(pen, cx - xs, my + xs, cx + xs, my - xs);
                    }
                }
                e.Graphics.SmoothingMode = old;
                int rx = (int)(ax + aw + 10 * k);
                TextRenderer.DrawText(e.Graphics, part[1], e.Font, new Rectangle(rx, b.Top, b.Right - rx, b.Height), sel ? e.ForeColor : Text2, flags);
            };
        }

        TextBox WordInput(Panel p, ListBox list, int y, MethodInvoker onAdd, MethodInvoker onDelete)
        {
            var box = new TextBox { Location = new Point(16, y + 2), Size = new Size(W - 200, 26), BorderStyle = BorderStyle.FixedSingle, Font = fWord };
            p.Controls.Add(box);
            var btnAdd = FlatButton("추가", W - 176, y, 76);
            var btnDel = FlatButton("삭제", W - 92, y, 76);
            btnAdd.Click += delegate { onAdd(); };
            btnDel.Click += delegate { onDelete(); };
            box.KeyDown += delegate (object s, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { onAdd(); e.SuppressKeyPress = true; } };
            p.Controls.Add(btnAdd);
            p.Controls.Add(btnDel);
            // 다른 곳을 누르면 선택(파란 줄)을 풂. 단 그 목록의 '삭제'를 누른 경우는 지울 단어를 알아야 하니 그대로 둠
            list.Leave += delegate { BeginInvoke((MethodInvoker)delegate { if (ActiveControl != btnDel) list.ClearSelected(); }); };
            p.MouseDown += delegate { list.ClearSelected(); };   // 빈 곳은 포커스를 안 가져가서 Leave 가 안 생김
            return box;
        }

        /// <summary>키로만 저장된 단어를 남기려던 모습으로 짐작: 한글 글자로 딱 맞게 조합되고 영어 단어가 아니면 한글 (elvrl → 딮기, rock → rock)</summary>
        string GuessKept(string key)
        {
            string h = Hangul.FromKeys(key);
            foreach (char c in h) if (c < 0xAC00 || c > 0xD7A3) return key;
            return app.Detector.IsEnglishWord(key) ? key : h;
        }

        void AddIgnoreFromBox()
        {
            string w = txtWord.Text.Trim();
            if (IgnoreStore.Normalize(w).Length == 0) { MessageBox.Show(this, "영문 또는 한글로 입력해 주세요.", AppInfo.Name); return; }
            app.AddIgnore(w);
            txtWord.Clear();
            RefreshAll();
        }

        void AddForceFromBox()
        {
            string w = ForceWord.Target(txtForce.Text);   // 적은 것은 치는 모습, 저장은 바뀐 뒤 모습
            if (w.Length == 0) { MessageBox.Show(this, "치는 모습 그대로(영문 또는 한글) 입력해 주세요.", AppInfo.Name); return; }
            app.AddForce(w);
            txtForce.Clear();
            RefreshAll();
        }

        // ── 키보드 · 마우스 ──
        Panel BuildMousePage()
        {
            Panel p = NewPage();
            const int RH = 66;

            Lbl(p, "키보드", fBold, Text1, 18, 12, 200, 22);
            Panel kcard = Card(p, 38, RH * 3);
            tCaps = Row(kcard, 0, RH, "Caps Lock 자동으로 끄기", "아래에서 켠 경우에 Caps Lock 을 자동으로 끕니다.", NewToggle(), false);
            // 시간 줄: 오른쪽에 [켜기/끄기 스위치] [초]
            tCapsTimer = NewToggle();
            numCaps = NewNumber(1, 120);
            var timerBox = new Panel { Size = new Size(tCapsTimer.Width + 10 + numCaps.Width, Math.Max(tCapsTimer.Height, numCaps.Height)), BackColor = CardBg };
            tCapsTimer.Location = new Point(0, (timerBox.Height - tCapsTimer.Height) / 2);
            numCaps.Location = new Point(tCapsTimer.Width + 10, (timerBox.Height - numCaps.Height) / 2);
            timerBox.Controls.Add(tCapsTimer);
            timerBox.Controls.Add(numCaps);
            Row(kcard, RH, RH, "시간이 지나면 끄기 (초)", "켜진 뒤 이 시간 동안 대문자를 치지 않으면 끕니다. 대문자를 칠 때마다 다시 셉니다. (1~120초)", timerBox, false);
            tCapsHangul = Row(kcard, RH * 2, RH, "한글을 치면 끄기", "한글 상태에서 Caps Lock 이 켜진 채 글자를 치면 바로 끄고, 그 글자는 한글로 입력됩니다.", NewToggle(), true);
            tCaps.CheckedChanged += delegate { app.S.CapsAuto = tCaps.Checked; UpdateCapsEnabled(); Save(); };
            tCapsTimer.CheckedChanged += delegate { app.S.CapsTimer = tCapsTimer.Checked; UpdateCapsEnabled(); Save(); };
            tCapsHangul.CheckedChanged += delegate { app.S.CapsHangul = tCapsHangul.Checked; Save(); };
            numCaps.ValueChanged += delegate { app.S.CapsSec = (int)numCaps.Value; Save(); };

            int my = 38 + RH * 3 + 16;
            Lbl(p, "마우스", fBold, Text1, 18, my, 200, 22);
            Panel card = Card(p, my + 26, RH * 3);
            tHideIdle = Row(card, 0, RH, "마우스를 멈추면 커서 숨기기", "마우스를 정해진 시간 동안 움직이지 않으면 커서를 숨깁니다.", NewToggle(), false);
            numIdle = Row(card, RH, RH, "숨기기까지 걸리는 시간 (초)", "마우스가 이 시간 동안 멈춰 있으면 숨깁니다. (1~60초)", NewNumber(1, 60), false);
            tHideTyping = Row(card, RH * 2, RH, "키보드 입력 시 커서 숨기기", "글자를 치기 시작하면 바로 커서를 숨깁니다.", NewToggle(), true);

            tHideIdle.CheckedChanged += delegate { app.S.HideIdle = tHideIdle.Checked; numIdle.Enabled = tHideIdle.Checked; Save(); };
            numIdle.ValueChanged += delegate { app.S.HideIdleSec = (int)numIdle.Value; Save(); };
            tHideTyping.CheckedChanged += delegate { app.S.HideTyping = tHideTyping.Checked; Save(); };

            Lbl(p, "마우스를 움직이거나 클릭하면 바로 다시 나타납니다.\n" +
                   "일부 프로그램이 직접 그리는 커서(게임, 그림 프로그램 등)는 숨겨지지 않을 수 있습니다.\n" +
                   "일시 정지 또는 자동 일시 정지 중에는 동작하지 않습니다.",
                fSmall, Text2, 18, my + 26 + RH * 3 + 12, W - 36, 60);
            return p;
        }

        // ── 자동 일시 정지 ──
        Panel BuildGamePage()
        {
            Panel p = NewPage();

            Panel status = Card(p, 16, 98);
            guardDot = new DoubleBufferedPanel { Location = new Point(16, 18), Size = new Size(14, 14) };
            guardDot.Paint += delegate (object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var b = new SolidBrush(guardDot.ForeColor)) e.Graphics.FillEllipse(b, 0, 0, guardDot.Width - 1, guardDot.Height - 1);
            };
            status.Controls.Add(guardDot);
            var btnTest = FlatButton("시험 (5초)", status.Width - 104, 12, 88);
            btnTest.Click += delegate { app.guard.TestUntil = DateTime.Now.AddSeconds(5); };
            status.Controls.Add(btnTest);
            lblGuard = Lbl(status, "", fBold, Text1, 38, 13, status.Width - 150, 22);
            lblGuardDetail = Lbl(status, "", fSmall, Text2, 38, 36, status.Width - 50, 20);
            // 실제 상태를 그대로 보여줌 (후킹 핸들이 있는지 직접 확인)
            lblDiag = Lbl(status, "", fSmall, Text1, 38, 62, status.Width - 50, 30);

            Panel card = Card(p, 126, 244);
            tAc = Row(card, 0, 92, "안티치트 감지 시 완전히 멈추기 (권장)", "Vanguard, EasyAntiCheat, BattlEye, FACEIT, nProtect, BlackCipher, XIGNCODE 등이 실행 중이면 키보드 후킹을 해제하고 어떤 입력도 보내지 않습니다.", NewToggle(), false);
            tFs = Row(card, 92, 76, "전체 화면 프로그램에서 멈추기", "제목 표시줄 없이 화면 전체를 덮는 창이 앞에 있으면 멈춥니다.", NewToggle(), false);
            tWinGames = Row(card, 168, 76, "윈도우가 아는 게임에서 멈추기", "윈도우 게임 바가 게임으로 기억한 프로그램이 앞에 있으면 멈춥니다. 아래 목록에 적지 않아도 됩니다.", NewToggle(), true);
            tWinGames.CheckedChanged += delegate { app.S.WinGames = tWinGames.Checked; Save(); };
            tAc.CheckedChanged += delegate
            {
                if (loading) return;
                if (!tAc.Checked && MessageBox.Show(this, "안티치트가 실행 중일 때도 키보드 후킹과 키 입력 주입이 동작하게 됩니다.\n게임에 따라 매크로로 오인될 수 있습니다. 정말 끌까요?",
                        "안티치트 감지 끄기", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                { tAc.Set(true); return; }
                app.S.AcGuard = tAc.Checked; Save();
            };
            tFs.CheckedChanged += delegate { app.S.FullscreenGuard = tFs.Checked; Save(); };

            Lbl(p, "직접 지정할 프로그램 (실행 파일 이름, 한 줄에 하나)", fBold, Text1, 18, 386, W - 170, 22);
            var btnPick = FlatButton("실행 중에서 고르기", W - 150, 380, 134);
            btnPick.Click += delegate { PickRunning(); };
            p.Controls.Add(btnPick);
            txtGames = new TextBox
            {
                Location = new Point(16, 414), Size = new Size(W - 32, 84), Multiline = true,
                ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.FixedSingle
            };
            txtGames.TextChanged += delegate
            {
                if (loading) return;
                app.S.Games.Clear();
                foreach (string line in txtGames.Lines) { string n = Guard.Normalize(line); if (n.Length > 0) app.S.Games.Add(n); }
                Save();
            };
            p.Controls.Add(txtGames);

            Lbl(p, "이 프로그램은 다른 프로그램(게임 포함)의 프로세스를 열거나 메모리를 읽고 쓰지 않으며, DLL 주입이나 드라이버를 쓰지 않습니다. " +
                   "자동 일시 정지 중에는 후킹 자체가 없어 이 프로그램을 실행하지 않은 것과 같습니다.",
                 fSmall, Text2, 18, 506, W - 36, 52);
            return p;
        }

        /// <summary>Caps Lock 줄들: 맨 위 스위치가 꺼져 있으면 아래 줄은 흐리게</summary>
        void UpdateCapsEnabled()
        {
            tCapsTimer.Enabled = tCaps.Checked;
            tCapsHangul.Enabled = tCaps.Checked;
            numCaps.Enabled = tCaps.Checked && tCapsTimer.Checked;
        }

        /// <summary>"실행 중에서 고르기": 지금 창이 떠 있는 프로그램 목록에서 체크한 것을 직접 지정 목록에 더함</summary>
        void PickRunning()
        {
            var have = new HashSet<string>();
            foreach (string line in txtGames.Lines) { string n = Guard.Normalize(line); if (n.Length > 0) have.Add(n); }
            using (var dlg = new ProgramPicker(have))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK || dlg.Picked.Count == 0) return;
                var lines = new List<string>(txtGames.Lines);
                while (lines.Count > 0 && lines[lines.Count - 1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
                foreach (string n in dlg.Picked) lines.Add(n + ".exe");
                txtGames.Text = string.Join("\r\n", lines);   // TextChanged 에서 저장됨
            }
        }

        Button FlatButton(string text, int x, int y, int w)
        {
            var b = new Button
            {
                Text = text, Location = new Point(x, y), Size = new Size(w, 30), FlatStyle = FlatStyle.Flat,
                BackColor = CardBg, ForeColor = Text1, Cursor = Cursors.Hand
            };
            b.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
            b.FlatAppearance.MouseOverBackColor = Color.FromArgb(241, 245, 249);
            return b;
        }

        // ── 상태 갱신 (트레이 타이머에서 호출) ──
        public void RefreshAll()
        {
            AppState st = app.State;
            string reason = app.GuardReason ?? "";
            if (st != shownState || reason != shownReason)
            {
                shownState = st;
                shownReason = reason;
                tMaster.Set(app.S.Enabled);
                header.Invalidate(true);

                if (app.GuardReason != null)
                {
                    guardDot.ForeColor = Art.Amber;
                    lblGuard.Text = "멈춤 · 키보드 후킹 해제됨";
                    lblGuardDetail.Text = app.GuardReason;
                }
                else if (!app.S.Enabled)
                {
                    guardDot.ForeColor = Art.Gray;
                    lblGuard.Text = "일시 정지 중 · 키보드 후킹 해제됨";
                    lblGuardDetail.Text = "상단 스위치를 켜면 다시 동작합니다.";
                }
                else
                {
                    guardDot.ForeColor = Green;
                    lblGuard.Text = "감지된 게임/안티치트 없음";
                    lblGuardDetail.Text = "게임이나 안티치트가 실행되면 자동으로 멈춥니다.";
                }
                guardDot.Invalidate();
            }

            string diag = "키보드·마우스 후킹: " + (app.Engine.Active ? "켜짐" : "해제됨 (입력을 전혀 보지 않음)") +
                          "\n커서 숨기기: " + (app.CursorFeatureRunning ? "동작 중" : (app.S.HideIdle || app.S.HideTyping ? "멈춤 (커서 원래대로)" : "꺼짐"));
            if (lblDiag.Text != diag) lblDiag.Text = diag;

            if (pages[2].Visible && lstRecent.Visible && shownRecent != app.RecentVersion)
            {
                shownRecent = app.RecentVersion;
                lstRecent.BeginUpdate();
                lstRecent.Items.Clear();
                foreach (ConvRecord r in app.Recent)
                    lstRecent.Items.Add(r.Before + "  →  " + r.After + (r.D.Kind == ConvertKind.ToHangul ? "    영→한" : "    한→영") + (r.Undone ? " · 되돌림" : ""));
                lstRecent.EndUpdate();
            }
            if (pages[3].Visible && shownIgnore != app.IgnoreVersion)
            {
                shownIgnore = app.IgnoreVersion;
                ignoreKeys.Clear();
                ignoreKeys.AddRange(app.Ignore.List());
                lstIgnore.BeginUpdate();
                lstIgnore.Items.Clear();
                foreach (string key in ignoreKeys)
                {
                    string kept = app.Ignore.Written(key);
                    if (kept == key) kept = GuessKept(key);   // 예전처럼 키로만 저장된 단어
                    lstIgnore.Items.Add(kept + "\t" + (ForceStore.IsHangulTarget(kept) ? key : Hangul.FromKeys(key)));
                }
                lstIgnore.EndUpdate();

                forceItems.Clear();
                forceItems.AddRange(app.Force.List());
                lstForce.BeginUpdate();
                lstForce.Items.Clear();
                foreach (string w in forceItems)
                {
                    string keys = ForceStore.Keys(w);
                    lstForce.Items.Add((ForceStore.IsHangulTarget(w) ? keys : Hangul.FromKeys(keys)) + "\t" + w);   // 치는 모습 → 바뀐 뒤 모습
                }
                lstForce.EndUpdate();
            }
        }
    }

    /// <summary>헤더(그라데이션) 위의 반투명 버튼</summary>
    sealed class HeaderButton : Control
    {
        bool hover;

        public HeaderButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) OnClick(EventArgs.Empty); base.OnKeyDown(e); }

        /// <summary>부모의 바탕만 그리는 함수 (있으면 부모 전체 대신 이것만 그림 → 부모 글자가 비쳐 그려지는 문제 방지)</summary>
        public Action<Graphics> BackgroundPainter;

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (Parent == null) { base.OnPaintBackground(e); return; }
            GraphicsState st = e.Graphics.Save();
            e.Graphics.TranslateTransform(-Left, -Top);
            if (BackgroundPainter != null) { BackgroundPainter(e.Graphics); e.Graphics.Restore(st); return; }
            var pe = new PaintEventArgs(e.Graphics, new Rectangle(Left, Top, Width, Height));
            InvokePaintBackground(Parent, pe);
            InvokePaint(Parent, pe);
            e.Graphics.Restore(st);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Art.RoundRect(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Height / 2f))
            {
                using (var b = new SolidBrush(Color.FromArgb(hover ? 70 : 40, 255, 255, 255))) g.FillPath(b, path);
                using (var p = new Pen(Color.FromArgb(90, 255, 255, 255))) g.DrawPath(p, path);
            }
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    sealed class DoubleBufferedPanel : Panel
    {
        public DoubleBufferedPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }
    }
    /// <summary>
    /// 지금 창이 떠 있는 프로그램 목록 (실행 파일 이름 — 창 제목). 체크한 것을 돌려줌.
    /// 프로그램 이름은 시스템 프로세스 목록(스냅샷)에서만 읽음 — 다른 프로그램을 열지 않음 (자동 일시 정지와 같은 원칙).
    /// </summary>
    sealed class ProgramPicker : Form
    {
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder sb, int n);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int v, int size);

        // 창은 있지만 고를 이유가 없는 것 (윈도우 자체, 이 프로그램 등)
        static readonly HashSet<string> Skip = new HashSet<string>
        {
            "explorer", "applicationframehost", "textinputhost", "shellexperiencehost", "searchhost", "startmenuexperiencehost",
            "systemsettings", "lockapp", "dwm", "taskmgr", "rundll32", "dllhost",
        };

        readonly CheckedListBox list = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle };
        readonly List<string> names = new List<string>();
        public readonly List<string> Picked = new List<string>();

        public ProgramPicker(HashSet<string> have)
        {
            Text = "실행 중인 프로그램에서 고르기";
            // 크기는 96 DPI 기준으로 적고 맨 끝에서 화면 배율(125%·150% 등)만큼 직접 늘림 (설정 창과 같은 방식)
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Malgun Gothic", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(520, 400);
            Padding = new Padding(12);

            var top = new Label { Dock = DockStyle.Top, Height = 46, Text = "자동 일시 정지할 프로그램을 체크하세요.\n목록에 없으면 그 프로그램(게임)을 먼저 실행해 두고 다시 여세요." };
            // 버튼은 오른쪽부터 자동으로 줄 세움 (위치를 손으로 계산하지 않아 화면 배율이 달라도 안 어긋남)
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 8, 0, 0) };
            var cancel = new Button { Text = "취소", Size = new Size(88, 30), DialogResult = DialogResult.Cancel };
            var ok = new Button { Text = "추가", Size = new Size(88, 30), DialogResult = DialogResult.OK };
            bottom.Controls.Add(cancel); bottom.Controls.Add(ok);
            AcceptButton = ok; CancelButton = cancel;
            Controls.Add(list); Controls.Add(top); Controls.Add(bottom);

            foreach (var kv in Running())
            {
                if (have.Contains(kv.Key)) continue;   // 이미 목록에 있음
                names.Add(kv.Key);
                list.Items.Add(kv.Key + ".exe   —   " + kv.Value);
            }
            if (names.Count == 0) list.Items.Add("(더할 수 있는 프로그램이 없습니다)");
            float k = Dpi.ScaleAt(Cursor.Position);
            if (k != 1f) Scale(new SizeF(k, k));
            FormClosing += delegate
            {
                if (DialogResult != DialogResult.OK) return;
                foreach (int i in list.CheckedIndices) if (i < names.Count) Picked.Add(names[i]);
            };
        }

        /// <summary>실행 파일 이름 → 대표 창 제목. 보이는 맨 위 창만 (도구 창·숨겨진 앱 창 제외)</summary>
        static SortedDictionary<string, string> Running()
        {
            var pidName = new Dictionary<uint, string>();
            IntPtr snap = Native.CreateToolhelp32Snapshot(0x2 /*TH32CS_SNAPPROCESS*/, 0);
            if (snap != IntPtr.Zero && snap != (IntPtr)(-1))
            {
                try
                {
                    var pe = new Native.PROCESSENTRY32W();
                    pe.dwSize = (uint)Marshal.SizeOf(typeof(Native.PROCESSENTRY32W));
                    if (Native.Process32FirstW(snap, ref pe))
                        do { pidName[pe.th32ProcessID] = Guard.Normalize(pe.szExeFile); } while (Native.Process32NextW(snap, ref pe));
                }
                finally { Native.CloseHandle(snap); }
            }
            uint own = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
            var result = new SortedDictionary<string, string>();
            EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                if (!IsWindowVisible(h) || GetWindow(h, 4 /*GW_OWNER*/) != IntPtr.Zero) return true;
                long ex = GetWindowLongPtr(h, -20 /*GWL_EXSTYLE*/).ToInt64();
                if ((ex & 0x80 /*TOOLWINDOW*/) != 0) return true;
                int cloaked;
                if (DwmGetWindowAttribute(h, 14 /*DWMWA_CLOAKED*/, out cloaked, 4) == 0 && cloaked != 0) return true;   // 다른 가상 데스크톱·숨은 앱
                var sb = new System.Text.StringBuilder(256);
                GetWindowText(h, sb, 256);
                string title = sb.ToString().Trim();
                if (title.Length == 0) return true;
                uint pid;
                Native.GetWindowThreadProcessId(h, out pid);
                string n;
                if (pid == own || !pidName.TryGetValue(pid, out n) || n.Length == 0 || Skip.Contains(n)) return true;
                if (!result.ContainsKey(n)) result[n] = title.Length > 60 ? title.Substring(0, 60) + "…" : title;
                return true;
            }, IntPtr.Zero);
            return result;
        }
    }
}
