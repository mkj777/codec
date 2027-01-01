using Codec.Models;
using Codec.Services.Scanning;
using Codec.Services.Scanning.Scanners;
using Codec.Services.Steam;
using Xunit;

namespace Codec.Tests
{
    /// <summary>
    /// The local install check against fake Steam libraries and Epic manifests in a temp folder.
    /// Nothing reads the real Steam, Epic or app data.
    /// </summary>
    [Trait("Story", "US-012")]
    public sealed class InstallStateServiceTests : IDisposable
    {
        private const int AppId = 990080;
        private readonly string _root;
        private readonly string _libraryA;
        private readonly string _libraryB;
        private readonly string _epicManifests;
        private readonly List<(string Path, int[] AppIds)> _libraries = new();

        public InstallStateServiceTests()
        {
            _root = Path.Combine(Path.GetTempPath(), $"codec-install-state-{Guid.NewGuid():N}");
            _libraryA = Path.Combine(_root, "SteamA");
            _libraryB = Path.Combine(_root, "SteamB");
            _epicManifests = Path.Combine(_root, "EpicManifests");
            Directory.CreateDirectory(Path.Combine(_libraryA, "steamapps"));
            Directory.CreateDirectory(Path.Combine(_libraryB, "steamapps"));
            Directory.CreateDirectory(_epicManifests);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_root))
                    Directory.Delete(_root, recursive: true);
            }
            catch
            {
            }
        }

        [Fact]
        public async Task Steam_ManifestGone_MarksTheGameNotInstalled()
        {
            AddLibrary(_libraryA);
            AddLibrary(_libraryB);
            Game game = SteamGame(isInstalled: true, Path.Combine(_libraryA, "steamapps", "common", "Hogwarts Legacy"));

            InstallStateUpdate update = Assert.Single(await CheckAsync(game));

            Assert.Equal(game.Id, update.GameId);
            Assert.False(update.IsInstalled);
            Assert.Null(update.FolderLocation);
        }

        [Fact]
        public async Task Steam_UnreadableManifest_LeavesTheStateAlone()
        {
            AddLibrary(_libraryA, AppId);
            File.WriteAllText(Path.Combine(_libraryA, "steamapps", $"appmanifest_{AppId}.acf"), "\"AppState\" { \"appid\" ");
            Game game = SteamGame(isInstalled: true, Path.Combine(_libraryA, "steamapps", "common", "Hogwarts Legacy"));

            Assert.Empty(await CheckAsync(game));
        }

        [Fact]
        public async Task Steam_ManifestInAnotherLibrary_IsInstalledAndTheLocationFollows()
        {
            AddLibrary(_libraryA);
            AddLibrary(_libraryB, AppId);
            string oldFolder = Path.Combine(_libraryA, "steamapps", "common", "Hogwarts Legacy");
            string newFolder = InstallSteamApp(_libraryB, AppId, "Hogwarts Legacy");
            Game game = SteamGame(isInstalled: false, oldFolder);
            game.Executable = Path.Combine(oldFolder, "Phoenix", "HogwartsLegacy.exe");

            InstallStateUpdate update = Assert.Single(await CheckAsync(game));
            update.ApplyTo(game);

            Assert.True(game.IsInstalled);
            Assert.Equal(newFolder, game.FolderLocation);
            Assert.Equal(Path.Combine(newFolder, "Phoenix", "HogwartsLegacy.exe"), game.Executable);
        }

        [Fact]
        public async Task Steam_ManifestWithAnEmptyInstallFolder_IsNotInstalled()
        {
            AddLibrary(_libraryA, AppId);
            string folder = InstallSteamApp(_libraryA, AppId, "Hogwarts Legacy", populate: false);
            Game game = SteamGame(isInstalled: true, folder);

            Assert.False(Assert.Single(await CheckAsync(game)).IsInstalled);
        }

        [Fact]
        public async Task Steam_UnreachableLibrary_LeavesTheStateAlone()
        {
            string unplugged = Path.Combine(_root, "Unplugged", "SteamLibrary");
            AddLibrary(_libraryA);
            AddLibrary(unplugged, AppId);
            Game listedThere = SteamGame(isInstalled: true, Path.Combine(_libraryA, "steamapps", "common", "Hogwarts Legacy"));
            Game storedThere = SteamGame(isInstalled: true, Path.Combine(unplugged, "steamapps", "common", "How to Fish"));
            storedThere.SteamID = 4001890;

            Assert.Empty(await CheckAsync(listedThere, storedThere));
        }

        [Fact]
        public async Task Steam_GameOnAMissingDrive_LeavesTheStateAlone()
        {
            AddLibrary(_libraryA);
            Game game = SteamGame(isInstalled: true, Path.Combine(MissingDriveRoot(), "SteamLibrary", "steamapps", "common", "Hades"));

            Assert.Empty(await CheckAsync(game));
        }

        [Fact]
        public async Task Steam_Reinstall_FlipsTheGameBack()
        {
            AddLibrary(_libraryA, AppId);
            string folder = Path.Combine(_libraryA, "steamapps", "common", "Hogwarts Legacy");
            Game game = SteamGame(isInstalled: true, folder);

            Assert.Single(await CheckAsync(game)).ApplyTo(game);
            Assert.False(game.IsInstalled);
            Assert.Null(game.InstalledUtc);

            InstallSteamApp(_libraryA, AppId, "Hogwarts Legacy");
            Assert.Single(await CheckAsync(game)).ApplyTo(game);

            Assert.True(game.IsInstalled);
            Assert.Equal(folder, game.FolderLocation);
            Assert.Equal(DateTime.UtcNow, game.InstalledUtc!.Value, TimeSpan.FromMinutes(1));
        }

        [Theory]
        [InlineData(false, 0, 66662933)]
        [InlineData(false, 500, 66662933)]
        [InlineData(true, 0, 66662933)]
        [InlineData(true, 500, 500)]
        public async Task Steam_SizeOfAnInstallation_ComesFromTheManifestUnlessOneWasMeasured(bool wasInstalled, long known, long expected)
        {
            AddLibrary(_libraryA, AppId);
            Game game = SteamGame(wasInstalled, InstallSteamApp(_libraryA, AppId, "Hogwarts Legacy", size: 66662933));
            game.FolderSize = known;

            foreach (InstallStateUpdate update in await CheckAsync(game))
                update.ApplyTo(game);

            Assert.True(game.IsInstalled);
            Assert.Equal(expected, game.FolderSize);
            Assert.Empty(await CheckAsync(game));
        }

        [Theory]
        [InlineData(1026, false)]
        [InlineData(1042, false)]
        [InlineData(4, true)]
        [InlineData(6, true)]
        [InlineData(1030, true)]
        public async Task Steam_CountsAsInstalledOnlyOnceEveryFileIsThere(int stateFlags, bool isInstalled)
        {
            AddLibrary(_libraryA);
            AddLibrary(_libraryB, AppId);
            string folder = InstallSteamApp(_libraryB, AppId, "Hogwarts Legacy", stateFlags: stateFlags);
            Game game = SteamGame(isInstalled: !isInstalled, folder);

            Assert.Equal(isInstalled, Assert.Single(await CheckAsync(game)).IsInstalled);
            string list = Path.Combine(_libraryA, "steamapps", "libraryfolders.vdf");
            Assert.Equal(isInstalled ? 1 : 0, (await new SteamScanner(list).ScanAsync(cancellationToken: TestContext.Current.CancellationToken)).Count);
        }

        [Fact]
        public async Task Steam_ManifestBeingWritten_IsReadWithoutBeingLocked()
        {
            AddLibrary(_libraryA, AppId);
            string folder = InstallSteamApp(_libraryA, AppId, "Hogwarts Legacy");
            string manifest = Path.Combine(_libraryA, "steamapps", $"appmanifest_{AppId}.acf");
            using var steam = new FileStream(manifest, FileMode.Open, FileAccess.Write, FileShare.Read);

            Assert.True(Assert.Single(await CheckAsync(SteamGame(isInstalled: false, folder))).IsInstalled);
        }

        [Fact]
        public async Task Steam_NoLibraryList_LeavesTheStateAlone()
        {
            Game game = SteamGame(isInstalled: true, Path.Combine(_libraryA, "steamapps", "common", "Hogwarts Legacy"));

            Assert.Empty(await CheckAsync(game));
        }

        [Fact]
        public async Task HiddenGames_AreSkipped()
        {
            AddLibrary(_libraryA);
            Game hidden = SteamGame(isInstalled: true, Path.Combine(_libraryA, "steamapps", "common", "Hogwarts Legacy"));
            hidden.IsHidden = true;
            Game hiddenManual = new() { Name = "Gone", ImportedFrom = "Added manually", Executable = Path.Combine(_root, "Gone", "gone.exe"), IsHidden = true };

            Assert.Empty(await CheckAsync(hidden, hiddenManual));
        }

        [Fact]
        public async Task NothingChanged_ReturnsNoUpdates()
        {
            AddLibrary(_libraryA, AppId);
            string folder = InstallSteamApp(_libraryA, AppId, "Hogwarts Legacy");
            string epicFolder = Path.Combine(_root, "Epic", "Fortnite");
            WriteFile(Path.Combine(epicFolder, "game.exe"));
            WriteEpicManifest("Fortnite", epicFolder);
            string manualExe = Path.Combine(_root, "Manual", "game.exe");
            WriteFile(manualExe);

            IReadOnlyList<InstallStateUpdate> updates = await CheckAsync(
                SteamGame(isInstalled: true, folder),
                new Game { Name = "Fortnite", ImportedFrom = "Epic Games", EpicAppId = "Fortnite", FolderLocation = epicFolder },
                new Game { Name = "Manual", ImportedFrom = "Added manually", Executable = manualExe, FolderLocation = Path.GetDirectoryName(manualExe)! });

            Assert.Empty(updates);
        }

        [Fact]
        public async Task Epic_ManifestGone_MarksTheGameNotInstalled_AndAReinstallFlipsItBack()
        {
            string folder = Path.Combine(_root, "Epic", "Fortnite");
            var game = new Game { Name = "Fortnite", ImportedFrom = "Epic Games", EpicAppId = "Fortnite", FolderLocation = folder };

            Assert.Single(await CheckAsync(game)).ApplyTo(game);
            Assert.False(game.IsInstalled);

            WriteFile(Path.Combine(folder, "game.exe"));
            WriteEpicManifest("Fortnite", folder);
            Assert.Single(await CheckAsync(game)).ApplyTo(game);
            Assert.True(game.IsInstalled);
        }

        [Fact]
        public async Task Epic_UnreadableManifest_LeavesTheStateAlone()
        {
            File.WriteAllText(Path.Combine(_epicManifests, "broken.item"), "{ not json");
            var game = new Game { Name = "Fortnite", ImportedFrom = "Epic Games", EpicAppId = "Fortnite", FolderLocation = Path.Combine(_root, "Epic", "Fortnite") };

            Assert.Empty(await CheckAsync(game));
        }

        [Fact]
        public async Task Manual_ExecutableGone_MarksTheGameNotInstalled_ButAMissingDriveDoesNot()
        {
            var gone = new Game { Name = "Gone", ImportedFrom = "Added manually", Executable = Path.Combine(_root, "Gone", "gone.exe") };
            var offline = new Game { Name = "Offline", ImportedFrom = "Added manually", Executable = Path.Combine(MissingDriveRoot(), "Games", "offline.exe") };

            InstallStateUpdate update = Assert.Single(await CheckAsync(gone, offline));

            Assert.Equal(gone.Id, update.GameId);
            Assert.False(update.IsInstalled);
        }

        [Fact]
        public async Task Riot_EmptyFolder_MarksTheGameNotInstalled()
        {
            string folder = Path.Combine(_root, "Riot Games", "VALORANT");
            Directory.CreateDirectory(folder);
            var game = new Game { Name = "VALORANT", ImportedFrom = "Riot Games", FolderLocation = folder };

            Assert.False(Assert.Single(await CheckAsync(game)).IsInstalled);
        }

        [Fact]
        public async Task Heuristic_MissingDrive_LeavesTheStateAlone_ButAMissingFolderDoesNot()
        {
            var gone = new Game { Name = "Gone", ImportedFrom = "Heuristic Scan", FolderLocation = Path.Combine(_root, "Games", "Gone") };
            var offline = new Game { Name = "Offline", ImportedFrom = "Heuristic Scan", FolderLocation = Path.Combine(MissingDriveRoot(), "Games", "Offline") };

            InstallStateUpdate update = Assert.Single(await CheckAsync(gone, offline));

            Assert.Equal(gone.Id, update.GameId);
            Assert.False(update.IsInstalled);
        }

        [Fact]
        public void SteamSync_KeepsTheStateOfAGameItCannotVerify()
        {
            var local = new Game { Name = "How to Fish", SteamID = 4001890, ImportedFrom = "Steam", IsSteamOwned = true, IsInstalled = true, SteamAppType = "game" };

            SteamOwnedReconciliation result = SteamLibraryService.ReconcileOwnedApps(
                [local],
                [new SteamOwnedApp(4001890, "How to Fish", "game")],
                new Dictionary<int, GameCandidate>(),
                _ => false,
                TestContext.Current.CancellationToken,
                _ => true);

            Assert.Empty(result.OwnershipUpdates);
            Assert.True(Assert.Single(result.Games).Game.IsInstalled);
        }

        private async Task<IReadOnlyList<InstallStateUpdate>> CheckAsync(params Game[] games)
        {
            string libraryList = Path.Combine(_libraryA, "steamapps", "libraryfolders.vdf");
            if (_libraries.Count > 0)
                WriteLibraryList(libraryList);

            var service = new InstallStateService(
                new ScanResourceLimiter(new ScanConcurrencyOptions(2, 2, 2, 2, 1, 1, 8, 4)),
                libraryList,
                _epicManifests);
            return await service.CheckAsync(games, TestContext.Current.CancellationToken);
        }

        private void AddLibrary(string path, params int[] appIds) => _libraries.Add((path, appIds));

        private void WriteLibraryList(string path)
        {
            var lines = new List<string> { "\"libraryfolders\"", "{" };
            for (int index = 0; index < _libraries.Count; index++)
            {
                (string libraryPath, int[] appIds) = _libraries[index];
                lines.Add($"\t\"{index}\"");
                lines.Add("\t{");
                lines.Add($"\t\t\"path\"\t\t\"{libraryPath.Replace('\\', '/')}\"");
                lines.Add("\t\t\"apps\"");
                lines.Add("\t\t{");
                lines.AddRange(appIds.Select(appId => $"\t\t\t\"{appId}\"\t\t\"1000\""));
                lines.Add("\t\t}");
                lines.Add("\t}");
            }

            lines.Add("}");
            File.WriteAllLines(path, lines);
        }

        private static string InstallSteamApp(string library, int appId, string installDir, bool populate = true, int stateFlags = 4, long size = 0)
        {
            File.WriteAllLines(Path.Combine(library, "steamapps", $"appmanifest_{appId}.acf"),
            [
                "\"AppState\"",
                "{",
                $"\t\"appid\"\t\t\"{appId}\"",
                $"\t\"name\"\t\t\"{installDir}\"",
                $"\t\"StateFlags\"\t\t\"{stateFlags}\"",
                $"\t\"installdir\"\t\t\"{installDir}\"",
                $"\t\"SizeOnDisk\"\t\t\"{size}\"",
                "}"
            ]);

            string folder = Path.Combine(library, "steamapps", "common", installDir);
            Directory.CreateDirectory(folder);
            if (populate)
                WriteFile(Path.Combine(folder, "Phoenix", "HogwartsLegacy.exe"));
            return folder;
        }

        private void WriteEpicManifest(string appName, string installLocation)
        {
            File.WriteAllText(
                Path.Combine(_epicManifests, $"{appName}.item"),
                System.Text.Json.JsonSerializer.Serialize(new
                {
                    DisplayName = appName,
                    InstallLocation = installLocation,
                    AppName = appName,
                    bIsApplication = true
                }));
        }

        private static Game SteamGame(bool isInstalled, string folder) => new()
        {
            Name = "Hogwarts Legacy",
            SteamID = AppId,
            ImportedFrom = "Steam",
            IsInstalled = isInstalled,
            FolderLocation = folder
        };

        private static void WriteFile(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "stub");
        }

        private static string MissingDriveRoot()
        {
            for (char letter = 'Z'; letter >= 'D'; letter--)
            {
                string root = $"{letter}:\\";
                if (!Directory.Exists(root))
                    return root;
            }

            throw new InvalidOperationException("Every drive letter is in use.");
        }
    }
}
