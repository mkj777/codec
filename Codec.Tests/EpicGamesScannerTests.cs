using Codec.Services.Scanning.Scanners;
using System.Text.Json;
using Xunit;

namespace Codec.Tests
{
    [Trait("Story", "US-050")]
    public sealed class EpicGamesScannerTests
    {
        [Fact]
        public async Task ScanAsync_AddsApplicationManifestWithEpicAppIdAndExecutableHint()
        {
            string tempRoot = CreateTempDirectory();

            try
            {
                string manifestsPath = Path.Combine(tempRoot, "Manifests");
                string installPath = Path.Combine(tempRoot, "Epic Games", "Fortnite");
                Directory.CreateDirectory(manifestsPath);
                Directory.CreateDirectory(Path.Combine(installPath, "FortniteGame", "Binaries", "Win64"));
                string executablePath = Path.Combine(installPath, "FortniteGame", "Binaries", "Win64", "FortniteClient-Win64-Shipping.exe");
                File.WriteAllText(executablePath, "stub");

                WriteManifest(
                    Path.Combine(manifestsPath, "fortnite.item"),
                    displayName: "Fortnite",
                    installLocation: installPath,
                    appName: "FortniteGame",
                    isApplication: true,
                    launchExecutable: @"FortniteGame\Binaries\Win64\FortniteClient-Win64-Shipping.exe");

                var scanner = new EpicGamesScanner(manifestsPath);
                var candidates = await scanner.ScanAsync();
                var candidate = Assert.Single(candidates);

                Assert.Equal("Fortnite", candidate.Name);
                Assert.Equal(Path.GetFullPath(installPath), candidate.FolderPath);
                Assert.Equal("Epic Games", candidate.Source);
                Assert.Equal("FortniteGame", candidate.EpicAppId);
                Assert.Equal(Path.GetFullPath(executablePath), candidate.ExecutableHintPath);
                Assert.Contains(Path.GetFullPath(installPath), scanner.KnownLibraryPaths);
            }
            finally
            {
                DeleteDirectoryIfExists(tempRoot);
            }
        }

        [Fact]
        public async Task ScanAsync_SkipsNonApplicationManifests()
        {
            string tempRoot = CreateTempDirectory();

            try
            {
                string manifestsPath = Path.Combine(tempRoot, "Manifests");
                string installPath = Path.Combine(tempRoot, "Epic Games", "UnrealEngine");
                Directory.CreateDirectory(manifestsPath);
                Directory.CreateDirectory(installPath);
                File.WriteAllText(Path.Combine(installPath, "Engine.exe"), "stub");

                WriteManifest(
                    Path.Combine(manifestsPath, "engine.item"),
                    displayName: "Unreal Engine",
                    installLocation: installPath,
                    appName: "UE_5.4",
                    isApplication: false);

                var scanner = new EpicGamesScanner(manifestsPath);
                var candidates = await scanner.ScanAsync();

                Assert.Empty(candidates);
            }
            finally
            {
                DeleteDirectoryIfExists(tempRoot);
            }
        }

        [Fact]
        public async Task ScanAsync_SkipsEmptyAndMissingInstallFolders()
        {
            string tempRoot = CreateTempDirectory();

            try
            {
                string manifestsPath = Path.Combine(tempRoot, "Manifests");
                string emptyInstallPath = Path.Combine(tempRoot, "Epic Games", "Empty");
                string missingInstallPath = Path.Combine(tempRoot, "Epic Games", "Missing");
                Directory.CreateDirectory(manifestsPath);
                Directory.CreateDirectory(emptyInstallPath);

                WriteManifest(
                    Path.Combine(manifestsPath, "empty.item"),
                    displayName: "Empty Game",
                    installLocation: emptyInstallPath,
                    appName: "EmptyGame",
                    isApplication: true);
                WriteManifest(
                    Path.Combine(manifestsPath, "missing.item"),
                    displayName: "Missing Game",
                    installLocation: missingInstallPath,
                    appName: "MissingGame",
                    isApplication: true);

                var scanner = new EpicGamesScanner(manifestsPath);
                var candidates = await scanner.ScanAsync();

                Assert.Empty(candidates);
            }
            finally
            {
                DeleteDirectoryIfExists(tempRoot);
            }
        }

        [Fact]
        public async Task ScanAsync_IgnoresMalformedManifests()
        {
            string tempRoot = CreateTempDirectory();

            try
            {
                string manifestsPath = Path.Combine(tempRoot, "Manifests");
                Directory.CreateDirectory(manifestsPath);
                File.WriteAllText(Path.Combine(manifestsPath, "broken.item"), "{ nope");

                var scanner = new EpicGamesScanner(manifestsPath);
                var candidates = await scanner.ScanAsync();

                Assert.Empty(candidates);
            }
            finally
            {
                DeleteDirectoryIfExists(tempRoot);
            }
        }

