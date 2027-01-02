using System.Collections.Concurrent;
using System.IO.Pipelines;
using System.Net;
using System.Text;
using System.Text.Json;
using Codec.Host;
using Codec.Models;
using Codec.Services;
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

    [Fact(Timeout = 30_000)]
    public async Task PicturesFromTheFolderOf080_ComeBackBeforeAllOtherWork()
    {
        const string old = @"C:\Codec\current\Assets\";
        var web = new OfficialArtService(new MetadataCache(httpHandler: Web()), new GameAssetService(httpHandler: Web()));
        var riot = new Game
        {
            Name = "LoR", IsFullyImported = true, IsInstalled = true, IsFavorite = true, FolderLocation = Path.Combine(_root, "gone"),
            LibraryCapsuleCache = old + @"Riot\lorCapsule.png", LibraryHeroCache = old + @"Riot\lorHero.jpg", LibraryLogoCache = old + @"Riot\lorLogo.png"
        };
        string here = Path.Combine(_root, "here.png");
        File.WriteAllText(here, "here");
        var epic = new Game { Name = "Fortnite", IsFullyImported = true, GridDbId = 7, LibraryCapsuleCache = here, LibraryHeroCache = here, LibraryIconCache = here, LibraryLogoCache = old + @"Epic\fortniteLogo.png" };
        var whole = new Game { Name = "Whole", IsFullyImported = true, GridDbId = 8, LibraryCapsuleCache = here, LibraryHeroCache = here, LibraryIconCache = here, LibraryLogoCache = here };
        string[] pictures = [(await web.FindCoverAsync(riot, Ct))!, (await web.FindHeroAsync(riot, Ct))!, (await web.FindLogoAsync(riot, Ct))!, (await web.FindIconAsync(riot, Ct))!.Path!];
        string fortnite = (await web.FindLogoAsync(epic, Ct))!;

        Pipe commands = new(), answers = new();
        Task work = new Session(new ServiceHost(), new Wire(answers.Writer.AsStream()), [riot, epic, whole], new AppSettings()).RunAsync(commands.Reader.AsStream());
        await commands.Writer.WriteAsync("{\"do\":\"maintain\"}\n"u8.ToArray(), Ct);
        using var heard = new StreamReader(answers.Reader.AsStream());
        var changed = new Dictionary<(Guid, string), string?>();
        while (!changed.ContainsKey((riot.Id, "IsInstalled")))
        {
            using JsonDocument message = JsonDocument.Parse((await heard.ReadLineAsync(Ct))!);
            Assert.Equal("game", message.RootElement.GetProperty("on").GetString());
            foreach (JsonProperty property in message.RootElement.GetProperty("set").EnumerateObject())
                changed[(message.RootElement.GetProperty("id").GetGuid(), property.Name)] = property.Value.ToString();
        }
        await commands.Writer.CompleteAsync();
        await work.WaitAsync(TimeSpan.FromSeconds(5), Ct);

        Assert.Equal(pictures, new[] { "LibCapsuleCache", "LibHeroCache", "LibLogoCache", "LibIconCache" }.Select(name => changed.GetValueOrDefault((riot.Id, name))));
        Assert.Equal(fortnite, changed.GetValueOrDefault((epic.Id, "LibLogoCache")));
        Assert.DoesNotContain(changed.Keys, key => key.Item1 == whole.Id || key.Item2 == "IsFavorite");
    }

    [Theory]
    [InlineData("catalog-cache.json")]
    [InlineData("catcache.bin")]
    public async Task AGameOfEpic_GetsEpicsPictures_InTheSizeThatIsShown(string catalog)
    {
        const string item = """
            {"id":"otter-item","releaseInfo":[{"appId":"Otter"}],"keyImages":[
              {"type":"DieselGameBox","url":"https://epic.example/wide.jpg"},{"type":"DieselGameBoxTall","url":"https://epic.example/tall.jpg"}]}
            """;
        string file = Path.Combine(_root, catalog);
        File.WriteAllText(file, catalog.EndsWith(".bin") ? Convert.ToBase64String(Encoding.UTF8.GetBytes($"[{item}]")) : "{\"items\":{\"otter-item\":{\"item\":" + item + "}}}");
        var epic = new EpicArtService(Assets(), () => [file]);
        var game = new Game { Name = "Otter", ImportedFrom = "Epic Games", EpicAppId = "Otter" };

        var cover = await epic.FindAsync(game, "cover", Ct);
        var hero = await epic.FindAsync(game, "hero", Ct);

        Assert.Equal("https://epic.example/tall.jpg?resize=1&h=900", File.ReadAllText(cover!.Path!));
        Assert.Equal("https://epic.example/wide.jpg?resize=1&w=1920", File.ReadAllText(hero!.Path!));
        Assert.Null(await epic.FindAsync(game, "logo", Ct));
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
