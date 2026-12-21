using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using Viewcut;

AppDomain.CurrentDomain.UnhandledException += (_, error) =>
{
    Console.Error.WriteLine(error.ExceptionObject);
    Environment.Exit(1);
};

if (args is ["--updates-live"])
{
    var latest = ReleaseCheck.LatestAsync(new Version(0, 0, 0), CancellationToken.None).GetAwaiter().GetResult();
    if (latest is null) throw new Exception("No stable desktop release returned");
    Console.WriteLine($"GitHub: {latest}, local: {ReleaseCheck.Current}");
    return;
}

if (args.Length == 2 && args[0] == "--updates")
{
    UpdateRegression.Run(args[1]);
    return;
}

if (args.Length == 2 && args[0] == "--layout")
{
    LayoutRegression.Run(Path.GetFullPath(args[1]));
    return;
}

if (args.Length == 2 && args[0] == "--browser")
{
    BrowserRegression.RunStandalone(Path.GetFullPath(args[1]));
    return;
}

if (args.Length != 2)
    throw new ArgumentException("Expected a tool directory and an empty test directory.");

var tools = Path.GetFullPath(args[0]);
var directory = Path.GetFullPath(args[1]);
Directory.CreateDirectory(directory);
var source = Path.Combine(directory, "相机 素材.mp4");
var second = Path.Combine(directory, "下一条 4K HEVC.mov");
var output = Path.Combine(directory, "片段 输出");
Directory.CreateDirectory(output);
var ffmpeg = Path.Combine(tools, "ffmpeg.exe");
var ffprobe = Path.Combine(tools, "ffprobe.exe");
await Run(ffmpeg, "-v", "error", "-y", "-f", "lavfi", "-i", "testsrc2=size=640x360:rate=30",
    "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000", "-t", "9", "-c:v", "libx264",
    "-g", "120", "-sc_threshold", "0", "-c:a", "aac", source);
await Run(ffmpeg, "-v", "error", "-y", "-f", "lavfi", "-i", "testsrc2=size=3840x2160:rate=30",
    "-t", "4", "-c:v", "libx265", "-preset", "ultrafast", "-x265-params", "pools=4:frame-threads=2:log-level=error", "-an", second);

var stamp = SourceStamp.Read(source);
var exportTools = Environment.GetEnvironmentVariable("VIEWCUT_EXPORT_TOOLS") ?? tools;
var exporter = new Exporter(exportTools);
var fast = new ExportJob(source, stamp, output, 1.8, 4.2);
var firstOutput = await exporter.ExportAsync(fast, CancellationToken.None);
var secondOutput = await exporter.ExportAsync(fast, CancellationToken.None);
Assert(firstOutput != secondOutput, "Repeated names get a suffix");
var named = fast with { Name = "相机 日落", Id = Guid.NewGuid() };
var namedOutput = await exporter.ExportAsync(named, CancellationToken.None);
Assert(Path.GetFileName(namedOutput) == "相机 日落.mp4", "Export uses the custom name verbatim");
try
{
    await exporter.ExportAsync(named, CancellationToken.None);
    throw new InvalidOperationException("Expected a custom name collision.");
}
catch (ClipNameConflictException)
{
    Assert(File.Exists(namedOutput), "A duplicate name leaves the existing output intact");
}
foreach (var clip in new[] { firstOutput, secondOutput })
    await Run(ffmpeg, "-v", "error", "-xerror", "-i", clip, "-f", "null", "-");
var fastLength = await Duration(firstOutput);
Assert(fastLength > 2.4 && fastLength < 4.5, $"Fast cut keeps keyframe lead-in ({fastLength:F3}s)");
foreach (var speed in new[] { .1, 1.25, 2, 10 })
{
    var job = new ExportJob(source, stamp, output, 1.4, 3.4) { Edits = new MediaEdits(true,1,speed) };
    var rendered = await exporter.ExportAsync(job, CancellationToken.None);
    var length = await Duration(rendered);
    var streams = await Run(ffprobe, "-v","error","-show_entries","stream=codec_type,width,height","-of","csv=p=0",rendered);
    Assert(Math.Abs(length - 2/speed) < .14 && streams.Contains("video,360,640") && streams.Contains("audio"),
        $"Rendered mirror + rotation at {speed}x ({length}s), with audio");
}
var hevc = new ExportJob(second, SourceStamp.Read(second), output, 0.5, 2.5);
var hevcOutput = await exporter.ExportAsync(hevc, CancellationToken.None);
await Run(ffmpeg, "-v", "error", "-xerror", "-i", hevcOutput, "-f", "null", "-");
Assert(Path.GetExtension(hevcOutput) == ".mov", "Silent HEVC MOV can be cut and decoded");

