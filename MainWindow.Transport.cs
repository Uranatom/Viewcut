using System.Globalization;

namespace Viewcut;

internal sealed partial class MainWindow
{
    private MediaEdits edits = MediaEdits.Original;
    private readonly FluentButton mirror = new() { Glyph = "mirror", Text = L.T("水平镜像"), Enabled = false };
    private readonly FluentButton rotate = new() { Glyph = "rotate", Text = L.T("顺时针旋转 90°"), Enabled = false };
    private readonly FluentButton speed = new() { Glyph = "speed", Text = L.T("倍速 · 右键自定义"), RateText = "×1.0", Enabled = false };
    private RatePopup? popup;

    private void ConfigureTransport(FlowLayoutPanel bar)
    {
        bar.Controls.Add(new Panel { Size = new Size(1,22), BackColor = EditorTheme.Border, Margin = new Padding(5,10,11,0) });
        bar.Controls.AddRange([mirror,rotate,speed]);
        mirror.Click += (_, _) => Adjust(edits with { Mirror = !edits.Mirror });
        rotate.Click += (_, _) => Adjust(edits.Rotate());
        speed.Click += (_, _) => ShowRates();
        speed.MouseEnter += (_, _) => ShowRates();
        speed.MouseUp += (_, e) => { if (e.Button == MouseButtons.Right) CustomRate(); };
        Deactivate += (_, _) => popup?.Close();
        ResizeBegin += (_, _) => popup?.Close();
    }

    private void ApplyEdits(MediaEdits next)
    {
        popup?.Close();
        edits = next;
        player?.ApplyEdits(next);
        preview?.ApplyEdits(next);
        mirror.Enabled = rotate.Enabled = speed.Enabled = true;
        speed.RateText = next.RateLabel();
        speed.Parent?.PerformLayout();
        Emphasize(mirror, next.Mirror);
        Emphasize(rotate, next.Turns != 0);
        Emphasize(speed, next.Speed != 1);
    }

    private void Adjust(MediaEdits next)
    {
        popup?.Close();
        if (current is null || sourceStamp is null || edits == next) return;
        var entries = store.Data.Adjustments;
        var prior = entries.ToArray();
        entries.RemoveAll(item => string.Equals(item.Source,current,StringComparison.OrdinalIgnoreCase));
        if (next != MediaEdits.Original) entries.Add(new(current,sourceStamp,next));
        if (!Save()) { entries.Clear(); entries.AddRange(prior); return; }
        ApplyEdits(next);
        RefreshClips();
    }

    private sealed class RatePopup : Form
    {
        protected override void WndProc(ref Message m)
        {
            // WM_MOUSEACTIVATE: keep focus on the editor and deliver the very first press.
            if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; }
            base.WndProc(ref m);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (Controls.Count != 5) return;
            int p = Padding.Top, h = ClientSize.Height - 2*p;
            for (int i=0;i<5;i++)
                Controls[i].Bounds = Rectangle.FromLTRB(p,p+i*h/5,ClientSize.Width-p,p+(i+1)*h/5);
        }

        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000; return cp; }
        }
    }

    private void ShowRates()
    {
        if (popup != null || !speed.Enabled) return;
        var anchor = speed.RectangleToScreen(speed.ClientRectangle);
        var width = LogicalToDeviceUnits(94);
        var row = LogicalToDeviceUnits(34);
        var pad = LogicalToDeviceUnits(5);
        var menu = popup = new RatePopup {
            FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
            AutoScaleMode = AutoScaleMode.None, Font = Font, BackColor = EditorTheme.Raised,
            Padding = new Padding(pad), ClientSize = new Size(width, 5 * row + 2 * pad)
        };
        var area = Screen.FromControl(speed).WorkingArea;
        // A top-level window can be wider than requested due to the Windows minimum
        // tracking size. Position it after creation and lay out from ClientSize.
        menu.Location = anchor.Location;
        _ = menu.Handle;
        menu.Location = new Point(Math.Clamp(anchor.Left + (anchor.Width-menu.Width)/2,area.Left,area.Right-menu.Width),
            Math.Max(area.Top,anchor.Top-menu.Height-pad));
        foreach (double rate in new[] { 3, 2, 1.5, 1, .5 })
        {
            var item = new Label {
                AutoSize = false, TextAlign = ContentAlignment.MiddleCenter,
                Text = (edits with { Speed = rate }).RateLabel(), Cursor = Cursors.Hand,
                ForeColor = rate == edits.Speed ? EditorTheme.Accent : EditorTheme.Text,
                BackColor = rate == edits.Speed ? EditorTheme.Playing : EditorTheme.Raised
            };
            var fill = item.BackColor;
            item.MouseEnter += (_, _) => item.BackColor = EditorTheme.Hover;
            item.MouseLeave += (_, _) => item.BackColor = fill;
            item.MouseDown += (_, e) => {
                if (e.Button == MouseButtons.Left) Adjust(edits with { Speed = rate });
            };
            menu.Controls.Add(item);
        }
        var watch = new System.Windows.Forms.Timer { Interval = 50 };
        var outside = 0;
        watch.Tick += (_, _) => {
            var pointer = MousePosition;
            outside = anchor.Contains(pointer) || menu.Bounds.Contains(pointer) ? 0 : outside + 1;
            if (outside >= 4) menu.Close();
        };
        menu.FormClosed += (_, _) => { watch.Dispose(); popup = null; };
        var fade = SystemInformation.IsMenuAnimationEnabled && Opacity > 0;
        if (fade) menu.Opacity = .7;
        else menu.Opacity = Opacity;
        watch.Tick += (_, _) => {
            if (fade && !menu.IsDisposed && menu.Opacity < 1) menu.Opacity = Math.Min(1, menu.Opacity + .16);
        };
        menu.Show(this);
        if (!menu.IsDisposed) watch.Start();
    }

    private void CustomRate()
    {
        popup?.Close();
        using var dialog = new Form {
            Text = L.T("自定义倍速（0.1–10）"), Font = Font, FormBorderStyle = FormBorderStyle.FixedDialog,
            ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false,
            AutoScaleDimensions = new SizeF(96,96), AutoScaleMode = AutoScaleMode.Dpi, ClientSize = new Size(286,116),
            BackColor = EditorTheme.Background, ForeColor = EditorTheme.Text
        };
        var input = new TextBox { Left = 18, Top = 18, Width = 250, Text = edits.Speed.ToString(CultureInfo.InvariantCulture),
            BackColor = EditorTheme.Raised, ForeColor = EditorTheme.Text };
        var ok = new Button { Text = L.T("确定"), Bounds = new Rectangle(186,64,82,32), FlatStyle = FlatStyle.Flat,
            BackColor = EditorTheme.Accent, ForeColor = EditorTheme.OnAccent, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = L.T("取消"), Bounds = new Rectangle(94,64,82,32), FlatStyle = FlatStyle.Flat,
            DialogResult = DialogResult.Cancel };
        var value = edits.Speed;
        input.TextChanged += (_, _) => ok.Enabled = double.TryParse(input.Text.Replace(',', '.'), NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out value) && value is >= .1 and <= 10;
        dialog.Controls.AddRange([input, cancel, ok]);
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;
        dialog.Shown += (_, _) => input.SelectAll();
        if (dialog.ShowDialog(this) == DialogResult.OK) Adjust(edits with { Speed = value });
    }
}
