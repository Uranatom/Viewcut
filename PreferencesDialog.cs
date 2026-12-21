namespace Viewcut;

internal sealed class PreferencesDialog : Form
{
    private readonly Dictionary<string, RadioButton> languages = [];
    private readonly Dictionary<string, RadioButton> themes = [];
    internal static readonly Size LogicalSize = new(480, 448);
    private bool updating;

    public PreferencesDialog(Func<string, bool> setLanguage, Func<string, bool> setTheme)
    {
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font(UiFonts.Text, 9.5f);
        Text = L.T("偏好设置");
        AccessibleName = "Viewcut Preferences";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = EditorTheme.Background;
        ForeColor = EditorTheme.Text;
        ClientSize = LogicalSize;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true,
            ColumnCount = 1, RowCount = 6, Padding = new Padding(24) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var row = 0; row < 5; row++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var languageRow = Options(languages, [("zh-CN", "简体中文"), ("en-US", "English")], setLanguage);
        var themeRow = Options(themes, [
            ("dark", L.T("深色")), ("light", L.T("浅色")),
            ("graphite", L.T("石墨黑")), ("paper", L.T("暖纸白")),
            ("midnight", L.T("午夜蓝")), ("ice", L.T("冰川蓝")),
            ("system", L.T("跟随系统"))], setTheme);
        layout.Controls.Add(Caption(L.T("语言")), 0, 0);
        layout.Controls.Add(languageRow, 0, 1);
        layout.Controls.Add(Caption(L.T("界面主题")), 0, 2);
        layout.Controls.Add(themeRow, 0, 3);
        layout.Controls.Add(new Label { Text = L.T("立即应用并自动保存。"), AutoSize = true,
            ForeColor = EditorTheme.Muted, Margin = new Padding(0, 3, 0, 6) }, 0, 4);
        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true,
            FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        var close = new FluentButton { Text = L.T("关闭"), DialogResult = DialogResult.OK, Emphasized = true };
        footer.Controls.Add(close);
        layout.Controls.Add(footer, 0, 5);
        Controls.Add(layout);
        AcceptButton = CancelButton = close;
        L.Changed += ApplyPreferences;
        EditorTheme.Changed += ApplyPreferences;
        HandleCreated += (_, _) => EditorTheme.ApplyWindow(this);
        ApplyPreferences();

        FlowLayoutPanel Options(Dictionary<string, RadioButton> controls, (string Code, string Label)[] choices, Func<string, bool> change)
        {
            var row = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true,
                Margin = new Padding(0, 4, 0, 12) };
            foreach (var (code, label) in choices)
            {
                RadioButton radio = controls == themes && code != "system"
                    ? new ThemeOption(code) { AutoSize = true, Cursor = Cursors.Hand, Margin = new Padding(0, 3, 8, 3) }
                    : new RadioButton { AutoSize = true, Margin = new Padding(0, 5, 22, 5) };
                radio.Text = label;
                radio.AccessibleName = code;
                radio.UseVisualStyleBackColor = false;
                radio.CheckedChanged += (_, _) =>
                {
                    if (updating || !radio.Checked) return;
                    change(code);
                    ApplyPreferences();
                };
                controls.Add(code, radio);
                row.Controls.Add(radio);
                if (code is "light" or "paper" or "ice") row.SetFlowBreak(radio, true);
            }
            return row;
        }
    }

    private sealed class ThemeOption(string code) : RadioButton
    {
        public override Size GetPreferredSize(Size proposedSize) => LogicalToDeviceUnits(new Size(204, 42));

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var scale = DeviceDpi / 96f;
            var colors = EditorTheme.Swatch(code);
            var hover = ClientRectangle.Contains(PointToClient(MousePosition));
            g.Clear(EditorTheme.Background);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var path = new System.Drawing.Drawing2D.GraphicsPath();
            path.AddRoundedRectangle(new RectangleF(1,1,Width-3,Height-3),new SizeF(7*scale,7*scale));
            using var bg = new SolidBrush(Checked ? EditorTheme.Playing : hover ? EditorTheme.Hover : EditorTheme.Surface);
            using var pen = new Pen(Checked ? EditorTheme.Accent : EditorTheme.Border, scale);
            g.FillPath(bg,path);
            g.DrawPath(pen,path);
            var x = 13 * scale;
            foreach (var color in new[] { colors[1], colors[3], colors[6] })
            {
                using var brush = new SolidBrush(color);
                var circle = new RectangleF(x,Height/2f-7*scale,14*scale,14*scale);
                g.FillEllipse(brush,circle);
                g.DrawEllipse(Pens.Gray,circle);
                x += 11 * scale;
            }
            var left = LogicalToDeviceUnits(61);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(left,0,Width-left-LogicalToDeviceUnits(26),Height),
                EditorTheme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            if (Checked)
            {
                var cx = Width-18*scale;
                var cy = Height/2f;
                pen.Width = 2*scale;
                g.DrawLines(pen,new PointF[] {new(cx-6*scale,cy),new(cx-2*scale,cy+4*scale),new(cx+5*scale,cy-4*scale)});
            }
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-4,-4));
        }
    }

    private static Label Caption(string text) => new() { Text = text, AutoSize = true,
        Margin = Padding.Empty, ForeColor = EditorTheme.Text };

    private void ApplyPreferences()
    {
        updating = true;
        SuspendLayout();
        L.ApplyTree(this);
        EditorTheme.ApplyTree(this);
        foreach (var (code, radio) in languages) radio.Checked = code == L.Language;
        foreach (var (code, radio) in themes) radio.Checked = code == EditorTheme.Mode;
        ResumeLayout(true);
        updating = false;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { L.Changed -= ApplyPreferences; EditorTheme.Changed -= ApplyPreferences; }
        base.Dispose(disposing);
    }
}