string? mkvOutput = null;
foreach (var (ext, codec, muxer) in new[]
{
    ("m4v", "libx264", "mp4"), ("MKV", "libx264", "matroska"), ("webm", "libvpx-vp9", "webm"),
    ("avi", "mpeg4", "avi"), ("ts", "libx264", "mpegts"), ("m2ts", "libx264", "mpegts")
})
{
    var sample = Path.Combine(directory, $"相机样片.{ext}");
    var arguments = new List<string> { "-v", "error", "-y", "-f", "lavfi", "-i", "testsrc2=size=160x90:rate=24",
        "-t", "3", "-an", "-c:v", codec, "-g", "24", "-f", muxer };
    if (ext == "m2ts") arguments.AddRange(["-mpegts_m2ts_mode", "1"]);
    arguments.Add(sample);
    await Run(ffmpeg, arguments.ToArray());
    Assert(VideoFormats.Supports(sample), $"{ext} is recognized for import");
    var exported = await exporter.ExportAsync(new ExportJob(sample, SourceStamp.Read(sample), output, .6, 1.8), CancellationToken.None);
    Assert(Path.GetExtension(exported) == "." + ext.ToLowerInvariant(), $"{ext} retains its container");
    await Run(ffmpeg, "-v", "error", "-xerror", "-i", exported, "-f", "null", "-");
    var transformed = await exporter.ExportAsync(new ExportJob(sample, SourceStamp.Read(sample), output, .6, 1.8)
        { Edits = new MediaEdits(true, 1, 2) }, CancellationToken.None);
    await Run(ffmpeg, "-v", "error", "-xerror", "-i", transformed, "-f", "null", "-");
    Assert(Math.Abs(await Duration(transformed) - .6) < .2, $"{ext} transforms silent video");
    if (ext == "MKV") mkvOutput = exported;
    File.Delete(sample);
}

try
{
    await exporter.ExportAsync(fast with { Stamp = stamp with { Size = 1 } }, CancellationToken.None);
    throw new Exception("Expected source verification failure");
}
catch (IOException) { Console.WriteLine("PASS: Changed source is rejected"); }
Assert(SourceStamp.Read(source) == stamp, "Original file is unchanged");
Assert(!Directory.EnumerateFiles(output, "*.partial*").Any(), "No partial files after successful exports");

var state = Path.Combine(directory, "state", "session.json");
var store = new SessionStore(state);
store.Data.Destination = output;
store.Data.Jobs.Add(fast with { State = JobState.Done, Output = firstOutput });
store.Data.Jobs.Add(fast with { State = JobState.Running });
store.Data.Jobs.Add(hevc);
store.Save();
var restored = new SessionStore(state).Data;
Assert(restored.Destination == output && restored.Jobs[0].Output == firstOutput
    && restored.Jobs[1].State == JobState.Failed && restored.Jobs[2].State == JobState.Waiting,
    "Saved clips, interrupted tasks, and pending tasks restore");
var legacyPath = Path.Combine(directory, "legacy.json");
var legacy = new
{
    Destination = output,
    Jobs = new[]
    {
        new { fast.Source, fast.Stamp, fast.Folder, fast.Start, fast.End, Exact = true, fast.Id, ClipId = (Guid?)null, State = 0 }
    }
};
File.WriteAllText(legacyPath, System.Text.Json.JsonSerializer.Serialize(legacy));
var migrated = new SessionStore(legacyPath);
Assert(migrated.Data.Clips.Count == 1 && migrated.Data.Clips[0].Id == fast.Id
    && migrated.Data.Jobs[0].State == JobState.Failed, "Old markers migrate to drafts without silently exporting");
migrated.Save();
Assert(new SessionStore(legacyPath).Data.Clips.Count == 1, "Migration runs once");

