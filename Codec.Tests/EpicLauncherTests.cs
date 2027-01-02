using System.Text.Json;
using System.Text.Json.Nodes;
using Codec.Models;
using Codec.Services.Importing;
using Codec.Services.Scanning;
using Codec.Services.Scanning.Scanners;
using Xunit;

namespace Codec.Tests;

/// <summary>The files of the new Epic Games Launcher, made up in a temp folder. Nothing reads the real launcher.</summary>
[Trait("Story", "US-050")]
public sealed class EpicLauncherTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"codec-epic-{Guid.NewGuid():N}");
    private readonly List<string> _log = ["""{"schemaVersion":1,"entryCount":1}"""];
    private readonly JsonObject _items = [];
    private readonly JsonArray _owned = [];

    private string Manifests => Path.Combine(_root, "Manifests");

    public EpicLauncherTests() => Directory.CreateDirectory(Path.Combine(_root, "cache", "prod", "account", "one"));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task OnlyWholeGamesOfTheCatalog_AreGames()
    {
        Installed("Otter", "Otter Ügame");
        Installed("Mod", "Mod kit", "engines", "games");
        Installed("Addon", "Level pack", "addons");
        Installed("Dlc", "Dlc", main: "item-Otter", categories: "games");
        Installed("UE_5", "Unreal Engine", space: "ue", categories: "games");
        Installed("Plugin", "Plugin", parent: "install-Otter", categories: "games");
        Line("Unknown", """ "complete":true,"version":"1" """);
        Owned("Away", "Away Game");
        Owned("Given", "Given back", owned: false);
        _owned.Add(new JsonObject { ["appId"] = "space:item-Otter:Otter", ["title"] = "Otter", ["owned"] = true });

        IReadOnlyList<EpicGame> games = await ReadAsync();

        Assert.Equal(["Away", "Otter"], games.Select(game => game.AppName).Order());
        EpicGame otter = games.Single(game => game.IsInstalled);
        Assert.Equal(("space", "item-Otter", Folder("Otter")), (otter.Namespace, otter.ItemId, otter.Folder));
        Assert.Equal(Path.Combine(Folder("Otter"), "game.exe"), otter.Executable);

        var scanner = EpicGamesScanner.OfBothLaunchers(Manifests, _root);
        Assert.Equal("Otter", Assert.Single(await scanner.ScanAsync(cancellationToken: TestContext.Current.CancellationToken)).EpicAppId);
        Assert.Contains(Folder("UE_5"), scanner.KnownLibraryPaths);
    }

    [Theory]
    [InlineData("""{"appId":{"namespace":"space","catalogItemId":"item-A","appName":"A"},"title":"A","owned":true}""")]
    [InlineData("""{"appId":"space:item-A:A","title":"A","owned":true}""")]
    [InlineData("""{"appId":"A","namespace":"space","itemId":"item-A","title":"A","owned":true}""")]
    [InlineData("""{"appId":"A","title":"A","owned":true}""")]
    public async Task AnOwnedGame_IsFoundHoweverItsEntryNamesIt(string entry)
    {
        Item("A", "A", ["games"]);
        _owned.Add(JsonNode.Parse(entry));

        EpicGame game = Assert.Single(await ReadAsync());

        Assert.Equal(("A", "space", "item-A", false), (game.AppName, game.Namespace, game.ItemId, game.IsInstalled));
    }

    [Theory]
    [Trait("Story", "US-012")]
    [InlineData(""" "complete":true,"version":"1" """, true)]
    [InlineData(""" "complete":false,"version":"1","pendingVersion":"2" """, true)]
    [InlineData(""" "complete":false,"pendingVersion":"1" """, false)]
    [InlineData(""" "complete":false,"version":"1" """, false)]
    public async Task TheLastLineOfAnInstallation_SaysWhetherItIsThere(string state, bool isInstalled)
    {
        Installed("Otter", "Otter");
        Line("Otter", isInstalled ? """ "complete":false,"pendingVersion":"1" """ : """ "complete":true,"version":"1" """);
        Line("Otter", state);

        Assert.Equal(isInstalled, Assert.Single(await ReadAsync()).IsInstalled);
        InstallStateUpdate update = Assert.Single(await CheckAsync(Game(isInstalled: !isInstalled)));
        Assert.Equal(isInstalled, update.IsInstalled);
        Assert.Empty(await CheckAsync(Game(isInstalled)));
    }

    [Fact]
    [Trait("Story", "US-012")]
    public async Task ADeletedInstallation_IsGone_ButNotWhileALineOrTheFileCannotBeRead()
    {
        Installed("Otter", "Otter");
        _log.Add("""{"installationId":"install-Otter","deleted":true,"writtenAt":"2027-01-01T10:00:00Z"}""");
        Assert.False(Assert.Single(await CheckAsync(Game(isInstalled: true))).IsInstalled);

        foreach (string unreadable in new[] { """{"installationId":"install-Ot""", """{"installationId":"install-New"}""" })
        {
            _log.Add(unreadable);
            Assert.Empty(await CheckAsync(Game(isInstalled: true)));
            _log.RemoveAt(_log.Count - 1);
        }

        Write();
        using (new FileStream(Path.Combine(_root, "installations.jsonl"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Empty(await Service().CheckAsync([Game(isInstalled: true)], TestContext.Current.CancellationToken));
        File.Delete(Path.Combine(_root, "installations.jsonl"));
        Assert.Empty(await Service().CheckAsync([Game(isInstalled: true)], TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task TheOldLauncher_StillCounts_AndTheNewOneWinsForAGameBothName()
    {
        Directory.CreateDirectory(Manifests);
        Manifest("Old", "Old Game");
        Manifest("Otter", "Otter by the old one");
        Installed("Otter", "Otter");
        Line("Otter", """ "complete":false,"pendingVersion":"1" """);

        IReadOnlyList<EpicGame> games = await ReadAsync();

        Assert.False(games.Single(game => game.AppName == "Otter").IsInstalled);
        EpicGame old = games.Single(game => game.AppName == "Old");
        Assert.Equal((true, null, null), (old.IsInstalled, old.Namespace, old.ItemId));
        Assert.Empty(await CheckAsync(Game(isInstalled: true, "Old")));
        Assert.False(Assert.Single(await CheckAsync(Game(isInstalled: true))).IsInstalled);
    }

    [Fact]
    public async Task OfTheOldLaunchersApps_OnlyGamesAreGames()
    {
        Directory.CreateDirectory(Manifests);
        Manifest("Old", "Old Game", categories: ["games", "applications"]);
        Manifest("Engine", "Unreal Engine", space: "ue");
        Manifest("Addon", "Level pack", categories: ["addons", "applications"]);
        Manifest("Plugin", "Plugin", categories: ["plugins"]);
        Manifest("Redist", "Some Redistributable");

        Assert.Equal("Old", Assert.Single(await ReadAsync()).AppName);

        var scanner = EpicGamesScanner.OfBothLaunchers(Manifests, _root);
        Assert.Equal("Old", Assert.Single(await scanner.ScanAsync(cancellationToken: TestContext.Current.CancellationToken)).EpicAppId);
        Assert.Contains(Folder("Engine"), scanner.KnownLibraryPaths);
    }

    [Fact]
    public void AGameOfTheFolderSearch_BecomesTheEpicGame_AndKeepsWhatThePlayerSet()
    {
        var found = new Game
        {
            Name = "otter-win64", ImportedFrom = "Heuristic Scan", FolderLocation = Path.Combine(Folder("Otter"), "bin"),
            Executable = Path.Combine(Folder("Otter"), "bin", "own.exe"), UseExecutableOverride = true, IsFavorite = true, IsHidden = true, SteamID = 7
        };
        Guid id = found.Id;
        DateTime added = found.DateAdded;

        Game? game = EpicLibrary.Take(Epic(), [found], adds: false, out IReadOnlyList<Game> twins);

        Assert.Same(found, game);
        Assert.Empty(twins);
        Assert.Equal((id, added, "Otter", "Epic Games", "Otter", "item-Otter"), (found.Id, found.DateAdded, found.Name, found.ImportedFrom, found.EpicAppId, found.EpicItemId));
        Assert.Equal((Folder("Otter"), Path.Combine(Folder("Otter"), "bin", "own.exe")), (found.FolderLocation, found.Executable));
        Assert.True(found is { IsFavorite: true, IsHidden: true });
    }

    [Fact]
    public void AnEntryWithTheSameId_StaysAndTakesOverWhatThePlayerSetOnTheOther()
    {
        Game known = Game(isInstalled: false);
        var found = new Game
        {
            ImportedFrom = "Heuristic Scan", FolderLocation = Folder("Otter"), IsFavorite = true,
            DateAdded = known.DateAdded.AddDays(-3), LastPlayedUtc = DateTime.UtcNow
        };

        Game? game = EpicLibrary.Take(Epic(), [found, known], adds: false, out IReadOnlyList<Game> twins);

        Assert.Same(known, game);
        Assert.Equal([found], twins);
        Assert.Equal((true, found.DateAdded, found.LastPlayedUtc), (known.IsFavorite, known.DateAdded, known.LastPlayedUtc));
    }

    [Fact]
    public void OfTwoEntriesInItsFolder_TheVisibleOneStays()
    {
        var hidden = new Game { ImportedFrom = "Heuristic Scan", FolderLocation = Folder("Otter"), IsHidden = true };
        var visible = new Game { ImportedFrom = "Heuristic Scan", FolderLocation = Folder("Otter") };

        Game? game = EpicLibrary.Take(Epic(), [hidden, visible], adds: false, out IReadOnlyList<Game> twins);

        Assert.Same(visible, game);
        Assert.Equal([hidden], twins);
        Assert.False(visible.IsHidden);
    }

    [Fact]
    public void AGameFromElsewhere_IsNeverChanged()
    {
        var manual = new Game { ImportedFrom = "Added manually", Executable = Path.Combine(Folder("Otter"), "game.exe") };
        var steam = new Game { ImportedFrom = "Steam", SteamID = 7, IgdbId = 8, FolderLocation = Path.Combine(_root, "Steam") };
        var beside = new Game { ImportedFrom = "Heuristic Scan", FolderLocation = Folder("Otter") + " 2" };

        Assert.Null(EpicLibrary.Take(Epic(), [manual], adds: true, out _));
        Game? added = EpicLibrary.Take(Epic(), [steam, beside], adds: true, out IReadOnlyList<Game> twins);

        Assert.NotNull(added);
        Assert.Empty(twins);
        Assert.Equal(("Added manually", "Steam", "Heuristic Scan"), (manual.ImportedFrom, steam.ImportedFrom, beside.ImportedFrom));
        Assert.Null(EpicLibrary.Take(Epic(), [steam, beside], adds: false, out _));
    }

    [Fact]
    public void AGameOnSteamAndOnEpic_IsNoDuplicateOfTheOther_AndAnOwnedOneKeepsNothingOut()
    {
        var steam = new Game { ImportedFrom = "Steam", SteamID = 7, IgdbId = 8 };
        Game epic = Game(isInstalled: true);
        Game owned = Game(isInstalled: false);
        (epic.SteamID, epic.IgdbId, owned.SteamID, owned.IgdbId) = (7, 8, 7, 8);
        var folder = new Game { ImportedFrom = "Heuristic Scan", SteamID = 7, Executable = Path.Combine(_root, "copy.exe") };

        Assert.False(LibraryImportCoordinator.IsAnyTheSameGame(epic, [steam]));
        Assert.False(LibraryImportCoordinator.IsAnyTheSameGame(steam, [epic]));
        Assert.False(LibraryImportCoordinator.IsAnyTheSameGame(folder, [owned]));
        Assert.True(LibraryImportCoordinator.IsAnyTheSameGame(folder, [epic]));
        Assert.True(LibraryImportCoordinator.IsAnyTheSameGame(epic, [owned]));
    }

    private EpicGame Epic() =>
        new("Otter", "Otter", "space", "item-Otter", Folder("Otter"), Path.Combine(Folder("Otter"), "game.exe"), IsInstalled: true);

    private Game Game(bool isInstalled, string app = "Otter") =>
        new() { Name = app, ImportedFrom = "Epic Games", EpicAppId = app, FolderLocation = Folder(app), IsInstalled = isInstalled };

    private string Folder(string app) => Path.Combine(_root, "games", app);

    private void Installed(string app, string title, params string[] categories) => Installed(app, title, null, "space", null, categories);

    private void Installed(string app, string title, string? main = null, string space = "space", string? parent = null, params string[] categories)
    {
        Item(app, title, categories.Length > 0 ? categories : ["games"], main);
        Line(app, $""" "complete":true,"version":"1"{(parent == null ? "" : $",\"parentInstallationId\":\"{parent}\"")} """, space);
    }

    private void Item(string app, string title, string[] categories, string? main = null) => _items[$"item-{app}"] = new JsonObject
    {
        ["item"] = new JsonObject
        {
            ["title"] = title,
            ["namespace"] = "space",
            ["mainGameItem"] = main == null ? null : new JsonObject { ["id"] = main },
            ["categories"] = new JsonArray([.. categories.Select(path => new JsonObject { ["path"] = path })]),
            ["releaseInfo"] = new JsonArray(new JsonObject { ["appId"] = app })
        }
    };

    private void Owned(string app, string title, bool owned = true)
    {
        Item(app, title, ["games"]);
        _owned.Add(new JsonObject { ["appId"] = $"space:item-{app}:{app}", ["title"] = title, ["owned"] = owned });
    }

    private void Line(string app, string state, string space = "space")
    {
        Directory.CreateDirectory(Folder(app));
        File.WriteAllText(Path.Combine(Folder(app), "game.exe"), "stub");
        _log.Add($$"""{"installationId":"install-{{app}}","artifactId":"{{app}}","namespace":"{{space}}","itemId":"item-{{app}}","dir":{{JsonSerializer.Serialize(Folder(app))}},"launchExecutable":"game.exe",{{state}}}""");
    }

    private void Manifest(string app, string title, string space = "space", string[]? categories = null)
    {
        Directory.CreateDirectory(Folder(app));
        File.WriteAllText(Path.Combine(Folder(app), "game.exe"), "stub");
        File.WriteAllText(Path.Combine(Manifests, $"{app}.item"), JsonSerializer.Serialize(new { DisplayName = title, AppName = app, InstallLocation = Folder(app), bIsApplication = true, CatalogNamespace = space, AppCategories = categories ?? [] }));
    }

    private void Write()
    {
        File.WriteAllText(Path.Combine(_root, "installations.jsonl"), string.Join("\r\n", _log));
        File.WriteAllText(Path.Combine(_root, "cache", "prod", "catalog-cache.json"), new JsonObject { ["items"] = _items.DeepClone() }.ToJsonString());
        File.WriteAllText(Path.Combine(_root, "cache", "prod", "account", "one", "library-cache.json"), new JsonObject { ["entries"] = _owned.DeepClone() }.ToJsonString());
    }

    private Task<IReadOnlyList<EpicGame>> ReadAsync()
    {
        Write();
        return EpicGamesScanner.ReadGamesAsync(Manifests, _root, TestContext.Current.CancellationToken);
    }

    private InstallStateService Service() =>
        new(new ScanResourceLimiter(new ScanConcurrencyOptions(2, 2, 2, 2, 1, 1, 8, 4)), Path.Combine(_root, "none.vdf"), Manifests, _root);

    private Task<IReadOnlyList<InstallStateUpdate>> CheckAsync(Game game)
    {
        Write();
        return Service().CheckAsync([game], TestContext.Current.CancellationToken);
    }
}
