using Codec.Services.Scanning;
using Codec.Services.Scanning.Scanners;
using System.Collections.Concurrent;
using Xunit;

namespace Codec.Tests
{
    [Trait("Story", "US-050")]
    public sealed class HeuristicScannerTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), $"codec-heuristic-{Guid.NewGuid():N}");

        public HeuristicScannerTests() => Directory.CreateDirectory(_root);

        public void Dispose()
        {
            try { Directory.Delete(_root, recursive: true); } catch { }
        }

        [Fact]
        public void Judge_KeepsAGameWhoseProgramLiesInAFolder()
        {
            string folder = CreateSimCity(Path.Combine("Games", "SimCity 2013"));

            GameCandidate? game = HeuristicScanner.Judge(new FolderListing(folder));

            Assert.Equal("SimCity 2013", game?.Name);
            Assert.Equal(folder, game?.FolderPath);
            Assert.Equal("Heuristic Scan", game?.Source);
        }

        [Fact]
        public void Judge_RejectsSoftwareThatOnlyBringsLibraries_EvenWhenItsProgramBearsTheFoldersName()
        {
            string folder = CreateFolder("Photo Manager", "PhotoManager.exe");
            AddFiles(folder, Enumerable.Range(0, 12).Select(i => $"runtime{i}.dll"));

            Assert.Null(HeuristicScanner.Judge(new FolderListing(folder)));
        }

        [Fact]
        public void Judge_RejectsAnElectronApp_EvenInAGamesFolder()
        {
            string folder = CreateFolder(Path.Combine("Games", "Notes"), "Notes.exe", "icudtl.dat", "resources.pak");
            AddFiles(folder, Enumerable.Range(0, 12).Select(i => $"runtime{i}.dll"));

            Assert.Null(HeuristicScanner.Judge(new FolderListing(folder)));
        }

        [Fact]
        public void Judge_KnowsAGameByItsEngine()
        {
            string folder = CreateFolder("Haste", "Haste.exe", "UnityPlayer.dll");

            GameCandidate? game = HeuristicScanner.Judge(new FolderListing(folder));

            Assert.True(game?.HasStrongGameSignals);
        }

        [Fact]
        public void Judge_CleansTheTrailingDomainTag_ButKeepsTheFolderPath()
        {
            string folder = CreateFolder(Path.Combine("Games", "CloverPit-SteamGG.NET"), "CloverPit.exe", "steam_appid.txt");

            GameCandidate? game = HeuristicScanner.Judge(new FolderListing(folder));

            Assert.Equal("CloverPit", game?.Name);
            Assert.Equal(folder, game?.FolderPath);
        }

        [Fact]
        public void FindFolders_LooksInside_OnlyWhereAFolderHasNoProgramOfItsOwn()
        {
            CreateFolder(Path.Combine("Publisher", "Bully"), "Bully.exe");
            CreateFolder("Other", "Other.exe");
            CreateFolder(Path.Combine("Other", "Tooling"), "Tooling.exe");

            var folders = FindFolders();

            Assert.Equal(["Other", "Publisher", Path.Combine("Publisher", "Bully")], folders);
        }

        [Fact]
        public void FindFolders_LooksIntoALaunchersFolder_ButDoesNotTakeItForAGame()
        {
            CreateFolder(Path.Combine("Rockstar Games", "Bully"), "Bully.exe");
            CreateFolder("Rockstar Games", "Launcher.exe");

            Assert.Equal([Path.Combine("Rockstar Games", "Bully")], FindFolders());
        }

        [Fact]
        public void FindFolders_LeavesOutWhatALauncherAnswersFor()
        {
            CreateFolder(Path.Combine("Epic Games", "Frostpunk"), "Frostpunk.exe");
            CreateFolder(Path.Combine("Epic Games", "Frostpunk 2"), "Frostpunk2.exe");
            CreateFolder(Path.Combine("Library", "steamapps", "Portal"), "Portal.exe");

            var folders = FindFolders(Path.Combine(_root, "Epic Games", "Frostpunk"), Path.Combine(_root, "Library"));

            Assert.Equal([Path.Combine("Epic Games", "Frostpunk 2")], folders);
        }

        [Fact]
        public void FindGames_KeepsTheOuterFolder_WhenAGameLiesInAFolderOfItsOwnName()
        {
            string outer = CreateFolder(Path.Combine("EA Games", "SimCity"), "steam_appid.txt");
            CreateFolder(Path.Combine("EA Games", "SimCity", "SimCity"), "SimCity.exe", "steam_appid.txt");
            string other = CreateFolder(Path.Combine("Backup", "SimCity"), "SimCity.exe", "steam_appid.txt");

            var games = FindGames();

            Assert.Equal([other, outer], games.Select(game => game.FolderPath).Order());
        }

        [Fact]
        public async Task ScanAsync_NamesAGameBeforeAllFoldersWereJudged()
        {
            CreateFolder(Path.Combine("Games", "Haste"), "Haste.exe", "UnityPlayer.dll");
            CreateFolder(Path.Combine("Games", "Frostpunk"), "Frostpunk.exe", "UnityPlayer.dll");
            var scanner = new HeuristicScanner(() => [Path.Combine(_root, "Games")]);
            var bothFound = new CountdownEvent(2);

            // Every call waits for the other one, so this only ends when finds are passed on at once.
            await scanner.ScanAsync(
                [],
                _ =>
                {
                    bothFound.Signal();
                    Assert.True(bothFound.Wait(TimeSpan.FromSeconds(10)));
                },
                TestContext.Current.CancellationToken);

            Assert.True(bothFound.IsSet);
        }

        [Fact]
        public async Task ScanAsync_StopsWhenCancelled()
        {
            CreateFolder(Path.Combine("Games", "Haste"), "Haste.exe", "UnityPlayer.dll");
            using var cancelled = new CancellationTokenSource();
            var scanner = new HeuristicScanner(() =>
            {
                cancelled.Cancel();
                return [Path.Combine(_root, "Games")];
            });

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => scanner.ScanAsync([], _ => Assert.Fail("Nothing may be found any more."), cancelled.Token));
        }

        [Fact]
        public void FolderListing_ReadsAFolderOnce_AndOnlyAsDeepAsAsked()
        {
            string folder = CreateFolder("Game", "Game.exe");
            CreateFolder(Path.Combine("Game", "Binaries"), "Engine.dll");
            CreateFolder(Path.Combine("Game", "Binaries", "Win64"), "Shipping.exe");
            var listing = new FolderListing(folder);

            Assert.Equal(["Engine.dll", "Game.exe"], listing.FilesWithin(1).Select(file => file.Name).Order());
            AddFiles(folder, ["Late.exe"]);

            Assert.Equal(["Engine.dll", "Game.exe", "Shipping.exe"], listing.FilesWithin(2).Select(file => file.Name).Order());
            Assert.Equal(Path.Combine(folder, "Binaries", "Win64", "Shipping.exe"), listing.FilesWithin(2).Single(file => file.Name == "Shipping.exe").FullPath);
        }

        [Fact]
        public void FolderListing_IsEmpty_WhereNothingCanBeRead()
        {
            var listing = new FolderListing(Path.Combine(_root, "Missing"));

            Assert.False(listing.IsReadable);
            Assert.Empty(listing.FilesWithin(2));
        }

        [Theory]
        [InlineData("HandBrake")]
        [InlineData("Chatterino")]
        [InlineData("RealWorld Cursor Editor")]
        [InlineData("Social Club")]
        [InlineData("GRYPHLINK")]
        [InlineData("Steamworks Common Redistributables")]
        public void NonGameCatalog_RejectsObservedUtilities(string name)
        {
            Assert.True(NonGameSoftwareCatalog.IsNonGameCandidate(
                new GameCandidate(name, Path.Combine(@"E:\", name), "Heuristic Scan")));
        }

        [Fact]
        public void ExecuteDetectionFunnel_IgnoresInnoSetupUninstaller()
        {
            string folder = CreateFolder(Path.Combine("Games", "LoveChoice-Steamrip.com"), "LoveChoice.exe");
            File.WriteAllText(Path.Combine(folder, "unins000.exe"), new string('x', 1024));

            Assert.Equal("LoveChoice.exe", SelectProgram(folder, "LoveChoice"));
        }

        [Fact]
        public void ExecuteDetectionFunnel_FindsTheProgramOfAnEngine_DeepInTheFolder()
        {
            string folder = CreateFolder("Silent Hill 2", "SHProto.exe");
            CreateFolder(Path.Combine("Silent Hill 2", "Engine", "Extras"), "UEPrereqSetup_x64.exe");
            string binaries = CreateFolder(Path.Combine("Silent Hill 2", "SHProto", "Binaries", "Win64"));
            File.WriteAllText(Path.Combine(binaries, "SHProto-Win64-Shipping.exe"), new string('x', 1024));

            Assert.Equal("SHProto-Win64-Shipping.exe", SelectProgram(folder, "Silent Hill 2"));
        }

        [Fact]
        public void ExecuteDetectionFunnel_TakesTheLauncher_OnlyWithAntiCheat()
        {
            string folder = CreateFolder("Arena", "ArenaLauncher.exe");
            File.WriteAllText(Path.Combine(folder, "Arena.exe"), new string('x', 1024));

            Assert.Equal("Arena.exe", SelectProgram(folder, "Arena"));
            CreateFolder(Path.Combine("Arena", "EasyAntiCheat"));
            Assert.Equal("ArenaLauncher.exe", SelectProgram(folder, "Arena"));
        }

        [Fact]
        public void ExecuteDetectionFunnel_FindsNothing_WithoutAProgram()
        {
            Assert.Equal("", ExecutableDetector.ExecuteDetectionFunnel(CreateFolder("Empty"), "Empty"));
            Assert.Equal("", ExecutableDetector.ExecuteDetectionFunnel(Path.Combine(_root, "Missing"), "Missing"));
        }

        private static string SelectProgram(string folder, string name) =>
            Path.GetFileName(ExecutableDetector.ExecuteDetectionFunnel(folder, name));

        private string[] FindFolders(params string[] excluded) =>
            new HeuristicScanner().FindFolders([_root], excluded)
                .Select(folder => Path.GetRelativePath(_root, folder.FullPath))
                .Order(StringComparer.Ordinal)
                .ToArray();

        private IReadOnlyCollection<GameCandidate> FindGames()
        {
            var games = new ConcurrentBag<GameCandidate>();
            var scanner = new HeuristicScanner();
            scanner.FindGames(scanner.FindFolders([_root], []), games.Add);
            return games;
        }

        [Theory]
        [InlineData(@"God of War", "GoW.exe")]
        [InlineData(@"The Witcher 3\bin\x64", "witcher3.exe")]
        [InlineData(@"Silent Hill 2\SHProto\Binaries\Win64", "SHProto-Win64-Shipping.exe")]
        [InlineData(@"ELDEN RING\Game", "eldenring.exe")]
        public void FindGameOf_NamesTheGameByItsFolder_NotByItsProgram(string folder, string program)
        {
            string name = folder.Split('\\')[0];
            CreateFolder(name, "Start.exe", "steam_api64.dll");
            CreateFolder(Path.Combine(name, "Engine"));
            string programFolder = CreateFolder(folder, program, "steam_api64.dll");

            GameCandidate? game = HeuristicScanner.FindGameOf(Path.Combine(programFolder, program));

            Assert.Equal(name, game?.Name);
            Assert.Equal(Path.Combine(_root, name), game?.FolderPath);
        }

        [Fact]
        public void FindGameOf_DoesNotNameAGameAfterTheDownloadsFolder()
        {
            string folder = CreateFolder("Downloads", "Celeste.exe", "steam_api64.dll");

            Assert.Null(HeuristicScanner.FindGameOf(Path.Combine(folder, "Celeste.exe")));
        }

        private string CreateSimCity(string name)
        {
            string folder = CreateFolder(name, "SimCity.dll");
            string binaries = CreateFolder(Path.Combine(name, "Bin"), "SimCity.exe", "SimCity_x86.exe", "Cleanup.exe", "Touchup.exe");
            AddFiles(binaries, Enumerable.Range(0, 8).Select(i => $"runtime{i}.dll"));
            return folder;
        }

        private string CreateFolder(string name, params string[] files)
        {
            string folder = Path.Combine(_root, name);
            Directory.CreateDirectory(folder);
            AddFiles(folder, files);
            return folder;
        }

        private static void AddFiles(string folder, IEnumerable<string> names)
        {
            foreach (string name in names)
                File.WriteAllText(Path.Combine(folder, name), "stub");
        }
    }
}
