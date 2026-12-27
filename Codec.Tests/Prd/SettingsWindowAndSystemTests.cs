using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Codec.Infrastructure;
using Codec.Models;
using Codec.Notices;
using Codec.Services.Storage;
using Codec.ViewModels;
using Xunit;

namespace Codec.Tests.Prd
{
    [Collection(AppDataCollection.Name)]
    public sealed class SettingsWindowAndSystemTests : IDisposable
    {
        public SettingsWindowAndSystemTests() => Shelf.ClearStorage();

        public void Dispose() => Shelf.ClearStorage();

        private static bool HasNotice(MainViewModel viewModel, string text) =>
            viewModel.Notices.Any(notice => notice.Text == text);

        [Fact]
        [Trait("Story", "US-070")]
        public void Options_IsOneSurface_440Wide_WhoseHeightFollowsTheWindow()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/SettingsView.axaml");
            string window = Repo.Read("Codec.Avalonia/Views/MainWindow.axaml");

            Assert.Contains("Classes=\"overlay\" Width=\"440\"", xaml);
            Assert.DoesNotContain("MinHeight=\"580\"", xaml);
            Assert.DoesNotContain("setting-icon", xaml);
            Assert.Matches("(?s)<views:SettingsView.*?MaxHeight=\"\\d+\".*?Margin=\"0,32\".*?VerticalAlignment=\"Stretch\"", window);
        }

        [Fact]
        [Trait("Story", "US-070")]
        public void SettingsFooter_HoldsTheVersionOnTheLeftAndTheGitHubMarkOnTheRight()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/SettingsView.axaml");

