using Codec.Models;
using Codec.Services.Fetching;
using Codec.Services.Importing;
using Codec.Services.Resolving;
using Codec.Services.Scanning;
using Codec.Services.Scanning.Scanners;
using Codec.Services.Storage;
using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Xunit;

namespace Codec.Tests
{
    /// <summary>A game stands on the shelf as soon as it is found and has a cover; nothing slower holds it up.</summary>
    [Trait("Story", "US-050")]
    public sealed class FirstScanTests : IDisposable
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

        private readonly string _root = Path.Combine(Path.GetTempPath(), $"codec-first-scan-{Guid.NewGuid():N}");
        private readonly ConcurrentQueue<string> _requests = new();
        private bool _isOffline;

        public FirstScanTests() => Directory.CreateDirectory(_root);

        public void Dispose()
        {
            try { Directory.Delete(_root, recursive: true); } catch { }
        }

        [Fact]
        public async Task AGameOfOneLauncher_DoesNotWaitForAnotherLauncher_NorForTheFolders()
        {
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            string folder = CreateGame(Path.Combine("Games", "Haste"), "Haste.exe", "UnityPlayer.dll");
            var scanner = CreateScanner(
                [
                    new FakeLauncher("Slow", () => release.Task.ContinueWith(_ => Array.Empty<GameCandidate>())),
                    new FakeLauncher("Fast", SteamGame(10, "Portal"))
                ]);

            await using var games = scanner.ScanIncrementallyAsync(TestContext.Current.CancellationToken).GetAsyncEnumerator(TestContext.Current.CancellationToken);
            Assert.True(await games.MoveNextAsync().AsTask().WaitAsync(Timeout, TestContext.Current.CancellationToken));
            Assert.Equal("Portal", games.Current.GameName);

            release.SetResult();
            Assert.True(await games.MoveNextAsync().AsTask().WaitAsync(Timeout, TestContext.Current.CancellationToken));
            Assert.Equal(folder, games.Current.FolderLocation);
            Assert.False(await games.MoveNextAsync().AsTask().WaitAsync(Timeout, TestContext.Current.CancellationToken));
        }

        [Fact]
        public async Task WhatALauncherAnswersFor_IsNotFoundASecondTimeInItsFolder()
        {
            string folder = CreateGame(Path.Combine("Games", "Frostpunk"), "Frostpunk.exe", "UnityPlayer.dll");
            var scanner = CreateScanner([new FakeLauncher("Epic Games", new GameCandidate("Frostpunk", folder, "Epic Games", EpicAppId: "frost"))]);

            var games = await ScanAsync(scanner);

            Assert.Equal("frost", Assert.Single(games).EpicAppId);
        }

        [Fact]
        public async Task AFolderCountsOnce_ButSteamGamesMayShareOne()
        {
            string shared = CreateGame("Half-Life", "hl.exe");
            string twice = CreateGame("Frostpunk", "Frostpunk.exe");
            var scanner = CreateScanner(
                [
                    new FakeLauncher("Steam", SteamGame(70, "Half-Life", shared), SteamGame(50, "Opposing Force", shared)),
                    new FakeLauncher(
                        "Epic Games",
                        new GameCandidate("Frostpunk", twice, "Epic Games", EpicAppId: "frost"),
                        new GameCandidate("Frostpunk", twice, "Epic Games", EpicAppId: "frost"))
                ],
                folders: "Nothing");

            var games = await ScanAsync(scanner);

            Assert.Equal(["Frostpunk", "Half-Life", "Opposing Force"], games.Select(game => game.GameName).Order());
        }

        [Fact]
        public async Task ALauncherThatFails_IsReported_AndCostsTheOthersNothing()
        {
            var failed = new ConcurrentQueue<string>();
            var scanner = CreateScanner(
                [
                    new FakeLauncher("Epic Games", () => Task.FromException<GameCandidate[]>(new IOException("unreadable"))),
                    new FakeLauncher("Steam", SteamGame(10, "Portal"))
                ],
                folders: "Nothing");

            var games = await ScanAsync(scanner, failed.Enqueue);

            Assert.Equal("Portal", Assert.Single(games).GameName);
            Assert.Equal(["Epic Games"], failed);
        }

        [Fact]
        public async Task AKnownGame_IsFoundAgain_WithoutASingleRequest()
        {
            CreateGame(Path.Combine("Games", "Haste"), "Haste.exe", "UnityPlayer.dll");
            Assert.Equal("Haste", Assert.Single(await ScanAsync(CreateScanner([]))).GameName);
            Assert.NotEmpty(_requests);
            _requests.Clear();

            Assert.Equal("Haste", Assert.Single(await ScanAsync(CreateScanner([]))).GameName);
            Assert.Empty(_requests);
        }

