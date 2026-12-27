using System.Text.Json;
using Codec.Models;
using Codec.Services.Storage;
using Codec.ViewModels;
using Codec.Views.Overlays;
using Xunit;

namespace Codec.Tests.Prd
{
    [Collection(AppDataCollection.Name)]
    public sealed class LaunchAndFirstRunTests : IDisposable
    {
        public LaunchAndFirstRunTests() => Shelf.ClearStorage();

        public void Dispose() => Shelf.ClearStorage();

        private static async Task SaveLibraryAsync(params Game[] games) =>
            await new LibraryStorageService().SaveAsync(games.ToList());

        [Fact]
        [Trait("Story", "US-001")]
        public void StartupOverlay_HoldsForTwoPointTwoSeconds_AndLeavesOverThreeHundredMilliseconds()
        {
            Assert.Equal(2200, Repo.Const<int>(typeof(StartupOverlay), "SequenceMs"));
            Assert.Equal(300, Repo.Const<int>(typeof(StartupOverlay), "ExitMs"));
        }

        [Fact]
        [Trait("Story", "US-001")]
        public void StartupOverlay_WithAnimationsOff_RestsFor450Milliseconds()
        {
            Assert.Equal(450, Repo.Const<int>(typeof(StartupOverlay), "ReducedSequenceMs"));
        }

        [Fact]
        [Trait("Story", "US-001")]
        public async Task StartupCovers_AreNineTilesFromTheCachedCovers()
        {
            await SaveLibraryAsync(
                Shelf.Game("One"), Shelf.Game("Two"), Shelf.Game("Three"));
            MainViewModel viewModel = Shelf.CreateViewModel();

            await viewModel.LoadLibraryAsync();

            Assert.Equal(9, viewModel.StartupCoverGames.Count);
            Assert.True(viewModel.HasStartupCovers);
        }

        [Fact]
        [Trait("Story", "US-001")]
        public async Task StartupCovers_AreEmptyWhenNoGameHasACachedCover()
        {
            var uncovered = new Game { Id = Guid.NewGuid(), Name = "No cover" };
            await SaveLibraryAsync(uncovered);
            MainViewModel viewModel = Shelf.CreateViewModel();

            await viewModel.LoadLibraryAsync();

            Assert.Empty(viewModel.StartupCoverGames);
            Assert.False(viewModel.HasStartupCovers);
        }

        [Fact]
        [Trait("Story", "US-001")]
        public async Task LibraryLoad_EndsTheInitialLoadingState()
        {
            await SaveLibraryAsync(Shelf.Game("One"));
            MainViewModel viewModel = Shelf.CreateViewModel();
            Assert.True(viewModel.IsInitialLoading);

            await viewModel.LoadLibraryAsync();

            Assert.False(viewModel.IsInitialLoading);
        }

        [Fact]
        [Trait("Story", "US-001")]
        public void StartupOverlay_LeavesEvenWhenTheLibraryLoadFails()
        {
            string source = Repo.Read("Codec.Avalonia/Views/Overlays/StartupOverlay.axaml.cs");
            int wait = source.IndexOf("Task.WhenAll", StringComparison.Ordinal);
            int swallow = source.IndexOf("catch", wait, StringComparison.Ordinal);
            int hide = source.IndexOf("IsVisible = false", wait, StringComparison.Ordinal);

            Assert.True(wait >= 0 && swallow > wait && hide > swallow);
        }

        [Fact]
        [Trait("Story", "US-001")]
        public void BackgroundWork_StartsOnlyAfterTheOverlayHasPlayed()
        {
            string source = Repo.Read("Codec.Avalonia/Views/MainWindow.axaml.cs");
            int played = source.IndexOf("await Startup.PlayAsync(load)", StringComparison.Ordinal);
            int maintenance = source.IndexOf("StartBackgroundMaintenanceAsync()", played, StringComparison.Ordinal);

            Assert.True(played >= 0 && maintenance > played);
            Assert.DoesNotContain("StartBackgroundMaintenanceAsync", Repo.Read("Codec.Avalonia/App.axaml.cs"));
        }

        [Fact]
        [Trait("Story", "US-003")]
        public async Task EmptyLibrary_WithOnboardingNotCompleted_OpensOnboarding()
        {
            MainViewModel viewModel = Shelf.CreateViewModel();

            await viewModel.LoadLibraryAsync();

            Assert.True(viewModel.IsOnboardingVisible);
            Assert.True(viewModel.IsOnboardingOwningScreen);
        }

        [Fact]
        [Trait("Story", "US-003")]
        public async Task LibraryWithGames_DoesNotOpenOnboarding()
        {
            await SaveLibraryAsync(Shelf.Game("One"));
            MainViewModel viewModel = Shelf.CreateViewModel();

            await viewModel.LoadLibraryAsync();

            Assert.False(viewModel.IsOnboardingVisible);
        }

        [Fact]
        [Trait("Story", "US-003")]
        public void OnboardingView_HasTitleBeginAndTheSleepingMascot()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/OnboardingView.axaml");

            Assert.Contains("Begin", xaml);
            Assert.Contains("shrimpSleep", xaml);
        }

        [Fact]
        [Trait("Story", "US-003")]
        public void OnboardingView_ShowsAStepIndicator()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/OnboardingView.axaml");

