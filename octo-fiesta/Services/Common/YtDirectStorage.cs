namespace octo_fiesta.Services.Common;

/// <summary>
/// YT star-to-library via direct/ (plan 2026-12-30): ForcePermanent downloads on the
/// YouTubeMusic provider land under &lt;DownloadPath&gt;/direct/, which navidrome mounts
/// read-only as native library items. Stream-triggered downloads stay reapable cache.
/// Isolated here so the BaseDownloadService wiring stays two small hooks.
/// </summary>
public static class YtDirectStorage
{
    public const string Subdir = "direct";

    // The yt service's ProviderName; hardcoded here rather than threaded through, since
    // the provider distinction is the feature's contract, not a configuration point
    private const string ProviderName = "youtubemusic";

    /// <summary>
    /// True when this download should bypass the permanent path and land in the
    /// reapable cache: a stream-triggered (unpinned) download on the YT service.
    /// The plan's semantics: pin = direct/, stream = cache.
    /// </summary>
    public static bool IsCacheDownload(string providerName, bool forcePermanent)
        => providerName == ProviderName && !forcePermanent;

    /// <summary>
    /// Prefixes direct/ onto the permanent base path for YT pinned downloads.
    /// Callers pass their own resolved permanent path; non-YT providers pass through.
    /// </summary>
    public static string ResolvePermanentPath(string providerName, string permanentBasePath)
        => providerName == ProviderName ? Path.Combine(permanentBasePath, Subdir) : permanentBasePath;
}
