using System.Runtime.InteropServices;
using System.Diagnostics;
using System.ComponentModel;

namespace Viewcut;

internal static class ShellImages
{
    // Cache-only retrieval avoids decoding the whole SD card while browsing.
    public static Bitmap? CachedThumbnail(string path)
    {
        var id = typeof(IShellItemImageFactory).GUID;
        if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref id, out var factory) < 0) return null;
        IntPtr bitmap = IntPtr.Zero;
        try
        {
            const uint SIIGBF_THUMBNAILONLY = 0x08;
            const uint SIIGBF_INCACHEONLY = 0x10;
            if (factory.GetImage(new NativeSize(160, 100), SIIGBF_THUMBNAILONLY | SIIGBF_INCACHEONLY, out bitmap) < 0)
                return null;
            return Image.FromHbitmap(bitmap);
        }
        catch (Exception ex) when (ex is ExternalException or ArgumentException) { return null; }
        finally
        {
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            Marshal.ReleaseComObject(factory);
        }
    }

    // Run only for visible tiles on a cache miss. Never write a sidecar to the source drive.
    internal static async Task<Bitmap?> ThumbnailAsync(string path, CancellationToken token)
    {
        try
        {
            if (CachedThumbnail(path) is { } cached) return cached;
            var binary = Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe");
            if (!File.Exists(binary)) return null;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(6));
            foreach (var seek in new[] { "0.5", "0" })
            {
                timeout.Token.ThrowIfCancellationRequested();
                using var process = new Process { StartInfo = new ProcessStartInfo(binary)
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
                    ArgumentList = { "-nostdin", "-v", "quiet", "-protocol_whitelist", "file", "-threads", "2",
                        "-ss", seek, "-i", path, "-map", "0:V:0", "-frames:v", "1", "-an",
                        "-vf", "scale=256:144:force_original_aspect_ratio=decrease", "-threads", "1",
                        "-c:v", "png", "-f", "image2pipe", "pipe:1" }
                }};
                process.Start();
                using var cancellation = timeout.Token.Register(() => {
                    try { process.Kill(); }
                    catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
                });
                using var data = new MemoryStream();
                await process.StandardOutput.BaseStream.CopyToAsync(data, timeout.Token);
                await process.WaitForExitAsync(timeout.Token);
                if (process.ExitCode != 0 || data.Length == 0) continue;
                data.Position = 0;
                using var frame = Image.FromStream(data);
                return new Bitmap(frame);
            }
        }
        catch (Exception ex) when (ex is IOException or ExternalException or InvalidOperationException
            or ArgumentException or OperationCanceledException or UnauthorizedAccessException) { }
        return null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NativeSize(int Width, int Height);

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(NativeSize size, uint flags, out IntPtr bitmap);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr context,
        ref Guid id, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory factory);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr handle);
}
