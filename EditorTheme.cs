using Microsoft.Win32;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Viewcut;

internal static class EditorTheme
{
    // Background, surface, raised, border, text, muted, accent, marker, hover, selection
    private static readonly Dictionary<string, Color[]> Palettes = new()
    {
        ["dark"] = Colors(0x20242b, 0x171a20, 0x2b313a, 0x404955, 0xe8eef5, 0xacb8c7, 0x75d8cf, 0xfbc06f, 0x38414d, 0x203d40),
        ["light"] = Colors(0xf3f3f3, 0xffffff, 0xfafafa, 0xd1d1d1, 0x1a1a1a, 0x5d5d5d, 0x006c69, 0x9c5700, 0xe5e5e5, 0xdcf4f0),
        ["graphite"] = Colors(0x212121, 0x181818, 0x303030, 0x464646, 0xf5f5f5, 0xb6b6b6, 0xb5d1ff, 0xffd193, 0x3d3d3d, 0x29394e),
        ["paper"] = Colors(0xf5f3ee, 0xfffefa, 0xeeece5, 0xd9d5c9, 0x282720, 0x626057, 0x895027, 0x944305, 0xe7e3d9, 0xf5e5d7),
        ["midnight"] = Colors(0x182334, 0x101927, 0x213149, 0x364962, 0xe5efff, 0xafc1d8, 0x65b7ff, 0xf9c580, 0x30445d, 0x193d60),
        ["ice"] = Colors(0xedf3fa, 0xffffff, 0xf6f9ff, 0xc8d5e6, 0x162b44, 0x506680, 0x075eb4, 0x984707, 0xdee9f8, 0xd4e7fc),
    };

    private static Color[] Colors(params int[] rgb) =>
        Array.ConvertAll(rgb, value => Color.FromArgb(value | unchecked((int)0xff000000)));

    public static Color[] Swatch(string mode) => Palettes[mode];
    private static readonly Color[] Dark = Palettes["dark"];
    private static readonly Color[] Light = Palettes["light"];
    private static readonly ConditionalWeakTable<Control, ColorRoles> Roles = new();
    public static string Mode { get; private set; } = "dark";
    public static bool IsLight { get; private set; }
    public static event Action? Changed;
    private static Color[] Palette => Mode == "system" ? (IsLight ? Light : Dark) : Palettes[Mode];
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
    public static Color[] ClipColors { get; private set; } = Clips(false, Dark[6]);
    private static Color[] Clips(bool light, Color accent) => light
        ? [accent, Color.FromArgb(89, 63, 155), Color.FromArgb(145, 43, 115), Color.FromArgb(131, 81, 0)]
        : [accent, Color.FromArgb(148, 188, 246), Color.FromArgb(221, 169, 240), Color.FromArgb(241, 190, 128)];

    public static void SetMode(string? mode)
    {
        var normalized = mode != null && (mode == "system" || Palettes.ContainsKey(mode)) ? mode : "dark";
        var light = normalized is "light" or "paper" or "ice" || normalized == "system" && SystemIsLight();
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
            Renderer = new ToolStripProfessionalRenderer(new MenuColors()),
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

    private sealed class MenuColors : ProfessionalColorTable
    {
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
