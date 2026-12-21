using Microsoft.Win32;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Viewcut;

internal static class EditorTheme
{
    public const string DefaultMode = "graphite";
    // Background, surface, raised, border, text, muted, accent, marker, hover, selection
    private static readonly Dictionary<string, Color[]> Palettes = new()
    {
        ["dark"] = Colors(0x20242b, 0x171a20, 0x2b313a, 0x404955, 0xe8eef5, 0xacb8c7, 0x75d8cf, 0xfbc06f, 0x38414d, 0x203d40),
        ["light"] = Colors(0xf3f3f3, 0xffffff, 0xfafafa, 0xd1d1d1, 0x1a1a1a, 0x5d5d5d, 0x006c69, 0x9c5700, 0xe5e5e5, 0xdcf4f0),
        ["graphite"] = Colors(0x212121, 0x181818, 0x303030, 0x464646, 0xf5f5f5, 0xb6b6b6, 0xb5d1ff, 0xffd193, 0x3d3d3d, 0x29394e),
        ["paper"] = Colors(0xf5f3ee, 0xfffefa, 0xeeece5, 0xd9d5c9, 0x282720, 0x626057, 0x895027, 0x944305, 0xe7e3d9, 0xf5e5d7),
        ["midnight"] = Colors(0x182334, 0x101927, 0x213149, 0x364962, 0xe5efff, 0xafc1d8, 0x65b7ff, 0xf9c580, 0x30445d, 0x193d60),
        ["ice"] = Colors(0xedf3fa, 0xffffff, 0xf6f9ff, 0xc8d5e6, 0x162b44, 0x506680, 0x075eb4, 0x984707, 0xdee9f8, 0xd4e7fc),
        ["github"] = Colors(0x0d1117, 0x010409, 0x161b22, 0x30363d, 0xe6edf3, 0x9da7b3, 0x58a6ff, 0xe3b341, 0x21262d, 0x132c49),
        ["githubLight"] = Colors(0xf6f8fa, 0xffffff, 0xeaeef2, 0xd0d7de, 0x1f2328, 0x57606a, 0x0969da, 0x9a6700, 0xe3e9ef, 0xddf0ff),
        ["iris"] = Colors(0x242133, 0x191724, 0x312e42, 0x48425c, 0xece8fc, 0xb9b2d1, 0xc4a7ff, 0xf6c177, 0x423c56, 0x43335e),
        ["lilac"] = Colors(0xf4f2fb, 0xfefcff, 0xeeeaf8, 0xd8d1e9, 0x312749, 0x685d7e, 0x6941b3, 0x9a480d, 0xe3dff1, 0xe9deff),
    };
    internal static readonly (string Dark, string Light, string DarkName, string LightName)[] Pairs = [
        ("dark","light","Viewcut","Viewcut"), ("graphite","paper","石墨黑","暖纸白"),
        ("midnight","ice","午夜蓝","冰川蓝"), ("github","githubLight","GitHub","GitHub"),
        ("iris","lilac","鸢尾紫","丁香紫")
    ];
    public static int Family { get; private set; } = 1;
    public static string ColorMode { get; private set; } = "dark";
    public static string Choice(int family, string colorMode) => colorMode switch
    {
        "system" => family == 0 ? "system" : "system:" + Pairs[family].Dark,
        "light" => Pairs[family].Light,
        _ => Pairs[family].Dark
    };
    public static string Name(int family) => L.T(IsLight ? Pairs[family].LightName : Pairs[family].DarkName);


    private static Color[] Colors(params int[] rgb) =>
        Array.ConvertAll(rgb, value => Color.FromArgb(value | unchecked((int)0xff000000)));

    public static Color[] Swatch(string mode) => Palettes[mode];
    private static readonly Color[] Dark = Palettes["dark"];
    private static readonly ConditionalWeakTable<Control, ColorRoles> Roles = new();
    public static string Mode { get; private set; } = DefaultMode;
    public static bool IsLight { get; private set; }
    public static event Action? Changed;
    private static Color[] Palette => Palettes[IsLight ? Pairs[Family].Light : Pairs[Family].Dark];
    public static Color Background => Palette[0];
    public static Color Surface => Palette[1];
    public static Color Raised => Palette[2];
    public static Color Border => Palette[3];
    public static Color Text => Palette[4];
    public static Color Muted => Palette[5];
    public static Color Accent => Palette[6];
    public static Color Marker => Palette[7];
    public static Color Hover => Palette[8];
    public static Color Playing => Palette[9];
    public static Color Folder => IsLight ? Color.FromArgb(152, 107, 0) : Color.FromArgb(255, 209, 93);
    public static Color OnAccent => IsLight ? Color.White : Dark[1];
    public static Color VideoText => Dark[4];
    public static Color VideoMuted => Dark[5];
    public static Color[] ClipColors { get; private set; } = Clips(false, Accent);
    private static Color[] Clips(bool light, Color accent) => light
        ? [accent, Color.FromArgb(89, 63, 155), Color.FromArgb(145, 43, 115), Color.FromArgb(131, 81, 0)]
        : [accent, Color.FromArgb(148, 188, 246), Color.FromArgb(221, 169, 240), Color.FromArgb(241, 190, 128)];

