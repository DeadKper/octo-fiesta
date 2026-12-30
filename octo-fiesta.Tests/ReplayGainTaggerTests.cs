using System.Text.RegularExpressions;
using octo_fiesta.Services.Common;

namespace octo_fiesta.Tests;

public class ReplayGainTaggerTests
{
    [Fact]
    public void IntegratedPattern_ParsesEbur128Summary()
    {
        var stderr = """
            [Parsed_ebur128_0 @ 0x55] Summary over the whole file:
            [Parsed_ebur128_0 @ 0x55] Integrated loudness: I: -12.4 LUFS
            [Parsed_ebur128_0 @ 0x55] True peak: Peak: -0.8 dBFS
            """;
        var m = ReplayGainTagger.IntegratedPattern.Match(stderr);
        Assert.True(m.Success);
        Assert.Equal(-12.4, double.Parse(m.Groups[1].Value));
        var p = ReplayGainTagger.PeakPattern.Match(stderr);
        Assert.True(p.Success);
        Assert.Equal(-0.8, double.Parse(p.Groups[1].Value));
    }

    [Fact]
    public void GainFormula_UsesMinus18LufsReference()
    {
        // RG 2.0: gain = -18 - integrated
        var integrated = -12.4;
        var gain = Math.Round(-18.0 - integrated, 2);
        Assert.Equal(-5.6, gain);
    }
}

public class ReplayGainTaggerFlacTests
{
    [Fact]
    public void TagFile_Flac_WritesXiphComments_NotId3Txxx()
    {
        var path = Path.Combine(Path.GetTempPath(), $"rg-test-{Guid.NewGuid():N}.flac");
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "ffmpeg",
                Arguments = $"-nostats -hide_banner -f lavfi -i \"sine=frequency=440:duration=1\" -q:a 5 -y \"{path}\"",
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            using var p = System.Diagnostics.Process.Start(psi)!;
            p.StandardError.ReadToEnd();
            p.WaitForExit(60_000);
            Assert.True(File.Exists(path), "fixture flac must exist");

            ReplayGainTagger.TagFile(path, new XunitLogger());

            using var file = TagLib.File.Create(path);
            var xiph = file.GetTag(TagLib.TagTypes.Xiph) as TagLib.Ogg.XiphComment;
            Assert.NotNull(xiph);
            var gain = xiph!.GetField("REPLAYGAIN_TRACK_GAIN");
            var peak = xiph.GetField("REPLAYGAIN_TRACK_PEAK");
            Assert.NotEmpty(gain);
            Assert.Matches("^[+-]?[0-9]+(\\.[0-9]+)? dB$", gain[0]);
            Assert.NotEmpty(peak);
            // the ID3 block is the bug: UTF-16 TXXX frames nothing downstream reads
            var id3 = file.GetTag(TagLib.TagTypes.Id3v2) as TagLib.Id3v2.Tag;
            Assert.Null(id3);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class XunitLogger : Microsoft.Extensions.Logging.ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => false;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId,
            TState state, Exception? exception, Func<TState, Exception?, string> formatter) { }
    }
}

public class ReplayGainTaggerSummaryTests
{
    [Fact]
    public void LastMatch_TakesTheSummaryNotLiveLines()
    {
        var stderr = """
            [Parsed_ebur128_0] t: 0.1  I: -70.0 LUFS
            [Parsed_ebur128_0] t: 0.2  I: -70.0 LUFS
            [Parsed_ebur128_0] Summary:
            [Parsed_ebur128_0] Integrated loudness: I: -9.2 LUFS
            [Parsed_ebur128_0] True peak: Peak: -1.2 dBFS
            """;
        var ims = ReplayGainTagger.IntegratedPattern.Matches(stderr);
        var integrated = double.Parse(ims[^1].Groups[1].Value);
        Assert.Equal(-9.2, integrated);
        var pms = ReplayGainTagger.PeakPattern.Matches(stderr);
        var peak = double.Parse(pms[^1].Groups[1].Value);
        Assert.Equal(-1.2, peak);
    }
}
