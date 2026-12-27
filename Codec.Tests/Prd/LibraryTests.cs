using System.Globalization;
using System.Text.RegularExpressions;
using Codec.Models;
using Codec.Services;
using Codec.Services.Storage;
using Codec.ViewModels;
using Xunit;

namespace Codec.Tests.Prd
{
    [Collection(AppDataCollection.Name)]
    public sealed class LibraryTests : IDisposable
    {
        public LibraryTests() => Shelf.ClearStorage();

        public void Dispose() => Shelf.ClearStorage();

        private static MainViewModel ViewModelWith(params Game[] games)
        {
            MainViewModel viewModel = Shelf.CreateViewModel();
            viewModel.IsInitialLoading = false;
            foreach (Game game in games)
                viewModel.Games.Add(game);
            return viewModel;
        }

        private static string Names(MainViewModel viewModel) =>
            string.Join(",", viewModel.DisplayedGames.Select(game => game.Name));

        [Fact]
        [Trait("Story", "US-010")]
        public void Shelf_UsesA204PixelTargetAndA26PixelGap()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/LibraryView.axaml");

            Assert.Contains("controls:CoverGrid.TargetWidth=\"204\"", xaml);
            Assert.Contains("controls:CoverGrid.Gap=\"26\"", xaml);
        }

        [Fact]
        [Trait("Story", "US-010")]
        public void Covers_AreTwoByThree()
        {
            Assert.Equal(1.5, Repo.Const<double>(typeof(Controls.CoverGrid), "CoverRatio"));
        }

        [Fact]
        [Trait("Story", "US-010")]
        public void ShelfTopMargin_IsTheCaptionStripPlusEightPixels()
        {
            string library = Repo.Read("Codec.Avalonia/Views/LibraryView.axaml");
            string window = Repo.Read("Codec.Avalonia/Views/MainWindow.axaml");

            Assert.Contains("Margin=\"32,44,32,0\"", library);
            Assert.Contains("Grid Height=\"36\"", window);
        }

        [Fact]
        [Trait("Story", "US-010")]
        public void Shelf_ScrollsToTheWindowEdgeWithNoTopMask()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/LibraryView.axaml");