            Assert.Matches("(?i)step", xaml);
        }

        [Fact]
        [Trait("Story", "US-003")]
        public void CaptionButtons_StayAboveOnboarding()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/MainWindow.axaml");

            Assert.Contains("Classes.over-onboarding=\"{Binding IsOnboardingVisible}\"", xaml);
            Assert.Matches("over-onboarding[^>]*>\\s*<Setter Property=\"ZIndex\" Value=\"(5[5-9]|[6-9]\\d|\\d{3,})\"", xaml);
        }

        [Fact]
        [Trait("Story", "US-004")]
        public void FirstRunScan_ReadsAsWorkingThenAsReady()
        {
            MainViewModel viewModel = Shelf.CreateViewModel();

            Assert.Equal("Finding your games", viewModel.ScanScreenTitle);
            Assert.True(viewModel.IsScanScreenBusy);

            viewModel.IsScanScreenComplete = true;

            Assert.Equal("Your shelf is ready.", viewModel.ScanScreenTitle);
            Assert.False(viewModel.IsScanScreenBusy);
        }

        [Fact]
        [Trait("Story", "US-004")]
        public async Task GamesArriving_DoNotDismissOnboarding()
        {
            MainViewModel viewModel = Shelf.CreateViewModel();
            await viewModel.LoadLibraryAsync();
            Assert.True(viewModel.IsOnboardingVisible);

            viewModel.Games.Add(Shelf.Game("Arrived"));
            viewModel.Games.Add(Shelf.Game("Arrived too"));

            Assert.True(viewModel.IsOnboardingVisible);
        }

        [Fact]
        [Trait("Story", "US-004")]
        public void OnboardingCounter_CountsGamesAdded()
        {
            MainViewModel viewModel = Shelf.CreateViewModel();

            Assert.Equal("0 games added", viewModel.OnboardingAddedText);
            viewModel.AddedCount = 1;
            Assert.Equal("1 game added", viewModel.OnboardingAddedText);
            viewModel.AddedCount = 14;
            Assert.Equal("14 games added", viewModel.OnboardingAddedText);
        }

        [Fact]
        [Trait("Story", "US-004")]
        public void OnboardingView_ReachesTheLibraryOnlyThroughOpenLibrary()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/OnboardingView.axaml");

            Assert.Contains("Open library", xaml);
        }

        [Fact]
        [Trait("Story", "US-005")]
        public void ConnectSteam_CarriesTheSteamMark_AndIsHiddenOnceConnected()
        {
            string onboarding = Repo.Read("Codec.Avalonia/Views/OnboardingView.axaml");
            string settings = Repo.Read("Codec.Avalonia/Views/SettingsView.axaml");

            Assert.Contains("Connect Steam", onboarding);
            Assert.Matches("(?s)Connect Steam.*?IsSteamConnected|IsSteamConnected.*?Connect Steam", onboarding);
            Assert.Matches("(?s)<Path[^>]*Data=\"M[^\"]+\"[^>]*/>\\s*<TextBlock[^>]*Text=\"Connect Steam\"", settings + onboarding);
        }

        [Fact]
        [Trait("Story", "US-006")]
        public async Task UnreadableLibraryWithABackup_LoadsTheBackupAndSaysSo()
        {
            var service = new LibraryStorageService();
            await service.SaveAsync([Shelf.Game("First")]);
            await service.SaveAsync([Shelf.Game("Second")]);
            File.WriteAllText(Path.Combine(AppDataPaths.Root, "library.json"), "{ not json");
            MainViewModel viewModel = Shelf.CreateViewModel();

            await viewModel.LoadLibraryAsync();

            Assert.True(viewModel.IsLibraryRestoredVisible);
            Assert.NotEmpty(viewModel.Games);
            Assert.False(viewModel.IsLibraryUnreadableVisible);
        }

        [Fact]
        [Trait("Story", "US-006")]
        public async Task UnreadableLibraryWithoutABackup_SetsTheFileAside_AndOffersNoOnboarding()
        {
            string path = Path.Combine(AppDataPaths.Root, "library.json");
            File.WriteAllText(path, "{ not json");
            MainViewModel viewModel = Shelf.CreateViewModel();

            await viewModel.LoadLibraryAsync();

            Assert.True(viewModel.IsLibraryUnreadableVisible);
            Assert.False(viewModel.IsOnboardingVisible);
            Assert.Contains(
                Directory.EnumerateFiles(AppDataPaths.Root, "library.json.corrupt-*"),
                file => File.ReadAllText(file) == "{ not json");
        }

        [Fact]
        [Trait("Story", "US-006")]
        public void UnreadableLibrary_RunsNoStartupScan()
        {
            string source = Repo.Read("Codec.Avalonia/ViewModels/MainViewModel.cs");

            Assert.Matches(
                "(?s)_appSettings\\.ScanOnStartup\\s*&&\\s*!_isLibraryUnreadable\\)\\s*await RunMaintenanceStepAsync\\(\"startup scan\"",
                source);
        }

        [Fact]
        [Trait("Story", "US-006")]
        public void Notices_UseTheDocumentedWording()
        {
            string source = Repo.Read("Codec.Avalonia/ViewModels/MainViewModel.Presentation.cs") +
                            Repo.Read("Codec.Avalonia/ViewModels/MainViewModel.cs") +
                            string.Join("", Repo.Files("Codec.Avalonia/Views", "*.axaml").Select(File.ReadAllText));

            Assert.Contains("Library restored from backup", source);
            Assert.Contains("Library could not be read", source);
        }
    }
}
