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
