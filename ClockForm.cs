using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;

using static MapleBar.Native;

namespace MapleBar;

/// <summary>
/// 게임 화면 위에 떠 있는 작은 시계 (메이플에는 시계가 없다).
/// 끌어서 옮기면 그 자리를 기억한다. 오른쪽 버튼으로 모양을 고른다.
/// 시계 여러 개 보기를 켜면 서울 기준 시간 차이를 둔 시계들을 넘겨 보거나 모아 본다.
/// 눌러도 게임에서 키보드를 빼앗지 않는다.
/// </summary>
sealed class ClockForm : Form
{
    readonly Settings st;
    readonly float sc;
    readonly System.Windows.Forms.Timer tick = new() { Interval = 200 };
    static readonly CultureInfo Ko = new("ko-KR");

    readonly Font bigFont, smallFont, secFont, dateFont;
    readonly SolidBrush shadowBrush = new(Color.FromArgb(9, 20, 10, 40)); // 그림자 색은 고정이라 재사용
    Point pos;         // 창 왼쪽 위 (그림자 포함)
    Size size;
    string drawnKey = "";
    bool hover, menuOpen;

    int S(float v) => UI.Scale(v, sc);
    int M => S(14); // 그림자 여백

    public ClockForm(Settings st, float sc)
    {
        this.st = st; this.sc = sc;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Cursor = Cursors.SizeAll;
        bigFont = new Font("Segoe UI Semibold", 36f * sc, GraphicsUnit.Pixel);
        secFont = new Font("Segoe UI Semibold", 16f * sc, GraphicsUnit.Pixel);
        smallFont = new Font("맑은 고딕", 13f * sc, FontStyle.Bold, GraphicsUnit.Pixel);
        dateFont = new Font("맑은 고딕", 12.5f * sc, FontStyle.Bold, GraphicsUnit.Pixel);
        probeG = Graphics.FromImage(probe);
        probeG.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        tick.Tick += (_, _) => Redraw();
        BuildMenu();
    }

    /// <summary>보여야 하면 띄우고 제자리에 둔다. 바의 게임 확인 타이머(0.5초)에서 부른다.</summary>
    public void Sync(bool want)
    {
        want &= st.ClockOn;
        if (!want)
        {
            if (Visible) { Hide(); tick.Stop(); }
            return;
        }
        if (!Visible) { DrawNow(); pos = Home(); } // 크기를 먼저 알아야 제자리에 처음부터 뜬다
        Redraw(force: !Visible);
        if (dragFrom == null) MoveTo(Home());
        if (!tick.Enabled) tick.Start();
    }

    // ── 자리: 주 모니터 기준 비율로 기억한다 (게임 창 위치는 읽지 않는다) ──
    static Rectangle Area => Screen.PrimaryScreen!.WorkingArea;

    Point Home()
    {
        var area = Area;
        // 기본: 오른쪽 위 구석
        double fx = st.ClockFX ?? double.NaN, fy = st.ClockFY ?? double.NaN;
        int cx = double.IsNaN(fx) ? area.Right - S(14) - (size.Width - 2 * M) / 2 : area.Left + (int)Math.Round(fx * area.Width);
        int top = double.IsNaN(fy) ? area.Top + S(10) : area.Top + (int)Math.Round(fy * area.Width);
        var p = new Point(cx - size.Width / 2, top - M);
        // 화면 밖으로 나가지 않게
        var scr = Screen.FromPoint(new Point(cx, top)).Bounds;
        p.X = Math.Clamp(p.X, scr.Left - M, Math.Max(scr.Left - M, scr.Right - size.Width + M));
        p.Y = Math.Clamp(p.Y, scr.Top - M, Math.Max(scr.Top - M, scr.Bottom - size.Height + M));
        return p;
    }

    void SaveHome()
    {
        var area = Area;
        st.ClockFX = (pos.X + size.Width / 2 - area.Left) / (double)area.Width;
        st.ClockFY = (pos.Y + M - area.Top) / (double)area.Width;
        st.Save();
    }

