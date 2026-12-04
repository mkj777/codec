using Codec.Infrastructure;
using Codec.Models;
using Codec.Services;
using Codec.ViewModels;
using Xunit;

namespace Codec.Tests
{
    /// <summary>
    /// A closed surface keeps the data it showed, because it is still on screen while it fades.
    /// Closing flips the open flag only; the next open replaces the data.
    /// </summary>
    public sealed class MainViewModelClosingTests : IAsyncLifetime
    {
        // ServiceHost resolves every path through AppDataPaths, which TestAppData has redirected
        // to a temp folder before any test runs. xunit builds one instance of this class per test.
        private readonly ServiceHost _host = new();

        public ValueTask InitializeAsync() => ValueTask.CompletedTask;

        // ServiceHost itself is not disposable; SteamKitService is the one service that is.
        public ValueTask DisposeAsync() => _host.SteamKit.DisposeAsync();

        private MainViewModel CreateViewModel() =>
            new(_host, new InlineDispatcher(), new NoFilePicker(), new NoWindow());

        private static Game OwnedSteamGame() => new()
        {
            Id = Guid.NewGuid(),
            Name = "Owned",
            SteamID = 10,
            ImportedFrom = "Steam",
            IsSteamOwned = true,
            IsInstalled = false
        };

        private static Game PlainGame() => new() { Id = Guid.NewGuid(), Name = "Plain" };

        [Fact]
        public void Back_KeepsSelectedGameAndOnlyClosesDetails()
        {
            MainViewModel viewModel = CreateViewModel();
            Game game = OwnedSteamGame();
            viewModel.SelectGameCommand.Execute(game);

            viewModel.BackCommand.Execute(null);

            Assert.False(viewModel.IsDetailsVisible);
            Assert.Same(game, viewModel.SelectedGame);
        }

        [Fact]
        public void Back_LeavesThePlayLabelAsItWas()
        {
            MainViewModel viewModel = CreateViewModel();
            viewModel.SelectGameCommand.Execute(OwnedSteamGame());
            string text = viewModel.PlayButtonText;
            string toolTip = viewModel.PlayButtonToolTip;
            string glyph = viewModel.PlayButtonGlyph;

            viewModel.BackCommand.Execute(null);

            Assert.Equal("INSTALL", text);
            Assert.Equal(text, viewModel.PlayButtonText);
            Assert.Equal(toolTip, viewModel.PlayButtonToolTip);
            Assert.Equal(glyph, viewModel.PlayButtonGlyph);
        }

        [Fact]
        public void Back_StopsThePlayCommandEvenThoughTheButtonStillShowsTheGame()
        {
            MainViewModel viewModel = CreateViewModel();
            viewModel.SelectGameCommand.Execute(OwnedSteamGame());
            Assert.True(viewModel.PlayGameCommand.CanExecute(null));

            viewModel.BackCommand.Execute(null);

            Assert.True(viewModel.CanPlaySelectedGame);
            Assert.False(viewModel.PlayGameCommand.CanExecute(null));
        }

        [Fact]
        public void Back_ClosesTheOverlaysAndSettingsPanel()
        {
            MainViewModel viewModel = CreateViewModel();
            viewModel.SelectGameCommand.Execute(PlainGame());
            viewModel.OpenGameSettingsCommand.Execute(null);
            viewModel.OpenMediaOverlayCommand.Execute(null);

            viewModel.BackCommand.Execute(null);

            Assert.False(viewModel.IsGameSettingsOpen);
            Assert.False(viewModel.IsMediaOverlayOpen);
            Assert.False(viewModel.IsFranchiseOverlayOpen);
        }

        [Fact]
        public void OpeningAnotherGame_ReplacesTheRetainedOneBeforeDetailsShows()
        {
            MainViewModel viewModel = CreateViewModel();
            Game first = OwnedSteamGame();
            Game second = PlainGame();
            viewModel.SelectGameCommand.Execute(first);
            viewModel.BackCommand.Execute(null);

            var order = new List<string>();
            viewModel.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(MainViewModel.SelectedGame))
                    order.Add("game");
                else if (e.PropertyName == nameof(MainViewModel.IsDetailsVisible))
                    order.Add("open");
            };

            viewModel.SelectGameCommand.Execute(second);

            Assert.Same(second, viewModel.SelectedGame);
            Assert.True(viewModel.IsDetailsVisible);
            Assert.Equal(new[] { "game", "open" }, order);
            Assert.Equal("MISSING", viewModel.PlayButtonText);
        }

        [Fact]
        public void ClosedDetails_IgnoreDetailsOnlyCommandsOnTheRetainedGame()
        {
            MainViewModel viewModel = CreateViewModel();
            viewModel.SelectGameCommand.Execute(PlainGame());
            viewModel.BackCommand.Execute(null);

            viewModel.OpenMediaOverlayCommand.Execute(null);
            viewModel.OpenFranchiseOverlayCommand.Execute(null);

            Assert.False(viewModel.IsMediaOverlayOpen);
            Assert.False(viewModel.IsFranchiseOverlayOpen);
        }

        [Fact]
        public async Task HidingTheOpenGame_KeepsItOnThePageForTheExit()
        {
            MainViewModel viewModel = CreateViewModel();
            Game game = PlainGame();
            viewModel.Games.Add(game);
            viewModel.SelectGameCommand.Execute(game);

            await viewModel.HideSelectedGameCommand.ExecuteAsync(null);

            Assert.True(game.IsHidden);
            Assert.False(viewModel.IsDetailsVisible);
            Assert.Same(game, viewModel.SelectedGame);
        }

        private sealed class InlineDispatcher : IUiDispatcher
        {
            public bool CheckAccess => true;
            public void Post(Action action, UiDispatchPriority priority = UiDispatchPriority.Normal) => action();
            public Task InvokeAsync(Action action, UiDispatchPriority priority = UiDispatchPriority.Normal)
            {
                action();
                return Task.CompletedTask;
            }

            public Task<T> InvokeAsync<T>(Func<T> action, UiDispatchPriority priority = UiDispatchPriority.Normal) =>
                Task.FromResult(action());

            public Task InvokeAsync(Func<Task> action, UiDispatchPriority priority = UiDispatchPriority.Normal) => action();
        }

        private sealed class NoFilePicker : IFilePickerService
        {
            public Task<string?> PickExecutableAsync(string? initialDirectory = null) => Task.FromResult<string?>(null);
            public Task<string?> PickLaunchScriptAsync(string? initialDirectory = null) => Task.FromResult<string?>(null);
        }

        private sealed class NoWindow : IWindowService
        {
            public void HideMainWindow() { }
            public void ShowMainWindow() { }
            public void CloseApplication() { }
            public Task OpenExternalUriAsync(Uri uri) => Task.CompletedTask;
        }
    }
}
