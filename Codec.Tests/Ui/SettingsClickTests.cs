using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.VisualTree;
using Codec.Infrastructure;
using Codec.Models;
using Codec.Services;
using Codec.Tests.Prd;
using Xunit;

namespace Codec.Tests.Ui
{
    [Collection(AppDataCollection.Name)]
    public sealed class SettingsClickTests
    {
        [Theory]
        [Trait("Story", "US-070")]
        [InlineData("Scan on startup")]
        [InlineData("Close to tray")]
        [InlineData("Launch Steam quietly")]
        public void EachToggleRow_FlipsFromItsLabel_AndFromTheSwitchItself_AndSaves(string label)
        {
            Screen.Run(screen =>
            {
                screen.OpenSettings();
                screen.SelectSection(label == "Launch Steam quietly" ? "Steam" : "App");
                ToggleSwitch toggle = screen.SwitchOf(label);
                Assert.NotEqual(true, toggle.IsChecked);

                screen.Click(screen.Text(label));
                Assert.True(toggle.IsChecked);
                screen.Host.AppSettings.Flush(TimeSpan.FromSeconds(2));
                var saved = screen.Host.AppSettings.Load();
                Assert.True(label switch
                {
                    "Scan on startup" => saved.ScanOnStartup,
                    "Close to tray" => saved.CloseToTray == true,
                    _ => saved.LaunchSteamSilent
                });

                screen.Click(toggle);
                Assert.False(toggle.IsChecked);
            });
        }

        [Fact]
        [Trait("Story", "US-071")]
        public void TheDesignRow_OpensTheDropdown_AndChoosingClassicRecoloursTheAppAndSaves()
        {
            Screen.Run(screen =>
            {
                try
                {
                    screen.OpenSettings();
                screen.SelectSection("App");
                    var application = Application.Current!;
                    object? before = application.TryGetResource("CodecBackgroundColor", application.ActualThemeVariant, out var first) ? first : null;

                    screen.Click(screen.Text("Design"));
                    var toggle = screen.Named<ToggleButton>("ThemeToggle");
                    Assert.True(toggle.IsChecked);

                    screen.Click(screen.All<ListBoxItem>(item => item.Content as string == "Classic").First());
                    Assert.False(toggle.IsChecked);
                    Assert.Equal("Classic", screen.ViewModel.SelectedThemeName);
                    object? after = application.TryGetResource("CodecBackgroundColor", application.ActualThemeVariant, out var second) ? second : null;
                    Assert.NotEqual(before, after);
                    screen.Host.AppSettings.Flush(TimeSpan.FromSeconds(2));
                    Assert.Equal("Classic", screen.Host.AppSettings.Load().Theme);

                    screen.Click(toggle);
                    screen.Click(screen.All<ListBoxItem>(item => item.Content as string == "Codec").First());
                    Assert.Equal("Codec", screen.ViewModel.SelectedThemeName);
                    Assert.Equal(before, application.TryGetResource("CodecBackgroundColor", application.ActualThemeVariant, out var third) ? third : null);
                }
                finally
                {
                    CodecThemes.Apply("Codec");
                }
            });
        }

        [Fact]
        [Trait("Story", "US-070")]
        public void TheCloseButton_TheScrim_AndEscape_EachCloseOptions()
        {
            Screen.Run(screen =>
            {
                screen.OpenSettings();
                screen.Click(screen.All<Button>(button => ToolTip.GetTip(button) as string == "Close options").First());
                Assert.False(screen.ViewModel.IsSettingsVisible);

                screen.OpenSettings();
                screen.ClickAt(new Point(20, 20));
                Assert.False(screen.ViewModel.IsSettingsVisible);

                screen.OpenSettings();
                screen.Press(Key.Escape);
                Assert.False(screen.ViewModel.IsSettingsVisible);
            });
        }

        [Fact]
        [Trait("Story", "US-070")]
        public void TheGitHubMark_OpensTheProjectPage()
        {
            Screen.Run(screen =>
            {
                screen.OpenSettings();
                screen.Click(screen.All<Button>(button => Avalonia.Automation.AutomationProperties.GetName(button) == "GitHub").First());

                Assert.Contains(screen.WindowService.OpenedUris, uri => uri.AbsoluteUri == "https://github.com/mkj777/codec");
            });
        }