    void MoveTo(Point p)
    {
        if (p == pos) return;
        pos = p;
        Present(null);
    }

    // ── 그리기 ──
    Bitmap? bmp; // 화면에 올리는 그림. 크기가 같으면 다시 쓴다 (화면에는 올릴 때 복사되어 들어간다)
    // 글자 재기·그리기에 쓰는 것들은 바뀌지 않으므로 한 번만 만든다
    readonly StringFormat fmt = MakeFormat();
    readonly Bitmap probe = new(1, 1);
    readonly Graphics probeG;

    static StringFormat MakeFormat()
    {
        var f = (StringFormat)StringFormat.GenericTypographic.Clone();
        f.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
        return f;
    }

    // ── 시계 여러 개 (시계 설정에서 켠다) ──
    public const int MaxClocks = 5;
    readonly record struct Face(DateTime Time, string? Name);

    /// <summary>시계 이름. 비워 두면 "서울", "서울 +3"처럼 시간 차이로 부른다</summary>
    public static string NameOf(ClockZone z, int i) =>
        !string.IsNullOrWhiteSpace(z.Name) ? z.Name.Trim() : i == 0 ? "서울" : "서울 " + Gap(z.Minutes);

    /// <summary>시간 차이 글자: +3, -1, +5:30</summary>
    public static string Gap(int m)
    {
        int a = Math.Abs(m);
        return (m < 0 ? "-" : "+") + (a % 60 == 0 ? $"{a / 60}" : $"{a / 60}:{a % 60:00}");
    }

    /// <summary>보여 줄 시계들과 폭을 맞출 모든 시계. 넘겨 보기면 지금 차례(page) 하나만 보인다 (아니면 page = -1)</summary>
    (List<Face> shown, List<Face> all, int page) Faces()
    {
        if (!st.ClockCustom) { var one = new List<Face> { new(DateTime.Now, null) }; return (one, one, -1); }
        var seoul = DateTime.UtcNow.AddHours(9); // PC 시간대와 상관없이 서울 시각
        var zs = st.Clocks.Take(MaxClocks).ToList();
        if (zs.Count == 0) zs.Add(new ClockZone());
        var all = zs.Select((z, i) => (z, i)).Where(p => p.z.Show)
            .Select(p => new Face(seoul.AddMinutes(p.i == 0 ? 0 : p.z.Minutes), NameOf(p.z, p.i))).ToList();
        if (all.Count == 0) all.Add(new Face(seoul, NameOf(zs[0], 0))); // 다 끄면 서울 시계 하나
        if (st.ClockMode == 1 || all.Count == 1) return (all, all, -1);
        int sec = Math.Clamp(st.ClockPageSec, 1, 60);
        int page = (int)(Environment.TickCount64 / 1000 / sec % all.Count);
        return (new List<Face> { all[page] }, all, page);
    }

    Bitmap DrawNow() { var (shown, all, page) = Faces(); return Draw(shown, all, page); }

    /// <summary>시계 설정이 바뀌면 바로 다시 그리고 제자리에 둔다</summary>
    public void Restyle()
    {
        if (!Visible) return;
        Redraw(force: true);
        if (dragFrom == null) MoveTo(Home());
    }

    void Redraw(bool force = false)
    {
        var (shown, all, page) = Faces();
        var kb = new System.Text.StringBuilder();
        foreach (var f in shown) kb.Append(f.Time.ToString(st.ClockSeconds ? "yyyyMMddHHmmss" : "yyyyMMddHHmm")).Append(f.Name).Append('|');
        foreach (var f in all) kb.Append(f.Name).Append('|');
        kb.Append(page).Append(st.Clock24).Append(st.ClockDate).Append(st.ClockSeconds).Append(st.ClockVertical).Append(hover);
        string key = kb.ToString();
        if (!force && key == drawnKey) { KeepTop(); return; }
        drawnKey = key;
        var old = size;
        Present(Draw(shown, all, page));
        if (size != old && dragFrom == null) MoveTo(Home()); // 시계 수나 폭이 바뀌면 같은 가운데를 지킨다
    }

