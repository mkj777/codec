using System.Text.RegularExpressions;
using Codec.Models;
using Codec.Services;
using Codec.Services.Storage;
using Codec.ViewModels;
using Codec.Views;
using Xunit;

namespace Codec.Tests.Prd
{
    [Collection(AppDataCollection.Name)]
    public sealed class RailAndDetailsTests : IDisposable
    {
        public RailAndDetailsTests() => Shelf.ClearStorage();

        public void Dispose() => Shelf.ClearStorage();

        private static MainViewModel ViewModelWith(params Game[] games)
        {
            MainViewModel viewModel = Shelf.CreateViewModel();
            viewModel.IsInitialLoading = false;
            foreach (Game game in games)
                viewModel.Games.Add(game);
            return viewModel;
        }

        [Fact]
        [Trait("Story", "US-021")]
        public void Rail_HoldsBrandSearchListMascotAndOptions_InThatOrder_WithoutAddOrScan()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/MainWindow.axaml");

            Assert.Contains("RowDefinitions=\"Auto,Auto,*,Auto,Auto\"", xaml);
            Assert.Matches("(?s)Text=\"Codec\".*?Grid.Row=\"1\".*?x:Name=\"SearchBox\".*?Grid.Row=\"2\".*?x:Name=\"RailList\".*?<Image Grid.Row=\"3\".*?Grid.Row=\"4\".*?Text=\"Options\"", xaml);
            Assert.DoesNotContain("Text=\"Add\"", xaml);
            Assert.DoesNotContain("Text=\"Scan\"", xaml);
        }

        [Fact]
        [Trait("Story", "US-021")]
        public void RailRow_ShowsIconOrCoverCropOrPlaceholder_AndTruncatesTheName()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/MainWindow.axaml");
            Game game = Shelf.Game("Alpha");