        [Fact]
        public async Task ScanAsync_PassesCancellationThrough_WhileReadingManifests()
        {
            string tempRoot = CreateTempDirectory();

            try
            {
                string manifestsPath = Path.Combine(tempRoot, "Manifests");
                string installPath = Path.Combine(tempRoot, "Game");
                Directory.CreateDirectory(manifestsPath);
                Directory.CreateDirectory(installPath);
                File.WriteAllText(Path.Combine(installPath, "Game.exe"), "exe");
                WriteManifest(Path.Combine(manifestsPath, "game.item"), "Game", installPath, "game", isApplication: true);

                using var cts = new CancellationTokenSource();
                var scanner = new EpicGamesScanner(
                    () =>
                    {
                        cts.Cancel();
                        return manifestsPath;
                    },
                    () => null,
                    Array.Empty<string>());

                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scanner.ScanAsync(cancellationToken: cts.Token));
            }
            finally
            {
                DeleteDirectoryIfExists(tempRoot);
            }
        }

        [Fact]
        public async Task ScanAsync_StaysSilent_WhenEpicIsNotInstalled()
        {
            string tempRoot = CreateTempDirectory();

            try
            {
                var scanner = new EpicGamesScanner(Path.Combine(tempRoot, "missing", "Manifests"));

                var candidates = await scanner.ScanAsync();

                Assert.Empty(candidates);
            }
            finally
            {
                DeleteDirectoryIfExists(tempRoot);
            }
        }

        [Fact]
        public async Task GamesWithAPendingUpdate_StillCountAsInstalled_ButNotThoseOnlyBeingInstalled()
        {
            string tempRoot = CreateTempDirectory();

            try
            {
                string manifestsPath = Path.Combine(tempRoot, "EpicGamesLauncher", "Data", "Manifests");
                string pendingPath = Path.Combine(manifestsPath, "Pending");
                string installedList = Path.Combine(tempRoot, "UnrealEngineLauncher", "LauncherInstalled.dat");
                Directory.CreateDirectory(pendingPath);
                Directory.CreateDirectory(Path.GetDirectoryName(installedList)!);
                foreach (string name in new[] { "Frostpunk", "Fortnite", "Hades" })
                {
                    string installPath = Path.Combine(tempRoot, name);
                    Directory.CreateDirectory(installPath);
                    File.WriteAllText(Path.Combine(installPath, $"{name}.exe"), "stub");
                    WriteManifest(
                        Path.Combine(name == "Frostpunk" ? manifestsPath : pendingPath, $"{name}.item"),
                        name, installPath, appName: $"App{name}", isApplication: true, launchExecutable: $"{name}.exe");
                }
                WriteManifest(
                    Path.Combine(pendingPath, "Frostpunk.item"),
                    "Frostpunk", Path.Combine(tempRoot, "Frostpunk"), appName: "AppFrostpunk", isApplication: true);
                File.WriteAllText(installedList, """{"InstallationList":[{"AppName":"AppFrostpunk"},{"AppName":"AppFortnite"}]}""");
                var scanner = new EpicGamesScanner(manifestsPath);

                var candidates = await scanner.ScanAsync();
                var installs = await EpicGamesScanner.ReadInstallsAsync(manifestsPath, TestContext.Current.CancellationToken);

                Assert.Equal(["Frostpunk", "Fortnite"], candidates.Select(candidate => candidate.Name));
                Assert.Contains(Path.Combine(tempRoot, "Fortnite"), scanner.KnownLibraryPaths);
                Assert.Equal(["AppFortnite", "AppFrostpunk"], installs!.ByAppName.Keys.Order());
                Assert.False(installs.HasUnreadableManifests);
            }
            finally
            {
                DeleteDirectoryIfExists(tempRoot);
            }
        }

        [Fact]
        public async Task PendingManifests_AreLeftOut_WhenEpicsListOfInstalledAppsCannotBeRead()
        {
            string tempRoot = CreateTempDirectory();

            try
            {
                string manifestsPath = Path.Combine(tempRoot, "EpicGamesLauncher", "Data", "Manifests");
                string installPath = Path.Combine(tempRoot, "Hades");
                Directory.CreateDirectory(Path.Combine(manifestsPath, "Pending"));
                Directory.CreateDirectory(installPath);
                File.WriteAllText(Path.Combine(installPath, "Hades.exe"), "stub");
                WriteManifest(Path.Combine(manifestsPath, "Pending", "Hades.item"), "Hades", installPath, "AppHades", isApplication: true);

                Assert.Empty(await new EpicGamesScanner(manifestsPath).ScanAsync());
            }
            finally
            {
                DeleteDirectoryIfExists(tempRoot);
            }
        }

        private static void WriteManifest(
            string path,
            string displayName,
            string installLocation,
            string appName,
            bool isApplication,
            string? launchExecutable = null)
        {
            var payload = new Dictionary<string, object?>
            {
                ["DisplayName"] = displayName,
                ["InstallLocation"] = installLocation,
                ["AppName"] = appName,
                ["LaunchExecutable"] = launchExecutable,
                ["bIsApplication"] = isApplication,
                ["bIsManaged"] = true,
                ["CatalogNamespace"] = "fn",
                ["CatalogItemId"] = "catalog-item"
            };

            File.WriteAllText(path, JsonSerializer.Serialize(payload));
        }

        private static string CreateTempDirectory()
        {
            string path = Path.Combine(Path.GetTempPath(), $"codec-epic-scan-{Guid.NewGuid():N}");
            Directory.CreateDirectory(path);
            return path;
        }

        private static void DeleteDirectoryIfExists(string path)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, recursive: true);
                }
            }
            catch
            {
                // best effort
            }
        }
    }
}