    static float Ascent(Font f) => f.Size * f.FontFamily.GetCellAscent(f.Style) / f.FontFamily.GetEmHeight(f.Style);
    static float LineH(Font f) => f.Size * (f.FontFamily.GetCellAscent(f.Style) + f.FontFamily.GetCellDescent(f.Style)) / f.FontFamily.GetEmHeight(f.Style);

    // 유리판 둥근 네모: 왼쪽 주황 띠 · 큰 시각 | 세로선 | 오전/오후(주황) · 날짜
    // 연한 연기색 위에 흰 빛을 얹어 어떤 배경에서도 흰 글씨가 읽히게 한다
    Bitmap Draw(List<Face> shown, List<Face> all, int page)
    {
        bool h24 = st.Clock24, sec = st.ClockSeconds, date = st.ClockDate;
        var pg = probeG;
        float W(string s, Font f) => pg.MeasureString(s, f, PointF.Empty, fmt).Width;

        // 폭은 가장 넓은 값과 모든 시계 이름 기준 (분·날짜·차례가 바뀔 때마다 들썩이지 않게)
        float bigW = W(h24 ? "23:59" : "12:59", bigFont);
        float secW = sec ? S(2) + W(":59", secFont) : 0;
        float topW = h24 ? 0 : W("오후", smallFont);
        foreach (var f in all)
            if (f.Name != null) topW = Math.Max(topW, W(f.Name, smallFont) + (h24 ? 0 : W(" 오후", smallFont)));
        float colW = Math.Max(topW, date ? W("12월 31일 수", dateFont) : 0);
        bool col = colW > 0;
        int stripe = S(4), padL = S(20), padR = S(20), gap = S(14);
        float digitH = bigFont.Size * 0.72f;              // 숫자 실제 높이
        float digitTop = Ascent(bigFont) - digitH;        // 줄 위쪽에서 숫자 윗면까지
        int cardW = (int)Math.Ceiling(padL + bigW + secW + (col ? gap * 2 + Math.Max(1, sc) + colW : 0) + padR);
        int cardH = (int)Math.Ceiling(digitH + S(30));
        // 모아 보기는 시계 판을 가로로 늘어놓거나 세로로 쌓는다
        int n = shown.Count, between = S(10);
        bool vert = st.ClockVertical;
        int allW = vert ? cardW : n * cardW + (n - 1) * between;
        int allH = vert ? n * cardH + (n - 1) * between : cardH;
        size = new Size(allW + 2 * M, allH + 2 * M);

        // 그림판은 다시 쓴다. 크기가 바뀔 때만 새로 만든다 (아래에서 투명하게 지우고 처음부터 그린다)
        if (bmp == null || bmp.Size != size)
        {
            bmp?.Dispose();
            bmp = new Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        }
        var b = bmp;
        using var g = Graphics.FromImage(b);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Transparent);
        for (int i = 0; i < n; i++)
            Card(new RectangleF(M + (vert ? 0 : i * (cardW + between)), M + (vert ? i * (cardH + between) : 0), cardW, cardH), shown[i]);
        return b;

