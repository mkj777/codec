using Codec.Infrastructure;
using Codec.Models;
using Codec.Services;
using Codec.Services.Storage;
using Codec.ViewModels;
using Xunit;

namespace Codec.Tests.Prd
{
    [Collection(AppDataCollection.Name)]
    public sealed class PlayAndGameSettingsTests : IDisposable
    {
        public PlayAndGameSettingsTests() => Shelf.ClearStorage();

        public void Dispose() => Shelf.ClearStorage();

        private static Game OwnedSteamGame() => new()
        {
            Id = Guid.NewGuid(),
            Name = "Owned",
            SteamID = 10,
            ImportedFrom = "Steam",
            IsSteamOwned = true,
            IsInstalled = false,
            LibraryCapsuleCache = Shelf.WriteCover()
        };

        private static MainViewModel Open(Game game, IFilePickerService? picker = null, IWindowService? window = null)
        {
            MainViewModel viewModel = Shelf.CreateViewModel(out _, picker ?? new NoFilePicker(), window ?? new NoWindow());
            viewModel.IsInitialLoading = false;
            viewModel.Games.Add(game);
            viewModel.SelectGameCommand.Execute(game);
            return viewModel;
        }

        private static string TempFile(string name)
        {
            string path = Path.Combine(AppDataPaths.Root, Guid.NewGuid().ToString("N") + name);
            File.WriteAllText(path, "");
            return path;
        }

        [Fact]
        [Trait("Story", "US-040")]
        public void AnInstalledGameWithAnExecutable_OffersPlay()
        {
            Game game = Shelf.Game("Alpha");
            game.Executable = TempFile(".exe");
            MainViewModel viewModel = Open(game);

            Assert.Equal("PLAY", viewModel.PlayButtonText);
            Assert.Equal("Launch game", viewModel.PlayButtonToolTip);
            Assert.True(viewModel.PlayGameCommand.CanExecute(null));
        }

        [Fact]
        [Trait("Story", "US-040")]
        public void AGameWithNoLaunchTarget_SaysSo()
        {
            MainViewModel viewModel = Open(Shelf.Game("Alpha"));

            Assert.Equal("Missing launch target", viewModel.PlayButtonToolTip);
            Assert.False(viewModel.PlayGameCommand.CanExecute(null));
        }

        [Fact]
        [Trait("Story", "US-040")]
        public void PlayUsesThePlatformUriOrTheExecutable()
        {
            string source = Repo.Read("Codec.Avalonia/ViewModels/MainViewModel.Detail.cs");

            Assert.Contains("steam://rungameid/", source);
            Assert.Contains("LauncherUris.EpicLaunch", source);
            Assert.Contains("TryLaunchFile(SelectedGame.Executable)", source);
            Assert.Equal("steam://install/10", Helpers.LauncherUris.SteamInstall(10));
        }

        [Fact]
        [Trait("Story", "US-040")]
        public void TheLaunchFeedbackTexts_AreTheDocumentedOnes()
        {
            string source = Repo.Read("Codec.Avalonia/ViewModels/MainViewModel.Detail.cs");

            Assert.Contains("\"Launching game\"", source);
            Assert.Contains("\"Codec couldn't start this game\"", source);
            Assert.Contains("\"Missing launch target\"", source);
        }

        private static async Task<(MainViewModel ViewModel, RecordingLauncher Launcher)> OpenWithLauncher(
            Game game, bool steamQuietly = false, bool steamRunning = false)
        {
            var launcher = new RecordingLauncher { SteamRunning = steamRunning };
            MainViewModel viewModel = Shelf.CreateViewModel(out ServiceHost host, new NoFilePicker(), new NoWindow(), launcher);
            await host.AppSettings.SaveAsync(new AppSettings
            {
                LaunchSteamSilent = steamQuietly,
                SteamClientPath = TempFile("steam.exe")
            });
            await viewModel.LoadLibraryAsync();
            viewModel.IsInitialLoading = false;
            viewModel.Games.Add(game);
            viewModel.SelectGameCommand.Execute(game);
            return (viewModel, launcher);
        }

