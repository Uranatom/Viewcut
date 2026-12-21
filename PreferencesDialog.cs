using System.Drawing.Drawing2D;

namespace Viewcut;

internal sealed class PreferencesDialog : Form
{
    internal static readonly Size LogicalSize = new(660, 484);
    private readonly Dictionary<string, RadioButton> languages = [];
    private readonly Dictionary<string, RadioButton> modes = [];
    private readonly Pill preset = new() { Name = "preset", Cursor = Cursors.Hand };
    private readonly Pill[] colors = [new(), new(), new()];
    private readonly ContextMenuStrip menu = EditorTheme.ContextMenu();
    private bool updating;
    private readonly CancellationTokenSource lifetime = new();

    public PreferencesDialog(Func<string, bool> setLanguage, Func<string, bool> setTheme,
        Func<CancellationToken, Task<Version?>>? checkRelease = null)
    {
        AutoScaleDimensions = new SizeF(96,96);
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
        AutoScroll = true;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(22,10,22,10),
            ColumnCount = 2, RowCount = 7, Margin = Padding.Empty };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46));
        foreach (var height in new[] { 54, 88, 66, 66, 66, 66, 58 })
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, height));
        layout.Paint += (_, e) => {
            using var rule = new Pen(EditorTheme.Border);
            var y = layout.Padding.Top;
            foreach (var height in layout.GetRowHeights().SkipLast(1))
            {
                y += height;
                e.Graphics.DrawLine(rule, layout.Padding.Left,y,layout.Width-layout.Padding.Right,y);
            }
        };
        var languageRow = Choices(languages,[("zh-CN","简体中文"),("en-US","English")],setLanguage);
        var modeRow = Choices(modes,[("system","系统"),("light","浅色"),("dark","深色")],
            mode => setTheme(EditorTheme.Choice(EditorTheme.Family,mode)));
        Row(0,"语言",null,languageRow);
        Row(1,"颜色模式","选择浅色、深色或跟随系统。",modeRow);
        Row(2,"主题","切换模式时保留对应的主题配色。",preset);
        Row(3,"强调色","选中控件和高亮标记的颜色。",colors[0]);
        Row(4,"背景色","工作区和工具栏的底色。",colors[1]);
        Row(5,"文字色","主界面文字和图标的颜色。",colors[2]);
        foreach (var color in colors) { color.TabStop = false; color.AccessibleRole = AccessibleRole.StaticText; }
        preset.Click += (_, _) => {
            menu.ShowImageMargin = true;
            menu.ShowCheckMargin = true;
            menu.MinimumSize = new Size(preset.Width,0);
            menu.Show(preset, new Point(preset.Width,preset.Height+3),ToolStripDropDownDirection.BelowLeft);
        };
        for (int i = 0; i < EditorTheme.Pairs.Length; i++)
        {
            var family = i;
            var item = new ToolStripMenuItem { Name = EditorTheme.Pairs[i].Dark };
            item.Click += (_, _) => { setTheme(EditorTheme.Choice(family,EditorTheme.ColorMode)); ApplyPreferences(); };
            menu.Items.Add(item);
        }
        var close = new FluentButton { Text = L.T("关闭"), DialogResult = DialogResult.OK, Anchor = AnchorStyles.Right, Emphasized = true };
        var reset = new Button { Text = L.T("恢复默认主题"), AutoSize = true, FlatStyle = FlatStyle.Flat,
            Anchor = AnchorStyles.Left, ForeColor = EditorTheme.Accent, Cursor = Cursors.Hand };
        reset.FlatAppearance.BorderSize = 0;
        reset.Click += (_, _) => { setTheme(EditorTheme.DefaultMode); ApplyPreferences(); };
        var check = new Button { Name = "checkUpdates", Text = L.T("检查更新"), AutoSize = true,
            Anchor = AnchorStyles.Right, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
        check.FlatAppearance.BorderSize = 0;
        var status = new Label { Name = "updateStatus", Text = $"v{ReleaseCheck.Current}", AutoSize = true,
            Anchor = AnchorStyles.Right, ForeColor = EditorTheme.Muted };
        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 4, RowCount = 1 };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.Controls.AddRange([reset, status, check, close]);
        layout.Controls.Add(footer,0,6);
        layout.SetColumnSpan(footer,2);
        check.Click += async (_, _) =>
        {
            UpdateNotice.ManualCheckStarted = true;
            check.Enabled = false;
            status.Text = L.T("正在检查…");
            var token = lifetime.Token;
            try
            {
                var latest = await Task.Run(() => (checkRelease ?? ReleaseCheck.LatestAsync)(token), token);
                if (token.IsCancellationRequested || !Visible) return;
                if (latest is null) status.Text = L.T("检查失败，请重试");
                else if (latest <= ReleaseCheck.Current) status.Text = L.T("已是最新版");
                else
                {
                    status.Text = $"v{ReleaseCheck.Current}";
                    using var notice = new UpdateNotice(latest) { StartPosition = FormStartPosition.CenterParent };
                    notice.ShowDialog(this);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            finally { if (!token.IsCancellationRequested) check.Enabled = true; }
        };
        Controls.Add(layout);
        AcceptButton = CancelButton = close;
        L.Changed += ApplyPreferences;
        EditorTheme.Changed += ApplyPreferences;
        HandleCreated += (_, _) => EditorTheme.ApplyWindow(this);
        DpiChanged += (_, _) => ApplyPreferences();
        ApplyPreferences();

        void Row(int index,string title,string? hint, Control control)
        {
            var captions = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false,
                AutoSize = true, Anchor = AnchorStyles.Left, Margin = Padding.Empty };
            captions.Controls.Add(new Label { AutoSize = true, Text = L.T(title), Font = new Font(UiFonts.Text,10,FontStyle.Bold),
                Margin = Padding.Empty });
            if (hint != null) captions.Controls.Add(new Label { AutoSize = true, Text = L.T(hint),
                ForeColor = EditorTheme.Muted, Margin = new Padding(0,4,0,0) });
            control.AccessibleName = L.T(title);
            control.Anchor = AnchorStyles.Right;
            if (index == 1) control.Dock = DockStyle.Fill;
            control.Margin = index == 1 ? new Padding(0,2,0,2) : Padding.Empty;
            layout.Controls.Add(captions,0,index);
            layout.Controls.Add(control,1,index);
        }

        Control Choices(Dictionary<string,RadioButton> group,(string Id,string Label)[] options,Func<string,bool> change)
        {
            Control row = group == modes ? new ModeRow() : new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            foreach (var (id,label) in options)
            {
                RadioButton option = group == modes ? new ModePreview(id) : new RadioButton();
                option.AutoSize = group != modes;
                option.Cursor = Cursors.Hand;
                option.Text = L.T(label);
                option.AccessibleName = id;
                option.Margin = new Padding(8,0,0,0);
                option.CheckedChanged += (_,_) => {
                    if (updating || !option.Checked) return;
                    change(id);
                    ApplyPreferences();
                };
                group.Add(id,option);
                row.Controls.Add(option);
            }
            return row;
        }
    }

    private static void Box(Graphics g, RectangleF bounds, float radius, Color fill, Color border, float stroke)
    {
        using var path = new GraphicsPath();
        path.AddRoundedRectangle(bounds,new SizeF(radius,radius));
        using var brush = new SolidBrush(fill);
        using var pen = new Pen(border,stroke);
        g.FillPath(brush,path);
        g.DrawPath(pen,path);
    }

    // Distribute the actual column width, including any rounding at fractional DPI.
    private sealed class ModeRow : Panel
    {
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (Controls.Count != 3) return;
            int gap = Math.Min(Width/12,LogicalToDeviceUnits(8));
            int w = Math.Min(LogicalToDeviceUnits(76), Math.Max(1,(Width-2*gap)/3));
            int h = Math.Min(Height,LogicalToDeviceUnits(68));
            for (int i=0; i<3; i++)
                Controls[i].Bounds = new Rectangle(Width-3*w-2*gap+i*(w+gap),(Height-h)/2,w,h);
        }
    }

    private sealed class ModePreview(string code) : RadioButton
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(EditorTheme.Background);
            var scale = DeviceDpi / 96f;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var state = g.Save();
            g.ScaleTransform(Width / 76f, Math.Min(scale,Math.Max(1,Height-Font.Height)/46f));
            var hot = ClientRectangle.Contains(PointToClient(MousePosition)) || Focused && ShowFocusCues;
            Box(g,new(1,1,73,44),9,EditorTheme.Raised,Checked ? EditorTheme.Accent : hot ? EditorTheme.Muted : EditorTheme.Border,Checked ? 2 : 1);
            var pair = EditorTheme.Pairs[EditorTheme.Family];
            void Draw(string key)
            {
                var p = EditorTheme.Swatch(key);
                Box(g,new(7,7,61,32),4,p[1],p[3],1);
                using var side = new SolidBrush(p[2]);
                using var text = new SolidBrush(p[5]);
                using var accent = new SolidBrush(p[6]);
                g.FillRectangle(side,9,9,12,28);
                g.FillRectangle(text,26,12,19,2);
                g.FillRectangle(text,26,18,31,2);
                g.FillRectangle(text,26,24,25,2);
                g.FillRectangle(accent,26,31,36,3);
                g.FillEllipse(accent,12,12,5,5);
            }
            Draw(code == "dark" ? pair.Dark : pair.Light);
            if (code == "system") { g.SetClip(new Rectangle(38,0,38,46)); Draw(pair.Dark); }
            g.Restore(state);
            var top = Math.Max(0,Math.Min(Height-Font.Height,LogicalToDeviceUnits(46)));
            TextRenderer.DrawText(g,Text,Font,new Rectangle(0,top,Width,Height-top),
                Checked ? EditorTheme.Accent : EditorTheme.Muted,TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    private sealed class Pill : Button
    {
        internal Color? Sample;
        public Pill() { AutoSize = true; FlatStyle = FlatStyle.Flat; }
        public override Size GetPreferredSize(Size proposedSize) => LogicalToDeviceUnits(new Size(Name == "preset" ? 182 : 118,34));
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(EditorTheme.Background);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var s = DeviceDpi/96f;
            bool hot = Sample == null && (ClientRectangle.Contains(PointToClient(MousePosition)) || Focused);
            Box(g,new(1,1,Width-3,Height-3),Height/2f-2,hot ? EditorTheme.Hover : EditorTheme.Raised,
                hot ? EditorTheme.Accent : EditorTheme.Border,s);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
            if (Sample is { } color)
            {
                using var brush = new SolidBrush(color);
                using var border = new Pen(EditorTheme.Muted,s);
                g.FillEllipse(brush,12*s,10*s,14*s,14*s);
                g.DrawEllipse(border,12*s,10*s,14*s,14*s);
            }
            else
            {
                TextRenderer.DrawText(g,"Aa",Font,new Rectangle(0,0,(int)(40*s),Height),EditorTheme.Accent,flags|TextFormatFlags.HorizontalCenter);
                using var pen = new Pen(EditorTheme.Muted,1.5f*s);
                g.DrawLines(pen,new PointF[]{new(Width-24*s,15*s),new(Width-19*s,20*s),new(Width-14*s,15*s)});
            }
            var left = LogicalToDeviceUnits(Sample == null ? 40 : 35);
            TextRenderer.DrawText(g,Text,Font,new Rectangle(left,0,Width-left-4,Height),EditorTheme.Text,flags);
        }
    }

    private void ApplyPreferences()
    {
        updating = true;
        SuspendLayout();
        L.ApplyTree(this);
        EditorTheme.ApplyTree(this);
        foreach (var (code,radio) in languages) radio.Checked = code == L.Language;
        foreach (var (code,radio) in modes) radio.Checked = code == EditorTheme.ColorMode;
        preset.Text = EditorTheme.Name(EditorTheme.Family);
        var samples = new[] { EditorTheme.Accent, EditorTheme.Background, EditorTheme.Text };
        for (int i=0; i<colors.Length; i++)
        {
            colors[i].Sample = samples[i];
            colors[i].Text = $"#{samples[i].ToArgb() & 0xffffff:X6}";
        }
        var size = LogicalToDeviceUnits(24);
        menu.ImageScalingSize = new Size(size,size);
        for (int i=0; i<menu.Items.Count; i++)
        {
            var item = (ToolStripMenuItem)menu.Items[i];
            item.Text = EditorTheme.Name(i);
            item.Checked = i == EditorTheme.Family;
            var p = EditorTheme.Swatch(EditorTheme.Choice(i,EditorTheme.IsLight ? "light" : "dark"));
            var badge = new Bitmap(size,size);
            using var g = Graphics.FromImage(badge);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var brush = new SolidBrush(p[1]);
            g.FillEllipse(brush,0,0,size-1,size-1);
            TextRenderer.DrawText(g,"Aa",Font,new Rectangle(0,0,size,size),p[6],
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
            item.Image?.Dispose();
            item.Image = badge;
        }
        ResumeLayout(true);
        updating = false;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            lifetime.Cancel();
            lifetime.Dispose();
            L.Changed -= ApplyPreferences;
            EditorTheme.Changed -= ApplyPreferences;
            foreach (ToolStripItem item in menu.Items) item.Image?.Dispose();
            menu.Dispose();
        }
        base.Dispose(disposing);
    }
}
