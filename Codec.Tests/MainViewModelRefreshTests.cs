using System.Reflection;
using Codec.Infrastructure;
using Codec.Models;
using Codec.Services;
using Codec.ViewModels;
using Xunit;

namespace Codec.Tests
{
    /// <summary>
    /// Library refreshes must not move the search selection, and an install check must not
    /// write back over what a scan or sync changed while the disk was read.
    /// </summary>
    [Trait("Story", "US-023")]
    [Trait("Story", "US-091")]
    public sealed class MainViewModelRefreshTests
    {
        static MainViewModelRefreshTests()
        {
            Velopack.VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
        }

        private static MainViewModel CreateViewModel(IUiDispatcher? dispatcher = null) =>
            new(new ServiceHost(), dispatcher ?? new HookDispatcher(), new NoFilePicker(), new NoWindow());

        // A game only reaches the shelf once its cover is a file on disk.
        private static Game ShelfGame(string name)
        {
            string cover = Path.Combine(TestAppData.Root, Guid.NewGuid().ToString("N") + ".png");
            File.WriteAllBytes(cover, [0]);
            return new Game { Id = Guid.NewGuid(), Name = name, LibraryCapsuleCache = cover };
        }

        private static async Task WaitUntilAsync(Func<bool> condition)
        {
            for (int i = 0; i < 100 && !condition(); i++)
                await Task.Delay(20);
            Assert.True(condition());
        }

        [Fact]
        public async Task Search_SelectsTheFirstResult_ButALibraryRefreshKeepsTheSelection()
        {
            MainViewModel viewModel = CreateViewModel();
            Game alpha = ShelfGame("Alpha One");
            Game beta = ShelfGame("Alpha Two");
            viewModel.Games.Add(alpha);
            viewModel.Games.Add(beta);

            viewModel.SearchText = "alpha";
            await WaitUntilAsync(() => viewModel.SidebarSelectedItem != null);
            Assert.Same(alpha, viewModel.SidebarSelectedItem);

            // The player moves on to the second result, then the library refreshes.
            viewModel.SidebarSelectedItem = beta;
            viewModel.Games.Add(ShelfGame("Alpha Three"));

            Assert.Same(beta, viewModel.SidebarSelectedItem);
        }

        [Fact]
        public async Task LibraryRefresh_DoesNotOpenOrRevealTheFirstResult()
        {
            MainViewModel viewModel = CreateViewModel();
            Game alpha = ShelfGame("Alpha One");
            Game beta = ShelfGame("Alpha Two");
            viewModel.Games.Add(alpha);
            viewModel.Games.Add(beta);
            viewModel.SearchText = "alpha";
            await WaitUntilAsync(() => viewModel.SidebarSelectedItem != null);

            viewModel.SelectGameCommand.Execute(beta);
            Assert.Same(beta, viewModel.SelectedGame);

            viewModel.Games.Add(ShelfGame("Alpha Three"));

            Assert.Same(beta, viewModel.SelectedGame);
            Assert.Same(beta, viewModel.SidebarSelectedItem);
        }

        [Fact]
        public async Task InstallCheck_DoesNotWriteBackOverAChangeMadeWhileItRan()
        {
            var dispatcher = new HookDispatcher();
            MainViewModel viewModel = CreateViewModel(dispatcher);
            string missing = Path.Combine(TestAppData.Root, "gone", "game.exe");
            Game game = new()
            {
                Id = Guid.NewGuid(),
                Name = "Moved",
                Executable = missing,
                FolderLocation = Path.GetDirectoryName(missing)!,
                IsInstalled = true
            };
            viewModel.Games.Add(game);

            // The first apply step runs after the disk was read: a scan changes the game there.
            bool installedAfterFirstApply = false;
            int calls = 0;
            dispatcher.BeforeInvoke = () =>
            {
                calls++;
                if (calls == 2)
                    game.FolderLocation = Path.Combine(TestAppData.Root, "elsewhere");
                if (calls == 3)
                    installedAfterFirstApply = game.IsInstalled;
            };

            await RefreshInstallStatesAsync(viewModel);

            // The stale answer was not applied; the check ran again and then applied its own.
            Assert.True(installedAfterFirstApply);
            Assert.False(game.IsInstalled);
        }

        [Fact]
        public async Task InstallCheck_RequestedWhileOneRuns_RunsOnceMore()
        {
            var dispatcher = new HookDispatcher();
            MainViewModel viewModel = CreateViewModel(dispatcher);
            string missing = Path.Combine(TestAppData.Root, "gone2", "game.exe");
            Game game = new()
            {
                Id = Guid.NewGuid(),
                Name = "Removed",
                Executable = missing,
                FolderLocation = Path.GetDirectoryName(missing)!,
                IsInstalled = true
            };
            viewModel.Games.Add(game);

            Task? nested = null;
            int snapshots = 0;
            dispatcher.BeforeInvoke = () =>
            {
                // The first run's snapshot step: ask again while this run holds the gate.
                if (++snapshots == 1)
                    nested = RefreshInstallStatesAsync(viewModel);
            };

            await RefreshInstallStatesAsync(viewModel);
            await nested!;

            // Two full runs: snapshot and apply each.
            Assert.True(snapshots >= 3);
            Assert.False(game.IsInstalled);
        }

        private static Task RefreshInstallStatesAsync(MainViewModel viewModel)
        {
            MethodInfo method = typeof(MainViewModel).GetMethod(
                "RefreshInstallStatesAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            return (Task)method.Invoke(viewModel, null)!;
        }

        private sealed class HookDispatcher : IUiDispatcher
        {
            public Action? BeforeInvoke { get; set; }
            public bool CheckAccess => true;
            public void Post(Action action, UiDispatchPriority priority = UiDispatchPriority.Normal) => action();

            public Task InvokeAsync(Action action, UiDispatchPriority priority = UiDispatchPriority.Normal)
            {
                BeforeInvoke?.Invoke();
                action();
                return Task.CompletedTask;
            }

            public Task<T> InvokeAsync<T>(Func<T> action, UiDispatchPriority priority = UiDispatchPriority.Normal)
            {
                BeforeInvoke?.Invoke();
                return Task.FromResult(action());
            }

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
