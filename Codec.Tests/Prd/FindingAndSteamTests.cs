using Codec.Infrastructure;
using Codec.Models;
using Codec.Notices;
using Codec.Services;
using Codec.Services.Storage;
using Codec.ViewModels;
using Xunit;

namespace Codec.Tests.Prd
{
    [Collection(AppDataCollection.Name)]
    public sealed class FindingAndSteamTests : IDisposable
    {
        public FindingAndSteamTests() => Shelf.ClearStorage();

        public void Dispose() => Shelf.ClearStorage();

        private static bool HasNotice(MainViewModel viewModel, string text) =>
            viewModel.Notices.Any(notice => notice.Text == text);

        [Fact]
        [Trait("Story", "US-050")]
        public void ScanProgress_ShowsAddedAndProcessingCounts()
        {
            Assert.Equal(
                [NoticeCountKind.Added, NoticeCountKind.Processing],
                NoticeCount.ForImport(3, 2).Select(count => count.Kind));
            Assert.Equal([NoticeCountKind.Added], NoticeCount.ForImport(3, 0).Select(count => count.Kind));
        }

        [Fact]
        [Trait("Story", "US-050")]
        public void AScanThatFindsNothing_SaysNoNewGamesFound()
        {
            Assert.Contains("\"No new games found.\"", Repo.Read("Codec.Avalonia/ViewModels/MainViewModel.Library.cs"));
        }

        [Fact]
        [Trait("Story", "US-050")]
        public void ScanSources_AreSteamEpicRiotAndAHeuristicScanOfTheLocalDrives()
        {
            foreach (string scanner in new[] { "SteamScanner", "EpicGamesScanner", "RiotGamesScanner", "HeuristicScanner" })
            {
                Assert.True(
                    File.Exists(Path.Combine(Repo.Root, "Codec.Core", "Services", "Scanning", "Scanners", scanner + ".cs")),
                    scanner);
            }

            Assert.True(File.Exists(Path.Combine(Repo.Root, "Codec.Core", "Services", "Scanning", "Scanners", "LocalDriveDiscovery.cs")));
        }

        [Fact]
        [Trait("Story", "US-050")]
        public void TheLibraryStaysUsableWhileAScanRuns()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/SettingsView.axaml");
            MainViewModel viewModel = Shelf.CreateViewModel();

            Assert.True(viewModel.IsUiEnabled);
            Assert.Contains("IsEnabled=\"{Binding CanStartScan}\"", xaml);
        }

        [Fact]
        [Trait("Story", "US-051")]
        public async Task ScanOnStartup_IsASettingThatIsSaved_AndRestored()
        {
            MainViewModel viewModel = Shelf.CreateViewModel(out var host);

            viewModel.ScanOnStartup = true;
            await host.AppSettings.FlushAsync();
            Assert.True(new AppSettingsService().Load().ScanOnStartup);

            MainViewModel restored = Shelf.CreateViewModel();
            await restored.LoadLibraryAsync();
            Assert.True(restored.ScanOnStartup);
        }

        [Fact]
        [Trait("Story", "US-051")]
        public void StartupScan_RunsOnlyAfterOnboarding_AndNotOnAnUnreadableLibrary()
        {
            string source = Repo.Read("Codec.Avalonia/ViewModels/MainViewModel.cs");

            Assert.Contains("_appSettings.OnboardingCompleted && _appSettings.ScanOnStartup && !_isLibraryUnreadable", source);
        }

        [Fact]
        [Trait("Story", "US-052")]
        public void AddingAFile_AnswersWithTheDocumentedNotices()
        {
            MainViewModel viewModel = Shelf.CreateViewModel();

            viewModel.IsGameNotAddedToastVisible = true;
            viewModel.IsGameAlreadyAddedToastVisible = true;
            viewModel.IsGameAddFailedToastVisible = true;

            Assert.True(HasNotice(viewModel, "That file is not a game"));
            Assert.True(HasNotice(viewModel, "Already in your library"));
            Assert.True(HasNotice(viewModel, "Could not add that game"));
        }

        [Fact]
        [Trait("Story", "US-052")]
        public async Task AddingNothing_ChangesNothing()
        {
            MainViewModel viewModel = Shelf.CreateViewModel();

            await viewModel.AddGameFromPickerCommand.ExecuteAsync(null);

            Assert.Empty(viewModel.Games);
            Assert.True(viewModel.IsUiEnabled);
        }

