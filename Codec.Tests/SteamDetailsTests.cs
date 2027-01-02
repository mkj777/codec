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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyAnInstalledGame_IsAskedForByItself(bool isInstalled)
    {
        var game = new Game { Name = "Portal", SteamID = 10, IsInstalled = isInstalled };
        var http = new Stub(HttpStatusCode.Forbidden, "", """
            {"response":{"store_items":[{"success":1,"appid":10,"name":"Portal","type":0,
              "categories":{"controller_categoryids":[57,28]},
              "basic_info":{"short_description":"Portals.","publishers":[{"name":"Valve"}],"developers":[{"name":"Valve South"}]},
              "release":{"steam_release_date":1303174800},
              "game_rating":{"rating":"t","agency":1},
              "screenshots":{"all_ages_screenshots":[{"filename":"steam/apps/10/ss_1.jpg?t=5"}]},
              "trailers":{"highlights":[{"adaptive_trailers":[{"cdn_path":"10/1/dash_av1.mpd","encoding":"dash_av1"}]}]}}]}}
            """);

        Assert.Equal(!isInstalled, await CreateService(http, new Pictures(false)).PopulateFromSteamAsync(game));

        Assert.Equal(isInstalled ? 1 : 0, http.Details);
        Assert.Equal(("Portals.", "Valve", "Valve South", "ESRB 13+"), (game.Description, game.Publisher, game.Developer, game.AgeRating));
        Assert.Equal(ControllerSupportLevel.Full, game.ControllerSupport);
        Assert.Equal(2011, game.ReleaseDate?.Year);
        Assert.Equal(
            ["https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/10/ss_1.1920x1080.jpg", "https://video.akamai.steamstatic.com/store_trailers/10/1/dash_av1.mpd"],
            game.Media);
    }

    private SteamDetailsService CreateService(HttpStatusCode status, string body, ISteamAssetSource pictures) =>
        CreateService(new Stub(status, body), pictures);

    private SteamDetailsService CreateService(Stub http, ISteamAssetSource pictures)
    {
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

    private sealed class Stub(HttpStatusCode status, string body, string? bundle = null) : HttpMessageHandler
    {
        public int Details { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == "/api/appdetails")
            {
                Details++;
                return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
            }
            return Task.FromResult(bundle != null && request.RequestUri.AbsolutePath.Contains("GetItems", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(bundle) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
