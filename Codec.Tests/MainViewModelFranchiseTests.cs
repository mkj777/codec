using Codec.Infrastructure;
using Codec.Models;
using Codec.Services;
using Codec.ViewModels;
using Xunit;

namespace Codec.Tests
{
    /// <summary>
    /// The franchise overlay's filter: Mainline, Extended and All, exactly one selected, and the
    /// timeline following the choice.
    /// </summary>
    [Trait("Story", "US-034")]
    public sealed class MainViewModelFranchiseTests : IAsyncLifetime
    {
        private readonly ServiceHost _host = new();

        public ValueTask InitializeAsync() => ValueTask.CompletedTask;
        public ValueTask DisposeAsync() => _host.SteamKit.DisposeAsync();

        private MainViewModel CreateViewModel() =>
            new(_host, new InlineDispatcher(), new NoFilePicker(), new NoWindow());

        private static readonly DateTime Base = new(2000, 1, 1);

        private static FranchiseGameRef Ref(int id, int? category, int? year = 2000) =>
            new(id, $"G{id}", year.HasValue ? new DateTime(year.Value, 1, 1) : null, null, null, null, category, null);

        // 1 main, 2 main, 3 dlc, 4 expansion, 5 remake, 6 port, 7 unknown category,
        // 8 bundle, 9 mod, 10 main without a date
        private static Game GameWithSeries() => new()
        {
            Id = Guid.NewGuid(),
            Name = "Series",
            FranchiseGames = new List<FranchiseGameRef>
            {
                Ref(2, 0, 2004), Ref(1, 0, 2000), Ref(3, 1, 2001), Ref(4, 2, 2002),
                Ref(5, 8, 2010), Ref(6, 11, 2011), Ref(7, null, 2012),
                Ref(8, 3, 2003), Ref(9, 5, 2005), Ref(10, 0, null)
            }
        };

        private MainViewModel OpenOverlay(Game? game = null)
        {
            MainViewModel viewModel = CreateViewModel();
            viewModel.SelectGameCommand.Execute(game ?? GameWithSeries());
            viewModel.OpenFranchiseOverlayCommand.Execute(null);
            return viewModel;
        }

        private static int[] Ids(MainViewModel viewModel) =>
            viewModel.FranchiseTimelineItems!.Select(i => i.Entry.IgdbId).ToArray();

        [Fact]
        public void Opening_StartsOnMainlineOrderedByReleaseDate()
        {
            MainViewModel viewModel = OpenOverlay();

            Assert.True(viewModel.IsFranchiseOverlayOpen);
            Assert.Equal(0, viewModel.FranchiseFilterMode);
            Assert.Equal(new[] { 1, 2 }, Ids(viewModel));
        }

        [Fact]
        public void Extended_AddsDlcExpansionRemakeAndUnclassified_NotPortsBundlesOrMods()
        {
            MainViewModel viewModel = OpenOverlay();

            viewModel.SelectFranchiseFilterCommand.Execute(1);

            Assert.Equal(new[] { 1, 3, 4, 2, 5, 7 }, Ids(viewModel));
        }

        [Fact]
        public void All_KeepsEverythingDatedExceptBundlesAndMods()
        {
            MainViewModel viewModel = OpenOverlay();

            viewModel.SelectFranchiseFilterCommand.Execute(2);

            Assert.Equal(new[] { 1, 3, 4, 2, 5, 6, 7 }.OrderBy(x => x).ToArray(), Ids(viewModel).OrderBy(x => x).ToArray());
            Assert.Equal(7, viewModel.FranchiseTimelineItems!.Count);
        }

        [Fact]
        public void Labels_ShowTheCountOfEachFilter()
        {
            MainViewModel viewModel = OpenOverlay();

            Assert.Equal("Mainline (2)", viewModel.FranchiseMainlineLabel);
            Assert.Equal("Extended (6)", viewModel.FranchiseExtendedLabel);
            Assert.Equal("All (7)", viewModel.FranchiseAllLabel);
        }

        [Fact]
        public void Entries_AlternateAboveAndBelowFromTheFirst()
        {
            MainViewModel viewModel = OpenOverlay();
            viewModel.SelectFranchiseFilterCommand.Execute(2);

            bool[] above = viewModel.FranchiseTimelineItems!.Select(i => i.IsAbove).ToArray();

            Assert.True(above[0]);
            for (int i = 1; i < above.Length; i++)
                Assert.NotEqual(above[i - 1], above[i]);
        }

        [Fact]
        public void SelectingAFilter_NotifiesSoTheChipsCanFollow()
        {
            MainViewModel viewModel = OpenOverlay();
            var changed = new List<string?>();
            viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

            viewModel.SelectFranchiseFilterCommand.Execute(2);

            Assert.Contains(nameof(MainViewModel.FranchiseFilterMode), changed);
            Assert.Contains(nameof(MainViewModel.FranchiseTimelineItems), changed);
        }

        [Fact]
        public void SelectingTheSameFilterAgain_KeepsItSelected()
        {
            MainViewModel viewModel = OpenOverlay();
            viewModel.SelectFranchiseFilterCommand.Execute(1);

            viewModel.SelectFranchiseFilterCommand.Execute(1);

            Assert.Equal(1, viewModel.FranchiseFilterMode);
            Assert.Equal(6, viewModel.FranchiseTimelineItems!.Count);
        }

        [Fact]
        public void ReopeningAfterAnotherChoice_ResetsToMainline()
        {
            MainViewModel viewModel = OpenOverlay();
            viewModel.SelectFranchiseFilterCommand.Execute(2);
            viewModel.CloseFranchiseOverlayCommand.Execute(null);

            viewModel.OpenFranchiseOverlayCommand.Execute(null);

            Assert.Equal(0, viewModel.FranchiseFilterMode);
            Assert.Equal(new[] { 1, 2 }, Ids(viewModel));
        }

        [Fact]
        public void OpeningAnotherGamesFranchise_ResetsTheFilterAndRebuildsForThatGame()
        {
            MainViewModel viewModel = OpenOverlay();
            viewModel.SelectFranchiseFilterCommand.Execute(2);
            viewModel.BackCommand.Execute(null);
            Game other = new()
            {
                Id = Guid.NewGuid(),
                Name = "Other",
                FranchiseGames = new List<FranchiseGameRef> { Ref(100, 0, 1999), Ref(101, 1, 2001) }
            };

            viewModel.SelectGameCommand.Execute(other);
            viewModel.OpenFranchiseOverlayCommand.Execute(null);

            Assert.Equal(0, viewModel.FranchiseFilterMode);
            Assert.Equal(new[] { 100 }, Ids(viewModel));
            Assert.Equal("Mainline (1)", viewModel.FranchiseMainlineLabel);
            Assert.Equal("All (2)", viewModel.FranchiseAllLabel);
        }

        [Fact]
        public void GameWithoutFranchise_DoesNotOpenTheOverlay()
        {
            MainViewModel viewModel = CreateViewModel();
            viewModel.SelectGameCommand.Execute(new Game { Id = Guid.NewGuid(), Name = "Solo" });

            viewModel.OpenFranchiseOverlayCommand.Execute(null);

            Assert.False(viewModel.IsFranchiseOverlayOpen);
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