        // 시계 판 하나
        void Card(RectangleF card, Face face)
        {
            var now = face.Time;
            string hm = now.ToString(h24 ? "H:mm" : "h:mm", Ko);
            string ss = ":" + now.ToString("ss");
            string? ampm = h24 ? null : (now.Hour < 12 ? "오전" : "오후");
            string? bottom = date ? now.ToString("M월 d일 ddd", Ko) : null;
            bool top = face.Name != null || ampm != null;
            float r = S(14);
            // 부드럽게 퍼지는 그림자
            for (int i = 8; i >= 1; i--)
            {
                var sr = card; sr.Inflate(i * sc, i * sc); sr.Offset(0, S(4));
                using var sp = UI.RoundRect(sr, r + i * sc);
                g.FillPath(shadowBrush, sp);
            }
            using (var cp = UI.RoundRect(card, r))
            {
                using (var smoke = new SolidBrush(Color.FromArgb(hover ? 175 : 160, 22, 18, 34))) g.FillPath(smoke, cp);
                using (var glass = new LinearGradientBrush(card, Color.FromArgb(hover ? 50 : 40, 255, 255, 255), Color.FromArgb(hover ? 18 : 10, 255, 255, 255), 90f)) g.FillPath(glass, cp);
                // 왼쪽 주황 띠 (판 모서리를 따라 잘린다)
                var keep = g.Clip;
                g.SetClip(cp);
                using (var ob = new LinearGradientBrush(new RectangleF(card.X, card.Y - 1, stripe, card.Height + 2), Color.FromArgb(255, 197, 107), Color.FromArgb(255, 122, 26), 90f))
                    g.FillRectangle(ob, card.X, card.Y, stripe, card.Height);
                g.Clip = keep;
                using var edge = new Pen(Color.FromArgb(105, 255, 255, 255), Math.Max(1, sc));
                using var ep = UI.RoundRect(RectangleF.Inflate(card, -0.5f, -0.5f), r - 0.5f); g.DrawPath(edge, ep); // 1px 선을 픽셀 칸 안에
            }
            // 윗면 빛 반사 한 줄
            var hl = RectangleF.Inflate(card, -sc, -sc);
            using (var hp = UI.RoundRect(hl, r - sc))
            using (var hb = new LinearGradientBrush(new RectangleF(hl.X, hl.Y - 1, hl.Width, hl.Height / 2 + 2), Color.FromArgb(90, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f))
            using (var hpen = new Pen(hb, Math.Max(1, sc)))
                g.DrawPath(hpen, hp);

            void Text(string s, Font f, Color c, float tx, float ty)
            {
                tx = (float)Math.Round(tx); ty = (float)Math.Round(ty); // 픽셀에 맞춰야 글씨가 번지지 않는다
                using var tb = new SolidBrush(c);
                g.DrawString(s, f, tb, tx, ty, fmt);
            }
            // 숫자는 글자 모양 그대로 칠한다: 반투명 판 위에 글자를 찍으면 가장자리가 뿌옇게 번진다.
            // 얇은 어두운 테두리를 먼저 둘러 밝은 배경 위에서도 또렷하게 한다.
            void Digits(string s, Font f, Color c, float tx, float ty)
            {
                using var p = new GraphicsPath();
                p.AddString(s, f.FontFamily, (int)f.Style, f.Size, new PointF((float)Math.Round(tx), (float)Math.Round(ty)), fmt);
                using (var rim = new Pen(Color.FromArgb(120, 8, 4, 18), Math.Max(2f, 2.5f * sc)) { LineJoin = LineJoin.Round })
                    g.DrawPath(rim, p);
                using var tb = new SolidBrush(c);
                g.FillPath(tb, p);
            }
            float x = card.Left + padL, y = card.Top + (cardH - digitH) / 2f, baseY = y + digitH;
            Digits(hm, bigFont, Color.White, x, y - digitTop);
            float tx = x + W(hm, bigFont);
            if (sec) { tx += S(2); Digits(ss, secFont, Color.FromArgb(235, 255, 255, 255), tx, baseY - Ascent(secFont) + S(1)); }
            if (col)
            {
                float lx = (float)Math.Round(x + bigW + secW + gap) + 0.5f;
                using (var lp = new Pen(Color.FromArgb(100, 255, 255, 255), Math.Max(1, sc)))
                    g.DrawLine(lp, lx, card.Top + S(13), lx, card.Bottom - S(13));
                float cx = lx + Math.Max(1, sc) + gap;
                var orange = Color.FromArgb(255, 197, 107);
                float th = top ? LineH(smallFont) : 0, bh = bottom == null ? 0 : LineH(dateFont);
                float cy = card.Top + (cardH - th - bh - (top && bottom != null ? S(1) : 0)) / 2f;
                if (top)
                {
                    // 윗줄: 시계 이름(흰색) · 오전/오후(주황)
                    float nx = cx;
                    if (face.Name != null) { Text(face.Name, smallFont, Color.FromArgb(225, 255, 255, 255), nx, cy); nx += W(face.Name + " ", smallFont); }
                    if (ampm != null) Text(ampm, smallFont, orange, nx, cy);
                    cy += th + S(1);
                }
                if (bottom != null) Text(bottom, dateFont, Color.FromArgb(245, 255, 255, 255), cx, cy);
            }
            // 넘겨 보기: 아래쪽 가운데 점으로 몇 번째 시계인지 보여 준다
            if (page >= 0)
            {
                float dr = Math.Max(1.5f, 2f * sc), step = S(8);
                float x0 = card.Left + card.Width / 2f - (all.Count - 1) * step / 2f, dy = card.Bottom - S(6);
                for (int k = 0; k < all.Count; k++)
                {
                    using var db = new SolidBrush(Color.FromArgb(k == page ? 235 : 80, 255, 255, 255));
                    g.FillEllipse(db, x0 + k * step - dr, dy - dr, dr * 2, dr * 2);
                }
            }
        }
    }

