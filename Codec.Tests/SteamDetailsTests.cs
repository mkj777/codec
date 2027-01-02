using System.Net;
using Codec.Models;
using Codec.Services.Fetching;
using Codec.Services.Storage;
using Xunit;

namespace Codec.Tests;

[Trait("Story", "US-050")]
public sealed class SteamDetailsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"codec-details-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "", false)]
    [InlineData(HttpStatusCode.TooManyRequests, "", false)]
    [InlineData(HttpStatusCode.OK, "null", false)]
    [InlineData(HttpStatusCode.OK, """{"10":{"success":false}}""", true)]
    [InlineData(HttpStatusCode.OK, """{"10":{"success":true,"data":{"short_description":"Portals."}}}""", true)]
    public async Task HeroAndLogo_ArriveWhateverTheStoreSaysAboutTheGame(HttpStatusCode status, string body, bool isAnswer)
    {
        var game = new Game { Name = "Portal", SteamID = 10 };

        Assert.Equal(isAnswer, await CreateService(status, body, new Pictures(false)).PopulateFromSteamAsync(game));

        Assert.Equal("https://pictures/hero.jpg", game.LibraryHeroUrl);
        Assert.Equal("https://pictures/logo.png", game.LibraryLogoUrl);
    }

    [Fact]
    public async Task WithoutSteamsListOfPictures_TheGameIsAskedForAgain()
    {
        var game = new Game { Name = "Portal", SteamID = 10 };

        Assert.False(await CreateService(HttpStatusCode.OK, """{"10":{"success":true,"data":{"short_description":"Portals."}}}""", new Pictures(true)).PopulateFromSteamAsync(game));

        Assert.Equal("Portals.", game.Description);
    }

    private SteamDetailsService CreateService(HttpStatusCode status, string body, ISteamAssetSource pictures)
    {
        var http = new Stub(status, body);
        return new SteamDetailsService(
            new MetadataCache(null, _root, http), pictures, store: new SteamStoreService(http: new HttpClient(http)), httpHandler: http);
    }

    private sealed class Pictures(bool isSilent) : ISteamAssetSource
    {
        public Task<(SteamLibraryAssets? Assets, bool LookupFailed)> LookupLibraryAssetsAsync(uint appId, CancellationToken ct = default) =>
            Task.FromResult<(SteamLibraryAssets?, bool)>(isSilent
                ? (null, true)
                : (new SteamLibraryAssets(appId, null, null, "https://pictures/hero.jpg", "hero", "https://pictures/logo.png", "logo"), false));

        public Task PrefetchLibraryAssetsAsync(IEnumerable<uint> appIds, CancellationToken ct = default) => Task.CompletedTask;

        public SteamLibraryAssets? TryGetCachedLibraryAssets(uint appId) => null;
    }

    private sealed class Stub(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(request.RequestUri!.AbsolutePath == "/api/appdetails"
                ? new HttpResponseMessage(status) { Content = new StringContent(body) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}