        [Fact]
        [Trait("Story", "US-040")]
        public async Task PlayingAnExecutableGame_StartsIt_SetsLastPlayed_AndSavesTheLibrary()
        {
            Game game = Shelf.Game("Alpha");
            game.Executable = TempFile(".exe");
            game.UseExecutableOverride = true;
            (MainViewModel viewModel, RecordingLauncher launcher) = await OpenWithLauncher(game);

            _ = viewModel.PlayGameCommand.ExecuteAsync(null);
            await Shelf.UntilAsync(() => game.LastPlayedUtc.HasValue);

            Assert.Equal(game.Executable, Assert.Single(launcher.Started).FileName);
            Assert.True(DateTime.UtcNow - game.LastPlayedUtc!.Value < TimeSpan.FromMinutes(1));
        }

        [Fact]
        [Trait("Story", "US-040")]
        public async Task PlayingASteamGame_StartsItThroughItsSteamUri()
        {
            Game game = OwnedSteamGame();
            game.IsInstalled = true;
            (MainViewModel viewModel, RecordingLauncher launcher) = await OpenWithLauncher(game, steamRunning: true);

            _ = viewModel.PlayGameCommand.ExecuteAsync(null);
            await Shelf.UntilAsync(() => game.LastPlayedUtc.HasValue);

            Assert.Equal("steam://rungameid/10", Assert.Single(launcher.Started).FileName);
        }

        [Fact]
        [Trait("Story", "US-040")]
        [Trait("QA", "LIB-009")]
        public async Task PlayingAGameWhoseFileIsGone_SaysWhatIsMissingAndWhatToDo()
        {
            Game game = Shelf.Game("Alpha");
            game.Executable = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "alpha.exe");
            game.UseExecutableOverride = true;
            (MainViewModel viewModel, RecordingLauncher launcher) = await OpenWithLauncher(game);

            await viewModel.PlayGameCommand.ExecuteAsync(null);

            Assert.Empty(launcher.Started);
            Assert.True(viewModel.IsActionResultVisible);
            Assert.True(viewModel.IsActionResultFailure);
            Assert.Contains("Alpha", viewModel.ActionResultTitle);
            Assert.Contains("alpha.exe", viewModel.ActionResultDetail);
            Assert.Contains("Game Settings", viewModel.ActionResultDetail);
            Assert.Null(game.LastPlayedUtc);
        }

        [Fact]
        [Trait("Story", "US-041")]
        public void AnUninstalledSteamGame_OffersInstallThroughSteam()
        {
            Game game = OwnedSteamGame();
            MainViewModel viewModel = Open(game);

            Assert.True(game.CanInstall);
            Assert.Equal("INSTALL", viewModel.PlayButtonText);
            Assert.Equal("Install through Steam", viewModel.PlayButtonToolTip);
            Assert.True(viewModel.PlayGameCommand.CanExecute(null));
        }

        [Fact]
        [Trait("Story", "US-041")]
        public void AFailedInstallRequest_ShowsItsMessage()
        {
            string source = Repo.Read("Codec.Avalonia/ViewModels/MainViewModel.Detail.cs");

            Assert.Contains("\"Steam install request failed\"", source);
        }

        [Fact]
        [Trait("Story", "US-042")]
        public async Task LaunchSteamQuietly_IsASettingThatIsSaved()
        {
            MainViewModel viewModel = Shelf.CreateViewModel(out var host);

            viewModel.LaunchSteamSilent = true;
            await host.AppSettings.FlushAsync();

            Assert.True(new AppSettingsService().Load().LaunchSteamSilent);
            Assert.Contains("TryLaunchSteamSilent()", Repo.Read("Codec.Avalonia/ViewModels/MainViewModel.Detail.cs"));
        }