var thread = new Thread(() =>
{
    using var window = new Form { ClientSize = new Size(640, 360), ShowInTaskbar = false, Opacity = 0 };
    using var video = new Panel { Dock = DockStyle.Fill };
    window.Controls.Add(video);
    window.Show();
    using var player = new Player(video.Handle);
    var watch = Stopwatch.StartNew();
    player.Open(source);
    WaitUntil(() => player.Ready && player.Position > 0.1 && player.Duration > 8);
    Console.WriteLine($"PASS: Embedded H.264 playback clock running ({watch.ElapsedMilliseconds}ms, includes 100ms playback)");
    player.TogglePause();
    WaitUntil(() => player.Paused);
    player.Seek(5.2, exact: true);
    WaitUntil(() => !player.Seeking && Math.Abs(player.Position - 5.2) < 0.07);
    Console.WriteLine("PASS: Exact paused seek");
    [System.Runtime.InteropServices.DllImport("libmpv-2.dll", EntryPoint = "mpv_get_property")]
    static extern int ReadProperty(IntPtr handle, string name, int format, out double value);
    var native = (IntPtr)typeof(Player).GetField("handle", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(player)!;
    bool Has(string property, double target) => ReadProperty(native, property, 5, out var actual) == 0 && actual == target;
    player.ApplyEdits(new MediaEdits(true,1,2));
    WaitUntil(() => Has("speed",2) && Has("video-out-params/w",360));
    player.ApplyEdits(MediaEdits.Original);
    WaitUntil(() => Has("speed",1) && Has("video-out-params/w",640));
    Console.WriteLine("PASS: Paused mpv rotation, speed and reset");
    player.Open(second);
    WaitUntil(() => player.Ready && !player.Paused && player.Position > 0.1 && player.Duration < 5);
    Console.WriteLine("PASS: Reuse embedded player for silent HEVC MOV");
    player.Open(Path.Combine(directory, "missing.mp4"));
    WaitUntil(() => player.Error is not null);
    player.Open(source);
    WaitUntil(() => player.Ready && player.Duration > 8);
    Console.WriteLine("PASS: Player recovers after a failed open");
    player.Dispose();
    window.Close();

    var uiStore = new SessionStore(Path.Combine(directory, "ui", "session.json"));
    uiStore.Data.Destination = output;
    using var app = new MainWindow(uiStore, directory) { ShowInTaskbar = false, Opacity = 0 };
    var controls = Descendants(app).ToArray();
    var browser = controls.OfType<FileBrowser>().Single();
    var list = controls.OfType<ListView>().Single(list => list.AccessibleName == "文件浏览器");
    var markIn = controls.OfType<Button>().Single(button => button.Text == "I  起点");
    var markOut = controls.OfType<Button>().Single(button => button.Text == "O  终点");
    var export = controls.OfType<Button>().Single(button => button.Text == "导出当前素材全部片段");
    var playPause = controls.OfType<Button>().Single(button => button.Text == "暂停");
    var previous = controls.OfType<Button>().Single(button => button.Text == "P  上一条");
    var timeline = controls.OfType<ClipTimeline>().Single();
    var labels = controls.OfType<Label>().ToArray();
    Exception? uiError = null;
    app.Shown += async (_, _) =>
    {
        try
        {
            await WaitForUi(() => browser.CurrentFolder == directory && list.VirtualListSize >= 2);
            Assert(app.Text == "Viewcut", "Opening a folder only browses its contents");
            var sourceIndex = Enumerable.Range(0, list.VirtualListSize).Single(index => list.Items[index].Text == Path.GetFileName(source));
            list.SelectedIndices.Add(sourceIndex);
            await Task.Delay(150);
            Assert(app.Text == "Viewcut", "Selecting a video once does not load it");
            ActivateEntry();
            await WaitForUi(() => app.Text.Contains("相机 素材.mp4") && labels.Any(label => label.Text.Contains("/ 00:00:09")));
            Assert(labels.Any(label => label.Text == "正在处理\n" + Path.GetFileName(source)), "Sidebar identifies the active video");
            Console.WriteLine("PASS: Double-click file activation loads the selected video");
            var flip = controls.OfType<FluentButton>().Single(b => b.Icon == "mirror");
            var turn = controls.OfType<FluentButton>().Single(b => b.Icon == "rotate");
            flip.PerformClick();
            turn.PerformClick();
            Assert(uiStore.Data.EditsFor(source,stamp) == new MediaEdits(true,3), "Clockwise after flip uses screen coordinates");
            var speedButton = controls.OfType<FluentButton>().Single(b => b.Icon == "speed");
            [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="SendMessageW")]
            static extern IntPtr SendRateMessage(IntPtr target,uint msg,IntPtr w,IntPtr l);
            async Task SetRate(string label,double rate)
            {
                speedButton.PerformClick();
                var popup = app.OwnedForms.Single(f => f.Visible && f.Controls.Count == 5);
                var options = popup.Controls.OfType<Label>().ToArray();
                Assert(options.Select(b => b.Text).SequenceEqual(["×3.0","×2.0","×1.5","×1.0","×0.5"]), "Five playback presets");
                var target = options.Single(b => b.Text == label);
                Assert(options.All(b => b.Left == popup.ClientSize.Width - b.Right), "Rate rows use symmetric margins");
                using (var shot = new Bitmap(popup.Width,popup.Height))
                {
                    popup.DrawToBitmap(shot,popup.ClientRectangle);
                    shot.Save(Path.Combine(directory,"speed-menu.png"));
                }
                SendRateMessage(target.Handle,0x201,(IntPtr)1,(IntPtr)((target.Height/2 << 16) | (target.Width-3)));
                var engine = (Player)typeof(MainWindow).GetField("player",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(app)!;
                var ptr = (IntPtr)typeof(Player).GetField("handle",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(engine)!;
                await WaitForUi(() => ReadProperty(ptr,"speed",5,out var actual)==0 && actual==rate);
                Assert(speedButton.RateText == label && popup.IsDisposed, "Preset changes the rate and closes the menu");
            }
            await SetRate("×0.5",.5);
            await SetRate("×3.0",3);
            await SetRate("×1.5",1.5);
            await SetRate("×2.0",2);
            Snapshot("transport.png");
            await SetRate("×1.0",1);
            flip.PerformClick();
            turn.PerformClick();
            Assert(uiStore.Data.EditsFor(source,stamp) == MediaEdits.Original, "Transform reset");
            var surface = controls.Single(control => control.Name == "videoSurface");
            Assert(surface.AllowDrop, "Player surface accepts external video drops");
            async Task DropVideo(string file)
            {
                var data = new DataObject(DataFormats.FileDrop, new[] { file });
                var drop = new DragEventArgs(data, 0, 10, 10, DragDropEffects.Copy, DragDropEffects.None);
                typeof(Control).GetMethod("OnDragEnter", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(surface, [drop]);
                Assert(drop.Effect == DragDropEffects.Copy, "Video drop advertises opening without moving the source");
                typeof(Control).GetMethod("OnDragDrop", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(surface, [drop]);
                await WaitForUi(() => app.Text.Contains(Path.GetFileName(file)) && typeof(MainWindow).GetField("player", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(app) is Player p && p.Ready);
            }
            await DropVideo(second);
            await DropVideo(mkvOutput!);
            Console.WriteLine("PASS: Dropped MKV loads in the embedded player");
            await DropVideo(source);
            Assert(SourceStamp.Read(source) == stamp, "Dropping a video loads it and preserves the original file");
            Assert(!controls.OfType<Button>().Any(button => button.Text is "打开视频" or "打开文件夹" or "X  跳过")
                && !controls.OfType<CheckBox>().Any(), "Removed toolbar actions and export mode are absent");

            browser.SetView(false);
            Assert(list.View == View.Details, "Browser switches to list view");
            Snapshot("browser-list.png");
            var searchBox = controls.OfType<TextBox>().Single(box => box.AccessibleName == "搜索当前文件夹");
            searchBox.Text = "相机";
            Assert(list.VirtualListSize == 1 && list.Items[0].Text == Path.GetFileName(source), "Browser filters names in the current directory");
            searchBox.Clear();
            browser.SetView(true);
            Assert(list.View == View.LargeIcon, "Browser switches to large icons");
            var cache = (Dictionary<string,Bitmap?>)typeof(FileBrowser).GetField("thumbnails",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(browser)!;
            await WaitForUi(() => cache.GetValueOrDefault(source) != null && cache.GetValueOrDefault(second) != null);
            Assert(cache[source]!.Width > 64, "Large view decodes video thumbnails before opening the player");
            Snapshot("browser-icons.png");
            var title = app.Text;
            await browser.NavigateAsync(output);
            Assert(browser.CurrentFolder == output && app.Text == title, "Browsing another folder keeps the loaded video");
            await browser.NavigateAsync(directory, source);
            await browser.NavigateAsync(output);
            var back = controls.OfType<Button>().Single(button => button.AccessibleName == "后退");
            back.PerformClick();
            await WaitForUi(() => browser.CurrentFolder == directory);
            var forward = controls.OfType<Button>().Single(button => button.AccessibleName == "前进");
            forward.PerformClick();
            await WaitForUi(() => browser.CurrentFolder == output);
            await browser.NavigateAsync(directory, source);
            Console.WriteLine("PASS: Browser back and forward navigation");

            var divider = controls.OfType<SidebarDivider>().Single(control => control.AccessibleName == "调整侧边栏宽度");
            var columns = (TableLayoutPanel)divider.Parent!;
            var oldFraction = columns.ColumnStyles[2].Width;
            browser.SetView(false, notify: false);
            await DragDivider(divider, horizontal: false);
            Assert(columns.ColumnStyles[2].Width > oldFraction, "Dragging the sidebar divider changes the width");
            var timelineDivider = controls.OfType<SidebarDivider>().Single(control => control.AccessibleName == "调整时间轴高度");
            var oldHeight = timeline.Height;
            await DragDivider(timelineDivider, horizontal: true);
            Assert(timeline.Height > oldHeight && uiStore.Data.TimelineFraction > 0.24, "Dragging the timeline divider changes and saves its height");
            browser.SetView(true, notify: false);

            async Task DragDivider(SidebarDivider control, bool horizontal)
            {
                var grab = control.PointToScreen(new Point(horizontal ? 25 : 2, horizontal ? 2 : 25));
                var initial = horizontal ? control.Top : control.Left;
                void Send(string message, int offset)
                {
                    var local = control.PointToClient(new Point(grab.X + (horizontal ? 0 : offset),
                        grab.Y + (horizontal ? offset : 0)));
                    typeof(Control).GetMethod("OnMouse" + message, BindingFlags.Instance | BindingFlags.NonPublic)!
                        .Invoke(control, [new MouseEventArgs(MouseButtons.Left, 1, local.X, local.Y, 0)]);
                }

                Send("Down", 0);
                for (var offset = -1; offset >= -44; offset--) Send("Move", offset);
                Assert((horizontal ? control.Top : control.Left) == initial, "A burst of mouse moves waits for one layout frame");
                await WaitForUi(() => (horizontal ? control.Top : control.Left) < initial);
                var intermediate = horizontal ? control.Top : control.Left;
                Assert(list.Columns.Cast<ColumnHeader>().Sum(column => column.Width) == list.ClientSize.Width,
                    "File columns fit while the divider is held");
                // Release before the next tick; the final pointer position must still be applied.
                Send("Up", -78);
                Assert((horizontal ? control.Top : control.Left) < intermediate && !control.Capture,
                    "Release applies the last pointer position and ends capture");
            }

            playPause.PerformClick();
            await WaitForUi(() => playPause.Text == "播放");
            var timeLabel = labels.Single(label => label.Text.Contains("/ 00:00:09"));
            TimeSpan CurrentTime() => TimeSpan.Parse(timeLabel.Text.Split(" / ")[0], CultureInfo.InvariantCulture);

            await JumpTo(0.5);
            markIn.PerformClick();
            await WaitForUi(() => labels.Any(label => label.Text.Contains("已标记起点")));
            await JumpTo(1.5);
            markOut.PerformClick();
            await WaitForUi(() => uiStore.Data.Clips.Count == 1);
            await JumpTo(3.1);
            markIn.PerformClick();
            await JumpTo(4.0);
            markOut.PerformClick();
            await WaitForUi(() => uiStore.Data.Clips.Count == 2);
            await Task.Delay(200);
            Assert(uiStore.Data.Jobs.Count == 0, "Marking multiple clips does not create export tasks");
            Assert(uiStore.Data.LatestClips(source, stamp).Length == 2, "Two clips appear as separate ranges");

            var marked = uiStore.Data.LatestClips(source, stamp);
            SendKey(Keys.Control | Keys.Z);
            Assert(uiStore.Data.LatestClips(source, stamp).SequenceEqual(marked[..1]), "Ctrl+Z undoes a completed clip mark");
            SendKey(Keys.Control | Keys.Y);
            Assert(uiStore.Data.LatestClips(source, stamp).SequenceEqual(marked), "Ctrl+Y restores the same clip IDs and ranges");
            SendKey(Keys.Control | Keys.Z);
            SendKey(Keys.Control | Keys.Shift | Keys.Z);
            Assert(uiStore.Data.LatestClips(source, stamp).SequenceEqual(marked), "Ctrl+Shift+Z also redoes clip edits");
            await JumpTo(5.3);
            markIn.PerformClick();
            await JumpTo(5.9);
            markOut.PerformClick();
            SendKey(Keys.Control | Keys.Z);
            await JumpTo(6.4);
            markIn.PerformClick();
            await JumpTo(7.2);
            markOut.PerformClick();
            Assert(!controls.OfType<FluentButton>().Single(button => button.Text == "重做").Enabled, "A new clip edit clears the redo branch");
            SendKey(Keys.Control | Keys.Z);
            Assert(uiStore.Data.LatestClips(source, stamp).SequenceEqual(marked), "Undoing a new branch keeps earlier clips intact");

            // mpv can deliver the final frame timestamp after the seek completion event.
            var seekTime = CurrentTime();
            await Task.Delay(200);
            var beforeHover = CurrentTime();
            Console.WriteLine($"Seek completed at {seekTime}, settled at {beforeHover}");
            Mouse("Move", 2.45, Scale(12), MouseButtons.None);
            await WaitForUi(() => PreviewMatches(2.45));
            Assert(CurrentTime() == beforeHover, $"Hover decodes its frame without moving the main playhead ({beforeHover} -> {CurrentTime()})");

            var original = uiStore.Data.Clips[0];
            Mouse("Down", original.Start, Scale(40), MouseButtons.Left);
            Mouse("Move", 0.76, Scale(40), MouseButtons.Left);
            await WaitForUi(() => PreviewMatches(0.76));
            Assert(uiStore.Data.Jobs.Count == 0, "Dragging previews the new start without exporting");
            Mouse("Up", 0.76, Scale(40), MouseButtons.Left);
            await WaitForUi(() => uiStore.Data.Clips[0].Start != original.Start);
            var adjusted = uiStore.Data.LatestClips(source, stamp)[0];
            Assert(adjusted.Id == original.Id && Math.Abs(adjusted.Start - 0.76) < 0.05 && adjusted.End == original.End,
                "Dragging the start handle updates only the start of the same clip");

            Mouse("Down", adjusted.End, Scale(40), MouseButtons.Left);
            Mouse("Move", 1.8, Scale(40), MouseButtons.Left);
            await WaitForUi(() => PreviewMatches(1.8));
            Mouse("Up", 1.8, Scale(40), MouseButtons.Left);
            var revised = uiStore.Data.LatestClips(source, stamp)[0];
            Assert(Math.Abs(revised.End - 1.8) < 0.05 && revised.Start == adjusted.Start,
                "Dragging the end handle updates only the end of the same clip");
            SendKey(Keys.Control | Keys.Z);
            Assert(uiStore.Data.LatestClips(source, stamp)[0] == adjusted, "One undo reverses one complete handle drag");
            SendKey(Keys.Control | Keys.Y);
            Assert(uiStore.Data.LatestClips(source, stamp)[0] == revised, "Redo restores the adjusted boundary exactly");
            LeaveTimeline();
            Assert(app.OwnedForms.OfType<FramePreview>().All(frame => !frame.Visible), "Preview closes when the pointer leaves");
            Assert(uiStore.Data.Jobs.Count == 0, "Adjusting both handles only changes saved draft ranges");
            var other = uiStore.Data.LatestClips(source, stamp)[1];
            Assert(ClipNames.Validate("SUNSET", other.Id, [revised with { Name = "Sunset" }], null, ".mp4") is not null,
                "Duplicate draft names are rejected without regard to case");
            Mouse("Down", (revised.Start + revised.End) / 2, Scale(40), MouseButtons.Right);
            var menu = (ContextMenuStrip)typeof(ClipTimeline).GetField("clipMenu", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(timeline)!;
            Assert(menu.Visible && menu.Items[0].Text == "重命名", "Right clicking a clip opens its rename menu");
            using (var fillDialog = new System.Windows.Forms.Timer { Interval = 30 })
            {
                fillDialog.Tick += (_, _) =>
                {
                    if (Application.OpenForms.OfType<RenameClipDialog>().FirstOrDefault() is not { } dialog) return;
                    fillDialog.Stop();
                    Descendants(dialog).OfType<TextBox>().Single().Text = "日落 片段";
                    Descendants(dialog).OfType<Button>().Single(button => button.Text == "确定").PerformClick();
                };
                fillDialog.Start();
                menu.Items[0].PerformClick();
                menu.Close();
            }
            revised = uiStore.Data.LatestClips(source, stamp)[0];
            Assert(revised.Name == "日落 片段", "Rename dialog persists the custom name");
            SendKey(Keys.Control | Keys.Z);
            Assert(uiStore.Data.LatestClips(source, stamp)[0].Name is null, "Undo restores the previous clip name");
            SendKey(Keys.Control | Keys.Y);
            Assert(uiStore.Data.LatestClips(source, stamp)[0] == revised, "Redo restores the custom name and boundaries");
            using (var screenshot = new Bitmap(app.Width, app.Height))
            {
                app.DrawToBitmap(screenshot, new Rectangle(0, 0, app.Width, app.Height));
                screenshot.Save(Path.Combine(directory, "editor.png"));
            }

            var newDirectory = Path.Combine(directory, "批量导出");
            Directory.CreateDirectory(newDirectory);
            uiStore.Data.Destination = newDirectory;
            Assert(Directory.GetFiles(newDirectory).Length == 0, "No outputs exist before clicking batch export");
            export.PerformClick();
            Assert(uiStore.Data.Jobs.Count == 2, "One click queues every clip of the current source");
            export.PerformClick();
            Assert(uiStore.Data.Jobs.Count == 2, "Repeated clicks cannot duplicate pending tasks");
            var batch = uiStore.Data.Jobs.ToArray();
            previous.PerformClick();
            await WaitForUi(() => app.Text.Contains("HEVC") && batch.All(job => job.State is JobState.Done or JobState.Failed));
            Assert(!controls.OfType<FluentButton>().Single(button => button.Text == "撤销").Enabled, "A different video has independent clip history");
            Assert(batch.All(job => job.State == JobState.Done && File.Exists(job.Output)), "Batch export completes while switching files");
            Assert(Path.GetFileName(batch[0].Output) == "日落 片段.mp4" && batch[1].Name is null, "Named and default files export in the same batch");
            Assert(batch[0].Start == revised.Start && batch[0].End == revised.End, "Batch export uses the final edited boundaries");
            var latest = new SessionStore(Path.Combine(directory, "ui", "session.json")).Data.LatestClips(source, stamp);
            Assert(latest.Length == 2 && latest[0] == revised, "Draft markers restore independently of exported snapshots");
            app.ActivateInput(directory);
            await WaitForUi(() => browser.CurrentFolder == directory);
            Assert(app.Text.Contains("HEVC"), "Folder activation does not automatically start a video");
            var restoredUi = new SessionStore(Path.Combine(directory, "ui", "session.json"));
            Assert(restoredUi.Data.SidebarFraction > 0.4 && restoredUi.Data.BrowserLargeIcons, "Browser and sidebar preferences persist");
            var frozenStart = batch[0].Start;
            uiStore.Data.Clips[0] = revised with { Start = revised.Start + 0.1 };
            Assert(batch[0].Start == frozenStart, "Editing a draft cannot mutate an already queued batch");

            var anotherSource = new ClipDraft(second, SourceStamp.Read(second), 0.5, 1.5);
            uiStore.Data.Clips.Add(anotherSource);
            app.ActivateInput(source);
            await WaitForUi(() => labels.Any(label => label.Text.Contains("/ 00:00:09")));
            var selectedRanges = uiStore.Data.LatestClips(source, stamp);
            var selectClip = typeof(MainWindow).GetMethod("SelectClip", BindingFlags.Instance | BindingFlags.NonPublic)!;
            selectClip.Invoke(app, [selectedRanges[0].Id, false, false]);
            selectClip.Invoke(app, [selectedRanges[1].Id, false, true]);
            Assert(timeline.SelectedIds.Count == 2, "Ctrl selection adds another timeline clip");
            selectClip.Invoke(app, [selectedRanges[1].Id, false, true]);
            Assert(timeline.SelectedIds.SetEquals([selectedRanges[0].Id]), "Ctrl selection toggles a selected clip off");
            selectClip.Invoke(app, [selectedRanges[1].Id, false, true]);
            Mouse("Down", (selectedRanges[0].Start + selectedRanges[0].End) / 2, Scale(40), MouseButtons.Right);
            Assert(menu.Items[1].Text == "删除选中片段" && !menu.Items[0].Enabled && timeline.SelectedIds.Count == 2,
                "Right click preserves multiple selection and offers batch deletion");
            menu.Items[1].PerformClick();
            menu.Close();
            Assert(uiStore.Data.LatestClips(source, stamp).Length == 0 && timeline.SelectedIds.Count == 0,
                "Batch deletion clears the markers and timeline selection");
            Assert(uiStore.Data.Clips.Single().Id == anotherSource.Id, "Deletion is limited to the loaded source");
            SendKey(Keys.Control | Keys.Z);
            Assert(uiStore.Data.LatestClips(source, stamp).SequenceEqual(selectedRanges), "One undo restores every clip in a multi-selection deletion");
            SendKey(Keys.Control | Keys.Y);
            Assert(uiStore.Data.LatestClips(source, stamp).Length == 0, "Redo reapplies the batch deletion");
            Assert(uiStore.Data.Jobs.SequenceEqual(batch) && batch.All(job => File.Exists(job.Output)),
                "Deletion keeps export history and exported files");
            Assert(new SessionStore(Path.Combine(directory, "ui", "session.json")).Data.LatestClips(source, stamp).Length == 0,
                "Deleted markers stay deleted after restoring the session");

            var deleteList = controls.OfType<ListView>().Single(control => control.Columns[0].Text == "片段");
            foreach (var key in new[] { Keys.Delete, Keys.Back })
            {
                var a = new ClipDraft(source, stamp, 0.6, 1.2);
                var b = new ClipDraft(source, stamp, 3.2, 3.8);
                uiStore.Data.Clips.AddRange([a, b]);
                typeof(MainWindow).GetMethod("RefreshClips", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(app, null);
                if (key == Keys.Delete)
                {
                    selectClip.Invoke(app, [a.Id, false, false]);
                    timeline.Focus();
                }
                else
                {
                    deleteList.SelectedIndices.Add(0);
                    deleteList.SelectedIndices.Add(1);
                    deleteList.Focus();
                    Assert(timeline.SelectedIds.Count == 2, "Clip list multi-selection synchronizes to the timeline");
                }
                var message = Message.Create(app.Handle, 0x0100, (IntPtr)key, IntPtr.Zero);
                var handled = typeof(MainWindow).GetMethod("ProcessCmdKey", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(app, [message, key]);
                Assert(handled is true && uiStore.Data.LatestClips(source, stamp).Length == (key == Keys.Delete ? 1 : 0),
                    $"{key} deletes the focused clip selection");
                if (key == Keys.Delete)
                {
                    Mouse("Down", (b.Start + b.End) / 2, Scale(40), MouseButtons.Right);
                    Assert(menu.Items[1].Text == "删除", "Single clip menu offers deletion");
                    menu.Items[1].PerformClick();
                    menu.Close();
                }
            }

            var listClip = new ClipDraft(source, stamp, 5.1, 5.8);
            uiStore.Data.Clips.Add(listClip);
            typeof(MainWindow).GetMethod("RefreshClips", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(app, null);
            deleteList.SelectedIndices.Add(0);
            deleteList.ContextMenuStrip!.Show(deleteList, new Point(8, 8));
            Assert(deleteList.ContextMenuStrip.Items[0].Enabled && deleteList.ContextMenuStrip.Items[1].Text == "删除",
                "Sidebar clip menu offers rename and delete for a single selection");
            deleteList.ContextMenuStrip.Items[1].PerformClick();
            deleteList.ContextMenuStrip.Close();
            Assert(uiStore.Data.LatestClips(source, stamp).Length == 0, "Sidebar menu removes the selected saved clip");

            controls.OfType<Button>().Single(button => button.Text == "文件").PerformClick();
            await BrowserRegression.Run(app, browser, directory);
            await PreferencesRegression.Run(app, uiStore, Path.Combine(directory, "ui", "session.json"));

            bool SendKey(Keys key)
            {
                var message = Message.Create(app.Handle, 0x0100, (IntPtr)(key & Keys.KeyCode), IntPtr.Zero);
                return (bool)typeof(MainWindow).GetMethod("ProcessCmdKey", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(app, [message, key])!;
            }

            void ActivateEntry() => typeof(ListView).GetMethod("OnItemActivate", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(list, [EventArgs.Empty]);

            void Snapshot(string filename)
            {
                using var screenshot = new Bitmap(app.Width, app.Height);
                app.DrawToBitmap(screenshot, new Rectangle(0, 0, app.Width, app.Height));
                screenshot.Save(Path.Combine(directory, filename));
            }

            async Task JumpTo(double seconds)
            {
                Mouse("Down", seconds, Scale(12), MouseButtons.Left);
                Mouse("Up", seconds, Scale(12), MouseButtons.Left);
                LeaveTimeline();
                var engine = (Player)typeof(MainWindow).GetField("player", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(app)!;
                await WaitForUi(() => !engine.Seeking && Math.Abs(CurrentTime().TotalSeconds - seconds) < 0.08);
            }
        }
        catch (Exception ex) { uiError = ex; }
        finally { app.Close(); }
    };
    Application.Run(app);
    if (uiError is not null) throw new InvalidOperationException("Main window smoke test failed.", uiError);

    int Scale(int size) => (int)Math.Round(size * timeline.DeviceDpi / 96d);

    void Mouse(string action, double seconds, int y, MouseButtons buttons)
    {
        var x = Scale(12) + (int)Math.Round(seconds / 9 * (timeline.Width - Scale(24)));
        typeof(Control).GetMethod("OnMouse" + action, BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(timeline, [new MouseEventArgs(buttons, 1, x, y, 0)]);
    }

    void LeaveTimeline() => typeof(Control).GetMethod("OnMouseLeave", BindingFlags.Instance | BindingFlags.NonPublic)!
        .Invoke(timeline, [EventArgs.Empty]);

    bool PreviewMatches(double seconds) => app.OwnedForms.OfType<FramePreview>()
        .Any(frame => frame.Visible && frame.FramePosition is { } position && Math.Abs(position - seconds) < 0.08);

    async Task WaitForUi(Func<bool> done)
    {
        var wait = Stopwatch.StartNew();
        while (wait.Elapsed < TimeSpan.FromSeconds(8))
        {
            if (done()) return;
            await Task.Delay(15);
        }
        throw new TimeoutException(string.Join(" | ", labels.Select(label => label.Text)));
    }

    void WaitUntil(Func<bool> done)
    {
        PumpUntil(() =>
        {
            player.Poll();
            return done();
        }, () => $"ready={player.Ready}, duration={player.Duration}, position={player.Position}, error={player.Error}");
    }

    void PumpUntil(Func<bool> done, Func<string>? details = null)
    {
        var wait = Stopwatch.StartNew();
        while (wait.Elapsed < TimeSpan.FromSeconds(8))
        {
            Application.DoEvents();
            if (done()) return;
            Thread.Sleep(15);
        }
        throw new TimeoutException($"UI event timed out. {details?.Invoke()}");
    }
});
thread.SetApartmentState(ApartmentState.STA);
thread.Start();
thread.Join();

async Task<double> Duration(string clip)
{
    var value = await Run(ffprobe, "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", clip);
    return double.Parse(value, CultureInfo.InvariantCulture);
}

static async Task<string> Run(string executable, params string[] arguments)
{
    var start = new ProcessStartInfo(executable) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
    foreach (var value in arguments) start.ArgumentList.Add(value);
    using var process = Process.Start(start)!;
    var stdout = process.StandardOutput.ReadToEndAsync();
    var stderr = process.StandardError.ReadToEndAsync();
    await process.WaitForExitAsync();
    if (process.ExitCode != 0) throw new Exception(await stderr);
    return await stdout;
}

static void Assert(bool success, string message)
{
    if (!success) throw new Exception(message);
    Console.WriteLine($"PASS: {message}");
}

static IEnumerable<Control> Descendants(Control parent)
{
    foreach (Control control in parent.Controls)
    {
        yield return control;
        foreach (var child in Descendants(control)) yield return child;
    }
}