            Assert.Matches("(?s)ColumnDefinitions=\"\\*,Auto\".*?Text=\"\\{Binding AppVersion\\}\".*?icon-quiet.*?https://github.com/mkj777/sundown", xaml);
            Assert.StartsWith("v", Shelf.CreateViewModel().AppVersion);
        }

        [Fact]
        [Trait("Story", "US-070")]
        public void SettingsHeader_CentresTheTitleAndTheCloseButtonOnOneLine()
        {
            var document = Repo.Xml("Codec.Avalonia/Views/SettingsView.axaml");
            var title = document.Descendants().First(element => (string?)element.Attribute("Text") == "Options");
            var close = document.Descendants().First(element => (string?)element.Attribute("Kind") == "X");

            Assert.Equal("Center", (string?)title.Attribute("VerticalAlignment"));
            Assert.Contains(close.Ancestors().Take(2), element => (string?)element.Attribute("VerticalAlignment") == "Center");
        }

        [Fact]
        [Trait("Story", "US-070")]
        public async Task TheToggles_SaveAtOnce()
        {
            MainViewModel viewModel = Shelf.CreateViewModel(out var host);

            viewModel.ScanOnStartup = true;
            viewModel.LaunchSteamSilent = true;
            viewModel.CloseToTray = true;
            await host.AppSettings.FlushAsync();

            AppSettings saved = new AppSettingsService().Load();
            Assert.True(saved.ScanOnStartup);
            Assert.True(saved.LaunchSteamSilent);
            Assert.True(saved.CloseToTray);
        }

        [Fact]
        [Trait("Story", "US-070")]
        public void Settings_CloseOnTheScrimTheCloseButtonAndEscape()
        {
            string window = Repo.Read("Codec.Avalonia/Views/MainWindow.axaml.cs");
            string xaml = Repo.Read("Codec.Avalonia/Views/MainWindow.axaml");

            Assert.Contains("viewModel.IsSettingsVisible = false", window);
            Assert.Matches("(?s)SettingsHost.*?PointerPressed|SettingsScrim", xaml);
        }

        [Fact]
        [Trait("Story", "US-071")]
        public void TheDesigns_AreCodecAndClassic()
        {
            Assert.Equal(["Codec", "Classic"], CodecThemes.Names);
        }

        [Fact]
        [Trait("Story", "US-071")]
        public async Task TheChosenDesign_IsSaved_AndRestoredAtLaunch()
        {
            MainViewModel viewModel = Shelf.CreateViewModel(out var host);

            viewModel.SelectedThemeIndex = 1;
            await host.AppSettings.FlushAsync();

            Assert.Equal("Classic", new AppSettingsService().Load().Theme);
            MainViewModel restored = Shelf.CreateViewModel();
            await restored.LoadLibraryAsync();
            Assert.Equal("Classic", restored.SelectedThemeName);
        }

        [Fact]
        [Trait("Story", "US-071")]
        public void TheDesign_IsAppliedBeforeTheFirstFrame()
        {
            string app = Repo.Read("Codec.Avalonia/App.axaml.cs");

            Assert.Matches("(?s)AppSettings\\.Load\\(\\).*?CodecThemes\\.Apply\\(settings\\.Theme\\).*?new MainWindow", app);
        }

        [Fact]
        [Trait("Story", "US-071")]
        public void Classic_IsNeutral_ExceptTheFavouriteGold()
        {
            string xaml = Repo.Read("Codec.Avalonia/Styles/Themes/Classic.axaml");
            var colours = Regex.Matches(xaml, "<Color x:Key=\"(\\w+)\">#(?:[0-9A-Fa-f]{2})?([0-9A-Fa-f]{6})</Color>");
            Assert.NotEmpty(colours);

            foreach (Match colour in colours)
            {
                if (colour.Groups[1].Value == "CodecAccentColor")
                    continue;

                int[] channels = Enumerable.Range(0, 3)
                    .Select(index => int.Parse(colour.Groups[2].Value.Substring(index * 2, 2), NumberStyles.HexNumber))
                    .ToArray();
                Assert.True(channels.Max() - channels.Min() <= 16, $"{colour.Groups[1].Value} is not neutral.");
            }
        }

        [Fact]
        [Trait("Story", "US-071")]
        public void ClassicToggles_ShowADarkKnobOnALightTrack()
        {
            string classic = Repo.Read("Codec.Avalonia/Styles/Themes/Classic.axaml");

            Assert.Contains("<Color x:Key=\"HighlightForegroundColor\">#1C1C1C</Color>", classic);
        }

        [Fact]
        [Trait("Story", "US-072")]
        public void Updates_AreCheckedThroughVelopack_OnDemandFromSettings()
        {
            Assert.Contains("Velopack", Repo.Read("Codec.Core/Services/UpdateService.cs"));
            string settings = Repo.Read("Codec.Avalonia/Views/SettingsView.axaml");
            Assert.Contains("Command=\"{Binding CheckForUpdatesCommand}\"", settings);
            Assert.Contains("Text=\"Check for updates\"", settings);
        }

        [Fact]
        [Trait("Story", "US-072")]
        public void UpdateResults_AreShownAsNotices()
        {
            MainViewModel viewModel = Shelf.CreateViewModel();

            viewModel.IsUpdateNoUpdateVisible = true;
            Assert.True(HasNotice(viewModel, "Codec is up to date"));

            viewModel.IsUpdateNoUpdateVisible = false;
            viewModel.IsUpdateErrorVisible = true;
            Assert.True(HasNotice(viewModel, "Update failed"));
        }

        [Fact]
        [Trait("Story", "US-072")]
        public void AReadyUpdate_OffersARestartAction()
        {
            MainViewModel viewModel = Shelf.CreateViewModel();

            viewModel.IsUpdateBannerVisible = true;

            NoticeItem update = Assert.Single(viewModel.Notices, notice => notice.Id == "update");
            Assert.Equal("Restart", update.ActionText);
            Assert.NotNull(viewModel.RestartToUpdateCommand);
        }

        [Fact]
        [Trait("Story", "US-073")]
        public void ResetCodec_AsksInPlaceNamingWhatIsRemoved()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/SettingsView.axaml");

            Assert.Contains("Click=\"ShowReset_Click\"", xaml);
            Assert.Contains("Reset Codec?", xaml);
            foreach (string removed in new[] { "library", "artwork", "settings", "logs", "Steam" })
                Assert.Matches($"(?is)Reset Codec\\?.*?{removed}", xaml);
        }

        [Fact]
        [Trait("Story", "US-073")]
        public void DuringTheReset_AVeilSaysYourDataIsBeingDeleted()
        {
            Assert.Contains("Your data is being deleted", Repo.Read("Codec.Avalonia/Views/MainWindow.axaml"));
        }

        [Fact]
        [Trait("Story", "US-073")]
        public void UninstallingThroughVelopack_DeletesTheAppData()
        {
            Assert.Contains("OnBeforeUninstallFastCallback(_ => AppResetService.DeleteAppData())", Repo.Read("Codec.Avalonia/Program.cs"));
        }

        [Fact]
        [Trait("Story", "US-074")]
        public void TheDebugSection_ListsItsFourTools_AndShowsOnlyInDebugBuilds()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/SettingsView.axaml");

            Assert.Matches("(?s)x:Name=\"DebugFlyout\".*?Debug data.*?Refresh covers.*?Check IDs.*?Start Steam silent", xaml);
            Assert.Contains("IsDebugMode: true", Repo.Read("Codec.Avalonia/Views/SettingsView.axaml.cs"));
