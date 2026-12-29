using octo_fiesta.Models.Domain;
using octo_fiesta.Services.Subsonic;

namespace octo_fiesta.Tests;

public class ReplayGainResponseTests
{
    [Fact]
    public void SongWithReplayGain_EmitsReplayGainObject()
    {
        var song = new Song
        {
            Title = "T",
            ExternalProvider = "youtubemusic",
            ExternalId = "1",
            ReplayGainTrackGain = -9.7,
            ReplayGainTrackPeak = 1.188502
        };

        var json = new SubsonicResponseBuilder().ConvertSongToJson(song);

        var rg = Assert.IsType<Dictionary<string, object>>(json["replayGain"]);
        Assert.Equal(-9.7, rg["trackGain"]);
        Assert.Equal(1.188502, rg["trackPeak"]);
    }

    [Fact]
    public void SongWithoutReplayGain_OmitsReplayGainObject()
    {
        var song = new Song { Title = "T", ExternalProvider = "youtubemusic", ExternalId = "1" };

        var json = new SubsonicResponseBuilder().ConvertSongToJson(song);

        Assert.False(json.ContainsKey("replayGain"));
    }
}