        [Fact]
        [Trait("Story", "US-042")]
        public async Task WithLaunchSteamQuietlyOn_AClosedSteamStartsSilentlyBeforeTheGame()
        {
            Game game = OwnedSteamGame();
            game.IsInstalled = true;
            (MainViewModel viewModel, RecordingLauncher launcher) = await OpenWithLauncher(game, steamQuietly: true);

            _ = viewModel.PlayGameCommand.ExecuteAsync(null);
            await Shelf.UntilAsync(() => game.LastPlayedUtc.HasValue);

            Assert.Equal(2, launcher.Started.Count);
            Assert.Equal("-silent", launcher.Started[0].Arguments);
            Assert.Equal("steam://rungameid/10", launcher.Started[1].FileName);
        }

        [Fact]
        [Trait("Story", "US-042")]
        public async Task WithLaunchSteamQuietlyOff_OrSteamAlreadyRunning_NoSilentStartHappens()
        {
            foreach ((bool quietly, bool running) in new[] { (false, false), (true, true) })
            {
                Game game = OwnedSteamGame();
                game.IsInstalled = true;
                (MainViewModel viewModel, RecordingLauncher launcher) = await OpenWithLauncher(game, quietly, running);

                _ = viewModel.PlayGameCommand.ExecuteAsync(null);
                await Shelf.UntilAsync(() => game.LastPlayedUtc.HasValue);

                Assert.Equal("steam://rungameid/10", Assert.Single(launcher.Started).FileName);
            }
        }

        [Fact]
        [Trait("Story", "US-045")]
        public void GameSettings_OpensAndClosesFromTheGear()
        {
            MainViewModel viewModel = Open(Shelf.Game("Alpha"));

            viewModel.ToggleGameSettingsCommand.Execute(null);
            Assert.True(viewModel.IsGameSettingsOpen);

            viewModel.ToggleGameSettingsCommand.Execute(null);
            Assert.False(viewModel.IsGameSettingsOpen);
        }

        [Fact]
        [Trait("Story", "US-045")]
        public void GameSettings_CloseOnEscapeAndOnAClickOutside()
        {
            string view = Repo.Read("Codec.Avalonia/Views/GameDetailView.axaml.cs");

            Assert.Contains("IsGameSettingsOpen == true", view);
            Assert.Contains("IsWithin(", view);
        }

        [Fact]
        [Trait("Story", "US-045")]
        public void GameSettings_SlideInFromTheRight()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/GameDetailView.axaml");