        [Fact]
        [Trait("Story", "US-072")]
        public void CheckForUpdates_RunsFromAClickAnywhereOnItsRow()
        {
            Screen.Run(screen =>
            {
                screen.OpenSettings();
                screen.SelectSection("App");
                Assert.Equal(UpdateStatus.Idle, screen.Host.Updates.Status);

                screen.Click(screen.Text("Check for updates"));

                Assert.True(
                    screen.PumpUntil(() => screen.Host.Updates.Status == UpdateStatus.DevelopmentMode),
                    $"{screen.Host.Updates.Status} {screen.Host.Updates.ErrorMessage}");
            });
        }

        [Fact]
        [Trait("Story", "US-060")]
        public void WithoutAnAccount_SteamOffersConnect_AndNothingElse()
        {
            Screen.Run(screen =>
            {
                screen.OpenSettings();
                screen.SelectSection("Steam");

                Button connect = screen.ButtonLabelled("Connect");
                Assert.Same(screen.ViewModel.ConnectSteamCommand, connect.Command);
                Assert.True(connect.IsEnabled);
                Assert.Equal("Not connected", screen.Text("Not connected").Text);
                Assert.Empty(screen.All<Button>(button => button.Content as string is "Disconnect"));
                Assert.Empty(screen.All<Button>(button => button.GetVisualDescendants().OfType<TextBlock>().Any(block => block.Text == "Sync now")));
            });
        }

        [Fact]
        [Trait("Story", "US-060")]
        public void TheQrPanel_ShowsCancelWhileSigningIn_AndTheButtonRunsTheCancelCommand()
        {
            Screen.Run(screen =>
            {
                screen.OpenSettings();
                screen.SelectSection("Steam");
                Assert.Empty(screen.All<Button>(button => button.Content as string == "Cancel" && screen.IsInsideSettings(button)));

                screen.ViewModel.IsSteamQrPending = true;
                screen.Settle();

                Button cancel = screen.All<Button>(button => button.Content as string == "Cancel" && screen.IsInsideSettings(button)).First();
                Assert.Same(screen.ViewModel.CancelSteamSignInCommand, cancel.Command);
                screen.Click(cancel);

                screen.ViewModel.IsSteamQrPending = false;
                Assert.True(screen.PumpUntil(() => !screen.All<Button>(button => button.Content as string == "Cancel" && screen.IsInsideSettings(button)).Any()));
            });
        }

        [Fact]
        [Trait("Story", "US-061")]
        public void WhenConnected_SettingsShowTheAccount_SyncNow_AndDisconnect()
        {
            Screen.Run(screen =>
            {
                screen.OpenSettings();
                screen.SelectSection("Steam");

                Assert.True(screen.ViewModel.IsSteamConnected);
                Assert.Equal("Tester", screen.Text("Tester").Text);
                Button sync = screen.All<Button>(button => button.GetVisualDescendants().OfType<TextBlock>().Any(block => block.Text == "Sync now")).First();
                Assert.Same(screen.ViewModel.SyncSteamLibraryCommand, sync.Command);
                Assert.Empty(screen.All<Button>(button => button.GetVisualDescendants().OfType<TextBlock>().Any(block => block.Text == "Connect")));
                Assert.NotNull(screen.ButtonLabelled("Disconnect"));
            }, steamConnected: true);
        }

        [Fact]
        [Trait("Story", "US-063")]
        public void Disconnect_AsksBesideTheSurface_CancelKeepsTheAccount_ConfirmRemovesIt()
        {
            Screen.Run(screen =>
            {
                screen.OpenSettings();
                screen.SelectSection("Steam");
                Rect surface = screen.BoundsOf(screen.Surface);
                Rect quietRow = screen.BoundsOf(screen.Text("Launch Steam quietly"));

                screen.Click(screen.ButtonLabelled("Disconnect"));
                Border card = Assert.IsType<Border>(screen.Flyout());
                Assert.True(screen.BoundsOf(card).Left >= surface.Right);
                Assert.Equal(quietRow, screen.BoundsOf(screen.Text("Launch Steam quietly")));

                screen.Click(screen.All<Button>(button => button.Content as string == "Cancel" && card.IsVisualAncestorOf(button)).First());
                Assert.Null(screen.Flyout());
                Assert.True(screen.ViewModel.IsSteamConnected);

                screen.Click(screen.ButtonLabelled("Disconnect"));
                screen.Click(screen.All<Button>(button => button.Content as string == "Disconnect" && screen.Flyout()!.IsVisualAncestorOf(button)).First());

                Assert.True(screen.PumpUntil(() => !screen.ViewModel.IsSteamConnected));
                Assert.False(screen.Host.SteamLibrary.HasStoredToken);
                Assert.Null(screen.Flyout());
            }, steamConnected: true);
        }

