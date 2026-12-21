using System.Globalization;

namespace Viewcut;

internal sealed record MediaEdits(bool Mirror = false, int Turns = 0, double Speed = 1)
{
    public static readonly MediaEdits Original = new();
    public MediaEdits Rotate() => this with { Turns = (Turns + (Mirror ? 3 : 1)) % 4 };
    public string RateLabel() => "×" + Speed.ToString("0.0#####", CultureInfo.InvariantCulture);

    public IEnumerable<string> Geometry()
    {
        if (Turns == 1) yield return "transpose=clock";
        if (Turns == 2) { yield return "hflip"; yield return "vflip"; }
        if (Turns == 3) yield return "transpose=cclock";
        if (Mirror) yield return "hflip";
    }

    public IEnumerable<string> Encoding(string muxer)
    {
        if (this == Original) return ["-c", "copy"];
        if (!double.IsFinite(Speed) || Speed is < 0.1 or > 10 || Turns is < 0 or > 3)
            throw new InvalidDataException(L.T("无效的播放设置。"));
        var filters = Geometry().ToList();
        filters.Add("pad=ceil(iw/2)*2:ceil(ih/2)*2");
        filters.Add("setpts=PTS/" + Speed.ToString("R", CultureInfo.InvariantCulture));
        if (Speed < 1) filters.Add("tpad=stop_mode=clone:stop_duration=2");
        var args = new List<string> { "-vf", string.Join(',', filters), "-pix_fmt", "yuv420p" };
        if (muxer == "webm")
            args.AddRange(["-c:v", "libvpx-vp9", "-crf", "25", "-b:v", "0", "-cpu-used", "4", "-c:a", "libopus"]);
        else
            args.AddRange(["-c:v", "libx264", "-preset", "veryfast", "-crf", "18", "-c:a",
                muxer switch { "avi" => "libmp3lame", "mpegts" => "ac3", _ => "aac" }]);
        var tempo = Speed;
        var stages = new List<string>();
        while (tempo < .5) { stages.Add("atempo=0.5"); tempo *= 2; }
        while (tempo > 2) { stages.Add("atempo=2"); tempo /= 2; }
        stages.Add("atempo=" + tempo.ToString("R", CultureInfo.InvariantCulture));
        stages.Add("apad=pad_dur=2");
        args.AddRange(["-af", string.Join(',', stages), "-b:a", "192k"]);
        return args;
    }
}