            Assert.Contains("Margin=\"-32,0,-32,-46\"", xaml);
            Assert.DoesNotContain("OpacityMask", xaml);
            Assert.DoesNotContain("EdgeFade", xaml);
        }

        [Fact]
        [Trait("Story", "US-010")]
        public void Shelf_ShowsNoTitlesUnderCoversAndNoContinueHero()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/LibraryView.axaml");

            Assert.DoesNotContain("Text=\"{Binding Name}\"", xaml);
            Assert.DoesNotContain("Continue", xaml);
        }

        [Fact]
        [Trait("Story", "US-010")]
        public void WideArtwork_IsLetterboxedWhole()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/LibraryView.axaml");

            Assert.Contains("Stretch=\"Uniform\"", xaml);
        }

        [Fact]
        [Trait("Story", "US-011")]
        public void CoverHover_ScalesTo1055Over300Ms_AndPressSettlesTo1015()
        {
            string xaml = Repo.Read("Codec.Avalonia/Styles/Library.axaml");

            Assert.Contains("scale(1.055)", xaml);
            Assert.Contains("scale(1.015)", xaml);
            Assert.Matches("(?s)TransformOperationsTransition Property=\"RenderTransform\" Duration=\"0:0:0.3\"", xaml);
        }

        [Fact]
        [Trait("Story", "US-011")]
        public void HoveredCover_IsNotClippedAtTheShelfEdges()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/LibraryView.axaml");

            Assert.Contains("ClipToBounds=\"False\"", xaml);
        }

        [Fact]
        [Trait("Story", "US-012")]
        public void UninstalledCover_RestsInGreyscale()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/LibraryView.axaml");

            Assert.Contains("Grayscale=\"{Binding IsNotInstalled}\"", xaml);
            Assert.True(Shelf.Game("Plain", installed: false).IsNotInstalled);
        }

        [Fact]
        [Trait("Story", "US-012")]
        public void InstallStates_RefreshInTheBackgroundAfterLaunch()
        {
            string source = Repo.Read("Codec.Avalonia/ViewModels/MainViewModel.cs");

            Assert.Contains("RunMaintenanceStepAsync(\"install states\", RefreshInstallStatesAsync)", source);
        }

        [Fact]
        [Trait("Story", "US-013")]
        public void ViewFilter_StartsOnInstalled_AndIsNotRemembered()
        {
            MainViewModel viewModel = Shelf.CreateViewModel();

            Assert.Equal(1, viewModel.LibraryTab);
            Assert.DoesNotContain(
                typeof(AppSettings).GetProperties(),
                property => property.Name.Contains("Tab", StringComparison.OrdinalIgnoreCase) ||
                            property.Name.Contains("View", StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        [Trait("Story", "US-013")]
        public void ViewFilter_OffersAllInstalledAndRecent()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/MainWindow.axaml");

            Assert.Contains("All", xaml);
            Assert.Contains("Installed", xaml);
            Assert.Contains("Recent", xaml);
        }

        [Fact]
        [Trait("Story", "US-013")]
        public void Installed_ShowsOnlyInstalledGames()
        {
            MainViewModel viewModel = ViewModelWith(Shelf.Game("Alpha"), Shelf.Game("Bravo", installed: false));

            Assert.Equal("Alpha", Names(viewModel));
        }

        [Fact]
        [Trait("Story", "US-013")]
        public async Task Installed_SearchFindsAnUninstalledGame()
        {
            MainViewModel viewModel = ViewModelWith(Shelf.Game("Alpha"), Shelf.Game("Bravo", installed: false));

            viewModel.SearchText = "bravo";
            await Shelf.UntilAsync(() => viewModel.DisplayedGames.Any(game => game.Name == "Bravo"));
        }

        [Fact]
        [Trait("Story", "US-013")]
        public void All_ShowsEveryGame()
        {
            MainViewModel viewModel = ViewModelWith(Shelf.Game("Alpha"), Shelf.Game("Bravo", installed: false));

            viewModel.LibraryTab = 0;

            Assert.Equal("Alpha,Bravo", Names(viewModel));
        }

        [Fact]
        [Trait("Story", "US-014")]
        public void Recent_ShowsAtMostTwelveGames_TheLatestPlayedOnes()
        {
            DateTime now = DateTime.UtcNow;
            Game[] games = Enumerable.Range(0, 15)
                .Select(index => Shelf.Game($"Game {index:00}", lastPlayedUtc: now.AddHours(-index)))
                .ToArray();
            MainViewModel viewModel = ViewModelWith(games);

            viewModel.LibraryTab = 2;

            Assert.Equal(12, viewModel.DisplayedGames.Count);
            Assert.DoesNotContain(viewModel.DisplayedGames, game => game.Name is "Game 12" or "Game 13" or "Game 14");
        }

        [Fact]
        [Trait("Story", "US-014")]
        public void Recent_ListsTheNewestPlayedGameFirst()
        {
            DateTime now = DateTime.UtcNow;
            MainViewModel viewModel = ViewModelWith(
                Shelf.Game("Alpha", lastPlayedUtc: now.AddDays(-3)),
                Shelf.Game("Bravo", lastPlayedUtc: now.AddDays(-1)),
                Shelf.Game("Charlie", lastPlayedUtc: now.AddDays(-2)));

            viewModel.LibraryTab = 2;

            Assert.Equal("Bravo,Charlie,Alpha", Names(viewModel));
        }

        [Fact]
        [Trait("Story", "US-014")]
        public void Recent_NeverShowsAGameThatWasNotPlayed_HoweverNewItIs()
        {
            MainViewModel viewModel = ViewModelWith(
                Shelf.Game("Played", lastPlayedUtc: DateTime.UtcNow.AddDays(-30)),
                Shelf.Game("Fresh", dateAdded: DateTime.Now));

            viewModel.LibraryTab = 2;

            Assert.Equal("Played", Names(viewModel));
        }

        [Fact]
        [Trait("Story", "US-014")]
        public void Recent_WithNoPlayedGames_ShowsTheEmptyViewWithItsText()
        {
            MainViewModel viewModel = ViewModelWith(Shelf.Game("Fresh"));

            viewModel.LibraryTab = 2;

            Assert.True(viewModel.IsEmptyViewVisible);
            Assert.Equal("No recents.", viewModel.EmptyViewText);
            Assert.False(viewModel.IsEmptyLibraryVisible);
        }

        [Fact]
        [Trait("Story", "US-014")]
        public async Task Recent_EmptyView_StaysAwayForASearchAndForASourceFilter()
        {
            MainViewModel viewModel = ViewModelWith(
                Shelf.Game("Fresh", source: "Steam"),
                Shelf.Game("Other", source: "Epic Games"));
            viewModel.LibraryTab = 2;
            Assert.True(viewModel.IsEmptyViewVisible);

            viewModel.SelectedImportFilter = "Epic Games";
            Assert.False(viewModel.IsEmptyViewVisible);

            viewModel.SelectedImportFilter = null;
            viewModel.SearchText = "nothing like this";
            await Shelf.UntilAsync(() => !viewModel.IsEmptyViewVisible);
        }

        [Fact]
        [Trait("Story", "US-014")]
        public void Recent_ReadsPlayHistoryFromBothSources()
        {
            string detail = Repo.Read("Codec.Avalonia/ViewModels/MainViewModel.Detail.cs");
            string steam = Repo.Read("Codec.Core/Services/Steam/SteamLibraryService.cs") +
                           Repo.Read("Codec.Avalonia/ViewModels/MainViewModel.Steam.cs");

            Assert.Contains("SelectedGame.LastPlayedUtc = DateTime.UtcNow", detail);
            Assert.Contains("LastPlayedUtc", steam);
        }

        [Fact]
        [Trait("Story", "US-014a")]
        public void Installed_WithNothingInstalled_ShowsTheWinkingText()
        {
            MainViewModel viewModel = ViewModelWith(Shelf.Game("Alpha", installed: false));

            Assert.True(viewModel.IsEmptyViewVisible);
            Assert.Equal("None installed! Wow, do you even need me?", viewModel.EmptyViewText);
            Assert.False(viewModel.IsEmptyLibraryVisible);
        }

        [Fact]
        [Trait("Story", "US-014a")]
        public void Installed_WithInstalledGames_ShowsNoEmptyView()
        {
            MainViewModel viewModel = ViewModelWith(Shelf.Game("Alpha"));

            Assert.False(viewModel.IsEmptyViewVisible);
        }

        [Fact]
        [Trait("Story", "US-014a")]
        public void Installed_EmptyView_StaysAwayForASourceFilterAndWhileLoading()
        {
            MainViewModel viewModel = ViewModelWith(
                Shelf.Game("Alpha", installed: false, source: "Steam"),
                Shelf.Game("Bravo", installed: false, source: "Epic Games"));
            Assert.True(viewModel.IsEmptyViewVisible);

            viewModel.SelectedImportFilter = "Epic Games";
            Assert.False(viewModel.IsEmptyViewVisible);

            viewModel.SelectedImportFilter = null;
            viewModel.IsInitialLoading = true;
            Assert.False(viewModel.IsEmptyViewVisible);
        }

        [Fact]
        [Trait("Story", "US-014a")]
        public void EmptyView_ShowsTheSleepingMascotAndTheText_WithoutTheEmptyLibraryActions()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/LibraryView.axaml");
            Match panel = Regex.Match(xaml, "(?s)<StackPanel[^>]*Reveal\\.IsOpen=\"\\{Binding IsEmptyViewVisible\\}\".*?</StackPanel>");

            Assert.True(panel.Success);
            Assert.Contains("shrimpSleep", panel.Value);
            Assert.Contains("EmptyViewText", panel.Value);
            Assert.DoesNotContain("Add games", panel.Value);
            Assert.DoesNotContain("Scan a folder", panel.Value);
        }

        [Theory]
        [InlineData(0, "Alpha,Bravo,Charlie")]
        [InlineData(1, "Charlie,Bravo,Alpha")]
        [InlineData(2, "Charlie,Bravo,Alpha")]
        [InlineData(3, "Alpha,Bravo,Charlie")]
        [InlineData(4, "Charlie,Bravo,Alpha")]
        [InlineData(5, "Alpha,Bravo,Charlie")]
        [Trait("Story", "US-015")]
        public void Sort_OffersAlphabeticSizeAndDateAddedInBothDirections(int sortIndex, string expected)
        {
            DateTime now = DateTime.Now;
            MainViewModel viewModel = ViewModelWith(
                Shelf.Game("Alpha", folderSize: 10, dateAdded: now.AddDays(-3)),
                Shelf.Game("Bravo", folderSize: 20, dateAdded: now.AddDays(-2)),
                Shelf.Game("Charlie", folderSize: 30, dateAdded: now.AddDays(-1)));

            viewModel.SelectedSortIndex = sortIndex;

            Assert.Equal(expected, Names(viewModel));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        [Trait("Story", "US-015")]
        public void Favourites_SortFirstInEveryOrder(int sortIndex)
        {
            MainViewModel viewModel = ViewModelWith(
                Shelf.Game("Alpha", folderSize: 30),
                Shelf.Game("Bravo", folderSize: 20),
                Shelf.Game("Zulu", folderSize: 10, favourite: true));

            viewModel.SelectedSortIndex = sortIndex;

            Assert.Equal("Zulu", viewModel.DisplayedGames[0].Name);
        }

        [Fact]
        [Trait("Story", "US-015")]
        public async Task Sort_IsSavedInSettings_AndRestoredAtLaunch()
        {
            MainViewModel viewModel = Shelf.CreateViewModel(out ServiceHost host);

            viewModel.SelectedSortIndex = 3;
            await host.AppSettings.FlushAsync();

            Assert.Equal(3, new AppSettingsService().Load().SelectedSortIndex);

            var restored = Shelf.CreateViewModel();
            await restored.LoadLibraryAsync();
            Assert.Equal(3, restored.SelectedSortIndex);
        }

        [Fact]
        [Trait("Story", "US-015")]
        public void Sort_UsesLucideArrows()
        {
            MainViewModel viewModel = Shelf.CreateViewModel();

            viewModel.SelectedSortIndex = 0;
            Assert.Equal(Lucide.Avalonia.LucideIconKind.ArrowDown, viewModel.SortArrowKind);
            viewModel.SelectedSortIndex = 1;
            Assert.Equal(Lucide.Avalonia.LucideIconKind.ArrowUp, viewModel.SortArrowKind);
        }

        [Fact]
        [Trait("Story", "US-016")]
        public void SourceFilter_ListsTheSourcesPresentAsChips()
        {
            MainViewModel viewModel = ViewModelWith(
                Shelf.Game("Alpha", source: "Steam"),
                Shelf.Game("Bravo", source: "Epic Games"),
                Shelf.Game("Charlie", source: "Riot Games"),
                Shelf.Game("Delta", source: "Heuristic Scan"));

            Assert.Equal(
                ["Epic Games", "Heuristic Scan", "Riot Games", "Steam"],
                viewModel.AvailableImportSources.Select(item => item.Name).OrderBy(name => name));
            Assert.True(viewModel.HasMultipleImportSources);
        }

        [Fact]
        [Trait("Story", "US-016")]
        public void SourceFilter_IsAbsentWithASingleSource()
        {
            MainViewModel viewModel = ViewModelWith(Shelf.Game("Alpha"), Shelf.Game("Bravo"));

            Assert.False(viewModel.HasMultipleImportSources);
        }

        [Fact]
        [Trait("Story", "US-016")]
        public void SourceFilter_ShowsOnlyTheChosenSource()
        {
            MainViewModel viewModel = ViewModelWith(
                Shelf.Game("Alpha", source: "Steam"),
                Shelf.Game("Bravo", source: "Epic Games"));

            viewModel.SelectedImportFilter = "Epic Games";

            Assert.Equal("Bravo", Names(viewModel));
        }

        [Fact]
        [Trait("Story", "US-017")]
        public void FilterPopup_HoldsViewSortAndSource_BesideTheSearch()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/MainWindow.axaml");

            Assert.Contains("Kind=\"SlidersHorizontal\"", xaml);
            Assert.Matches("(?s)<Popup PlacementTarget=\"\\{Binding #FilterToggle\\}\".*?Text=\"View\".*?Text=\"Sort\".*?Text=\"Source\".*?</Popup>", xaml);
        }

        [Fact]
        [Trait("Story", "US-017")]
        public void FilterButton_RoundsLikeTheSearchField()
        {
            string window = Repo.Read("Codec.Avalonia/Views/MainWindow.axaml");
            string controls = Repo.Read("Codec.Avalonia/Styles/Controls.axaml");

            Assert.Matches("(?s)x:Name=\"FilterToggle\".*?CornerRadius=\"\\{DynamicResource CodecRadiusMedium\\}\"", window);
            Assert.Matches("(?s)TextBox\\.rail-search\">.*?CornerRadius\" Value=\"\\{DynamicResource CodecRadiusMedium\\}", controls);
        }

        [Fact]
        [Trait("Story", "US-017")]
        public void Library_CarriesNothingThatFiltersOrOrdersTheShelf()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/LibraryView.axaml");

            Assert.DoesNotContain("SelectedSortIndex", xaml);
            Assert.DoesNotContain("LibraryTab", xaml);
            Assert.DoesNotContain("SelectedImportFilter", xaml);
            Assert.DoesNotContain("AvailableImportSources", xaml);
        }

        [Fact]
        [Trait("Story", "US-018")]
        public void Summary_ReadsCountAndSizeOnOneLine()
        {
            MainViewModel viewModel = ViewModelWith(
                Shelf.Game("Alpha", folderSize: 1024L * 1024 * 1024 * 2),
                Shelf.Game("Bravo", folderSize: 1024L * 1024 * 1024 * 3 / 2));

            Assert.Equal("2 games, 3.5 GB", viewModel.LibrarySummaryText);
        }

        [Fact]
        [Trait("Story", "US-018")]
        public void Summary_UsesADotAsTheDecimalSeparator_OnAGermanSystem()
        {
            CultureInfo previous = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                MainViewModel viewModel = ViewModelWith(Shelf.Game("Alpha", folderSize: 1024L * 1024 * 1024 * 3 / 2));

                Assert.Equal("1 game, 1.5 GB", viewModel.LibrarySummaryText);
            }
            finally
            {
                CultureInfo.CurrentCulture = previous;
            }
        }

        [Fact]
        [Trait("Story", "US-018")]
        public void Summary_SitsInsideTheScrollingShelf()
        {
            var document = Repo.Xml("Codec.Avalonia/Views/LibraryView.axaml");
            System.Xml.Linq.XElement summary = document.Descendants()
                .Single(element => (string?)element.Attribute("Text") == "{Binding LibrarySummaryText}");

            Assert.Contains(summary.Ancestors(), element => element.Name.LocalName == "ScrollViewer");
        }

        [Fact]
        [Trait("Story", "US-019")]
        public void EmptyLibrary_ShowsTheMascotTheTextAndBothActions()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/LibraryView.axaml");
            MainViewModel viewModel = Shelf.CreateViewModel();
            viewModel.IsInitialLoading = false;

            Assert.True(viewModel.IsEmptyLibraryVisible);
            Assert.Contains("Nothing here yet.", xaml);
            Assert.Contains("Add games", xaml);
            Assert.Contains("Scan a folder", xaml);
            Assert.Contains("shrimpSleep", xaml);
        }

        [Fact]
        [Trait("Story", "US-019")]
        public void EmptyLibrary_IsNotShownWhileTheLibraryLoads()
        {
            MainViewModel viewModel = Shelf.CreateViewModel();

            Assert.True(viewModel.IsInitialLoading);
            Assert.False(viewModel.IsEmptyLibraryVisible);
        }

        [Fact]
        [Trait("Story", "US-019")]
        public void RailMascot_HidesWhileTheLibraryIsEmpty()
        {
            MainViewModel viewModel = Shelf.CreateViewModel();
            string xaml = Repo.Read("Codec.Avalonia/Views/MainWindow.axaml");

            Assert.False(viewModel.HasGames);
            Assert.Matches("(?s)<Image Grid.Row=\"3\".*?IsVisible=\"\\{Binding HasGames\\}\"", xaml);
        }

        [Fact]
        [Trait("Story", "US-020")]
        public async Task ToggleFavourite_FlipsTheMark_AndSavesItInTheLibrary()
        {
            Game game = Shelf.Game("Alpha");
            MainViewModel viewModel = ViewModelWith(game);

            await viewModel.ToggleFavoriteCommand.ExecuteAsync(game);

            Assert.True(game.IsFavorite);
            var saved = await new LibraryStorageService().LoadAsync();
            Assert.True(saved.Single(candidate => candidate.Id == game.Id).IsFavorite);

            await viewModel.ToggleFavoriteCommand.ExecuteAsync(game);
            Assert.False(game.IsFavorite);
        }

        [Fact]
        [Trait("Story", "US-020")]
        public async Task Favourite_SortsFirst_AndCarriesItsMarkInTheRail()
        {
            Game alpha = Shelf.Game("Alpha");
            Game zulu = Shelf.Game("Zulu");
            MainViewModel viewModel = ViewModelWith(alpha, zulu);

            await viewModel.ToggleFavoriteCommand.ExecuteAsync(zulu);

            Assert.Equal("Zulu", viewModel.DisplayedGames[0].Name);
            Assert.Equal("Zulu", viewModel.SidebarFilteredGames[0].Name);
            string rail = Repo.Read("Codec.Avalonia/Views/MainWindow.axaml");
            Assert.Contains("IsFavorite", rail);
        }

        [Fact]
        [Trait("Story", "US-020")]
        public void RightClick_IsTheOnlyWayToFavourite_AndOpensTheOwnMenuAtThePointer()
        {
            string menu = Repo.Read("Codec.Avalonia/Views/GameContextMenu.axaml");
            string window = Repo.Read("Codec.Avalonia/Views/MainWindow.axaml");
            string library = Repo.Read("Codec.Avalonia/Views/LibraryView.axaml");
            string detail = Repo.Read("Codec.Avalonia/Views/GameDetailView.axaml");

            Assert.Contains("Add to favourites", menu);
            Assert.Contains("Remove from favourites", menu);
            Assert.Contains("Placement=\"Pointer\"", window);
            Assert.DoesNotContain("ToggleFavorite", library);
            Assert.DoesNotContain("ToggleFavorite", detail);
            Assert.DoesNotContain("ToggleFavorite", window.Replace("GameMenu", ""));
        }

        [Fact]
        [Trait("Story", "US-020")]
        public void ContextMenu_DoesNotOpenUnderAModal_AndRailRightClickDoesNotCollapseTheRail()
        {
            string code = Repo.Read("Codec.Avalonia/Views/MainWindow.axaml.cs");

            Assert.Matches("(?s)OnContextRequested.*?IsAnyModalOpen", code);
            Assert.Contains("IsInsideRailItem", code);
        }

        [Fact]
        [Trait("Story", "US-020")]
        public void ContextMenu_ClosesOnOutsideClick()
        {
            string window = Repo.Read("Codec.Avalonia/Views/MainWindow.axaml");

            Assert.Matches("(?s)<Popup x:Name=\"GameMenu\".*?IsLightDismissEnabled=\"True\"", window);
        }
    }
}