        [Fact]
        public async Task AFolderNoDatabaseKnows_IsLookedUpOnce_UntilItChanges()
        {
            string folder = CreateGame("Thing", "Thing.exe");
            GameScanner Scanner() => CreateScanner([new FakeLauncher("Folders", new GameCandidate("Thing", folder, HeuristicScanner.SourceName))], folders: "Nothing");
            Assert.Empty(await ScanAsync(Scanner()));
            Assert.NotEmpty(_requests);
            _requests.Clear();

            Assert.Empty(await ScanAsync(Scanner()));
            Assert.Empty(_requests);

            Directory.SetLastWriteTimeUtc(folder, DateTime.UtcNow.AddMinutes(1));
            Assert.Empty(await ScanAsync(Scanner()));
            Assert.NotEmpty(_requests);
        }

        [Fact]
        public async Task ALookupThatFailed_IsRepeatedByTheNextScan()
        {
            string folder = CreateGame("Broken", "Broken.exe");
            GameScanner Scanner() => CreateScanner([new FakeLauncher("Folders", new GameCandidate("Broken", folder, HeuristicScanner.SourceName))], folders: "Nothing");
            _isOffline = true;
            Assert.Empty(await ScanAsync(Scanner()));
            _requests.Clear();

            Assert.Empty(await ScanAsync(Scanner()));
            Assert.NotEmpty(_requests);
        }