        [Fact]
        [Trait("Story", "US-073")]
        public void Reset_AsksBesideTheSurface_WithoutMovingAnyRow()
        {
            Screen.Run(screen =>
            {
                screen.OpenSettings();
                screen.SelectSection("App");
                Rect surface = screen.BoundsOf(screen.Surface);
                string[] labels = ["Scan on startup", "Design", "Check for updates", "Reset Codec"];
                var before = labels.Select(label => screen.BoundsOf(screen.Text(label))).ToArray();

                screen.Click(screen.Text("Reset Codec"));

                Border card = Assert.IsType<Border>(screen.Flyout());
                Rect flyout = screen.BoundsOf(card);
                Assert.True(flyout.Left >= surface.Right, $"flyout {flyout} overlaps surface {surface}");
                Assert.True(flyout.Right <= screen.Window.Bounds.Width);
                Assert.Equal(before, labels.Select(label => screen.BoundsOf(screen.Text(label))).ToArray());
                Assert.Equal(surface, screen.BoundsOf(screen.Surface));
                Assert.Contains(screen.All<TextBlock>(), block => block.Text == "Reset Codec?" && card.IsVisualAncestorOf(block));
            });
        }

        [Theory]
        [Trait("Story", "US-073")]
        [InlineData("App", "Reset Codec")]
        [InlineData("Steam", "Disconnect")]
        public void TheQuestionCard_OpensRightOfTheSurface_AndInsideTheWindow_AtTheMinimumSize(string section, string trigger)
        {
            Screen.Run(screen =>
            {
                screen.OpenSettings();
                screen.SelectSection(section);
                Rect surface = screen.BoundsOf(screen.Surface);

                screen.Click(trigger == "Disconnect" ? screen.ButtonLabelled("Disconnect") : screen.Text(trigger));

                Border card = Assert.IsType<Border>(screen.Flyout());
                Rect flyout = screen.BoundsOf(card);
                Assert.True(flyout.Left >= surface.Right, $"flyout {flyout} overlaps surface {surface}");
                Assert.True(flyout.Right <= 980, $"flyout {flyout} leaves the 980 px window");
                Assert.True(flyout.Top >= 0 && flyout.Bottom <= 620);
                Assert.Equal(surface, screen.BoundsOf(screen.Surface));
            }, steamConnected: true, width: 980, height: 620, games: 60);
        }

        [Fact]
        [Trait("Story", "US-073")]
        public void ChangingSection_ClosesAnOpenQuestion()
        {
            Screen.Run(screen =>
            {
                screen.OpenSettings();
                screen.SelectSection("App");
                screen.Click(screen.Text("Reset Codec"));
                Assert.NotNull(screen.Flyout());

                screen.ViewModel.SelectOptionsSectionCommand.Execute("Steam");
                screen.Settle();

                Assert.Null(screen.Flyout());
                Assert.False(screen.ViewModel.IsResetConfirmVisible);
            });
        }

        [Fact]
        [Trait("Story", "US-073")]
        public void Reset_CancelAndEscapeCloseOnlyTheQuestion_AndNothingIsDeleted()
        {
            Screen.Run(screen =>
            {
                screen.OpenSettings();
                screen.SelectSection("App");

                screen.Click(screen.Text("Reset Codec"));
                screen.Click(screen.ButtonLabelled("Cancel"));
                Assert.Null(screen.Flyout());
                Assert.True(screen.ViewModel.IsSettingsVisible);

                screen.Click(screen.Text("Reset Codec"));
                screen.Press(Key.Escape);
                Assert.Null(screen.Flyout());
                Assert.True(screen.ViewModel.IsSettingsVisible);

                screen.Press(Key.Escape);
                Assert.False(screen.ViewModel.IsSettingsVisible);
                Assert.Equal(0, screen.Reset.Calls);
                Assert.False(screen.ViewModel.IsResetting);
            });
        }