            Assert.Contains("ShowsRailIconPlaceholder", xaml);
            Assert.Contains("RailIconCover", xaml);
            Assert.Contains("TextTrimming=\"CharacterEllipsis\"", xaml);
            Assert.Contains("MaxLines=\"1\"", xaml);
            Assert.True(game.ShowsRailIconPlaceholder == false);
        }

        [Fact]
        [Trait("Story", "US-021")]
        public void RailList_FadesOutAtItsBottomEdge()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/MainWindow.axaml");

            Assert.Contains("controls:EdgeFade.Bottom=\"40\"", xaml);
        }

        [Fact]
        [Trait("Story", "US-021")]
        public void OpeningAGame_MarksItInTheRail_FromTheShelfAndFromTheRail()
        {
            Game alpha = Shelf.Game("Alpha");
            Game bravo = Shelf.Game("Bravo");
            MainViewModel viewModel = ViewModelWith(alpha, bravo);

            viewModel.SelectGameCommand.Execute(alpha);
            Assert.Same(alpha, viewModel.SidebarSelectedItem);

            viewModel.SelectGameFromRailCommand.Execute(bravo);
            Assert.Same(bravo, viewModel.SidebarSelectedItem);
        }

        [Fact]
        [Trait("Story", "US-022")]
        public void RailRows_AnimateNothingPerRow()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/MainWindow.axaml");
            Match template = Regex.Match(xaml, "(?s)<ListBox\\.ItemTemplate>.*?</ListBox\\.ItemTemplate>");

            Assert.True(template.Success);
            Assert.DoesNotContain("Transition", template.Value);
            Assert.DoesNotContain("Animation", template.Value);
        }

        [Fact]
        [Trait("Story", "US-023")]
        public async Task Search_IsFuzzy_AndFiltersRailAndShelf()
        {
            MainViewModel viewModel = ViewModelWith(Shelf.Game("Hades"), Shelf.Game("Celeste"));

            viewModel.SearchText = "hadse";
            await Shelf.UntilAsync(() => viewModel.DisplayedGames.Count == 1);

            Assert.Equal("Hades", viewModel.DisplayedGames[0].Name);
            Assert.Equal("Hades", viewModel.SidebarFilteredGames.Single().Name);
        }

        [Fact]
        [Trait("Story", "US-023")]
        public async Task Search_IsDebounced()
        {
            MainViewModel viewModel = ViewModelWith(Shelf.Game("Hades"), Shelf.Game("Celeste"));

            viewModel.SearchText = "hades";

            Assert.Equal(2, viewModel.SidebarFilteredGames.Count);
            await Shelf.UntilAsync(() => viewModel.SidebarFilteredGames.Count == 1);
        }

        [Fact]
        [Trait("Story", "US-023")]
        public async Task SearchWithoutAMatch_SaysNothingFound_AndAnEmptyLibrarySaysNoGamesYet()
        {
            MainViewModel viewModel = ViewModelWith(Shelf.Game("Hades"));

            viewModel.SearchText = "zzzzzz";
            await Shelf.UntilAsync(() => viewModel.IsSidebarEmpty);
            Assert.Equal("Nothing found", viewModel.SidebarEmptyMessage);

            Assert.Equal("No games yet", Shelf.CreateViewModel().SidebarEmptyMessage);
        }

        [Fact]
        [Trait("Story", "US-023")]
        public void CtrlF_FocusesSearch_OpeningTheRailFirst_AndDoesNothingUnderAnOverlay()
        {
            string code = Repo.Read("Codec.Avalonia/Views/MainWindow.axaml.cs");

            Assert.Matches("(?s)private static bool CanFocusSearch.*?IsUiEnabled.*?HasGames.*?!viewModel\\.IsInitialLoading.*?!viewModel\\.IsAnyModalOpen", code);
            Assert.Matches("(?s)private void FocusSearch.*?IsSidebarCollapsed", code);
        }

        [Fact]
        [Trait("Story", "US-023")]
        public void SearchField_HasNoBorder_AndLiftsItsFillOnHoverAndFocus()
        {
            string controls = Repo.Read("Codec.Avalonia/Styles/Controls.axaml");

            Assert.Matches("(?s)TextBox\\.rail-search\">.*?BorderThickness\" Value=\"0\"", controls);
            Assert.Matches("(?s)TextBox\\.rail-search:pointerover, TextBox\\.rail-search:focus\">\\s*<Setter Property=\"Background\" Value=\"\\{DynamicResource CodecSurfaceHoverBrush\\}", controls);
        }

        [Fact]
        [Trait("Story", "US-024")]
        public void Rail_CollapsesToZeroWidth_OverOneHundredEightyMilliseconds()
        {
            string library = Repo.Read("Codec.Avalonia/Styles/Library.axaml");
            string converters = Repo.Read("Codec.Avalonia/Views/MainWindow.axaml");

            Assert.Contains("DoubleTransition Property=\"Width\" Duration=\"0:0:0.18\"", library);
            Assert.Contains("Collapsed=\"0\"", converters);
        }

        [Fact]
        [Trait("Story", "US-024")]
        public async Task CollapsedRail_IsSaved_AndRestored()
        {
            MainViewModel viewModel = Shelf.CreateViewModel(out ServiceHost host);

            viewModel.ToggleSidebarCommand.Execute(null);
            await host.AppSettings.FlushAsync();

            Assert.True(new AppSettingsService().Load().IsSidebarCollapsed);
            MainViewModel restored = Shelf.CreateViewModel();
            await restored.LoadLibraryAsync();
            Assert.True(restored.IsSidebarCollapsed);
        }

        [Fact]
        [Trait("Story", "US-030")]
        public void OpeningAGame_ShowsItsPage_AndBackKeepsTheGameForTheExit()
        {
            Game game = Shelf.Game("Alpha");
            MainViewModel viewModel = ViewModelWith(game);

            viewModel.SelectGameCommand.Execute(game);
            Assert.True(viewModel.IsDetailsVisible);
            Assert.False(viewModel.IsLibraryGridVisible);

            viewModel.BackCommand.Execute(null);
            Assert.False(viewModel.IsDetailsVisible);
            Assert.True(viewModel.IsLibraryGridVisible);
            Assert.Same(game, viewModel.SelectedGame);
        }

        [Fact]
        [Trait("Story", "US-030")]
        public void Back_WithAnOverlayOpen_ClosesOnlyTheTopLayer()
        {
            Game game = Shelf.Game("Alpha");
            game.Media = ["a.jpg", "b.jpg"];
            MainViewModel viewModel = ViewModelWith(game);
            viewModel.SelectGameCommand.Execute(game);
            viewModel.OpenMediaOverlayCommand.Execute(null);
            Assert.True(viewModel.IsMediaOverlayOpen);

            viewModel.BackCommand.Execute(null);

            Assert.False(viewModel.IsMediaOverlayOpen);
            Assert.True(viewModel.IsDetailsVisible);
        }

        [Fact]
        [Trait("Story", "US-030")]
        public void EscapeBackspaceAndRightClick_PeelOneLayerAtATime()
        {
            string code = Repo.Read("Codec.Avalonia/Views/MainWindow.axaml.cs");

            Assert.Contains("Key.Back or Key.Escape", code);
            Assert.Contains("RightButtonPressed", code);
            Assert.Matches("(?s)TryCloseDetailLayer.*?TryCloseTransientLayer.*?IsMediaOverlayOpen.*?IsFranchiseOverlayOpen.*?IsGameSettingsOpen.*?BackCommand", code);
        }

        [Fact]
        [Trait("Story", "US-030")]
        public void Wordmark_ReturnsToTheLibrary()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/MainWindow.axaml");

            Assert.Matches("(?s)Classes=\"wordmark-home\".*?Command=\"\\{Binding BackCommand\\}\"", xaml);
        }

        [Fact]
        [Trait("Story", "US-030")]
        public void Details_ShowsTheLogoAsTitleWhenThereIsOne_OtherwiseTheName()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/GameDetailView.axaml");

            Assert.Contains("HasLogo", xaml);
            Assert.Contains("LibraryLogo", xaml);
            Assert.True(new Game { LibraryLogoUrl = "https://example.invalid/logo.png" }.HasLogo);
            Assert.False(new Game().HasLogo);
        }

        [Fact]
        [Trait("Story", "US-030")]
        public void DetailsArt_AdaptsItsScrimAndGlowToTheArtBrightness()
        {
            string code = Repo.Read("Codec.Avalonia/Views/GameDetailView.axaml.cs");

            Assert.Contains("GlowMaxOpacity", code);
            Assert.Contains("ArtLuminance", code);
        }

        [Theory]
        [InlineData("Publisher")]
        [InlineData("Developer")]
        [InlineData("Genre")]
        [InlineData("Themes")]
        [InlineData("Game Modes")]
        [InlineData("Age Rating")]
        [InlineData("Release Date")]
        [InlineData("Price")]
        [InlineData("Steam Achievements")]
        [InlineData("Steam Reviews")]
        [InlineData("Main Story")]
        [InlineData("Completionist")]
        [InlineData("Controller")]
        [InlineData("FOLDER SIZE")]
        [Trait("Story", "US-031")]
        public void Facts_ShowTheirLabel(string label)
        {
            Assert.Contains($"Text=\"{label}\"", Repo.Read("Codec.Avalonia/Views/GameDetailView.axaml"));
        }

        [Fact]
        [Trait("Story", "US-031")]
        public void Facts_ChangeLayoutAt900And680Pixels()
        {
            Assert.Equal(900d, Repo.Const<double>(typeof(GameDetailView), "ComfortableWidth"));
            Assert.Equal(680d, Repo.Const<double>(typeof(GameDetailView), "CompactWidth"));
        }

        [Theory]
        [InlineData("Publisher")]
        [InlineData("Developer")]
        [InlineData("Genre")]
        [InlineData("Themes")]
        [InlineData("Game Modes")]
        [InlineData("Age Rating")]
        [InlineData("Release Date")]
        [InlineData("Price")]
        [InlineData("Steam Achievements")]
        [InlineData("Steam Reviews")]
        [InlineData("Main Story")]
        [InlineData("Completionist")]
        [InlineData("Controller")]
        [Trait("Story", "US-031")]
        public void AFactWithNoData_IsLeftOut(string label)
        {
            var label_ = Repo.Xml("Codec.Avalonia/Views/GameDetailView.axaml").Descendants()
                .First(element => (string?)element.Attribute("Text") == label);

            var gated = label_.Ancestors().Take(3)
                .Any(element => ((string?)element.Attribute("IsVisible"))?.StartsWith("{Binding") == true);

            Assert.True(gated, $"The \"{label}\" fact is always shown; with no data it must be hidden.");
        }

        [Fact]
        [Trait("Story", "US-032")]
        public void Details_OffersWebsiteSteamIgdbRawgAndHowLongToBeatLinks()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/GameDetailView.axaml");

            foreach (string label in new[] { "Description", "Website", "Steam", "IGDB", "RAWG", "HowLongToBeat" })
                Assert.Contains($"Text=\"{label}\"", xaml);
        }

        [Fact]
        [Trait("Story", "US-032")]
        public async Task Links_OpenInTheDefaultBrowser_AndOnlyWhenTheyAreAddresses()
        {
            var window = new NoWindow();
            MainViewModel viewModel = Shelf.CreateViewModel(out _, new NoFilePicker(), window);

            await viewModel.OpenExternalLinkCommand.ExecuteAsync("https://store.steampowered.com/app/1");
            await viewModel.OpenExternalLinkCommand.ExecuteAsync("not an address");
            await viewModel.OpenExternalLinkCommand.ExecuteAsync(null);

            Assert.Equal(["https://store.steampowered.com/app/1"], window.OpenedUris.Select(uri => uri.ToString()));
        }

        [Fact]
        [Trait("Story", "US-033")]
        public void Media_OpensAnOverlay_AndStepsThroughTheItems()
        {
            Game game = Shelf.Game("Alpha");
            game.Media = ["a.jpg", "b.jpg", "c.jpg"];
            MainViewModel viewModel = ViewModelWith(game);
            viewModel.SelectGameCommand.Execute(game);

            viewModel.OpenMediaOverlayCommand.Execute("b.jpg");

            Assert.True(viewModel.IsMediaOverlayOpen);
            Assert.Equal(1, viewModel.SelectedMediaIndex);
            viewModel.CloseMediaOverlayCommand.Execute(null);
            Assert.False(viewModel.IsMediaOverlayOpen);
        }

        [Fact]
        [Trait("Story", "US-033")]
        public void MediaOverlay_ClosesOnScrimCloseButtonAndEscape_AndStepsWithTheArrowKeys()
        {
            string view = Repo.Read("Codec.Avalonia/Views/GameDetailView.axaml.cs");
            string window = Repo.Read("Codec.Avalonia/Views/MainWindow.axaml.cs");

            Assert.Contains("MediaScrim_PointerPressed", view);
            Assert.Contains("CloseMediaOverlay_Click", view);
            Assert.Matches("(?s)IsMediaOverlayOpen && e\\.Key is \\(Key\\.Left or Key\\.Right\\)", window);
        }

        [Fact]
        [Trait("Story", "US-033")]
        public void Trailers_DoNotAutoplay_AndOpenNoSecondWindow()
        {
            string video = Repo.Read("Codec.Avalonia/Media/CodecVideoView.axaml.cs");

            Assert.DoesNotMatch("Autoplay\\s*=\\s*true|AutoPlay\\s*=\\s*true", video);
            Assert.Contains("--no-video-title-show", Repo.Read("Codec.Avalonia/Media/CodecVideoView.axaml.cs") + Repo.Read("Codec.Avalonia/Program.cs") + Repo.Read("Codec.Avalonia/App.axaml.cs"));
        }

        [Fact]
        [Trait("Story", "US-034")]
        public void Franchise_CountsMainlineExtendedAndAll_AndSelectsExactlyOneFilter()
        {
            Game game = Shelf.Game("Alpha");
            game.FranchiseGames =
            [
                new FranchiseGameRef(1, "Main", new DateTime(2010, 1, 1), null, null, null, 0, null),
                new FranchiseGameRef(2, "Dlc", new DateTime(2011, 1, 1), null, null, null, 1, null),
                new FranchiseGameRef(3, "Other", new DateTime(2012, 1, 1), null, null, null, 11, null)
            ];
            MainViewModel viewModel = ViewModelWith(game);
            viewModel.SelectGameCommand.Execute(game);

            viewModel.OpenFranchiseOverlayCommand.Execute(null);

            Assert.True(viewModel.IsFranchiseOverlayOpen);
            Assert.Equal(1, viewModel.FranchiseMainlineCount);
            Assert.Equal(2, viewModel.FranchiseExtendedCount);
            Assert.Equal(3, viewModel.FranchiseAllCount);
            viewModel.SelectFranchiseFilterCommand.Execute(2);
            Assert.Equal(2, viewModel.FranchiseFilterMode);
            Assert.Equal(3, viewModel.FranchiseTimelineItems!.Count);
        }

        [Fact]
        [Trait("Story", "US-034")]
        public void FranchiseTimeline_AlternatesEntriesAboveAndBelowTheLine()
        {
            Game game = Shelf.Game("Alpha");
            game.FranchiseGames =
            [
                new FranchiseGameRef(1, "One", new DateTime(2010, 1, 1), null, null, null, 0, null),
                new FranchiseGameRef(2, "Two", new DateTime(2011, 1, 1), null, null, null, 0, null),
                new FranchiseGameRef(3, "Three", new DateTime(2012, 1, 1), null, null, null, 0, null)
            ];
            MainViewModel viewModel = ViewModelWith(game);
            viewModel.SelectGameCommand.Execute(game);

            viewModel.OpenFranchiseOverlayCommand.Execute(null);

            Assert.Equal([true, false, true], viewModel.FranchiseTimelineItems!.Select(item => item.IsAbove));
        }

        [Fact]
        [Trait("Story", "US-035")]
        public void AGameFromAnotherSourceAlsoOwnedOnSteam_IsFlagged()
        {
            var owned = new Game { ImportedFrom = "Epic Games", IsSteamOwned = true, SteamID = 10 };
            var steamGame = new Game { ImportedFrom = "Steam", IsSteamOwned = true, SteamID = 10 };
            var plain = new Game { ImportedFrom = "Epic Games" };

            Assert.True(owned.IsAlsoOwnedOnSteam);
            Assert.False(steamGame.IsAlsoOwnedOnSteam);
            Assert.False(plain.IsAlsoOwnedOnSteam);
            Assert.Contains("You also own this on Steam", Repo.Read("Codec.Avalonia/Views/GameDetailView.axaml"));
        }
    }
}