    public static void SetMode(string? mode)
    {
        if (mode == null || (!Palettes.ContainsKey(mode) && !mode.StartsWith("system", StringComparison.Ordinal))) mode = DefaultMode;
        var system = mode == "system" || mode?.StartsWith("system:",StringComparison.Ordinal) == true;
        var code = system && mode!.Length > 7 ? mode[7..] : mode;
        Family = Math.Max(0, Array.FindIndex(Pairs, pair => pair.Dark == code || pair.Light == code));
        ColorMode = system ? "system" : code == Pairs[Family].Light ? "light" : "dark";
        var normalized = Choice(Family, ColorMode);
        var light = system ? SystemIsLight() : ColorMode == "light";
        var changed = Mode != normalized || IsLight != light;
        Mode = normalized;
        IsLight = light;
        if (!changed) return;
        ClipColors = Clips(light, Accent);
        Changed?.Invoke();
    }

    private static bool SystemIsLight()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is not int value || value != 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return true; }
    }

    public static void ApplyTree(Control root)
    {
        var roles = Roles.GetValue(root, control => new ColorRoles(Role(control.BackColor), Role(control.ForeColor)));
        if (roles.Back >= 0) root.BackColor = Palette[roles.Back];
        if (roles.Fore >= 0) root.ForeColor = Palette[roles.Fore];
        if (root is ListView or TreeView && root.IsHandleCreated)
            SetWindowTheme(root.Handle, IsLight ? "Explorer" : "DarkMode_Explorer", null);
        if (root is Form form && form.IsHandleCreated) ApplyWindow(form);
        if (root.ContextMenuStrip is { } menu) ApplyMenu(menu);
        foreach (Control child in root.Controls) ApplyTree(child);
        root.Invalidate();
    }

    public static void ApplyWindow(Form form)
    {
        var dark = IsLight ? 0 : 1;
        // 20 is supported by current Windows 10/11; older DWM revisions used 19.
        if (DwmSetWindowAttribute(form.Handle, 20, ref dark, sizeof(int)) != 0)
            DwmSetWindowAttribute(form.Handle, 19, ref dark, sizeof(int));
    }

    private static int Role(Color color)
    {
        foreach (var palette in Palettes.Values)
            for (var index = 0; index < palette.Length; index++)
                if (color.ToArgb() == palette[index].ToArgb()) return index;
        return -1;
    }
    private sealed record ColorRoles(int Back, int Fore);

    public static ContextMenuStrip ContextMenu()
    {
        var menu = new ContextMenuStrip
        {
            BackColor = Raised, ForeColor = Text,
            Renderer = new MenuRenderer(),
            Font = new Font(UiFonts.Text, 9.5f), ShowImageMargin = false
        };
        void ThemeChanged() => ApplyMenu(menu);
        void LanguageChanged() => L.ApplyMenu(menu.Items);
        Changed += ThemeChanged;
        L.Changed += LanguageChanged;
        menu.Opening += (_, _) => { ThemeChanged(); LanguageChanged(); };
        menu.Disposed += (_, _) => { Changed -= ThemeChanged; L.Changed -= LanguageChanged; };
        return menu;
    }

    private static void ApplyMenu(ContextMenuStrip menu)
    {
        menu.BackColor = Raised;
        menu.ForeColor = Text;
        void StyleItems(ToolStripItemCollection items)
        {
            foreach (ToolStripItem item in items)
            {
                item.ForeColor = Text;
                if (item is not ToolStripDropDownItem dropdown || !dropdown.HasDropDownItems) continue;
                dropdown.DropDown.BackColor = Raised;
                dropdown.DropDown.ForeColor = Text;
                dropdown.DropDown.Renderer = menu.Renderer;
                StyleItems(dropdown.DropDownItems);
            }
        }
        StyleItems(menu.Items);
        menu.Invalidate(true);
    }

    private sealed class MenuRenderer() : ToolStripProfessionalRenderer(new MenuColors())
    {
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
        {
            using var brush = new SolidBrush(Raised);
            e.Graphics.FillRectangle(brush,e.AffectedBounds);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var r = e.ImageRectangle;
            var s = Math.Min(r.Width,r.Height) / 16f;
            var x = r.Left + r.Width/2f;
            var y = r.Top + r.Height/2f;
            using var pen = new Pen(Accent,Math.Max(1.6f,1.6f*s));
            var state = e.Graphics.Save();
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            e.Graphics.DrawLines(pen,new PointF[] {new(x-5*s,y),new(x-1*s,y+4*s),new(x+6*s,y-4*s)});
            e.Graphics.Restore(state);
        }
    }

    private sealed class MenuColors : ProfessionalColorTable
    {
        public override Color ImageMarginGradientBegin => Raised;
        public override Color ImageMarginGradientMiddle => Raised;
        public override Color ImageMarginGradientEnd => Raised;
        public override Color CheckBackground => Raised;
        public override Color CheckSelectedBackground => Hover;
        public override Color CheckPressedBackground => Playing;
        public override Color ToolStripDropDownBackground => Raised;
        public override Color MenuItemSelected => Border;
        public override Color MenuItemBorder => Border;
        public override Color MenuBorder => Border;
    }

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr window, string theme, string? subIdList);
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
