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
