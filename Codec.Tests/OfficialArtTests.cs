using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Codec.Models;
using Codec.Services.Fetching;
using Codec.Services.Storage;
using Xunit;

namespace Codec.Tests;

public sealed class OfficialArtTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"codec-art-{Guid.NewGuid():N}");
    private readonly ConcurrentQueue<string> _requests = new();
    private string _cover = "/api/art/runeterra/cover-1.jpg";
    private bool _isDown;

    public OfficialArtTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("Legends of Runeterra")]
    [InlineData("LoR ")]
    [InlineData("legends of runeterra")]
    public async Task AGameTheServerHasArtFor_NeedsNoOtherSource(string name)
    {
        var found = await Displayed().EnsureDisplayedAssetsAsync(new Game { Name = name }, cancellationToken: Ct);

        Assert.True(found.AreRequiredAssetsReady);
        Assert.Equal(_cover, File.ReadAllText(found.CapsuleCachePath!));
        Assert.Equal("/api/art/runeterra/hero-1.jpg", File.ReadAllText(found.HeroCachePath!));
        Assert.Equal("/api/art/runeterra/logo-1.png", File.ReadAllText(found.LogoCachePath!));
        Assert.Equal(["/api/art", _cover, "/api/art/runeterra/hero-1.jpg", "/api/art/runeterra/logo-1.png"], _requests.Order());
    }

    [Fact]
    public async Task ArtFromElsewhere_Goes_WhenTheOfficialArtIsHere()
    {
        string earlier = Path.Combine(_root, "Assets", "GridDb", "griddb_1_2.png");
        Directory.CreateDirectory(Path.GetDirectoryName(earlier)!);
        File.WriteAllText(earlier, "made by a fan");
        var game = new Game { Name = "LoR", LibraryCapsuleCache = earlier, LibraryHeroCache = @"C:\Codec\current\Assets\Riot\hero.jpg" };

        var found = await Displayed().EnsureDisplayedAssetsAsync(game, force: true, cancellationToken: Ct);

        Assert.True(found.AreRequiredAssetsReady);
        Assert.False(File.Exists(earlier));
    }

    [Fact]
    public async Task AGameWithOnlyAnOfficialLogo_GetsTheRestFromElsewhere()
    {
        var found = await Displayed().EnsureDisplayedAssetsAsync(new Game { Name = "Fortnite", GridDbId = 7 }, cancellationToken: Ct);

        Assert.Equal("https://cdn.example/grid.png", File.ReadAllText(found.CapsuleCachePath!));
        Assert.Equal("/api/art/fortnite/logo-1.png", File.ReadAllText(found.LogoCachePath!));
        Assert.True(found.HasLogoSource);
        Assert.False(found.HasHeroSource);
    }

    [Fact]
    public async Task ASteamGame_DoesNotWaitForCodecsServer()
    {
        Assert.Null(await Official().FindCoverAsync(new Game { Name = "LoR", SteamID = 10 }, Ct));
        Assert.Empty(_requests);
    }

    [Fact]
    public async Task APictureThatIsHere_IsNotLoadedAgain_AndCountsAsNew()
    {
        var game = new Game { Name = "LoR" };
        string cover = (await Official().FindCoverAsync(game, Ct))!;
        File.SetLastWriteTimeUtc(cover, DateTime.UtcNow.AddDays(-30));
        _requests.Clear();

        Assert.Equal(cover, await Official().FindCoverAsync(game, Ct));
        Assert.Empty(_requests);
        Assert.True(DateTime.UtcNow - File.GetLastWriteTimeUtc(cover) < TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task AnotherPictureOnTheServer_ReplacesTheOneThatIsHere()
    {
        var game = new Game { Name = "LoR" };
        string before = (await Official().FindCoverAsync(game, Ct))!;
        _cover = "/api/art/runeterra/cover-2.jpg";
        Directory.Delete(Path.Combine(_root, "Cache"), recursive: true);

        string after = (await Official().FindCoverAsync(game, Ct))!;

        Assert.NotEqual(before, after);
        Assert.Equal(_cover, File.ReadAllText(after));
    }

    [Fact]
    public async Task AfterAnOutage_TheListIsAskedForAgain()
    {
        OfficialArtService official = Official();
        var game = new Game { Name = "LoR" };
        _isDown = true;
        Assert.Null(await official.FindCoverAsync(game, Ct));

        _isDown = false;
        Assert.NotNull(await official.FindCoverAsync(game, Ct));
    }

    private OfficialArtService Official() => new(new MetadataCache(null, Path.Combine(_root, "Cache"), Web()), Assets());

    private DisplayedAssetService Displayed() => new(
        Assets(), new GridDbService(Assets(), httpHandler: Web()), new RawgDetailsService(new MetadataCache(null, Path.Combine(_root, "Cache"), Web())), officialArt: Official());

    private GameAssetService Assets() => new(httpHandler: Web(), assetsRootDirectory: Path.Combine(_root, "Assets"));

    private StubHandler Web() => new(address =>
    {
        string path = address.Host == new Uri(CodecServer.Url("/")).Host ? address.PathAndQuery : address.ToString();
        _requests.Enqueue(path);
        if (_isDown)
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(path switch
            {
                "/api/art" => $$"""
                    {"games":[
                      {"names":["Legends of Runeterra","LoR"],"cover":"{{_cover}}","hero":"/api/art/runeterra/hero-1.jpg","logo":"/api/art/runeterra/logo-1.png","icon":"/api/art/runeterra/icon-1.png"},
                      {"names":["Fortnite"],"logo":"/api/art/fortnite/logo-1.png"}]}
                    """,
                "/api/griddb/grids?id=7" => """{"data":[{"id":9,"url":"https://cdn.example/grid.png"}]}""",
                _ => path
            }, Encoding.UTF8)
        };
    });

    private sealed class StubHandler(Func<Uri, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(answer(request.RequestUri!));
    }
}