        [Fact]
        [Trait("Story", "US-073")]
        public void Reset_ClickingOutsideTheQuestion_IsNotAnAnswer()
        {
            Screen.Run(screen =>
            {
                screen.OpenSettings();
                screen.SelectSection("App");
                screen.Click(screen.Text("Reset Codec"));

                screen.ClickAt(new Point(20, 20));

                Assert.Null(screen.Flyout());
                Assert.True(screen.ViewModel.IsSettingsVisible);
                Assert.Equal(0, screen.Reset.Calls);
            });
        }

        [Fact]
        [Trait("Story", "US-073")]
        public void Reset_Confirming_StartsTheResetOnce_BehindTheVeil()
        {
            Screen.Run(screen =>
            {
                screen.OpenSettings();
                screen.SelectSection("App");
                screen.Click(screen.Text("Reset Codec"));

                screen.Click(screen.ButtonLabelled("Reset"));

                Assert.True(screen.ViewModel.IsResetting);
                Assert.False(screen.ViewModel.IsSettingsVisible);
                Assert.Contains(screen.All<TextBlock>(), block => block.Text?.Contains("being deleted") == true);
                Assert.True(screen.PumpUntil(() => screen.Reset.Calls == 1, 6000));
            });
        }

        [Fact]
        [Trait("Story", "US-124")]
        public void Reset_TheQuestionTakesTheKeyboard_AndHandsItBack()
        {
            Screen.Run(screen =>
            {
                screen.OpenSettings();
                screen.SelectSection("App");
                screen.Click(screen.Text("Reset Codec"));

                Assert.True(screen.PumpUntil(() => screen.Focused is Button { Content: "Cancel" }));

                screen.Press(Key.Enter);
                Assert.Null(screen.Flyout());
                Assert.True(screen.PumpUntil(() => screen.Focused is Button button &&
                                                  button.GetVisualDescendants().OfType<TextBlock>().Any(block => block.Text == "Reset Codec")));
            });
        }

        [Fact]
        [Trait("Story", "US-049")]
        public void HiddenGames_ListInPlace_AndEachRestoreBringsOneBack()
        {
            Screen.Run(screen =>
            {
                var hades = new Game { Name = "Hades", IsHidden = true };
                var celeste = new Game { Name = "Celeste", IsHidden = true };
                screen.ViewModel.Games.Add(hades);
                screen.ViewModel.Games.Add(celeste);
                screen.OpenSettings();
                Assert.True(screen.PumpUntil(() => screen.ViewModel.HasHiddenGames));

                Assert.Empty(screen.All<TextBlock>(block => block.Text == "Hades"));
                screen.Click(screen.Text("Hidden and ignored"));
                Assert.Equal("2", screen.Text("2").Text);
                Assert.NotEmpty(screen.All<TextBlock>(block => block.Text == "Hades"));

                Button restore = screen.All<Button>(button => button.Content as string == "Restore").First();
                screen.Click(restore);
                Assert.True(screen.PumpUntil(() => screen.ViewModel.HiddenGameCount == 1));
                Assert.Single(screen.ViewModel.Games, game => !game.IsHidden);
                Assert.Contains(screen.ViewModel.Notices, notice => notice.Text == "Game restored");

                screen.Click(screen.All<Button>(button => button.Content as string == "Restore").First());
                Assert.True(screen.PumpUntil(() => !screen.ViewModel.HasHiddenGames));
                Assert.All(screen.ViewModel.Games, game => Assert.False(game.IsHidden));
            });
        }

        [Fact]
        [Trait("Story", "US-124")]
        public void Options_TakeTheKeyboard_KeepItInside_AndGiveItBack()
        {
            Screen.Run(screen =>
            {
                screen.OpenSettings();
                Assert.True(screen.PumpUntil(() => screen.Focused is Button button && button.Classes.Contains("options-tab") && screen.IsInsideSettings(screen.Focused)));

                for (int step = 0; step < 24; step++)
                {
                    screen.Press(Key.Tab);
                    Assert.True(screen.IsInsideSettings(screen.Focused), $"focus left Settings at step {step}: {screen.Focused}");
                }

                screen.Press(Key.Escape);
                Assert.False(screen.IsInsideSettings(screen.Focused));
            });
        }