        [Fact]
        public async Task ARiotGame_StandsOnTheShelf_WithTheCoverOfCodecsServer()
        {
            var pipeline = CreatePipeline();

            var result = await pipeline.IdentifyAsync(
                new GameImportRequest(string.Empty, @"E:\Riot Games\VALORANT", "VALORANT", "Riot Games"), [], TestContext.Current.CancellationToken);

            Assert.Equal(GameImportResultStatus.Added, result.Status);
            Assert.True(result.DetailsFollow);
            Assert.False(result.Game!.IsFullyImported);
            Assert.Equal("image", File.ReadAllText(result.Game.LibraryCapsuleCache!));
            Assert.Equal([CodecServer.Url("/api/art"), CodecServer.Url("/api/art/valorant/cover-1.jpg")], _requests);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task AGameLoadedWithoutCodecsServer_CountsButLacksDetails(bool isServerSilent)
        {
            long before = Environment.TickCount64;
            var pipeline = CreatePipeline(wasServerSilentSince: moment => isServerSilent && moment >= before);
            var found = await pipeline.IdentifyAsync(
                new GameImportRequest(string.Empty, Path.Combine(_root, "VALORANT"), "VALORANT", "Riot Games"), [], TestContext.Current.CancellationToken);

            var result = await pipeline.CompleteAsync(found.Game!, TestContext.Current.CancellationToken);

            Assert.Equal(GameImportResultStatus.Added, result.Status);
            Assert.True(result.Game!.IsFullyImported);
            Assert.Equal(isServerSilent, result.Game.LacksDetails);
        }

        [Fact]
        public async Task AGameNobodyCouldName_IsIdentifiedOnceTheServerIsBack()
        {
            string folder = CreateGame("Haste", "Haste.exe");
            var pipeline = CreatePipeline(wasServerSilentSince: _ => _isOffline);
            _isOffline = true;
            var found = await pipeline.IdentifyAsync(
                new GameImportRequest(Path.Combine(folder, "Haste.exe"), folder, "Haste", "Epic Games", EpicAppId: "haste"), [], TestContext.Current.CancellationToken);
            Assert.Null(found.Game!.IgdbId);
            await pipeline.CompleteAsync(found.Game, TestContext.Current.CancellationToken);
            Assert.True(found.Game.LacksDetails);

            _isOffline = false;
            await pipeline.CompleteAsync(found.Game, TestContext.Current.CancellationToken);

            Assert.Equal(1, found.Game.IgdbId);
            Assert.False(found.Game.LacksDetails);
        }

        [Fact]
        public async Task WhatTheScanCouldNotAsk_IsAskedAgainWithTheDetails()
        {
            string folder = CreateGame("Haste", "Haste.exe");
            GameScanner scanner = CreateScanner([new FakeLauncher("Epic Games", new GameCandidate("Haste", folder, "Epic Games", EpicAppId: "haste"))], folders: "Nothing");
            _isOffline = true;
            ValidatedScanCandidate found = Assert.Single(await ScanAsync(scanner));
            Assert.True(found.IsLookupOpen);

            _isOffline = false;
            var request = new GameImportRequest(
                found.ExecutablePath, found.FolderLocation, found.GameName, found.ImportSource, RawgId: 45821,
                EpicAppId: found.EpicAppId, IsLookupOpen: found.IsLookupOpen);
            var pipeline = CreatePipeline();
            Game game = (await pipeline.IdentifyAsync(request, [], TestContext.Current.CancellationToken)).Game!;
            Assert.True(game.LacksDetails);
            await pipeline.CompleteAsync(game, TestContext.Current.CancellationToken);

            Assert.Equal((1, false), (game.IgdbId, game.LacksDetails));
        }

        [Fact]
        public async Task AGameOnlyRawgKnewWhileIgdbWasBusy_IsLookedUpAtIgdbAgain()
        {
            string folder = CreateGame("Haste", "Haste.exe");
            var pipeline = CreatePipeline(wasServerSilentSince: _ => _isOffline);
            var game = new Game
            {
                Name = "Haste", ImportedFrom = "Epic Games", Executable = Path.Combine(folder, "Haste.exe"),
                FolderLocation = folder, RawgID = 45821, LacksDetails = true
            };

            _isOffline = true;
            await pipeline.CompleteAsync(game, TestContext.Current.CancellationToken);
            Assert.Equal((null, 45821), (game.IgdbId, game.RawgID));

            _isOffline = false;
            await pipeline.CompleteAsync(game, TestContext.Current.CancellationToken);
            Assert.Equal(1, game.IgdbId);
        }

        [Theory]
        [InlineData("library_600x900.jpg")]
        [InlineData(@"0123abc\library_capsule.jpg")]
        public async Task ASteamGame_GetsTheCoverTheSteamClientAlreadyHas(string cover)
        {
            string steam = Path.Combine(_root, "Steam");
            string source = Path.Combine(steam, "appcache", "librarycache", "10", cover);
            Directory.CreateDirectory(Path.GetDirectoryName(source)!);
            File.WriteAllText(source, "cover of Steam");
            var pipeline = CreatePipeline(steam);

            var result = await pipeline.IdentifyAsync(
                new GameImportRequest(string.Empty, @"E:\Steam\Portal", "Portal", "Steam", SteamAppId: 10), [], TestContext.Current.CancellationToken);

            Assert.True(result.DetailsFollow);
            Assert.Equal("cover of Steam", File.ReadAllText(result.Game!.LibraryCapsuleCache!));
            Assert.StartsWith(Path.Combine(_root, "Assets"), result.Game.LibraryCapsuleCache);
            Assert.Empty(_requests);
        }

        [Fact]
        public async Task ASteamGame_GetsTheCoverTheStoreNames_WhenTheClientHasNone()
        {
            var pipeline = CreatePipeline(Path.Combine(_root, "Steam"));

            var result = await pipeline.IdentifyAsync(
                new GameImportRequest(string.Empty, @"E:\Steam\Portal", "Portal", "Steam", SteamAppId: 10), [], TestContext.Current.CancellationToken);

            Assert.Equal("image", File.ReadAllText(result.Game!.LibraryCapsuleCache!));
            Assert.Contains(_requests, url => url.EndsWith("/steam/apps/10/abc/library_capsule_2x.jpg", StringComparison.Ordinal));
        }

        [Fact]
        public async Task AGameWithoutACoverOfItsOwn_ShowsItsWidePicture_OnTheFirstDayAndAWeekLater()
        {
            string steam = Path.Combine(_root, "Steam");
            string standIn = Path.Combine(steam, "appcache", "librarycache", "20", "library_600x900.jpg");
            Directory.CreateDirectory(Path.GetDirectoryName(standIn)!);
            File.WriteAllBytes(standIn, [0x89, 0x50, 0x4E, 0x47]);
            var http = new StubHandler(Answer);
            var assets = new GameAssetService(httpHandler: http, assetsRootDirectory: Path.Combine(_root, "Assets"));
            var artwork = new DisplayedAssetService(
                assets, new GridDbService(assets, httpHandler: http), new RawgDetailsService(new MetadataCache(null, Path.Combine(_root, "Cache"), http)),
                new SteamStoreService(http: new HttpClient(http)), () => steam);
            var game = new Game { Name = "Cry of Fear", SteamID = 20 };

            Assert.True(await artwork.EnsureCoverAsync(game, TestContext.Current.CancellationToken));
            var refreshed = await artwork.EnsureDisplayedAssetsAsync(game, force: true, TestContext.Current.CancellationToken);

            Assert.Equal("image", File.ReadAllText(game.LibraryCapsuleCache!));
            Assert.Equal(game.LibraryCapsuleCache, refreshed.CapsuleCachePath);
            Assert.Equal(2, _requests.Count(url => url.EndsWith("/steam/apps/20/capsule_616x353.jpg", StringComparison.Ordinal)));
            Assert.DoesNotContain(_requests, url => url.Contains("600x900", StringComparison.Ordinal) || url.Contains("portrait", StringComparison.Ordinal));
        }

        private GameScanner CreateScanner(IReadOnlyList<PlatformScanner> launchers, string folders = "Games")
        {
            var http = new StubHandler(Answer);
            return new GameScanner(
                new GameNameService(new GameDetailsService(new MetadataCache(null, Path.Combine(_root, "Cache"), http)), httpHandler: http, store: new SteamStoreService(http: new HttpClient(http))),
                new IgdbService(new HttpClient(http)),
                launchers,
                new HeuristicScanner(() => [Path.Combine(_root, folders)]));
        }

        private static async Task<List<ValidatedScanCandidate>> ScanAsync(GameScanner scanner, Action<string>? sourceFailed = null)
        {
            var games = new List<ValidatedScanCandidate>();
            await foreach (var game in scanner.ScanIncrementallyAsync(TestContext.Current.CancellationToken, sourceFailed: sourceFailed))
                games.Add(game);
            return games;
        }

        private GameImportPipeline CreatePipeline(string? steamRoot = null, Func<long, bool>? wasServerSilentSince = null)
        {
            var http = new StubHandler(Answer);
            var cache = new MetadataCache(null, Path.Combine(_root, "Cache"), http);
            var details = new GameDetailsService(cache);
            var store = new SteamStoreService(http: new HttpClient(http));
            var assets = new GameAssetService(httpHandler: http, assetsRootDirectory: Path.Combine(_root, "Assets"));
            var rawg = new RawgDetailsService(cache);
            return new GameImportPipeline(
                new GameNameService(details, httpHandler: http, store: store),
                details,
                new SteamDetailsService(cache, new SteamKitService(), store: store),
                rawg,
                new IgdbService(new HttpClient(http)),
                new HltbService(cache),
                new DisplayedAssetService(
                    assets, new GridDbService(assets, httpHandler: http), rawg, store, () => steamRoot,
                    new OfficialArtService(cache, assets)),
                wasServerSilentSince: wasServerSilentSince);
        }

        private HttpResponseMessage Answer(HttpRequestMessage request)
        {
            string url = request.RequestUri!.ToString();
            _requests.Enqueue(url);
            if (_isOffline)
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            if (url.EndsWith("/api/art", StringComparison.Ordinal))
                return Json("""{"games":[{"names":["VALORANT"],"cover":"/api/art/valorant/cover-1.jpg"}]}""");
            if (url.Contains("rawg", StringComparison.OrdinalIgnoreCase))
                return Json("""{"results":[]}""");
            if (url.Contains("GetItems", StringComparison.Ordinal))
            {
                return Json("""
                {"response":{"store_items":[{"success":1,"appid":10,"name":"Portal","type":0,
                  "assets":{"asset_url_format":"steam/apps/10/${FILENAME}","library_capsule_2x":"abc/library_capsule_2x.jpg"}},
                  {"success":1,"appid":20,"name":"Cry of Fear","type":0,
                  "assets":{"library_capsule":"portrait.png","main_capsule":"capsule_616x353.jpg","header":"header.jpg"}}]}}
                """);
            }
            if (request.Content?.ReadAsStringAsync().Result.Contains("Thing", StringComparison.Ordinal) == true)
                return Json("[]");
            return url.EndsWith(".jpg", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("image", Encoding.UTF8, "image/jpeg") }
                : Json("""[{ "id": 1, "name": "Haste", "slug": "haste" }]""");
        }

        private static HttpResponseMessage Json(string body) =>
            new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

        private static GameCandidate SteamGame(int appId, string name, string? folder = null) =>
            new(name, folder ?? Path.Combine(@"E:\Steam", name), "Steam", SteamAppId: appId);

        private string CreateGame(string name, params string[] files)
        {
            string folder = Path.Combine(_root, name);
            Directory.CreateDirectory(folder);
            foreach (string file in files)
                File.WriteAllText(Path.Combine(folder, file), "stub");
            return folder;
        }

        private sealed class FakeLauncher(string name, Func<Task<GameCandidate[]>> scan) : PlatformScanner
        {
            public FakeLauncher(string name, params GameCandidate[] games)
                : this(name, () => Task.FromResult(games))
            {
            }

            public override string PlatformName => name;

            public override async Task<List<GameCandidate>> ScanAsync(IProgress<string>? progress = null, CancellationToken cancellationToken = default)
            {
                GameCandidate[] games = await scan();
                _knownLibraryPaths.AddRange(games.Select(game => game.FolderPath));
                return games.ToList();
            }
        }

        private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
                Task.FromResult(responder(request));
        }
    }
}
