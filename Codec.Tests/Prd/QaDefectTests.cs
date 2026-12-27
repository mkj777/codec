using Codec.Models;
using Codec.Services.Importing;
using Codec.ViewModels;
using Codec.Services.Scanning;
using Codec.Services.Scanning.Scanners;
using Xunit;

namespace Codec.Tests.Prd
{
    public sealed class QaDefectTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "codec-qa-" + Guid.NewGuid().ToString("N"));

        public QaDefectTests() => Directory.CreateDirectory(_root);

        public void Dispose()
        {
            try { Directory.Delete(_root, recursive: true); } catch { }
        }

        private string Library(string name)
        {
            string library = Path.Combine(_root, name);
            Directory.CreateDirectory(Path.Combine(library, "steamapps", "common"));
            return library;
        }

        private static void WriteLibraryList(string path, string library, params int[] listedAppIds)
        {
            var lines = new List<string>
            {
                "\"libraryfolders\"", "{", "\t\"0\"", "\t{",
                $"\t\t\"path\"\t\t\"{library.Replace("\\", "\\\\")}\"",
                "\t\t\"apps\"", "\t\t{"
            };
            lines.AddRange(listedAppIds.Select(id => $"\t\t\t\"{id}\"\t\t\"1000\""));
            lines.AddRange(["\t\t}", "\t}", "}"]);
            File.WriteAllLines(path, lines);
        }

        private static void InstallSteamApp(string library, int appId, string name, string installDir)
        {
            File.WriteAllLines(Path.Combine(library, "steamapps", $"appmanifest_{appId}.acf"),
            [
                "\"AppState\"", "{",
                $"\t\"appid\"\t\t\"{appId}\"",
                $"\t\"name\"\t\t\"{name}\"",
                $"\t\"installdir\"\t\t\"{installDir}\"",
                "}"
            ]);

            string folder = Path.Combine(library, "steamapps", "common", installDir);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "game.exe"), "x");
        }

        [Fact]
        [Trait("Story", "US-050")]
        [Trait("QA", "SCN-008")]
        public async Task SteamScan_FindsAGameSteamHasNotYetListedInItsLibraryList()
        {
            string library = Library("SteamLibrary");
            string list = Path.Combine(library, "steamapps", "libraryfolders.vdf");
            InstallSteamApp(library, 10, "Old Game", "OldGame");
            InstallSteamApp(library, 20, "Helltaker", "Helltaker");
            WriteLibraryList(list, library, 10);

            List<GameCandidate> found = await new SteamScanner(list).ScanAsync(null, TestContext.Current.CancellationToken);

            Assert.Contains(found, candidate => candidate.SteamAppId == 20);
            Assert.Contains(found, candidate => candidate.SteamAppId == 10);
        }

        [Fact]
        [Trait("Story", "US-050")]
        [Trait("QA", "SCN-008")]
        public async Task SteamInstallRead_CountsAGameMissingFromTheLibraryListAsInstalled()
        {
            string library = Library("SteamLibrary");
            string list = Path.Combine(library, "steamapps", "libraryfolders.vdf");
            InstallSteamApp(library, 20, "Helltaker", "Helltaker");
            WriteLibraryList(list, library);

            IReadOnlyList<SteamLibraryInstalls>? libraries =
                await new SteamScanner(list).ReadLibraryInstallsAsync(TestContext.Current.CancellationToken);

            Assert.True(Assert.Single(libraries!).InstalledFolders.ContainsKey(20));
        }

        [Theory]
        [Trait("Story", "US-050")]
        [InlineData("../../../Elsewhere")]
        [InlineData("..")]
        public async Task SteamScan_IgnoresAManifestThatPointsOutsideItsLibrary(string installDir)
        {
            string library = Library("SteamLibrary");
            string list = Path.Combine(library, "steamapps", "libraryfolders.vdf");
            InstallSteamApp(library, 30, "Stray", installDir);
            WriteLibraryList(list, library, 30);

            Assert.Empty(await new SteamScanner(list).ScanAsync(null, TestContext.Current.CancellationToken));
        }

        [Theory]
        [Trait("Story", "US-050")]
        [Trait("QA", "SCN-012")]
        [InlineData("Spiel Ü – #1 ™ & Co")]
        [InlineData("日本語のゲーム")]
        [InlineData("100% Orange Juice")]
        [InlineData("Game [Beta] (2026) {x}")]
        public async Task SteamScan_HandlesUnicodeAndSpecialCharactersInPaths(string installDir)
        {
            string library = Library("Steam Bibliothek Ünï #2");
            string list = Path.Combine(library, "steamapps", "libraryfolders.vdf");
            InstallSteamApp(library, 30, installDir, installDir);
            WriteLibraryList(list, library, 30);

            List<GameCandidate> found = await new SteamScanner(list).ScanAsync(null, TestContext.Current.CancellationToken);

            GameCandidate candidate = Assert.Single(found);
            Assert.Equal(installDir, candidate.Name);
            Assert.True(Directory.Exists(candidate.FolderPath));
        }
    }

    public sealed class QaNameTests
    {
        [Theory]
        [Trait("Story", "US-050")]
        [Trait("QA", "SCN-012")]
        [InlineData("Pokémon Legends", "pokémon legends")]
        [InlineData("Spiel Ü – #1", "spiel ü 1")]
        [InlineData("日本語のゲーム", "日本語のゲーム")]
        public void ALookupName_KeepsLettersFromEveryScript(string name, string expected)
        {
            Assert.Equal(expected, Codec.Services.Fetching.IgdbService.NormalizeIgdbLookupName(name));
        }
    }

    [Collection(AppDataCollection.Name)]
    public sealed class QaMessageTests : IDisposable
    {
        public QaMessageTests() => Shelf.ClearStorage();

        public void Dispose() => Shelf.ClearStorage();

        [Fact]
        [Trait("Story", "US-090")]
        [Trait("QA", "UI-008")]
        public async Task EveryFailureNotice_SaysWhatToDo_AndNeverShowsAnExceptionText()
        {
            MainViewModel viewModel = Shelf.CreateViewModel();
            viewModel.IsInitialLoading = false;

            var failures = new (Action Raise, Action Clear)[]
            {
                (() => viewModel.IsUpdateErrorVisible = true, () => viewModel.IsUpdateErrorVisible = false),
                (() => viewModel.IsLibraryUnreadableVisible = true, () => viewModel.IsLibraryUnreadableVisible = false),
                (() => viewModel.IsGameMissingToastVisible = true, () => viewModel.IsGameMissingToastVisible = false),
                (() => viewModel.IsGameNotAddedToastVisible = true, () => viewModel.IsGameNotAddedToastVisible = false),
                (() => viewModel.IsGameAddFailedToastVisible = true, () => viewModel.IsGameAddFailedToastVisible = false),
            };

            foreach ((Action raise, Action clear) in failures)
            {
                raise();
                await Shelf.UntilAsync(() => viewModel.Notices.Any(notice => notice.IsError));

                foreach (var notice in viewModel.Notices.Where(notice => notice.IsError))
                {
                    Assert.False(string.IsNullOrWhiteSpace(notice.Detail), $"'{notice.Text}' has no line on what to do");
                    Assert.DoesNotContain("Exception", notice.Detail + notice.Text);
                }

                clear();
                await Shelf.UntilAsync(() => !viewModel.Notices.Any(notice => notice.IsError));
            }
        }

        [Fact]
        [Trait("Story", "US-090")]
        [Trait("QA", "UI-008")]
        public void EveryImportIssueReason_SaysWhatToDo()
        {
            foreach (ImportIssueReason reason in Enum.GetValues<ImportIssueReason>())
            {
                string text = ImportIssue.Describe(reason);
                Assert.Matches("(?i)(try|check|scan again|retry|open|choose|connection)", text);
            }
        }

        [Fact]
        [Trait("Story", "US-090")]
        [Trait("QA", "UI-008")]
        public void NoFailureMessage_PassesAnExceptionTextToThePlayer()
        {
            foreach (string file in new[]
            {
                "Codec.Avalonia/ViewModels/MainViewModel.cs",
                "Codec.Avalonia/ViewModels/MainViewModel.Detail.cs",
            })
            {
                string source = Repo.Read(file);
                Assert.DoesNotMatch(@"ShowActionResult\([^;]*\.Message", source);
                Assert.DoesNotContain("Failed to launch Steam: {ex.Message}", source);
            }
        }
    }
}
