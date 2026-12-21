using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;

namespace Viewcut;

internal static class ReleaseCheck
{
    internal static readonly Version Current = new(typeof(Program).Assembly.GetName().Version!.ToString(3));
    private const string Latest = "https://api.github.com/repos/Uranatom/Viewcut/releases/latest";

    internal static async Task<Version?> LatestAsync(CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            using var client = CreateClient(true);
            try
            {
                return await FindAsync(client, deadline.Token).ConfigureAwait(false);
            }
            catch (HttpRequestException ex) when (
                ex.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionRefused } &&
                HttpClient.DefaultProxy.GetProxy(new Uri(Latest))?.IsLoopback == true)
            {
                // A local proxy app may have exited while Windows still points at its port.
                using var direct = CreateClient(false);
                return await FindAsync(direct, deadline.Token).ConfigureAwait(false);
            }
        }
        catch (HttpRequestException) { return null; }
    }

    private static HttpClient CreateClient(bool useProxy) =>
        new(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = useProxy })
            { MaxResponseContentBufferSize = 512 * 1024 };

    internal static async Task<Version?> FindAsync(HttpClient client, CancellationToken token)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Latest);
            request.Headers.UserAgent.ParseAdd($"Viewcut/{Current}");
            using var response = await client.SendAsync(request, token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false));
            var release = json.RootElement;
            if (release.ValueKind != JsonValueKind.Object ||
                !release.TryGetProperty("draft", out var draft) || draft.ValueKind != JsonValueKind.False ||
                !release.TryGetProperty("prerelease", out var preview) || preview.ValueKind != JsonValueKind.False ||
                !release.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String ||
                tag.GetString() is not string name || !name.StartsWith('v') ||
                !Version.TryParse(name.AsSpan(1), out var version) || version.Revision >= 0 ||
                version.Build < 0 || name != $"v{version}" ||
                !release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
                return null;

            // A web-only release or an unfinished upload is not a desktop update.
            foreach (var asset in assets.EnumerateArray())
                if (asset.ValueKind == JsonValueKind.Object &&
                    asset.TryGetProperty("name", out var file) && file.ValueEquals("Viewcut-Setup-x64.exe") &&
                    asset.TryGetProperty("state", out var state) && state.ValueEquals("uploaded"))
                    return version;
        }
        catch (Exception ex) when (ex is OperationCanceledException or
            JsonException or InvalidOperationException or IOException)
        {
            // Optional notification. Retry on the next launch.
        }
        return null;
    }
}

internal sealed class UpdateNotice : Form
{
    internal static bool ManualCheckStarted { get; set; }
    protected override bool ShowWithoutActivation => true;

    internal static async Task CheckAfterStartupAsync(Form owner, CancellationToken token)
    {
        try
        {
            await Task.Delay(2000, token);
            var latest = await Task.Run(() => ReleaseCheck.LatestAsync(token), token);
            if (latest is null || latest <= ReleaseCheck.Current || token.IsCancellationRequested || owner.IsDisposed || owner.Disposing) return;
            while (Control.MouseButtons != MouseButtons.None) await Task.Delay(250, token);
            if (Form.ActiveForm == owner && owner.Enabled)
                ShowNotice();
            else
                owner.Activated += OnActivated;

            void OnActivated(object? sender, EventArgs e)
            {
                owner.Activated -= OnActivated;
                ShowNotice();
            }
            void ShowNotice()
            {
                if (ManualCheckStarted) return;
                var notice = new UpdateNotice(latest);
                notice.Load += (_, _) =>
                {
                    var area = Screen.FromControl(owner).WorkingArea;
                    notice.Location = new Point(
                        Math.Max(area.Left, Math.Min(owner.Right, area.Right) - notice.Width - 16),
                        Math.Max(area.Top, Math.Min(owner.Bottom, area.Bottom) - notice.Height - 16));
                };
                notice.Show(owner);
            }
        }
        catch (OperationCanceledException) { }
    }

    internal UpdateNotice(Version latest)
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font(UiFonts.Text, 9.5f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Text = L.F("发现新版 Viewcut {0}", latest);
        ClientSize = new Size(390, 126);
        BackColor = EditorTheme.Background;
        ForeColor = EditorTheme.Text;
        var message = new Label { Text = L.F("当前版本为 {0}。可在 GitHub 查看更新说明并自行下载。", ReleaseCheck.Current),
            Dock = DockStyle.Fill, Padding = new Padding(16, 14, 16, 0) };
        var later = ActionButton("稍后再说", false);
        var view = ActionButton("查看新版", true);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false, Height = 54, Padding = new Padding(12, 0, 12, 0) };
        buttons.Controls.AddRange([view, later]);
        Controls.AddRange([message, buttons]);
        CancelButton = later;
        later.Click += (_, _) => Close();
        view.Click += (_, _) =>
        {
            var url = $"https://github.com/Uranatom/Viewcut/releases/tag/v{latest}";
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
                Close();
            }
            catch (Win32Exception) { message.Text = L.F("无法打开浏览器。请访问 {0}", url); }
        };
        HandleCreated += (_, _) => EditorTheme.ApplyWindow(this);
        ResumeLayout(true);
    }

    private static Button ActionButton(string text, bool primary)
    {
        var button = new Button { Text = L.T(text), FlatStyle = FlatStyle.Flat, Size = new Size(118, 34),
            BackColor = primary ? EditorTheme.Accent : EditorTheme.Raised,
            ForeColor = primary ? EditorTheme.OnAccent : EditorTheme.Text };
        button.FlatAppearance.BorderSize = 0;
        return button;
    }
}