        [Fact]
        [Trait("Story", "US-074")]
        public void DebugTools_ExistOnlyInADebugBuild_EachBoundToItsCommand()
        {
            Screen.Run(screen =>
            {
                screen.OpenSettings();
                var expected = new (string Label, object Command)[]
                {
                    ("Debug data", screen.ViewModel.DebugDumpDataCommand),
                    ("Refresh covers", screen.ViewModel.RefreshCoversCommand),
                    ("Check IDs", screen.ViewModel.DebugCheckIdsCommand),
                    ("Start Steam silent", screen.ViewModel.DebugLaunchSteamSilentCommand)
                };

                if (screen.ViewModel.IsDebugMode)
                {
                    Rect surface = screen.BoundsOf(screen.Surface);
                    Border card = screen.All<Border>(border => border.Classes.Contains("debug-card")).First();
                    Assert.True(screen.BoundsOf(card).Right <= surface.Left, "the debug card must hang outside the surface");
                    Assert.True(screen.BoundsOf(card).Left >= 0);
                }

                foreach ((string label, object command) in expected)
                {
                    var matches = screen.All<Button>(button => button.Content as string == label).ToList();
                    if (screen.ViewModel.IsDebugMode)
                    {
                        Assert.Same(command, Assert.Single(matches).Command);
                    }
                    else
                    {
                        Assert.Empty(matches);
                    }
                }
            });
        }

        private static readonly Dictionary<string, string[]> SectionRows = new()
        {
            ["Library"] = ["Add games", "Scan for games"],
            ["Steam"] = ["Steam", "Launch Steam quietly"],
            ["App"] = ["Scan on startup", "Close to tray", "Design", "Check for updates", "Reset Codec"]
        };

        private static void AssertShowsOnly(Screen screen, string section)
        {
            foreach ((string name, string[] labels) in SectionRows)
            {
                foreach (string label in labels)
                {
                    bool shown = screen.All<TextBlock>(block => block.Text == label && block.Classes.Contains("setting-label") && screen.IsInsideSettings(block)).Any();
                    Assert.True(shown == (name == section), $"'{label}' of {name} {(shown ? "shows" : "is missing")} while {section} is selected");
                }
            }
        }

        [Fact]
        [Trait("Story", "US-070")]
        public void TheSections_SwitchByClick_AndShowOnlyTheirOwnRows()
        {
            Screen.Run(screen =>
            {
                screen.OpenSettings();
                Assert.Equal("Library", screen.ViewModel.SelectedOptionsSection);
                AssertShowsOnly(screen, "Library");

                foreach (string section in new[] { "Steam", "App", "Library" })
                {
                    screen.SelectSection(section);
                    AssertShowsOnly(screen, section);
                }
            });
        }

        [Fact]
        [Trait("Story", "US-070")]
        public void TheSections_SwitchWithLeftAndRight_AndKeepTheKeyboardOnTheChosenTab()
        {
            Screen.Run(screen =>
            {
                screen.OpenSettings();
                Assert.True(screen.PumpUntil(() => ReferenceEquals(screen.Focused, screen.SectionButton("Library"))));

                screen.Press(Key.Right);
                Assert.Equal("Steam", screen.ViewModel.SelectedOptionsSection);
                Assert.Same(screen.SectionButton("Steam"), screen.Focused);
                AssertShowsOnly(screen, "Steam");

                screen.Press(Key.Right);
                screen.Press(Key.Right);
                Assert.Equal("App", screen.ViewModel.SelectedOptionsSection);
                AssertShowsOnly(screen, "App");

                screen.Press(Key.Left);
                Assert.Equal("Steam", screen.ViewModel.SelectedOptionsSection);
                Assert.Same(screen.SectionButton("Steam"), screen.Focused);
            });
        }