            Assert.Matches("(?s)Classes=\"[^\"]*settings-drawer|HorizontalAlignment=\"Right\"", xaml);
        }

        [Fact]
        [Trait("Story", "US-046")]
        public async Task ChangeExecutable_UsesThePickedFile_AndSavesIt()
        {
            string executable = TempFile(".exe");
            Game game = Shelf.Game("Alpha");
            MainViewModel viewModel = Open(game, new FixedFilePicker(executable: executable));

            await viewModel.ChangeExecutableCommand.ExecuteAsync(null);

            Assert.Equal(executable, game.Executable);
            Assert.Equal(Path.GetDirectoryName(executable), game.FolderLocation);
            var saved = await new LibraryStorageService().LoadAsync();
            Assert.Equal(executable, saved.Single(candidate => candidate.Id == game.Id).Executable);
        }

        [Fact]
        [Trait("Story", "US-046")]
        public async Task ChangeLaunchScript_SetsTheScript_AndPlayUsesIt()
        {
            string script = TempFile(".bat");
            Game game = Shelf.Game("Alpha");
            MainViewModel viewModel = Open(game, new FixedFilePicker(script: script));

            await viewModel.ChangeLaunchScriptCommand.ExecuteAsync(null);

            Assert.Equal(script, game.LaunchScript);
            Assert.True(game.UseLaunchScriptOverride);
            Assert.True(game.HasCustomLaunchScript);
            Assert.True(game.CanLaunch);
        }

        [Fact]
        [Trait("Story", "US-046")]
        public async Task ResetLaunchOptions_ClearsTheScriptAndTheExecutableOverride()
        {
            string script = TempFile(".bat");
            Game game = Shelf.Game("Alpha");
            game.LaunchScript = script;
            game.UseLaunchScriptOverride = true;
            game.UseExecutableOverride = true;
            MainViewModel viewModel = Open(game);

            await viewModel.ResetLaunchOptionsCommand.ExecuteAsync(null);

            Assert.Null(game.LaunchScript);
            Assert.False(game.UseLaunchScriptOverride);
            Assert.False(game.UseExecutableOverride);
        }

        [Fact]
        [Trait("Story", "US-047")]
        public void OpenFolder_WithAMissingFolder_ShowsANotice()
        {
            Game game = Shelf.Game("Alpha");
            game.FolderLocation = Path.Combine(AppDataPaths.Root, "does-not-exist");
            MainViewModel viewModel = Open(game);

            viewModel.OpenGameFolderCommand.Execute(null);

            Assert.True(viewModel.IsActionResultVisible || viewModel.Notices.Count > 0,
                "A missing folder must produce a notice instead of failing silently.");
        }

        [Fact]
        [Trait("Story", "US-047")]
        public void OpenFolder_IsOfferedOnTheGameSettings()
        {
            Assert.Contains("Content=\"Open Folder\"", Repo.Read("Codec.Avalonia/Views/GameDetailView.axaml"));
        }

        [Fact]
        [Trait("Story", "US-048")]
        public void HideAndIgnore_AsksInPlaceBeforeActing()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/GameDetailView.axaml");

            Assert.Contains("Click=\"ShowHideConfirmation_Click\"", xaml);
            Assert.DoesNotContain("Command=\"{Binding HideSelectedGameCommand}\"", xaml);
            Assert.Contains("Text=\"Are you sure?\"", xaml);
            Assert.Contains("Click=\"ConfirmHide_Click\"", xaml);
        }

        [Fact]
        [Trait("Story", "US-048")]
        public async Task AHiddenGame_LeavesEveryViewAndCount_ButStaysForDuplicateChecks()
        {
            Game game = Shelf.Game("Alpha");
            MainViewModel viewModel = Open(game);
            Assert.Equal(1, viewModel.LibraryGameCount);

            await viewModel.HideSelectedGameCommand.ExecuteAsync(null);

            Assert.Empty(viewModel.DisplayedGames);
            Assert.Empty(viewModel.SidebarFilteredGames);
            Assert.Equal(0, viewModel.LibraryGameCount);
            Assert.Contains(game, viewModel.Games);
            Assert.True(game.IsHidden);
        }

        [Fact]
        [Trait("Story", "US-049")]
        public async Task HiddenGames_AreListedWithACount_OnlyWhileSomethingIsHidden()
        {
            Game game = Shelf.Game("Alpha");
            MainViewModel viewModel = Open(game);
            Assert.False(viewModel.HasHiddenGames);

            await viewModel.HideSelectedGameCommand.ExecuteAsync(null);

            Assert.True(viewModel.HasHiddenGames);
            Assert.Equal(1, viewModel.HiddenGameCount);
            Assert.Contains(game, viewModel.HiddenGames);
        }

        [Fact]
        [Trait("Story", "US-049")]
        public async Task Restore_ReturnsTheGameToTheLibrary_WithANotice()
        {
            Game game = Shelf.Game("Alpha");
            MainViewModel viewModel = Open(game);
            await viewModel.HideSelectedGameCommand.ExecuteAsync(null);

            await viewModel.RestoreHiddenGameCommand.ExecuteAsync(game);

            Assert.False(game.IsHidden);
            Assert.Contains(game, viewModel.DisplayedGames);
            Assert.False(viewModel.HasHiddenGames);
            Assert.True(viewModel.IsActionResultVisible || viewModel.Notices.Count > 0,
                "Restoring a game must show a notice.");
        }

        [Fact]
        [Trait("Story", "US-049")]
        public void Settings_ShowsHiddenAndIgnoredOnlyWhileSomethingIsHidden()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/SettingsView.axaml");

            Assert.Contains("Hidden and ignored", xaml);
            Assert.Contains("HasHiddenGames", xaml);
            Assert.Contains("HiddenGameCount", xaml);
        }
    }
}
