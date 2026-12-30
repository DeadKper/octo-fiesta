using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using octo_fiesta.Models.Domain;
using octo_fiesta.Models.Settings;
using octo_fiesta.Services;
using octo_fiesta.Services.Common;
using octo_fiesta.Services.Local;

namespace octo_fiesta.Tests;

/// <summary>
/// YT star-to-library via direct/ (plan 2026-12-30): ForcePermanent downloads on the
/// YouTubeMusic provider land under &lt;DownloadPath&gt;/direct/, stream-triggered
/// downloads go to the reapable cache even under StorageMode: Permanent, and other
/// providers keep the un-prefixed permanent path.
/// </summary>
public class YtDirectStorageTests : IDisposable
{
    private const string Provider = "youtubemusic";

    private readonly string _artist = "YtDirectArtist" + Guid.NewGuid().ToString("N");
    private readonly string _ytPath = Path.Combine(Path.GetTempPath(), "octo-fiesta-yt-direct-tests-" + Guid.NewGuid());
    private readonly string _otherPath;
    private readonly string _cacheRoot;

    public YtDirectStorageTests()
    {
        _otherPath = Path.Combine(Path.GetDirectoryName(_ytPath)!, "other-provider");
        _cacheRoot = PathHelper.GetCachePath();
    }

    public void Dispose()
    {
        foreach (var path in new[] { _ytPath, _otherPath, Path.Combine(_cacheRoot, _artist) })
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, true);
            }
        }
    }

    private Song Track(string id) => new()
    {
        ExternalProvider = Provider,
        ExternalId = id,
        Title = "Title " + id,
        Artist = _artist,
        Album = "Album",
        Track = 1
    };

    private FakeDownloadService CreateService(StorageMode storageMode, string providerPath)
    {
        var metadataServiceMock = new Mock<IMusicMetadataService>();
        metadataServiceMock
            .Setup(x => x.GetSongAsync(It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync((string p, string id) => Track(id));

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Library:DownloadPath"] = providerPath,
                ["YouTubeMusic:DownloadPath"] = providerPath
            })
            .Build();

        return new FakeDownloadService(
            new Mock<IHttpClientFactory>().Object,
            config,
            new Mock<ILocalLibraryService>().Object,
            metadataServiceMock.Object,
            new SubsonicSettings { StorageMode = storageMode },
            new Mock<IServiceProvider>().Object,
            NullLogger.Instance);
    }

    [Fact]
    public async Task ForcePermanent_YoutubeMusic_LandsUnderDirectSubtree()
    {
        var service = CreateService(StorageMode.Permanent, _ytPath);
        var path = await service.DownloadPermanent(Provider, "force1");
        Assert.StartsWith(Path.Combine(_ytPath, "direct") + Path.DirectorySeparatorChar, path);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task StreamTriggered_PermanentMode_GoesToReapableCache()
    {
        var service = CreateService(StorageMode.Permanent, _ytPath);
        var path = await service.DownloadStreamKind(Provider, "stream1");
        Assert.StartsWith(_cacheRoot, path);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task NonYoutubeMusic_ForcePermanent_KeepsUnprefixedPermanentPath()
    {
        var metadataServiceMock = new Mock<IMusicMetadataService>();
        metadataServiceMock
            .Setup(x => x.GetSongAsync(It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync((string p, string id) => Track(id));

        var service = new FakeDownloadService(
            new Mock<IHttpClientFactory>().Object,
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Library:DownloadPath"] = _otherPath
            }).Build(),
            new Mock<ILocalLibraryService>().Object,
            metadataServiceMock.Object,
            new SubsonicSettings { StorageMode = StorageMode.Permanent },
            new Mock<IServiceProvider>().Object,
            NullLogger.Instance) { TestProviderName = "deezer" };

        var path = await service.DownloadPermanent("deezer", "dz1");
        Assert.StartsWith(_otherPath, path);
        Assert.DoesNotContain("direct", path.Split(Path.DirectorySeparatorChar));
        Assert.True(File.Exists(path));
    }

    private sealed class FakeDownloadService : BaseDownloadService
    {
        public string TestProviderName { get; init; } = Provider;

        public FakeDownloadService(
            IHttpClientFactory httpClientFactory,
            IConfiguration configuration,
            ILocalLibraryService localLibraryService,
            IMusicMetadataService metadataService,
            SubsonicSettings subsonicSettings,
            IServiceProvider serviceProvider,
            ILogger logger)
            : base(httpClientFactory, configuration, localLibraryService, metadataService, subsonicSettings, serviceProvider, logger)
        {
        }

        public Task<string> DownloadPermanent(string provider, string externalId)
            => DownloadSongToPermanentAsync(provider, externalId);

        public Task<string> DownloadStreamKind(string provider, string externalId)
            => DownloadSongAsync(provider, externalId);

        protected override string ProviderName => TestProviderName;

        public override Task<bool> IsAvailableAsync() => Task.FromResult(true);

        protected override string? ExtractExternalIdFromAlbumId(string albumId) => albumId;

        protected override string? GetTargetQuality() => null;

        protected override Task<DownloadResult> DownloadTrackAsync(string trackId, Song song, CancellationToken cancellationToken)
        {
            var stream = new MemoryStream(new byte[] { 0x49, 0x44, 0x33 });
            return Task.FromResult(new DownloadResult(stream, "mp3", null));
        }
    }
}
