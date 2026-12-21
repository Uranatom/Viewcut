using System.Net;
using Viewcut;

internal static class UpdateRegression
{
    private sealed class Reply(string body, HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.Method != HttpMethod.Get || request.RequestUri?.AbsoluteUri !=
                "https://api.github.com/repos/Uranatom/Viewcut/releases/latest" || request.Headers.UserAgent.Count == 0)
                throw new Exception("Unexpected release request");
            token.ThrowIfCancellationRequested();
            if (body == "offline") throw new IOException();
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    public static void Run(string output)
    {
        const string valid = """
            {"tag_name":"v0.10.0","draft":false,"prerelease":false,
             "assets":[{"name":"Viewcut-Setup-x64.exe","state":"uploaded"}]}
            """;
        void Check(string body, string? expected = null, HttpStatusCode status = HttpStatusCode.OK, bool cancel = false)
        {
            using var client = new HttpClient(new Reply(body, status));
            var result = ReleaseCheck.FindAsync(client, new CancellationToken(cancel))
                .GetAwaiter().GetResult();
            if ((result > new Version(0, 9, 1) ? result.ToString() : null) != expected) throw new Exception($"Unexpected update result for {body}");
        }
        Check(valid, "0.10.0");
        foreach (var tag in new[] { "v0.9.0", "v0.9.1", "v0.11.0-beta", "v1.0.0/other", "v1.2", "v1.2.3.4" })
            Check(valid.Replace("v0.10.0", tag));
        Check(valid.Replace("draft\":false", "draft\":true"));
        Check(valid.Replace("prerelease\":false", "prerelease\":true"));
        Check(valid.Replace("Setup-x64", "Web-Windows"));
        Check(valid.Replace("uploaded", "starter"));
        Check(valid, status: HttpStatusCode.Forbidden);
        Check(valid, cancel: true);
        Check("offline");
        Check("{");
        Console.WriteLine("PASS stable version comparisons, assets, failed requests and cancellation");

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Directory.CreateDirectory(output);
        foreach (var language in new[] { "zh-CN", "en-US" })
        {
            L.SetLanguage(language);
            EditorTheme.SetMode(language == "en-US" ? "light" : "graphite");
            using var popup = new UpdateNotice(new Version(0, 10, 0));
            popup.Show();
            Application.DoEvents();
            using var image = new Bitmap(popup.Width, popup.Height);
            popup.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
            image.Save(Path.Combine(output, language + ".png"));
            ((Button)popup.CancelButton!).PerformClick();
            if (popup.Visible) throw new Exception("Dismissal failed");
            Version? reply = null;
            using var preferences = new PreferencesDialog(_ => false, _ => false, _ => Task.FromResult(reply));
            preferences.Show();
            var check = (Button)preferences.Controls.Find("checkUpdates", true).Single();
            var status = preferences.Controls.Find("updateStatus", true).Single();
            void WaitFor(Func<bool> ready)
            {
                var timeout = Environment.TickCount64 + 3000;
                while (!ready() && Environment.TickCount64 < timeout)
                {
                    Application.DoEvents();
                    Thread.Sleep(5);
                }
                if (!ready()) throw new Exception("Manual update check timed out");
            }
            check.PerformClick();
            WaitFor(() => check.Enabled);
            if (status.Text != L.T("检查失败，请重试")) throw new Exception("Missing failure message");
            reply = ReleaseCheck.Current;
            check.PerformClick();
            WaitFor(() => check.Enabled);
            if (status.Text != L.T("已是最新版")) throw new Exception("Missing current version message");
            reply = new Version(99, 0, 0);
            using var dismiss = new System.Windows.Forms.Timer { Interval = 50 };
            var shown = false;
            dismiss.Tick += (_, _) =>
            {
                if (Application.OpenForms.OfType<UpdateNotice>().FirstOrDefault() is not { } notice) return;
                shown = notice.Text.Contains("99.0.0");
                notice.Close();
            };
            dismiss.Start();
            check.PerformClick();
            WaitFor(() => check.Enabled);
            if (!shown) throw new Exception("Missing manual release notice");
        }
        Console.WriteLine("PASS bilingual notification dismissal");
    }
}
