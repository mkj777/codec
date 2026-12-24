using Codec.Helpers;
using Codec.Models;
using Codec.Services.Storage;
using CommunityToolkit.Mvvm.Input;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Codec.ViewModels
{
    public partial class MainViewModel
    {
        // ---------------------------------------------------------------------------------
        // Game Detail Commands
        // ---------------------------------------------------------------------------------

        [RelayCommand]
        private void OpenGameSettings()
        {
            IsGameSettingsOpen = true;
        }

        [RelayCommand]
        private void ToggleGameSettings()
        {
            IsGameSettingsOpen = !IsGameSettingsOpen;
        }

        [RelayCommand]
        private void CloseGameSettings()
        {
            IsGameSettingsOpen = false;
        }

        [RelayCommand]
        private void OpenMediaOverlay(string? media)
        {
            if (!IsDetailsVisible)
                return;

            int index = string.IsNullOrWhiteSpace(media)
                ? 0
                : SelectedGame?.Media.IndexOf(media) ?? 0;

            SelectedMediaIndex = Math.Max(0, index);
            IsMediaOverlayOpen = true;
        }

        [RelayCommand]
        private void CloseMediaOverlay()
        {
            IsMediaOverlayOpen = false;
        }

        // Mainline = main game (0) only
        private const int MainlineFranchiseCategory = 0;
        // Always exclude: bundle (3), mod (5)
        private static readonly HashSet<int> ExcludedFranchiseCategories = new() { 3, 5 };
        private static readonly HashSet<string> LaunchAvailabilityPropertyNames = new(StringComparer.Ordinal)
        {
            nameof(Game.Executable),
            nameof(Game.ImportedFrom),
            nameof(Game.SteamID),
            nameof(Game.EpicAppId),
            nameof(Game.LaunchScript),
            nameof(Game.UseLaunchScriptOverride),
            nameof(Game.UseExecutableOverride),
            nameof(Game.CanLaunch),
            nameof(Game.CanInstall),
            nameof(Game.IsInstalled),
            nameof(Game.IsSteamOwned)
        };

        private LaunchFeedbackState _launchFeedbackState;

        public bool IsLaunchingGame => _launchFeedbackState != LaunchFeedbackState.Idle;

        public bool IsLaunchSpinnerVisible => _launchFeedbackState is LaunchFeedbackState.Launching or LaunchFeedbackState.RequestingInstall;

        public bool IsPlayGlyphVisible => !IsLaunchSpinnerVisible;

        public bool CanPlaySelectedGame => (SelectedGame?.CanLaunch == true || SelectedGame?.CanInstall == true || SelectedGame?.HasBrokenLaunchTarget == true) && !IsLaunchingGame;

        public string PlayButtonText => _launchFeedbackState switch
        {
            LaunchFeedbackState.Launching => "LAUNCHING",
            LaunchFeedbackState.RequestingInstall => "REQUESTING",
            LaunchFeedbackState.Failed => SelectedGame?.CanInstall == true ? "REQUEST FAILED" : "COULDN'T START",
            _ => SelectedGame?.CanInstall == true ? "INSTALL" : SelectedGame?.IsNotInstalled == true ? "NOT INSTALLED" : SelectedGame?.CanLaunch == true ? "PLAY" : "MISSING"
        };

        // The button keeps showing the retained game while Details fades out; only running it
        // needs the page to be open.
        private bool CanRunPlayCommand => CanPlaySelectedGame && IsDetailsVisible;

        public double PlayButtonOpacity => CanPlaySelectedGame ? 1d : 0.46d;

        public string PlayButtonToolTip => _launchFeedbackState switch
        {
            LaunchFeedbackState.Launching => "Launching game",
            LaunchFeedbackState.RequestingInstall => "Requesting install from Steam",
            LaunchFeedbackState.Failed => SelectedGame?.CanInstall == true ? "Steam install request failed" : "Codec couldn't start this game",
            _ => SelectedGame?.CanInstall == true ? "Install through Steam" : SelectedGame?.IsNotInstalled == true ? "Game is not installed" : SelectedGame?.CanLaunch == true ? "Launch game" : "Missing launch target"
        };

        partial void OnIsDetailsVisibleChanged(bool value) => PlayGameCommand.NotifyCanExecuteChanged();

        partial void OnSelectedGameChanged(Game? oldValue, Game? newValue)
        {
            if (oldValue != null)
            {
                oldValue.PropertyChanged -= SelectedGame_PropertyChanged;
            }

            if (newValue != null)
            {
                newValue.PropertyChanged += SelectedGame_PropertyChanged;
            }

            NotifyPlayAvailabilityChanged();
        }

        private void SelectedGame_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == null || LaunchAvailabilityPropertyNames.Contains(e.PropertyName))
            {
                NotifyPlayAvailabilityChanged();
            }
        }

        private void NotifyPlayAvailabilityChanged()
        {
            OnPropertyChanged(nameof(CanPlaySelectedGame));
            OnPropertyChanged(nameof(PlayButtonText));
            OnPropertyChanged(nameof(PlayButtonOpacity));
            OnPropertyChanged(nameof(PlayButtonToolTip));
            PlayGameCommand.NotifyCanExecuteChanged();
        }

        private void SetLaunchFeedbackState(LaunchFeedbackState state)
        {
            _launchFeedbackState = state;
            OnPropertyChanged(nameof(IsLaunchingGame));
            OnPropertyChanged(nameof(IsLaunchSpinnerVisible));
            OnPropertyChanged(nameof(IsPlayGlyphVisible));
            NotifyPlayAvailabilityChanged();
        }

        [RelayCommand]
        private void OpenFranchiseOverlay()
        {
            if (!IsDetailsVisible || SelectedGame?.FranchiseGames == null) return;
            FranchiseFilterMode = 0;
            RebuildFranchiseTimelineItems();
            IsFranchiseOverlayOpen = true;
        }

        [RelayCommand]
        private void SelectFranchiseFilter(int mode) => FranchiseFilterMode = mode;

        [RelayCommand]
        private void CloseFranchiseOverlay() => IsFranchiseOverlayOpen = false;

        // Extended mode: mainline + DLC + expansion + standalone expansion + expanded game + remake + remaster
        private static readonly HashSet<int> ExtendedFranchiseCategories = new() { 0, 1, 2, 4, 8, 9, 10 };

        partial void OnFranchiseFilterModeChanged(int value) => RebuildFranchiseTimelineItems();

        private void RebuildFranchiseTimelineItems()
        {
            if (SelectedGame?.FranchiseGames == null)
            {
                FranchiseTimelineItems = null;
                FranchiseMainlineCount = 0;
                FranchiseExtendedCount = 0;
                FranchiseAllCount = 0;
                return;
            }

            var base_ = SelectedGame.FranchiseGames
                .Where(g => g.ReleaseDate.HasValue)
                .Where(g => !g.IgdbCategory.HasValue || !ExcludedFranchiseCategories.Contains(g.IgdbCategory.Value))
                .ToList();

            FranchiseMainlineCount = base_.Count(g => g.IgdbCategory == MainlineFranchiseCategory);
            FranchiseExtendedCount = base_.Count(g => !g.IgdbCategory.HasValue || ExtendedFranchiseCategories.Contains(g.IgdbCategory.Value));
            FranchiseAllCount = base_.Count;

            IEnumerable<FranchiseGameRef> filtered = FranchiseFilterMode switch
            {
                0 => base_.Where(g => g.IgdbCategory == MainlineFranchiseCategory),
                1 => base_.Where(g => !g.IgdbCategory.HasValue || ExtendedFranchiseCategories.Contains(g.IgdbCategory.Value)),
                _ => base_
            };

            FranchiseTimelineItems = filtered
                .OrderBy(g => g.ReleaseDate)
                .Select((e, i) => new FranchiseTimelineItem(e, i % 2 == 0))
                .ToList();
        }

        private async Task SetLaunchScriptAsync(string launchScriptPath)
        {
            if (SelectedGame == null)
                return;

            string? normalizedPath = NormalizeExistingFilePath(launchScriptPath);
            if (normalizedPath == null)
                return;

            SelectedGame.LaunchScript = normalizedPath;
            SelectedGame.UseLaunchScriptOverride = true;
            SelectedGame.UseExecutableOverride = false;
            OnPropertyChanged(nameof(SelectedGame));
            await _services.LibraryStorage.SaveAsync(Games.ToList());
        }

        [RelayCommand]
        private async Task ChangeLaunchScriptAsync()
        {
            if (!IsDetailsVisible || SelectedGame == null)
                return;

            string? selectedPath = await _filePicker.PickLaunchScriptAsync(GetLaunchPickerInitialDirectory());
            if (selectedPath != null)
                await SetLaunchScriptAsync(selectedPath);
        }

        private async Task SetExecutableAsync(string executablePath)
        {
            if (SelectedGame == null)
                return;

            string? normalizedPath = NormalizeExistingFilePath(executablePath);
            if (normalizedPath == null)
                return;

            SelectedGame.Executable = normalizedPath;
            SelectedGame.FolderLocation = Path.GetDirectoryName(normalizedPath) ?? SelectedGame.FolderLocation;
            SelectedGame.LaunchScript = null;
            SelectedGame.UseLaunchScriptOverride = false;
            SelectedGame.UseExecutableOverride = SelectedGame.IsSteamLaunchTarget
                || SelectedGame.IsEpicLaunchTarget
                || SelectedGame.IsRiotLaunchTarget;
            OnPropertyChanged(nameof(SelectedGame));
            await _services.LibraryStorage.SaveAsync(Games.ToList());
        }

        [RelayCommand]
        private async Task ChangeExecutableAsync()
        {
            if (!IsDetailsVisible || SelectedGame == null)
                return;

            string? selectedPath = await _filePicker.PickExecutableAsync(GetLaunchPickerInitialDirectory());
            if (selectedPath != null)
                await SetExecutableAsync(selectedPath);
        }

        [RelayCommand]
        private async Task ResetLaunchOptionsAsync()
        {
            if (!IsDetailsVisible || SelectedGame == null)
                return;

            SelectedGame.LaunchScript = null;
            SelectedGame.UseLaunchScriptOverride = false;
            SelectedGame.UseExecutableOverride = false;
            OnPropertyChanged(nameof(SelectedGame));
            await _services.LibraryStorage.SaveAsync(Games.ToList());
        }

        private static string? NormalizeExistingFilePath(string? filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                return null;

            try
            {
                string normalizedPath = Path.GetFullPath(filePath);
                return File.Exists(normalizedPath) ? normalizedPath : null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Hides the open game instead of removing it. A removed game came straight back with
        /// the next scan or Steam sync; a hidden one stays in the library, where every
        /// duplicate check still finds it, and only the player's views leave it out.
        /// </summary>
        [RelayCommand]
        private async Task HideSelectedGameAsync()
        {
            if (!IsDetailsVisible || SelectedGame == null)
                return;

            Game selected = SelectedGame;
            Game? gameToHide = Games.Contains(selected)
                ? selected
                : Games.FirstOrDefault(game => game.Id == selected.Id);
            if (gameToHide == null)
                return;

            IsGameSettingsOpen = false;
            // SelectedGame stays: the page is still fading out and keeps showing this game.
            IsDetailsVisible = false;
            SidebarSelectedItem = null;
            gameToHide.IsHidden = true;

            await _services.LibraryStorage.SaveAsync(Games.ToList());
        }

        [RelayCommand(CanExecute = nameof(CanRunPlayCommand))]
        private async Task PlayGameAsync()
        {
            if (!IsDetailsVisible || SelectedGame == null || (!SelectedGame.CanLaunch && !SelectedGame.CanInstall && !SelectedGame.HasBrokenLaunchTarget))
                return;

            bool isInstallRequest = SelectedGame.CanInstall;
            SetLaunchFeedbackState(isInstallRequest
                ? LaunchFeedbackState.RequestingInstall
                : LaunchFeedbackState.Launching);
            bool launched = false;
            Exception? launchError = null;

            try
            {
                bool isSteamGame = SelectedGame.IsSteamLaunchTarget;
                bool isEpicGame = SelectedGame.IsEpicLaunchTarget;
                bool isRiotGame = SelectedGame.IsRiotLaunchTarget;

                if (SelectedGame.CanInstall)
                {
                    _processLauncher.Start(new ProcessStartInfo
                    {
                        FileName = LauncherUris.SteamInstall(SelectedGame.SteamID!.Value),
                        UseShellExecute = true
                    });
                    launched = true;
                }
                else if (SelectedGame.HasCustomLaunchScript && TryLaunchFile(SelectedGame.LaunchScript))
                {
                    launched = true;
                }
                else if (SelectedGame.UseExecutableOverride && TryLaunchFile(SelectedGame.Executable))
                {
                    launched = true;
                }
                else if (isSteamGame)
                {
                    bool steamRunning = _processLauncher.IsRunning("steam");
                    if (LaunchSteamSilent && !steamRunning)
                        TryLaunchSteamSilent();

                    _processLauncher.Start(new ProcessStartInfo
                    {
                        FileName = $"steam://rungameid/{SelectedGame.SteamID!.Value}",
                        UseShellExecute = true
                    });
                    launched = true;
                }
                else if (isEpicGame)
                {
                    _processLauncher.Start(new ProcessStartInfo
                    {
                        FileName = LauncherUris.EpicLaunch(SelectedGame.EpicAppId!),
                        UseShellExecute = true
                    });
                    launched = true;
                }
                else if (isRiotGame && TryLaunchFile(SelectedGame.LaunchScript))
                {
                    launched = true;
                }
                else
                {
                    launched = TryLaunchFile(SelectedGame.Executable);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to launch {SelectedGame.Name}: {ex.Message}");
                launchError = ex;
            }

            if (!launched)
            {
                ShowLaunchFailure(SelectedGame, isInstallRequest, launchError);
                SetLaunchFeedbackState(LaunchFeedbackState.Failed);
                await Task.Delay(1400);
                SetLaunchFeedbackState(LaunchFeedbackState.Idle);
                return;
            }

            if (!isInstallRequest && SelectedGame != null)
            {
                SelectedGame.LastPlayedUtc = DateTime.UtcNow;
                _recentGames = null; // the next visit to Recent counts this launch
                await _services.LibraryStorage.SaveAsync(Games.ToList());
            }

            await Task.Delay(isInstallRequest ? 4000 : 12000);
            SetLaunchFeedbackState(LaunchFeedbackState.Idle);
        }

        private string? GetLaunchPickerInitialDirectory()
        {
            if (SelectedGame == null)
                return null;

            return TryGetExistingDirectory(SelectedGame.LaunchScript)
                ?? (Directory.Exists(SelectedGame.FolderLocation) ? SelectedGame.FolderLocation : null)
                ?? TryGetExistingDirectory(SelectedGame.Executable);
        }

        private static string? TryGetExistingDirectory(string? filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                return null;

            try
            {
                string? directory = Path.GetDirectoryName(filePath);
                return Directory.Exists(directory) ? directory : null;
            }
            catch
            {
                return null;
            }
        }

        private void ShowLaunchFailure(Game game, bool installRequest, Exception? error)
        {
            if (installRequest)
            {
                ShowActionResult($"Couldn't ask Steam to install {game.Name}", "Check that Steam is installed and signed in, then try again.", failed: true);
                return;
            }

            string? target = game.HasCustomLaunchScript ? game.LaunchScript
                : !string.IsNullOrWhiteSpace(game.Executable) ? game.Executable
                : game.LaunchScript;

            string detail;
            if (error != null)
                detail = "Windows would not start it. Open its folder from Game Settings and start it from there, or choose another file.";
            else if (string.IsNullOrWhiteSpace(target))
                detail = "Codec has no file to start. Choose one in Game Settings.";
            else
                detail = $"{Path.GetFileName(target)} is missing. If the game moved, choose its new file in Game Settings.";

            ShowActionResult($"Couldn't start {game.Name}", detail, failed: true);
        }

        private bool TryLaunchFile(string? filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                return false;

            _processLauncher.Start(new ProcessStartInfo
            {
                FileName = filePath,
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(filePath)
            });

            return true;
        }

        [RelayCommand]
        private void OpenGameFolder()
        {
            if (!IsDetailsVisible || SelectedGame == null)
                return;

            try
            {
                string folderPath = SelectedGame.FolderLocation;

                if (!string.IsNullOrWhiteSpace(folderPath) && Directory.Exists(folderPath))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "explorer.exe",
                        Arguments = $"\"{folderPath}\"",
                        UseShellExecute = true
                    });
                }
                else
                {
                    ShowActionResult("Folder not found", $"{SelectedGame.Name} is not there any more. If it moved, choose its new file in Game Settings.", failed: true);
                }
            }
            catch (Exception ex)
            {
                ShowActionResult("Could not open the folder", "Open it from Windows Explorer, or choose the game's file again in Game Settings.", failed: true);
            }
        }

        // ---------------------------------------------------------------------------------
        // Game Selection (offline-first: show immediately, refresh in background)
        // ---------------------------------------------------------------------------------

        /// <summary>
        /// Asks the rail to bring a game's row to the top of the list. Raised whenever a game is
        /// opened from somewhere other than the rail itself; a row that was just clicked is
        /// already under the pointer and stays where it is.
        /// </summary>
        public event Action<Game>? RailRevealRequested;

        /// <summary>Opens a game from the shelf, or anywhere else outside the rail.</summary>
        [RelayCommand]
        private void SelectGame(Game game)
        {
            OpenGame(game);
            RequestRailReveal(game);
        }

        /// <summary>Opens a game from its rail row, which leaves the rail where it is.</summary>
        [RelayCommand]
        private void SelectGameFromRail(Game game) => OpenGame(game);

        private void OpenGame(Game game)
        {
            SelectedGame = game;
            IsDetailsVisible = true;

            // The rail row is a button, so clicking it never reached the ListBox's own
            // selection and only a right click highlighted anything. Marking the selection
            // here also highlights games opened from the shelf, which is what the rail is for.
            if (SidebarFilteredGames.Contains(game))
                SidebarSelectedItem = game;
        }

        private void RequestRailReveal(Game game)
        {
            if (SidebarFilteredGames.Contains(game))
                RailRevealRequested?.Invoke(game);
        }

        private static void ApplyDisplayedAssetHydration(Game game, Services.Fetching.DisplayedAssetService.DisplayedAssetHydrationResult hydration)
        {
            game.GridDbId = hydration.GridDbId ?? game.GridDbId;
            game.LibraryCapsuleCache = hydration.CapsuleCachePath;
            game.HasHeroAssetSource = hydration.HasHeroSource;
            game.LibraryHeroUrl = hydration.HeroUrl;
            game.LibraryHeroCache = hydration.HeroCachePath;
            game.HasLogoAssetSource = hydration.HasLogoSource;
            game.LibraryLogoUrl = hydration.LogoUrl;
            game.LibraryLogoCache = hydration.LogoCachePath;
        }
    }

    internal enum LaunchFeedbackState
    {
        Idle,
        Launching,
        RequestingInstall,
        Failed
    }
}