        [Fact]
        [Trait("Story", "US-070")]
        public void OnlyTheChosenTab_TakesTheOnClass_AndTheUnderline()
        {
            Screen.Run(screen =>
            {
                screen.OpenSettings();
                foreach (string chosen in new[] { "Library", "Steam", "App" })
                {
                    screen.SelectSection(chosen);
                    foreach (string section in SectionRows.Keys)
                    {
                        Button tab = screen.SectionButton(section);
                        Border underline = tab.GetVisualDescendants().OfType<Border>().Single(border => border.Classes.Contains("tab-underline"));
                        double expected = section == chosen ? 1 : 0;

                        Assert.Equal(section == chosen, tab.Classes.Contains("on"));
                        Assert.True(screen.PumpUntil(() => Math.Abs(underline.Opacity - expected) < 0.01), $"the {section} underline is at {underline.Opacity} while {chosen} is chosen");
                    }
                }
            });
        }

        [Fact]
        [Trait("Story", "US-070")]
        public void OpeningOptions_AlwaysStartsOnLibrary()
        {
            Screen.Run(screen =>
            {
                screen.OpenSettings();
                screen.SelectSection("App");
                screen.Press(Key.Escape);
                Assert.False(screen.ViewModel.IsSettingsVisible);

                screen.OpenSettings();
                Assert.Equal("Library", screen.ViewModel.SelectedOptionsSection);
            });
        }

        private sealed class CountingPicker : IFilePickerService
        {
            public int Executables { get; private set; }

            public Task<string?> PickExecutableAsync(string? initialDirectory = null)
            {
                Executables++;
                return Task.FromResult<string?>(null);
            }

            public Task<string?> PickLaunchScriptAsync(string? initialDirectory = null) => Task.FromResult<string?>(null);
        }

        [Fact]
        [Trait("Story", "US-052")]
        public void AddAndScan_LiveInTheLibrarySection_AddOpensThePicker_ScanIsWiredAndReachable()
        {
            var picker = new CountingPicker();
            Screen.Run(screen =>
            {
                screen.OpenSettings();
                Button add = screen.OptionsButton("Add games");
                Button scan = screen.OptionsButton("Scan for games");
                Assert.Same(screen.ViewModel.AddGameFromPickerCommand, add.Command);
                Assert.Same(screen.ViewModel.ScanGamesCommand, scan.Command);
                Assert.True(add.IsEnabled);
                Assert.True(scan.IsEnabled);

                Visual? hit = screen.Window.GetVisualAt(screen.BoundsOf(scan).Center);
                Assert.True(hit != null && hit.GetSelfAndVisualAncestors().Contains(scan), "the Scan row is covered by something else");

                screen.Click(add);

                Assert.Equal(1, picker.Executables);
            }, picker: picker);
        }

        private sealed class PendingPicker(Task<string?> pending) : IFilePickerService
        {
            public Task<string?> PickExecutableAsync(string? initialDirectory = null) => pending;
            public Task<string?> PickLaunchScriptAsync(string? initialDirectory = null) => pending;
        }

        [Fact]
        [Trait("Story", "US-091")]
        public void WhileAnAddRuns_AddAndScanInsideOptionsAreDisabled()
        {
            var picked = new TaskCompletionSource<string?>();
            Screen.Run(screen =>
            {
                screen.OpenSettings();
                Button add = screen.OptionsButton("Add games");
                Button scan = screen.OptionsButton("Scan for games");

                screen.Click(add);

                Assert.False(screen.ViewModel.IsUiEnabled);
                Assert.False(add.IsEnabled);
                Assert.False(scan.IsEnabled);

                picked.SetResult(null);
                Assert.True(screen.PumpUntil(() => add.IsEnabled && scan.IsEnabled));
            }, picker: new PendingPicker(picked.Task));
        }

        [Fact]
        [Trait("Story", "US-070")]
        public void EveryInteractiveControlInSettings_IsKnownToTheClickTests()
        {
            var document = Repo.Xml("Codec.Avalonia/Views/SettingsView.axaml");
            int controls = document.Descendants().Count(element =>
                element.Name.LocalName is "ToggleSwitch" or "ToggleButton" ||
                element.Attribute("Command") != null ||
                element.Attribute("Click") != null ||
                element.Attribute("Tapped") != null);

            Assert.Equal(31, controls);
        }
    }
}