#if DEBUG
            Assert.True(Shelf.CreateViewModel().IsDebugMode);
#else
            Assert.False(Shelf.CreateViewModel().IsDebugMode);
#endif
        }

        [Fact]
        [Trait("Story", "US-074")]
        public void DebugBuilds_CloseTheWindowOutright()
        {
            Assert.Matches("(?s)OnClosing.*?if \\(viewModel\\.IsDebugMode\\)\\s*return;", Repo.Read("Codec.Avalonia/Views/MainWindow.axaml.cs"));
        }

        [Fact]
        [Trait("Story", "US-080")]
        public void CaptionButtons_RestAt08Opacity_AndGoFullOnHover()
        {
            string controls = Repo.Read("Codec.Avalonia/Styles/Controls.axaml");

            Assert.Matches("(?s)Button\\.chrome\">.*?Property=\"Opacity\" Value=\"0\\.8\"", controls);
            Assert.Matches("(?s)Button\\.chrome:pointerover\">\\s*<Setter Property=\"Opacity\" Value=\"1\"", controls);
        }

        [Fact]
        [Trait("Story", "US-080")]
        public void CaptionStrip_DragsAndTheButtonsCarryTheirPlatformRoles()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/MainWindow.axaml");

            Assert.Contains("ElementRole=\"TitleBar\"", xaml);
            Assert.Contains("ElementRole=\"MinimizeButton\"", xaml);
            Assert.Contains("ElementRole=\"MaximizeButton\"", xaml);
            Assert.Contains("ElementRole=\"CloseButton\"", xaml);
        }

        [Fact]
        [Trait("Story", "US-081")]
        public void WindowPlacement_IsSavedAndValidatedAgainstTheScreens()
        {
            string[] saved = ["WindowX", "WindowY", "WindowWidth", "WindowHeight", "WindowMaximized"];

            foreach (string name in saved)
                Assert.NotNull(typeof(AppSettings).GetProperty(name));

            Assert.Contains("screen.WorkingArea.Contains", Repo.Read("Codec.Avalonia/Infrastructure/WindowChrome.cs"));
        }

        [Fact]
        [Trait("Story", "US-081")]
        public void WindowSize_IsSavedAsTheClientSize_SoItDoesNotGrowByItsFrame()
        {
            string code = Repo.Read("Codec.Avalonia/Views/MainWindow.axaml.cs");

            Assert.Contains("_normalSize = ClientSize", code);
            Assert.DoesNotContain("_normalSize = FrameSize", code);
        }

        [Fact]
        [Trait("Story", "US-082")]
        public void TheFirstClose_AsksKeepCodecOpen()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/MainWindow.axaml");
            MainViewModel viewModel = Shelf.CreateViewModel();

            Assert.Contains("Text=\"Keep Codec open?\"", xaml);
            Assert.Contains("Content=\"Keep open\"", xaml);
            Assert.Contains("Content=\"Close Codec\"", xaml);
            Assert.False(viewModel.HasCloseBehaviorChoice);
        }

        [Fact]
        [Trait("Story", "US-082")]
        public async Task TheAnswer_IsSaved_AndChangeableInSettings()
        {
            MainViewModel viewModel = Shelf.CreateViewModel(out var host);

            viewModel.CloseToTray = true;
            await host.AppSettings.FlushAsync();

            Assert.True(viewModel.HasCloseBehaviorChoice);
            Assert.Equal(true, new AppSettingsService().Load().CloseToTray);
            Assert.Contains("Text=\"Close to tray\"", Repo.Read("Codec.Avalonia/Views/SettingsView.axaml"));
        }

        [Fact]
        [Trait("Story", "US-082")]
        public void TheTray_OffersOpenCodecAndExit()
        {
            string tray = Repo.Read("Codec.Avalonia/Infrastructure/TrayService.cs");

            Assert.Contains("new NativeMenuItem(\"Open Codec\")", tray);
            Assert.Contains("new NativeMenuItem(\"Exit\")", tray);
        }

        [Fact]
        [Trait("Story", "US-082")]
        public void EscapeDismissesTheCloseQuestion()
        {
            Assert.Matches("(?s)if \\(viewModel\\.IsCloseChoiceVisible\\)\\s*viewModel\\.IsCloseChoiceVisible = false", Repo.Read("Codec.Avalonia/Views/MainWindow.axaml.cs"));
        }

        [Fact]
        [Trait("Story", "US-083")]
        public void RunningAsAdministrator_IsFlaggedWithItsNotice()
        {
            MainViewModel viewModel = Shelf.CreateViewModel();

            viewModel.IsAdminWarningVisible = true;

            NoticeItem notice = Assert.Single(viewModel.Notices, item => item.Id == "admin");
            Assert.Equal("Running as Administrator", notice.Text);
            Assert.Equal("Some features may not work correctly.", notice.Detail);
        }

        [Fact]
        [Trait("Story", "US-090")]
        public void Notices_StackAtTheBottomRight_AboveEverything_AndTakeNoClicksUnderAModal()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/MainWindow.axaml");
            Match stack = Regex.Match(xaml, "(?s)<overlays:NoticeStack.*?/>");

            Assert.True(stack.Success);
            Assert.Contains("HorizontalAlignment=\"Right\"", stack.Value);
            Assert.Contains("IsHitTestVisible=\"{Binding !IsAnyModalOpen}\"", stack.Value);

            int stackZ = int.Parse(Regex.Match(stack.Value, "ZIndex=\"(\\d+)\"").Groups[1].Value);
            var others = Regex.Matches(xaml.Replace(stack.Value, ""), "ZIndex=\"(\\d+)\"")
                .Select(match => int.Parse(match.Groups[1].Value));
            Assert.All(others.Where(z => z < 80), z => Assert.True(z < stackZ));
        }

        [Fact]
        [Trait("Story", "US-090")]
        public void ANotice_ShowsOneActivityAndOneProgressValue()
        {
            Assert.NotNull(typeof(NoticeItem).GetProperty(nameof(NoticeItem.Text)));
            Assert.NotNull(typeof(NoticeItem).GetProperty(nameof(NoticeItem.Progress)));
            Assert.Null(typeof(NoticeItem).GetProperty("Stage"));
        }

        [Fact]
        [Trait("Story", "US-091")]
        public async Task WhileAnAddRuns_TheControlsItWouldRaceWithAreDisabled()
        {
            var picked = new TaskCompletionSource<string?>();
            MainViewModel viewModel = Shelf.CreateViewModel(out _, new PendingFilePicker(picked.Task), new NoWindow());
            Assert.True(viewModel.IsUiEnabled);

            Task add = viewModel.AddGameFromPickerCommand.ExecuteAsync(null);

            Assert.False(viewModel.IsUiEnabled);
            picked.SetResult(null);
            await add;
            Assert.True(viewModel.IsUiEnabled);
        }

        [Fact]
        [Trait("Story", "US-091")]
        public void SearchListAddScanAndOptions_AreBoundToTheLock()
        {
            string xaml = Repo.Read("Codec.Avalonia/Views/MainWindow.axaml");
            string options = Repo.Read("Codec.Avalonia/Views/SettingsView.axaml");

            Assert.Matches("(?s)x:Name=\"SearchBox\".*?IsEnabled=\"\\{Binding IsUiEnabled\\}\"", xaml);
            Assert.Matches("(?s)x:Name=\"RailList\".*?IsEnabled=\"\\{Binding IsUiEnabled\\}\"", xaml);
            Assert.Matches("(?s)Command=\"\\{Binding AddGameFromPickerCommand\\}\"\\s*IsEnabled=\"\\{Binding IsUiEnabled\\}\"", options);
            Assert.Matches("(?s)Command=\"\\{Binding ScanGamesCommand\\}\"\\s*IsEnabled=\"\\{Binding CanStartScan\\}\"", options);
            Assert.Matches("(?s)IsEnabled=\"\\{Binding IsUiEnabled\\}\"\\s*Click=\"SettingsButton_Click\"", xaml);
        }

        [Fact]
        [Trait("Story", "US-100")]
        public async Task LibraryAndSettings_KeepABackupCopyBesideThem()
        {
            var library = new LibraryStorageService();
            await library.SaveAsync([Shelf.Game("First")]);
            await library.SaveAsync([Shelf.Game("Second")]);
            var settings = new AppSettingsService();
            await settings.SaveAsync(new AppSettings { SelectedSortIndex = 1 });
            await settings.SaveAsync(new AppSettings { SelectedSortIndex = 2 });

            Assert.True(File.Exists(Path.Combine(AppDataPaths.Root, "library.json.bak")));
            Assert.True(File.Exists(Path.Combine(AppDataPaths.Root, "settings.json.bak")));
        }

        [Fact]
        [Trait("Story", "US-100")]
        public void TheScanCache_IsWrittenThroughTheSameCrashSafeStore()
        {
            Assert.Contains("JsonFileStore", Repo.Read("Codec.Core/Services/Scanning/ScanCache.cs"));
        }

        [Fact]
        [Trait("Story", "US-100")]
        public void AFailedWrite_NeverLeavesATruncatedMainFile()
        {
            string store = Repo.Read("Codec.Core/Services/Storage/JsonFileStore.cs");

            Assert.Contains("TempPath", store);
            Assert.Contains("File.Replace(TempPath, Path, BackupPath", store);
        }

        [Fact]
        [Trait("Story", "US-101")]
        public void NoCodeBuildsAnAppDataPathOutsideAppDataPaths()
        {
            string[] allowed = ["AppDataPaths.cs", "AppResetService.cs"];
            var offenders = Repo.Files("Codec.Core", "*.cs").Concat(Repo.Files("Codec.Avalonia", "*.cs"))
                .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") &&
                               !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
                .Where(file => !allowed.Contains(Path.GetFileName(file)))
                .Where(file => Regex.IsMatch(File.ReadAllText(file), "SpecialFolder\\.(Local)?ApplicationData|%LOCALAPPDATA%"))
                .Select(Path.GetFileName)
                .ToList();

            Assert.Empty(offenders);
        }

        [Fact]
        [Trait("Story", "US-101")]
        public void TheAppDataRoot_IsLocalAppDataCodecGameLibrary()
        {
            Assert.Equal("Codec Game Library", LibraryStorageService.AppDataFolderName);
            Assert.Contains("AppDataFolderName", Repo.Read("Codec.Core/Services/Storage/AppDataPaths.cs"));
        }

        [Fact]
        [Trait("Story", "US-103")]
        public void UnhandledUnobservedAndDispatcherErrors_AreLoggedToCrashLog()
        {
            string program = Repo.Read("Codec.Avalonia/Program.cs");

            Assert.Contains("AppDomain.CurrentDomain.UnhandledException", program);
            Assert.Contains("TaskScheduler.UnobservedTaskException", program);
            Assert.Contains("Dispatcher.UIThread.UnhandledException", program);
            Assert.Contains("\"crash.log\"", program);
            Assert.Matches("(?s)UnhandledException.*?BuildAvaloniaApp\\(\\)\\.StartWithClassicDesktopLifetime", program);
        }

        [Fact]
        [Trait("Story", "US-104")]
        public void NumbersAndDates_UseEnglishFormatWhateverTheSystemSays()
        {
            string program = Repo.Read("Codec.Avalonia/Program.cs");

            Assert.Contains("CultureInfo.GetCultureInfo(\"en-US\")", program);
            Assert.Contains("CultureInfo.DefaultThreadCurrentCulture = formatting", program);
            Assert.Contains("CultureInfo.CurrentCulture = formatting", program);
        }

        [Fact]
        [Trait("Story", "US-110")]
        public void Images_DecodeAtDrawnWidthTimesRenderScalingTimes106_AndUpgradeAfter150Ms()
        {
            Assert.Equal(1.06, Repo.Const<double>(typeof(Media.CodecImage), "HoverHeadroom"));
            FieldInfo delay = typeof(Media.CodecImage).GetField("UpgradeDelay", BindingFlags.NonPublic | BindingFlags.Static)!;
            Assert.Equal(TimeSpan.FromMilliseconds(150), (TimeSpan)delay.GetValue(null)!);
        }

        [Fact]
        [Trait("Story", "US-110")]
        public void ARecycledCard_DropsItsPreviousImageAtOnce()
        {
            Assert.Contains("ClearOnRebind=\"True\"", Repo.Read("Codec.Avalonia/Views/LibraryView.axaml"));
        }

        [Fact]
        [Trait("Story", "US-120")]
        public void EveryLucideIcon_UsesStroke175()
        {
            var offenders = Repo.Files("Codec.Avalonia", "*.axaml")
                .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
                .SelectMany(file => Repo.Xml(Path.GetRelativePath(Repo.Root, file)).Descendants()
                    .Where(element => element.Name.LocalName == "LucideIcon" &&
                                      (string?)element.Attribute("StrokeWidth") != "1.75" &&
                                      !((string?)element.Attribute("StrokeWidth") ?? "").StartsWith("{"))
                    .Select(_ => Path.GetFileName(file)))
                .ToList();

            Assert.Empty(offenders);
        }

        [Fact]
        [Trait("Story", "US-120")]
        public void NoUnicodeSymbolOrEmoji_IsUsedAsAnIcon()
        {
            var symbol = new Regex("[\\u2190-\\u2BFF]|[\\uD83C-\\uD83E][\\uDC00-\\uDFFF]");
            var offenders = Repo.Files("Codec.Avalonia", "*.axaml")
                .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
                .Where(file => Regex.Matches(File.ReadAllText(file), "(?:Text|Content)=\"([^\"]*)\"")
                    .Any(match => symbol.IsMatch(match.Groups[1].Value)))
                .Select(Path.GetFileName)
                .ToList();

            Assert.Empty(offenders);
        }

        [Fact]
        [Trait("Story", "US-120")]
        public void BrandMarks_ComeAsPaths_AndABrandButtonCarriesItsMark()
        {
            foreach ((string file, string label) in new[]
            {
                ("Codec.Avalonia/Views/SettingsView.axaml", "Connect"),
                ("Codec.Avalonia/Views/OnboardingView.axaml", "Connect Steam")
            })
            {
                var button = Repo.Xml(file).Descendants()
                    .Where(element => element.Name.LocalName == "Button")
                    .First(element => element.Descendants().Any(child => (string?)child.Attribute("Text") == label));

                Assert.Contains(button.Descendants(), child => child.Name.LocalName == "Path");
            }

            Assert.Contains("Simple Icons", Repo.Read("Codec.Avalonia/Views/SettingsView.axaml"));
        }

        [Fact]
        [Trait("Story", "US-121")]
        public void NothingBounces()
        {
            var easings = Repo.Files("Codec.Avalonia", "*.axaml")
                .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
                .SelectMany(file => Regex.Matches(File.ReadAllText(file), "Easing=\"(\\w+)\"").Select(match => match.Groups[1].Value));

            Assert.DoesNotContain(easings, name => Regex.IsMatch(name, "Bounce|Elastic|Back|Spring"));
        }

        [Fact]
        [Trait("Story", "US-121")]
        public void ComingAndGoing_UsesRevealWithTheCodecEase()
        {
            string motion = Repo.Read("Codec.Avalonia/Styles/Motion.axaml");

            Assert.Contains("<SplineEasing x:Key=\"CodecEase\"", motion);
            Assert.Matches("(?s)Property=\"Opacity\" Duration=\"0:0:0.22\" Easing=\"\\{StaticResource CodecEase\\}\"", motion);
        }

        [Fact]
        [Trait("Story", "US-121")]
        public void ListsNeverAnimatePerRow()
        {
            string library = Repo.Read("Codec.Avalonia/Views/LibraryView.axaml");
            Match template = Regex.Match(library, "(?s)<ItemsRepeater\\.ItemTemplate>.*?</ItemsRepeater\\.ItemTemplate>");

            Assert.True(template.Success);
            Assert.DoesNotContain("<Animation", template.Value);
        }

        [Fact]
        [Trait("Story", "US-123")]
        public void HideDisconnectAndReset_EachNeedAnInAppConfirmation()
        {
            string settings = Repo.Read("Codec.Avalonia/Views/SettingsView.axaml");
            string details = Repo.Read("Codec.Avalonia/Views/GameDetailView.axaml");

            Assert.Contains("Click=\"ShowDisconnect_Click\"", settings);
            Assert.Contains("Click=\"ConfirmDisconnect_Click\"", settings);
            Assert.Contains("Click=\"ShowReset_Click\"", settings);
            Assert.DoesNotContain("Command=\"{Binding DisconnectSteamCommand}\"", settings.Replace("ConfirmDisconnect_Click", ""));
            Assert.Contains("Click=\"ShowHideConfirmation_Click\"", details);
        }

        [Fact]
        [Trait("Story", "US-123")]
        public void LightDismiss_NeverAnswersAConfirmation()
        {
            string settings = Repo.Read("Codec.Avalonia/Views/SettingsView.axaml.cs");

            Assert.Contains("HideDisconnect_Click", settings);
            Assert.Contains("HideReset_Click", settings);
            Assert.DoesNotContain("ConfirmDisconnect_Click(null", settings);
        }

        private sealed class PendingFilePicker(Task<string?> pending) : IFilePickerService
        {
            public Task<string?> PickExecutableAsync(string? initialDirectory = null) => pending;
            public Task<string?> PickLaunchScriptAsync(string? initialDirectory = null) => pending;
        }
    }
}
