using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using AppleTag = TagLib.Mpeg4.AppleTag;

namespace octo_fiesta.Services.Common;

/// <summary>
/// Measures a track's integrated loudness (ITU-R BS.1770, via ffmpeg ebur128) and writes
/// ReplayGain 2.0 tags in place, so navidrome serves them in the Subsonic replayGain
/// response and clients (Feishin) can normalize playback. RG 2.0 reference is -18 LUFS:
/// track gain (dB) = -18 - integrated.
/// Fails silently by design: a tagger problem must never fail a download, and a file
/// without tags is just played un-normalized.
/// </summary>
public static class ReplayGainTagger
{
    private const double ReferenceLufs = -18.0;

    internal static readonly Regex IntegratedPattern =
        new(@"I:\s*(-?\d+(?:\.\d+)?)\s*LUFS", RegexOptions.Compiled);

    internal static readonly Regex PeakPattern =
        new(@"Peak:\s*(-?\d+(?:\.\d+)?)\s*dBFS", RegexOptions.Compiled);

    /// <summary>
    /// Reads ReplayGain 2.0 tags from a local file without modifying it.
    /// Returns (trackGainDb, trackPeakLinear); (null, null) when the file has no tags.
    /// </summary>
    public static (double? Gain, double? Peak) ReadTags(string filePath)
    {
        try
        {
            using var file = TagLib.File.Create(filePath);
            var apple = file.GetTag(TagLib.TagTypes.Apple) as TagLib.Mpeg4.AppleTag;
            double? gain = null, peak = null;
            if (apple != null)
            {
                var g = apple.GetDashBox("com.apple.iTunes", "replaygain_track_gain");
                var p = apple.GetDashBox("com.apple.iTunes", "replaygain_track_peak");
                gain = ParseGain(g);
                peak = ParsePeak(p);
            }
            else if (file.GetTag(TagLib.TagTypes.Id3v2) is TagLib.Id3v2.Tag id3)
            {
                foreach (var frame in id3.OfType<TagLib.Id3v2.UserTextInformationFrame>())
                {
                    var text = frame.Text.Length > 0 ? frame.Text[0] : null;
                    var rest = frame.Text.Length > 1 ? frame.Text[1] : null;
                    if (string.Equals(text, "REPLAYGAIN_TRACK_GAIN", StringComparison.OrdinalIgnoreCase))
                        gain = ParseGain(rest);
                    else if (string.Equals(text, "REPLAYGAIN_TRACK_PEAK", StringComparison.OrdinalIgnoreCase))
                        peak = ParsePeak(rest);
                }
            }
            else if (file.GetTag(TagLib.TagTypes.Xiph) is TagLib.Ogg.XiphComment xiph)
            {
                var g = xiph.GetField("REPLAYGAIN_TRACK_GAIN");
                var p = xiph.GetField("REPLAYGAIN_TRACK_PEAK");
                gain = g.Length > 0 ? ParseGain(g[0]) : null;
                peak = p.Length > 0 ? ParsePeak(p[0]) : null;
            }
            return (gain, peak);
        }
        catch
        {
            return (null, null);
        }
    }