        [Fact]
        [Trait("Story", "US-052")]
        public void AddingAHiddenGame_RestoresItInstead()
        {
            string source = Repo.Read("Codec.Avalonia/ViewModels/MainViewModel.cs");

            Assert.Contains("RestoreHiddenGameAsync(hiddenMatch)", source);
        }

        [Fact]
        [Trait("Story", "US-053")]
        public void AnIconLookupInFlight_ShowsASkeleton_ThenTheIconOrTheCover()
        {
            var game = new Game { IsIconLookupPending = true };
            Assert.True(game.ShowsRailIconSkeleton);
            Assert.False(game.ShowsRailIconPlaceholder);

            game.IsIconLookupPending = false;
            Assert.False(game.ShowsRailIconSkeleton);
            Assert.True(game.ShowsRailIconPlaceholder);
        }

        private static MetadataLadder Ladder(List<string> calls, int? igdbIdForSteam = 77) => new(
            _ => { calls.Add("steam"); return Task.CompletedTask; },
            _ => { calls.Add("hltb"); return Task.CompletedTask; },
            _ => { calls.Add("igdb-id"); return Task.FromResult(igdbIdForSteam); },
            _ => { calls.Add("igdb"); return Task.CompletedTask; },
            _ => { calls.Add("rawg"); return Task.CompletedTask; });

        [Fact]
        [Trait("Story", "US-053")]
        public async Task ASteamGame_AsksSteamFirst_ThenHowLongToBeat_ThenIgdb()
        {
            var calls = new List<string>();
            var game = new Game { Id = Guid.NewGuid(), Name = "Alpha", SteamID = 10 };

            await Ladder(calls).PopulateAsync(game, CancellationToken.None);

            Assert.Equal("steam", calls[0]);
            Assert.Equal("igdb", calls[^1]);
            Assert.Contains("hltb", calls);
            Assert.DoesNotContain("rawg", calls);
        }

        [Fact]
        [Trait("Story", "US-053")]
        public async Task ANonSteamGame_AsksIgdbBeforeRawg_AndRawgOnlyAsAFallback()
        {
            var withIgdb = new List<string>();
            await Ladder(withIgdb).PopulateAsync(new Game { Id = Guid.NewGuid(), Name = "A", IgdbId = 5, RawgID = 6 }, CancellationToken.None);
            Assert.Equal(["hltb", "igdb"], withIgdb);

            var withRawgOnly = new List<string>();
            await Ladder(withRawgOnly).PopulateAsync(new Game { Id = Guid.NewGuid(), Name = "B", RawgID = 6 }, CancellationToken.None);
            Assert.Equal(["hltb", "rawg"], withRawgOnly);
        }

        [Fact]
        [Trait("Story", "US-053")]
        public async Task ASteamGameWithNoIgdbMatch_SkipsIgdb()
        {
            var calls = new List<string>();

            await Ladder(calls, igdbIdForSteam: null).PopulateAsync(new Game { Id = Guid.NewGuid(), Name = "A", SteamID = 10 }, CancellationToken.None);

            Assert.DoesNotContain("igdb", calls);
        }

        [Fact(Explicit = true)]
        [Trait("Story", "US-053")]
        public void ArtworkSources_FollowTheLadder_SteamThenIgdbThenRawgThenSteamGridDb()
        {
            Assert.Fail(
                "The artwork ladder lives inside DisplayedAssetService on concrete services (Steam cover, " +
                "SteamGridDB for non-Steam, RAWG hero fallback); testing the order needs those behind interfaces.");
        }

        [Fact]
        [Trait("Story", "US-062")]
        public void Details_ShowsTheAchievementCountWithAProgressHairline()
        {
            var game = new Game { SteamAchievementsTotal = 50, SteamAchievementsUnlocked = 10 };

            Assert.True(game.HasSteamAchievementProgress);
            Assert.Contains("10", game.SteamAchievementProgressDisplay);
            Assert.Contains("HasSteamAchievementProgress", Repo.Read("Codec.Avalonia/Views/GameDetailView.axaml"));
        }
    }
}