    // ── 화면에 올리기 (반투명 가장자리까지) ──
    void Present(Bitmap? fresh)
    {
        if (!Visible) { Show(); }
        if (!IsHandleCreated) return;
        try
        {
            if (fresh == null) MoveLayered(Handle, pos); // 그림은 그대로, 자리만 옮긴다
            else PushLayered(Handle, fresh, pos);
        }
        finally
        {
            KeepTop();
        }
    }

    void KeepTop()
    {
        if (menuOpen || !IsHandleCreated || !Visible) return;
        SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_KEEP | SWP_NOOWNERZORDER);
    }

    // ── 끌어서 옮기기 ──
    Point? dragFrom;
    Point dragStart;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left) { dragFrom = Cursor.Position; dragStart = pos; }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragFrom is Point f && MouseButtons == MouseButtons.Left)
            MoveTo(new Point(dragStart.X + Cursor.Position.X - f.X, dragStart.Y + Cursor.Position.Y - f.Y));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (dragFrom == null) return;
        dragFrom = null;
        if (pos != dragStart) SaveHome();
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Redraw(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Redraw(); }

    // ── 오른쪽 버튼 메뉴 ──
    void BuildMenu()
    {
        var menu = UI.Rounded(new ContextMenuStrip { Font = new Font("맑은 고딕", 9.5f * UI.Z), ShowImageMargin = false, ShowCheckMargin = true });
        ToolStripMenuItem Check(string text, Func<bool> get, Action<bool> set)
        {
            var it = new ToolStripMenuItem(text) { CheckOnClick = true };
            it.CheckedChanged += (_, _) => { if (it.Checked == get()) return; set(it.Checked); st.Save(); Redraw(force: true); MoveTo(Home()); };
            menu.Opening += (_, _) => it.Checked = get();
            return it;
        }
        menu.Items.Add(Check("초 보기", () => st.ClockSeconds, v => st.ClockSeconds = v));
        menu.Items.Add(Check("날짜 보기", () => st.ClockDate, v => st.ClockDate = v));
        menu.Items.Add(Check("24시간으로 보기", () => st.Clock24, v => st.Clock24 = v));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("시계 여러 개 설정", null, (_, _) => ClockSetForm.Open(st, Restyle));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("처음 자리로", null, (_, _) => { st.ClockFX = st.ClockFY = null; st.Save(); MoveTo(Home()); });
        menu.Items.Add("시계 숨기기", null, (_, _) => { st.ClockOn = false; st.Save(); Sync(false); });
        menu.Opened += (_, _) => menuOpen = true;
        menu.Closed += (_, _) => menuOpen = false;
        ContextMenuStrip = menu;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST;
            return cp;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            tick.Dispose(); bmp?.Dispose(); shadowBrush.Dispose();
            fmt.Dispose(); probeG.Dispose(); probe.Dispose();
            bigFont.Dispose(); smallFont.Dispose(); secFont.Dispose(); dateFont.Dispose();
            var menuFont = ContextMenuStrip?.Font; ContextMenuStrip?.Dispose(); menuFont?.Dispose(); // 폼이 메뉴를 대신 치워 주지 않는다
        }
        base.Dispose(disposing);
    }
}