    private static double? ParseGain(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        return double.TryParse(text.Split(' ')[0], System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    private static double? ParsePeak(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        return double.TryParse(text.Split(' ')[0], System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    /// <summary>
    /// Measures and tags the file if the runtime has ffmpeg. Any error is logged and
    /// swallowed. Safe to call on any container format TagLib can open.
    /// </summary>
    public static void TagFile(string filePath, ILogger logger)
    {
        try
        {
            if (!File.Exists(filePath))
            {
                return;
            }

            var (integratedLufs, peakDbfs) = Measure(filePath);
            if (integratedLufs == null)
            {
                logger.LogDebug("ReplayGain: no loudness measurement for {File}", filePath);
                return;
            }

            var gainDb = Math.Round(ReferenceLufs - integratedLufs.Value, 2);
            var peakLinear = peakDbfs.HasValue
                ? Math.Pow(10, peakDbfs.Value / 20.0)
                : 1.0;

            var gainText = $"{gainDb.ToString(System.Globalization.CultureInfo.InvariantCulture):+#0.00;-#0.00} dB";
            var peakText = peakLinear.ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture);

            using var tagFile = TagLib.File.Create(filePath);
            if (tagFile is TagLib.Flac.File flac)
            {
                // FLAC carries ReplayGain in VORBIS_COMMENT (what metaflac, navidrome's
                // taglib and ExoPlayer's VorbisComment metadata all read) — not in an
                // ID3v2 TXXX block, which nothing reads inside a FLAC.
                if (flac.GetTag(TagLib.TagTypes.Xiph, create: true) is TagLib.Ogg.XiphComment comments)
                {
                    comments.SetField("REPLAYGAIN_TRACK_GAIN", gainText);
                    comments.SetField("REPLAYGAIN_TRACK_PEAK", peakText);
                }
            }
            else switch (tagFile)
            {
                case TagLib.Mpeg4.File mpeg4:
                    WriteAppleFreeform(mpeg4, "replaygain_track_gain", gainText);
                    WriteAppleFreeform(mpeg4, "replaygain_track_peak", peakText);
                    break;
                default:
                    var id3 = (TagLib.Id3v2.Tag?)tagFile.GetTag(TagLib.TagTypes.Id3v2, create: true)
                              ?? (TagLib.Id3v2.Tag?)tagFile.GetTag(TagLib.TagTypes.Xiph, create: true);
                    if (id3 != null)
                    {
                        SetId3Field(id3, "REPLAYGAIN_TRACK_GAIN", gainText);
                        SetId3Field(id3, "REPLAYGAIN_TRACK_PEAK", peakText);
                    }
                    else
                    {
                        var xiph = tagFile.GetTag(TagLib.TagTypes.Xiph, create: true);
                        if (xiph is TagLib.Ogg.XiphComment comment)
                        {
                            comment.SetField("REPLAYGAIN_TRACK_GAIN", gainText);
                            comment.SetField("REPLAYGAIN_TRACK_PEAK", peakText);
                        }
                    }

                    break;
            }

            tagFile.Save();
            logger.LogInformation(
                "ReplayGain: {File} = {Gain} ({Lufs} LUFS integrated, peak {Peak} dBFS)",
                Path.GetFileName(filePath), gainText, integratedLufs, peakDbfs);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "ReplayGain: tagging failed for {File} (download continues untagged)", filePath);
        }
    }

    /// <summary>
    /// ffmpeg's ebur128 filter prints a summary like
    /// "I: -12.3 LUFS" / "Peak: -0.9 dBFS" on stderr at end of input.
    /// </summary>
    private static (double? Integrated, double? Peak) Measure(string filePath)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "ffmpeg",
            Arguments = $"-nostats -hide_banner -i \"{filePath}\" -map 0:a:0 -af ebur128=peak=true -f null -",
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var process = Process.Start(psi);
        if (process == null)
        {
            return (null, null);
        }

        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit(120_000);

        // ebur128 prints per-frame lines AND a final "Summary:" block; only the
        // summary carries the real integrated loudness. Take the LAST match.
        var integratedMatch = IntegratedPattern.Matches(stderr) is { Count: > 0 } ims ? ims[^1] : null;
        var peakMatch = PeakPattern.Matches(stderr) is { Count: > 0 } pms ? pms[^1] : null;
        double? integrated = integratedMatch is { Success: true }
            ? double.Parse(integratedMatch.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)
            : null;
        double? peak = peakMatch is { Success: true }
            ? double.Parse(peakMatch.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)
            : null;
        // A near-silence measurement means the parse or the decode went wrong:
        // better untagged than 52 dB of nonsense.
        if (integrated is < -60)
        {
            return (null, null);
        }
        return (integrated, peak);
    }

    private static void WriteAppleFreeform(TagLib.Mpeg4.File mpeg4, string name, string value)
    {
        // ReplayGain convention for MP4: freeform atom ----:com.apple.iTunes:<name>.
        // Mpeg4.File.Tag is a CombinedTag; the Apple tag is the one that carries dash boxes.
        if (mpeg4.GetTag(TagLib.TagTypes.Apple, create: true) is AppleTag appleTag)
        {
            appleTag.SetDashBox("com.apple.iTunes", name, value);
        }
    }

    private static void SetId3Field(TagLib.Id3v2.Tag id3, string key, string value)
    {
        var frame = TagLib.Id3v2.UserTextInformationFrame.Get(id3, key, create: true);
        frame.Text = [value];
    }
}
