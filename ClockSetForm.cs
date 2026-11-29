namespace MapleBar;

/// <summary>
/// 시계 여러 개 설정 창. 켜면 시계마다 이름과 서울 기준 시간 차이(시간·분)를 정하고,
/// 넘겨 보기(정한 초마다 다음 시계)나 모아 보기(가로·세로로 한꺼번에)를 고른다.
/// 바꾸면 바로 저장하고 시계에 반영한다.
/// </summary>
sealed class ClockSetForm : Form
{
    static ClockSetForm? open;

    /// <summary>창을 띄운다. 이미 떠 있으면 그 창을 앞으로 가져온다</summary>
    public static void Open(Settings st, Action changed)
    {
        if (open is { IsDisposed: false }) { open.Activate(); return; }
        var f = open = new ClockSetForm(st, changed);
        var a = Screen.FromPoint(Cursor.Position).WorkingArea;
        f.Location = new Point(a.Left + (a.Width - f.Width) / 2, a.Top + (a.Height - f.Height) / 4);
        f.Show();
    }

    readonly Settings st;
    readonly Action changed;
    readonly float sc;
    readonly Pen border = new(UI.Line);
    readonly Font fTitle, fText, fBold, fSmall;
    int S(float v) => UI.Scale(v, sc);

    ClockSetForm(Settings st, Action changed)
    {
        this.st = st; this.changed = changed;
        sc = DeviceDpi / 96f * UI.Z;
        fTitle = new Font("맑은 고딕", 11.5f * UI.Z, FontStyle.Bold);
        fText = new Font("맑은 고딕", 9.5f * UI.Z);
        fBold = new Font("맑은 고딕", 9.5f * UI.Z, FontStyle.Bold);
        fSmall = new Font("맑은 고딕", 8.5f * UI.Z);
        Text = "시계 설정";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = UI.Back;
        AutoScaleMode = AutoScaleMode.None;
        KeyPreview = true;
        if (st.Clocks.Count == 0) st.Clocks.Add(new ClockZone());
        Build();
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) { e.Handled = true; Close(); } };
        MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) Native.DragWindow(Handle); }; // 빈 곳을 끌어서 옮긴다
        Paint += (_, e) => e.Graphics.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
        HandleCreated += (_, _) => UI.RoundCorners(Handle);
    }

    void Changed() { st.Save(); changed(); }

    /// <summary>칸 수나 보는 방법이 바뀌면 창을 다시 짠다 (누른 단추가 사라지므로 클릭이 끝난 뒤에)</summary>
    void Rebuild() => BeginInvoke(Build);

    void Build()
    {
        SuspendLayout();
        var old = Controls.Cast<Control>().ToList();
        Controls.Clear();
        foreach (var c in old) c.Dispose();

        int w = S(480), x0 = S(18), rowH = S(30);
        Controls.Add(new Panel { BackColor = UI.Accent, Location = Point.Empty, Size = new Size(w, S(5)) });
        var title = Lbl("시계 설정", fTitle, UI.Text, x0, S(18));
        var close = Btn("닫기", false, () => Close(), 0, S(14), S(56));
        close.Left = w - x0 - close.Width;
        int y = S(56);

        var sw = new RectSwitch(sc, "시계 여러 개 보기", st.ClockCustom) { Font = fBold, ForeColor = UI.Text, Location = new Point(x0, y) };
        sw.Changed += v => { st.ClockCustom = v; Changed(); Rebuild(); };
        Controls.Add(sw);
        y += rowH + S(2);
        Lbl(st.ClockCustom ? "서울 시각을 기준으로 시계마다 시간 차이를 정해요" : "끄면 지금처럼 시계 하나만 보여요", fSmall, UI.Sub, x0, y);
        y += S(26);

        if (st.ClockCustom)
        {
            int labelW = S(84), segW = S(96);
            // 보는 방법
            Row("보는 방법", y);
            Btn("넘겨 보기", st.ClockMode == 0, () => { st.ClockMode = 0; Changed(); Rebuild(); }, x0 + labelW, y, segW);
            Btn("모아 보기", st.ClockMode == 1, () => { st.ClockMode = 1; Changed(); Rebuild(); }, x0 + labelW + segW + S(8), y, segW);
            y += rowH + S(10);
            if (st.ClockMode == 0)
            {
                Row("넘기는 간격", y);
                var nb = Num(1, 60, Math.Clamp(st.ClockPageSec, 1, 60), x0 + labelW, y);
                nb.ValueChanged += (_, _) => { st.ClockPageSec = nb.Value; Changed(); };
                Lbl("초마다 다음 시계", fText, UI.Text, nb.Right + S(6), y, rowH);
            }
            else
            {
                Row("놓는 방향", y);
                Btn("가로로", !st.ClockVertical, () => { st.ClockVertical = false; Changed(); Rebuild(); }, x0 + labelW, y, segW);
                Btn("세로로", st.ClockVertical, () => { st.ClockVertical = true; Changed(); Rebuild(); }, x0 + labelW + segW + S(8), y, segW);
            }
            y += rowH + S(16);

            Lbl($"시계 ({st.Clocks.Count}/{ClockForm.MaxClocks})", fBold, UI.Text, x0, y);
            Lbl("보이기 · 이름 · 서울 기준 시간 차이", fSmall, UI.Sub, x0 + S(86), y + S(2));
            y += S(26);
            for (int i = 0; i < Math.Min(st.Clocks.Count, ClockForm.MaxClocks); i++)
            {
                ClockRow(i, x0, y, w);
                y += rowH + S(8);
            }
            if (st.Clocks.Count < ClockForm.MaxClocks)
            {
                Btn("+ 시계 추가", false, () => { st.Clocks.Add(new ClockZone()); Changed(); Rebuild(); }, x0, y, w - 2 * x0);
                y += rowH + S(8);
            }
        }
        ClientSize = new Size(w, y + S(10));
        ResumeLayout();
        Invalidate();
    }

    /// <summary>시계 한 줄: 이름 칸 · (+/−) 시간 분 · 삭제. 첫 시계는 서울 기준이라 시간 차이가 없다</summary>
    void ClockRow(int i, int x, int y, int w)
    {
        var z = st.Clocks[i];
        int rowH = S(30);
        var show = new TickBox(sc, z.Show) { Location = new Point(x, y + (rowH - S(22)) / 2) };
        show.Changed += v => { z.Show = v; Changed(); };
        UI.SetTip(show, "체크하면 시계에 보여요");
        Controls.Add(show);
        x = show.Right + S(8);
        var name = new TextField
        {
            Font = fText, MaxLength = 8, ImeMode = ImeMode.NoControl, Text = z.Name,
            PlaceholderText = ClockForm.NameOf(new ClockZone { Minutes = z.Minutes }, i),
            Width = S(120), Radius = S(8),
        };
        name.Location = new Point(x, y + (rowH - name.Height) / 2);
        Controls.Add(name);
        int cx = name.Right + S(12);
        if (i == 0)
        {
            z.Minutes = 0;
            name.TextChanged += (_, _) => { z.Name = name.Text; Changed(); };
            Lbl("기준 시각 (서울)", fText, UI.Sub, cx, y, rowH);
            return;
        }

        bool neg = z.Minutes < 0;
        int abs = Math.Abs(z.Minutes);
        var sign = Btn(neg ? "−" : "+", false, () => { }, cx, y, S(30));
        var hours = Num(0, 23, Math.Min(23, abs / 60), sign.Right + S(6), y);
        var hl = Lbl("시간", fText, UI.Text, hours.Right + S(4), y, rowH);
        var mins = Num(0, 59, abs % 60, hl.Right + S(8), y);
        var ml = Lbl("분", fText, UI.Text, mins.Right + S(4), y, rowH);
        void Apply()
        {
            z.Minutes = (neg ? -1 : 1) * (hours.Value * 60 + mins.Value);
            name.PlaceholderText = ClockForm.NameOf(new ClockZone { Minutes = z.Minutes }, i);
            Changed();
        }
        sign.Click += (_, _) => { neg = !neg; sign.Text = neg ? "−" : "+"; Apply(); };
        UI.SetTip(sign, "누르면 + / − 가 바뀌어요");
        hours.ValueChanged += (_, _) => Apply();
        mins.ValueChanged += (_, _) => Apply();
        name.TextChanged += (_, _) => { z.Name = name.Text; Changed(); };
        var del = Btn("삭제", false, () => { st.Clocks.Remove(z); Changed(); Rebuild(); }, 0, y, S(50));
        del.Left = w - S(18) - del.Width;
    }

    // ── 부품 ──
    void Row(string text, int y) => Lbl(text, fText, UI.Sub, S(18), y, S(30));

    Label Lbl(string text, Font font, Color color, int x, int y, int rowH = 0)
    {
        var l = new Label { Text = text, Font = font, ForeColor = color, AutoSize = true, BackColor = Color.Transparent, UseMnemonic = false };
        l.Location = new Point(x, rowH > 0 ? y + (rowH - l.PreferredHeight) / 2 : y);
        l.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) Native.DragWindow(Handle); };
        Controls.Add(l);
        return l;
    }

    /// <summary>둥근 네모 단추. on이면 주황(고른 것), 아니면 회색</summary>
    RoundLabel Btn(string text, bool on, Action click, int x, int y, int w)
    {
        Color back = on ? UI.Accent : UI.HoverBack, fore = on ? Color.White : UI.Text;
        var b = new RoundLabel
        {
            AutoSize = false, Size = new Size(w, S(30)), Radius = S(8), Text = text, Fill = back, ForeColor = fore,
            TextAlign = ContentAlignment.MiddleCenter, Font = fBold, Cursor = Cursors.Hand, UseMnemonic = false,
            Location = new Point(x, y),
        };
        b.MouseEnter += (_, _) => b.Fill = ControlPaint.Dark(back, 0.05f);
        b.MouseLeave += (_, _) => b.Fill = back;
        b.Click += (_, _) => click();
        Controls.Add(b);
        return b;
    }

    NumBox Num(int min, int max, int value, int x, int y)
    {
        var nb = new NumBox
        {
            Minimum = min, Maximum = max, Value = value,
            Size = new Size(S(54), S(30)), Radius = S(8), Font = fBold, ForeColor = UI.Text, Location = new Point(x, y),
        };
        Controls.Add(nb);
        return nb;
    }

    /// <summary>둥근 네모 체크 칸. 켜지면 주황 바탕에 흰 체크</summary>
    sealed class TickBox : Control
    {
        readonly float sc;
        bool on, hot;
        public event Action<bool>? Changed;
        int S(float v) => UI.Scale(v, sc);

        public TickBox(float sc, bool on)
        {
            this.sc = sc; this.on = on;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Size = new Size(S(22), S(22));
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }
        protected override void OnClick(EventArgs e) { base.OnClick(e); on = !on; Invalidate(); Changed?.Invoke(on); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using var path = UI.RoundRect(r, S(5));
            Color fill = on ? UI.Accent : UI.HoverBack;
            if (hot) fill = ControlPaint.Dark(fill, 0.06f);
            using (var b = new SolidBrush(fill)) g.FillPath(b, path);
            if (!on) { using var p = new Pen(UI.Line); g.DrawPath(p, path); return; }
            using var pen = new Pen(Color.White, Math.Max(2f, S(2.2f)))
            { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round, LineJoin = System.Drawing.Drawing2D.LineJoin.Round };
            float w = Width, h = Height;
            g.DrawLines(pen, new[] { new PointF(w * 0.26f, h * 0.52f), new PointF(w * 0.43f, h * 0.69f), new PointF(w * 0.75f, h * 0.33f) });
        }
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ClassStyle |= 0x20000; // 그림자 (CS_DROPSHADOW)
            return cp;
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        if (open == this) open = null;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { border.Dispose(); fTitle.Dispose(); fText.Dispose(); fBold.Dispose(); fSmall.Dispose(); }
        base.Dispose(disposing);
    }
}
