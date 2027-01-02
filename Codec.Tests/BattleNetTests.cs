using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Codec.Helpers;
using Codec.Models;
using Codec.Services.Importing;
using Codec.Services.Scanning;
using Codec.Services.Scanning.Scanners;
using Xunit;

namespace Codec.Tests;

/// <summary>The files of Battle.net, made up in a temp folder. Nothing reads the real one.</summary>
[Trait("Story", "US-050")]
public sealed class BattleNetTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"codec-battlenet-{Guid.NewGuid():N}");
    private readonly List<byte[]> _products = [];

    private string List => Path.Combine(_root, "product.db");
    private string Catalog => Path.Combine(_root, "Cache");

    public BattleNetTests()
    {
        Directory.CreateDirectory(Catalog);
        Product("agent", Folder("Agent"));
        Product("battle.net", Folder("App"));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task OnlyProductsOfTheCatalog_AreGames_UnderTheirEnglishNameAndStartName()
    {
        Product("otter", Folder("Otter"));
        Product("otter_beta", Folder("Otter Beta"));
        Product("coming", Folder("Coming"), isInstalled: false);
        Product("unknown", Folder("Unknown"));
        Index(Fragment("Ott", "otter_name", new() { ["otter"] = (null, null), ["otter_beta"] = ("OttB", "beta_name"), ["coming"] = ("Com", null), ["battle.net"] = ("App", null) },
            new() { ["otter_name"] = "Otter Ü", ["beta_name"] = "Otter: Beta" }));

        IReadOnlyList<BattleNetGame> games = await ReadAsync();

        Assert.Equal(
            [("coming", "Otter Ü", "Com", false), ("otter", "Otter Ü", "Ott", true), ("otter_beta", "Otter: Beta", "OttB", true)],
            games.Select(game => (game.Uid, game.Name, game.StartName, game.IsInstalled)).Order());
    }

    [Theory]
    [InlineData("Otter Game", "Otter Game", null)]
    [InlineData("Otter Game Classic", "Otter Game", null)]
    [InlineData("OtG: Forever", "Otter Game", "Otter Game: Forever")]
    [InlineData("OtGame", "Otter Game", "Otter Game: OtGame")]
    [InlineData("Night Classic", "Otter Game", "Otter Game: Night Classic")]
    [InlineData("PTR", "Otter Game", "Otter Game")]
    [InlineData("Game", "Otter Game", "Otter Game")]
    [InlineData("Otter", null, null)]
    public void AnEdition_IsLookedUpUnderItsFullName(string title, string? game, string? expected) =>
        Assert.Equal(expected, BattleNetFiles.FullName(title, game, "OtG"));

    [Fact]
    public async Task AnEdition_HasItsOwnLogo_AndTheRestFromTheProductItStartsUnder()
    {
        static JsonObject Picture(string hash, string name) => new() { ["hash"] = hash, ["name"] = name };
        var fragment = JsonNode.Parse(
            """
            {"fragment_id":"art","products":[
              {"id":"Mdw","base":{"key_art":"m#cover","logo":"m#logo","types":{
                "retail":{"uid":"marten"},
                "classic":{"uid":"marten_classic","override_product_id":"MdwC","logo":"m#classic_logo"}}}},
              {"id":"MdwC","base":{"key_art":"m#classic_cover","logo":"m#logo"}}]}
            """)!.AsObject();
        fragment["files"] = new JsonObject
        {
            ["default"] = new JsonObject
            {
                ["m#cover"] = Picture("aa00000000000000", "cover.jpg"),
                ["m#logo"] = Picture("bb00000000000000", "logo.png"),
                ["m#classic_cover"] = Picture("cc00000000000000", "classic.jpg"),
                ["m#classic_logo"] = Picture("dd00000000000000", "classic.png"),
            }
        };
        Index(Entry("art", Store(fragment)));

        var art = await BattleNetFiles.ReadArtAsync(Catalog, TestContext.Current.CancellationToken);

        Assert.Equal(("aa00000000000000", "bb00000000000000"), (Name(art["marten"].Cover), Name(art["marten"].Logo)));
        Assert.Equal(("cc00000000000000", "dd00000000000000"), (Name(art["marten_classic"].Cover), Name(art["marten_classic"].Logo)));
        static string? Name(BattleNetPicture? picture) => picture == null ? null : Path.GetFileName(picture.Path);
    }

    [Fact]
    public async Task AnEditionAloneInItsFolder_CountsWithAllOfIt()
    {
        Directory.CreateDirectory(Path.Combine(Folder("Otter"), "_retail_"));
        Product("otter", Folder("Otter"), edition: "_retail_");
        Index(Fragment("Ott", "n", new() { ["otter"] = (null, null) }, new() { ["n"] = "Otter" }));

        Assert.Equal(Folder("Otter"), Assert.Single(await ReadAsync()).Folder);
    }

    [Fact]
    public async Task EditionsOfAGame_AreNamedAsTheCatalogNamesThem()
    {
        string[] uids = ["meadow", "meadow_forever", "meadow_ptr", "meadow_beta"];
        foreach (string uid in uids)
            Product(uid, Folder("Meadow"));
        string hash = Store((JsonObject)JsonNode.Parse("""
            {
              "fragment_id": "meadow",
              "products": [{ "id": "Mea", "base": { "uid": "meadow", "name": "meadow#NAME", "override_product_id": "Mea", "types": {
                "retail": { "badges": [] },
                "forever": { "uid": "meadow_forever", "name": "meadow#FOREVER", "override_product_id": "MeaF" },
                "ptr": { "uid": "meadow_ptr", "name": "meadow#PTR" },
                "beta": { "uid": "meadow_beta", "selector_display_name": "meadow#BETA" } } } }],
              "strings": { "default": { "meadow#NAME": "Meadow", "meadow#FOREVER": "Meadow: Forever", "meadow#PTR": "PTR", "meadow#BETA": "Night Beta" }, "deDE": { "meadow#NAME": "Wiese" } }
            }
            """)!);
        Index(Entry("meadow", hash));

        Assert.Equal(
            [("meadow", "Meadow", "Mea"), ("meadow_beta", "Night Beta", "Mea"), ("meadow_forever", "Meadow: Forever", "MeaF"), ("meadow_ptr", "Meadow PTR", "Mea")],
            (await ReadAsync()).Select(game => (game.Uid, game.Name, game.StartName)).Order());
    }

    [Fact]
    public async Task TheNewestReadableIndexCounts_AndAMissingFragmentIsPassedOver()
    {
        Product("otter", Folder("Otter"));
        Product("heron", Folder("Heron"));
        Dictionary<string, (string?, string?)> otter = new() { ["otter"] = (null, null) };
        Index(DateTime.UtcNow.AddDays(-2), Fragment("Old", "n", otter, new() { ["n"] = "Old name" }));
        Index(DateTime.UtcNow.AddDays(-1),
            Entry("gone", "00112233445566778899aabbccddeeff"),
            Entry("variant", Store(Products("Var", "n", new() { ["heron"] = (null, null) }, new() { ["n"] = "Variant" })), requires: "something"),
            Fragment("New", "n", otter, new() { ["n"] = "New name" }));
        string broken = Path.Combine(Catalog, "ff", "ff", "ffff");
        Directory.CreateDirectory(Path.GetDirectoryName(broken)!);
        File.WriteAllText(broken, """{"fragment_id":"default","fragments":[""");
        File.WriteAllBytes(broken + "picture", [0x89, 0x50]);

        BattleNetGame game = Assert.Single(await ReadAsync());

        Assert.Equal(("otter", "New name", "New"), (game.Uid, game.Name, game.StartName));
    }

    [Fact]
    public async Task WithoutACatalog_OnlyGamesOfTheLibraryAreKnown()
    {
        Product("otter", Folder("Otter"));
        Product("heron", Folder("Heron"));
        Directory.Delete(Catalog);
        Write();

        IReadOnlyList<BattleNetGame> games = await BattleNetScanner.ReadGamesAsync(
            List, Catalog, uid => uid == "heron" ? ("Heron", "Her") : null, TestContext.Current.CancellationToken);

        Assert.Equal(("heron", "Heron", "Her"), Assert.Single(games.Select(game => (game.Uid, game.Name, game.StartName))));
    }

    [Fact]
    public async Task EditionsInOneFolder_AreGamesOfTheirOwn()
    {
        string shared = Folder("Meadow");
        Directory.CreateDirectory(Path.Combine(shared, "_retail_"));
        Directory.CreateDirectory(Path.Combine(shared, "_classic_"));
        Product("meadow", shared, edition: "_retail_");
        Product("meadow_classic", shared, edition: "_classic_");
        Product("meadow_era", shared, edition: "_era_");
        Index(Fragment("M", "n", new() { ["meadow"] = (null, null), ["meadow_classic"] = ("MC", null), ["meadow_era"] = ("MC", null) }, new() { ["n"] = "Meadow" }));

        IReadOnlyList<BattleNetGame> all = await ReadAsync();

        Assert.Equal(
            [("meadow", Path.Combine(shared, "_retail_"), false), ("meadow_classic", Path.Combine(shared, "_classic_"), true), ("meadow_era", shared, true)],
            all.Select(game => (game.Uid, game.Folder, game.SharesStart)).Order());

        Game Found(params string[] place) => new() { Name = "x", ImportedFrom = "Heuristic Scan", FolderLocation = shared, Executable = Path.Combine([shared, .. place]) };
        var (classic, beside) = (Found("_classic_", "game.exe"), Found("Launcher.exe"));
        List<Game> games = [classic];
        Assert.Null(BattleNetLibrary.Take(all.Single(game => game.Uid == "meadow"), all, games, adds: false, out _));
        Assert.Same(classic, BattleNetLibrary.Take(all.Single(game => game.Uid == "meadow_classic"), all, games, adds: false, out _));
        Assert.Equal(("meadow_classic", "MC", true), (classic.BattleNetUid, classic.BattleNetStartName, classic.BattleNetSharesStart));
        Assert.Single(all, game => BattleNetLibrary.Take(game, all, [beside], adds: false, out _) != null);
    }

    [Theory]
    [Trait("Story", "US-012")]
    [InlineData(true, null, true)]
    [InlineData(true, 0, true)]
    [InlineData(true, 3, true)]
    [InlineData(false, 0, false)]
    [InlineData(false, null, false)]
    public async Task WhatTheListSays_IsTheState(bool listed, int? operation, bool isInstalled)
    {
        Directory.CreateDirectory(Folder("Otter"));
        File.WriteAllText(Path.Combine(Folder("Otter"), "game.exe"), "stub");
        Product("otter", Folder("Otter"), listed, operation: operation);

        InstallStateUpdate update = Assert.Single(await CheckAsync(Game(isInstalled: !isInstalled)));

        Assert.Equal((isInstalled, isInstalled ? 4L : null), (update.IsInstalled, update.FolderSize));
        Assert.Empty(await CheckAsync(Game(isInstalled)));
    }

    [Fact]
    [Trait("Story", "US-012")]
    public async Task AGameThatIsNotListedAnyMore_IsGone_ButNotWhileTheListCannotBeRead()
    {
        Assert.False(Assert.Single(await CheckAsync(Game(isInstalled: true))).IsInstalled);

        byte[] whole = File.ReadAllBytes(List);
        foreach (byte[] broken in new[] { [], whole[..^3], Encoding.UTF8.GetBytes("{}") })
        {
            File.WriteAllBytes(List, broken);
            Assert.Empty(await Service().CheckAsync([Game(isInstalled: true)], TestContext.Current.CancellationToken));
            await Assert.ThrowsAsync<InvalidDataException>(() => BattleNetScanner.ReadGamesAsync(List, Catalog, _ => null, TestContext.Current.CancellationToken));
        }
        File.WriteAllBytes(List, whole);
        using (new FileStream(List, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Empty(await Service().CheckAsync([Game(isInstalled: true)], TestContext.Current.CancellationToken));
        File.Delete(List);
        Assert.Empty(await Service().CheckAsync([Game(isInstalled: true)], TestContext.Current.CancellationToken));
    }

    [Fact]
    public void AGameOfTheFolderSearch_BecomesTheBattleNetGame_AndKeepsWhatThePlayerSet()
    {
        string own = Path.Combine(Folder("Otter"), "bin", "own.exe");
        var found = new Game
        {
            Name = "otter-win64", ImportedFrom = "Heuristic Scan", FolderLocation = Path.Combine(Folder("Otter"), "bin"),
            Executable = own, UseExecutableOverride = true, IsFavorite = true, IsHidden = true, SteamID = 7
        };
        (Guid id, DateTime added) = (found.Id, found.DateAdded);

        Assert.Same(found, Take([found], adds: false));

        Assert.Equal((id, added, "Otter", "Battle.net", "otter", "Ott"), (found.Id, found.DateAdded, found.Name, found.ImportedFrom, found.BattleNetUid, found.BattleNetStartName));
        Assert.Equal((Folder("Otter"), own), (found.FolderLocation, found.Executable));
        Assert.True(found is { IsFavorite: true, IsHidden: true, IsBattleNetLaunchTarget: true });
    }

    [Fact]
    public void AGameFromElsewhere_IsNeverChanged_AndKeepsNoBattleNetGameOut()
    {
        var manual = new Game { ImportedFrom = "Added manually", Executable = Path.Combine(Folder("Otter"), "game.exe") };
        var steam = new Game { ImportedFrom = "Steam", SteamID = 7, IgdbId = 8, FolderLocation = Folder("Steam") };

        Assert.Null(Take([manual], adds: true));
        Assert.NotNull(Take([steam], adds: true));
        Assert.Null(Take([steam], adds: false));
        Assert.Equal(("Added manually", "Steam"), (manual.ImportedFrom, steam.ImportedFrom));

        Game game = Game(isInstalled: false);
        (game.SteamID, game.IgdbId) = (null, 8);
        var copy = new Game { ImportedFrom = "Heuristic Scan", IgdbId = 8, Executable = Path.Combine(_root, "copy.exe") };
        Assert.False(LibraryImportCoordinator.IsAnyTheSameGame(copy, [game]));
        Assert.False(game.IsMovedInstallOf(copy));
        game.IsInstalled = true;
        game.SteamID = 7;
        Assert.False(LibraryImportCoordinator.IsAnyTheSameGame(steam, [game]));
    }

    [Fact]
    public void ItsIds_StayWithTheGame_AndItNeedsNoProgramOfItsOwn()
    {
        Game game = Game(isInstalled: true);
        game.BattleNetStartName = "Ott";
        var merged = new Game();
        merged.MergeFetchedMetadataFrom(game.CreateHydrationSnapshot());

        Assert.Equal(("otter", "Ott"), (merged.BattleNetUid, merged.BattleNetStartName));
        Assert.True(GameImportPipeline.AllowsMissingExecutable(new GameImportRequest("", "", "Otter", PlatformSourceNames.BattleNet), hasLaunchScript: false));
    }

    private Game? Take(IReadOnlyCollection<Game> games, bool adds)
    {
        var otter = new BattleNetGame("otter", "Otter", "Ott", false, Folder("Otter"), Folder("Otter"), IsInstalled: true);
        return BattleNetLibrary.Take(otter, [otter], games, adds, out _);
    }

    private Game Game(bool isInstalled) =>
        new() { Name = "Otter", ImportedFrom = "Battle.net", BattleNetUid = "otter", FolderLocation = Folder("Otter"), IsInstalled = isInstalled };

    private string Folder(string name) => Path.Combine(_root, "games", name);

    private static byte[] Number(ulong value) => value < 128 ? [(byte)value] : [(byte)(value | 128), .. Number(value >> 7)];

    private static byte[] Count(int place, int value) => [.. Number((ulong)place << 3), .. Number((ulong)value)];

    private static byte[] Bytes(int place, params byte[] content) => [.. Number((ulong)place << 3 | 2), .. Number((ulong)content.Length), .. content];

    private static byte[] Text(int place, string text) => Bytes(place, Encoding.UTF8.GetBytes(text));

    private void Product(string uid, string folder, bool isInstalled = true, string? edition = null, int? operation = null)
    {
        int installed = isInstalled ? 1 : 0;
        _products.Add(Bytes(1,
        [
            .. Text(1, uid), .. Text(2, "code"),
            .. Bytes(3, [.. Text(1, folder.Replace('\\', '/')), .. Text(2, "eu"), .. edition == null ? [] : Text(13, edition)]),
            .. Bytes(4, [.. Bytes(1, [.. Count(1, installed), .. Count(2, installed)]), .. Bytes(4, [2 << 3 | 1, .. BitConverter.GetBytes(0.5)])]),
            .. operation is { } number ? Bytes(5, Count(1, number)) : []
        ]));
    }

    private static JsonObject Products(string id, string name, Dictionary<string, (string? Start, string? Name)> types, Dictionary<string, string> strings) => new()
    {
        ["fragment_id"] = "games",
        ["products"] = new JsonArray(new JsonObject
        {
            ["id"] = id,
            ["base"] = new JsonObject
            {
                ["name"] = name,
                ["types"] = new JsonObject(types.Select((type, i) => KeyValuePair.Create<string, JsonNode?>($"type{i}", new JsonObject
                {
                    ["uid"] = type.Key, ["override_product_id"] = type.Value.Start, ["name"] = type.Value.Name
                })))
            }
        }),
        ["strings"] = new JsonObject { ["default"] = JsonSerializer.SerializeToNode(strings), ["deDE"] = new JsonObject { [name] = "Anders" } }
    };

    private string Store(JsonObject content, DateTime? written = null)
    {
        string hash = Guid.NewGuid().ToString("N");
        string file = Path.Combine(Catalog, hash[..2], hash[2..4], hash);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content.ToJsonString());
        File.SetLastWriteTimeUtc(file, written ?? DateTime.UtcNow.AddDays(-3));
        return hash;
    }

    private static JsonObject Entry(string name, string hash, string? requires = null)
    {
        var entry = new JsonObject { ["name"] = name, ["hash"] = hash };
        if (requires != null)
            entry["requires"] = requires;
        return entry;
    }

    private JsonObject Fragment(string id, string name, Dictionary<string, (string?, string?)> types, Dictionary<string, string> strings) =>
        Entry("games", Store(Products(id, name, types, strings)));

    private void Index(params JsonObject[] fragments) => Index(DateTime.UtcNow, fragments);

    private void Index(DateTime written, params JsonObject[] fragments) =>
        Store(new JsonObject { ["fragment_id"] = "default", ["fragments"] = new JsonArray([.. fragments]) }, written);

    private void Write() => File.WriteAllBytes(List, [.. _products.SelectMany(product => product), .. Bytes(8, Text(1, "bdko"))]);

    private Task<IReadOnlyList<BattleNetGame>> ReadAsync()
    {
        Write();
        return BattleNetScanner.ReadGamesAsync(List, Catalog, _ => null, TestContext.Current.CancellationToken);
    }

    private InstallStateService Service() =>
        new(new ScanResourceLimiter(new ScanConcurrencyOptions(2, 2, 2, 2, 1, 1, 8, 4)), Path.Combine(_root, "none.vdf"), Path.Combine(_root, "none"), battleNetList: List);

    private Task<IReadOnlyList<InstallStateUpdate>> CheckAsync(Game game)
    {
        Write();
        return Service().CheckAsync([game], TestContext.Current.CancellationToken);
    }
}
