using Codec.Models;
using Codec.Helpers;
using Codec.Infrastructure;
using Codec.Services;
using Codec.Services.Importing;
using Codec.Services.Resolving;
using Codec.Services.Scanning;
using Codec.Services.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System;
using System.Collections.Specialized;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AppSettings = Codec.Services.Storage.AppSettings;

namespace Codec.ViewModels
{
    public partial class MainViewModel : ObservableObject
    {
        private const int SidebarSearchDebounceDelayMs = 60;

        /// <summary>Long enough to read two lines before the process is replaced.</summary>
        private const int ResetNoticeDurationMs = 2400;
        private static readonly StringComparer GameNameComparer = StringComparer.CurrentCultureIgnoreCase;

        private readonly IUiDispatcher _uiDispatcher;
        private readonly IFilePickerService _filePicker;
        private readonly IWindowService _windowService;
        private readonly IProcessLauncher _processLauncher;
        private readonly ServiceHost _services;
        private readonly LibraryImportCoordinator _importCoordinator;
        private CancellationTokenSource? _sidebarSearchDebounceCts;
        private string _appliedSearchText = string.Empty;
        private string[] _appliedSearchTokens = Array.Empty<string>();
        private AppSettings _appSettings = new();
        private bool _suppressSettingsSave = false;
        private readonly HashSet<Game> _trackedLibraryGames = new();
        private Task? _backgroundMaintenanceTask;

        public RangeObservableCollection<Game> Games { get; } = new();
        public RangeObservableCollection<Game> SidebarFilteredGames { get; } = new();
        public RangeObservableCollection<Game> DisplayedGames { get; } = new();
        public ObservableCollection<Game> StartupCoverGames { get; } = new();
        public ObservableCollection<ImportFilterItem> AvailableImportSources { get; } = new();

        public bool HasStartupCovers => StartupCoverGames.Count > 0;
        public bool HasMultipleImportSources => AvailableImportSources.Count > 1;

        [ObservableProperty]
        private string? _selectedImportFilter;

        public MainViewModel(
            ServiceHost services,
            IUiDispatcher uiDispatcher,
            IFilePickerService filePicker,
            IWindowService windowService,
            IProcessLauncher? processLauncher = null)
        {
            _services = services;
            _uiDispatcher = uiDispatcher;
            _filePicker = filePicker;
            _windowService = windowService;
            _processLauncher = processLauncher ?? new SystemProcessLauncher();
            _importCoordinator = new LibraryImportCoordinator(
                _services.GameImportPipeline,
                new GameScanner(_services.GameName, _services.Igdb, _services.ScanResources),
                GetLibrarySnapshotAsync,
                CommitImportedGameAsync,
                CompleteMissingGameMetadataAsync,
                _services.ScanConcurrency);
            _importCoordinator.StatusChanged += ImportCoordinator_StatusChanged;
            _importCoordinator.NotificationRaised += ImportCoordinator_NotificationRaised;
            _services.Updates.StatusChanged += OnUpdateStatusChanged;
            OnUpdateStatusChanged(); // sync current state immediately (race-safe)
            Games.CollectionChanged += Games_CollectionChanged;
            InitializeNoticeTracking();
            RefreshSidebarFilteredGames();
            RefreshAvailableImportSources();
            RefreshDisplayedGames();
        }

        // ---------------------------------------------------------------------------------
        // Observable Properties
        // ---------------------------------------------------------------------------------

        private IEnumerable<Game> ReadyLibraryGames => Games.Where(IsReadyForLibrary);
        public bool HasGames => ReadyLibraryGames.Any();
        public bool IsEmptyLibrary => !HasGames;
        public int LibraryGameCount => ReadyLibraryGames.Count();
        public string LibraryGameLabel => LibraryGameCount == 1 ? "game" : "games";
        public int InstalledLibraryGameCount => ReadyLibraryGames.Count(game => game.IsInstalled);
        public int NotInstalledLibraryGameCount => LibraryGameCount - InstalledLibraryGameCount;
        public bool HasNotInstalledLibraryGames => NotInstalledLibraryGameCount > 0;
        public string LibraryTotalSizeText => FormatLibrarySize(
            ReadyLibraryGames.Sum(game => Math.Max(0L, game.FolderSize)));
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsLibraryGridVisible))]
        private bool _isDetailsVisible;

        public bool IsLibraryGridVisible => !IsDetailsVisible;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsEmptyLibraryVisible))]
        [NotifyPropertyChangedFor(nameof(IsEmptyViewVisible))]
        private bool _isInitialLoading = true;

        [ObservableProperty]
        private bool _isOnboardingVisible;

        [ObservableProperty]
        private string _loadingTitle = "Finding your games...";

        [ObservableProperty]
        private string _loadingSubtitle = "This will take a few minutes...";

        [ObservableProperty]
        private Game? _selectedGame;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(OnboardingScanActivity))]
        private bool _isScanning;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanStartScan))]
        private bool _isImportActive;

        public bool CanStartScan => !IsImportActive && IsUiEnabled;

        [ObservableProperty] private bool _isScanProgressVisible;
        [ObservableProperty] private string _scanProgressMessage = string.Empty;
        [ObservableProperty] private bool _scanProgressIsIndeterminate = true;
        [ObservableProperty] private double _scanProgressValue;
        [ObservableProperty] private double _scanProgressMaximum = 1;
        [ObservableProperty] private double _scanProgressMinimum;

        [ObservableProperty] private bool _isAppSpinnerActive;
        [ObservableProperty] private bool _isGameSettingsOpen;
        [ObservableProperty] private bool _isMediaOverlayOpen;
        [ObservableProperty] private int _selectedMediaIndex;
        [ObservableProperty] private bool _isFranchiseOverlayOpen;
        [ObservableProperty] private List<FranchiseTimelineItem>? _franchiseTimelineItems;
        // 0 = Mainline only, 1 = Extended, 2 = All
        [ObservableProperty] private int _franchiseFilterMode;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(FranchiseMainlineLabel))]
        private int _franchiseMainlineCount;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(FranchiseExtendedLabel))]
        private int _franchiseExtendedCount;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(FranchiseAllLabel))]
        private int _franchiseAllCount;

        public string FranchiseMainlineLabel => $"Mainline ({FranchiseMainlineCount})";
        public string FranchiseExtendedLabel => $"Extended ({FranchiseExtendedCount})";
        public string FranchiseAllLabel => $"All ({FranchiseAllCount})";
        [ObservableProperty] private bool _isSettingsVisible;

        public const string LibrarySection = "Library";
        public const string SteamSection = "Steam";
        public const string AppSection = "App";

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsLibrarySectionSelected))]
        [NotifyPropertyChangedFor(nameof(IsSteamSectionSelected))]
        [NotifyPropertyChangedFor(nameof(IsAppSectionSelected))]
        private string _selectedOptionsSection = LibrarySection;

        public bool IsLibrarySectionSelected => SelectedOptionsSection == LibrarySection;
        public bool IsSteamSectionSelected => SelectedOptionsSection == SteamSection;
        public bool IsAppSectionSelected => SelectedOptionsSection == AppSection;

        [RelayCommand]
        private void SelectOptionsSection(string? section)
        {
            if (section is LibrarySection or SteamSection or AppSection)
                SelectedOptionsSection = section;
        }

        partial void OnSelectedOptionsSectionChanged(string value)
        {
            IsResetConfirmVisible = false;
            IsDisconnectConfirmVisible = false;
        }

        partial void OnIsSettingsVisibleChanged(bool value)
        {
            if (value)
            {
                SelectedOptionsSection = LibrarySection;
            }
            else
            {
                IsResetConfirmVisible = false;
                IsDisconnectConfirmVisible = false;
            }
        }

        [ObservableProperty] private bool _isResetConfirmVisible;
        [ObservableProperty] private bool _isDisconnectConfirmVisible;
        [ObservableProperty] private bool _isCloseChoiceVisible;
        [ObservableProperty]
        private bool _isSidebarCollapsed;
        [ObservableProperty] private bool _scanOnStartup;
        [ObservableProperty] private bool _launchSteamSilent;
        [ObservableProperty] private bool _closeToTray;
        public bool HasCloseBehaviorChoice => _appSettings.CloseToTray.HasValue;

        public bool HasCompletedOnboarding => _appSettings.OnboardingCompleted;
        /// <summary>
        /// False while one whole-library operation owns the app.
        ///
        /// A cover refresh, an add and a reset all rewrite the same library, so search, the
        /// game list, Add, Scan and Settings close for the duration rather than letting a
        /// second one start on top of the first.
        /// </summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanStartScan))]
        private bool _isUiEnabled = true;
        [ObservableProperty] private bool _isImportStatusVisible;
        private bool _isBackgroundStartupScan;

        [ObservableProperty] private bool _isScanCompleteVisible;
        [ObservableProperty] private bool _isGameNotAddedToastVisible;
        [ObservableProperty] private bool _isGameAlreadyAddedToastVisible;
        [ObservableProperty] private bool _isGameMissingToastVisible;
        [ObservableProperty] private int _scanCompleteAddedCount;
        [ObservableProperty] private string _importStatusMessage = string.Empty;
        [ObservableProperty] private bool _isResetting;
        [ObservableProperty] private bool _isResetErrorVisible;
        [ObservableProperty] private string _resetErrorMessage = string.Empty;
        [ObservableProperty] private int _queuedCount;
        [ObservableProperty] private int _processingCount;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(OnboardingAddedText))]
        private int _addedCount;
        [ObservableProperty] private int _skippedCount;
        [ObservableProperty] private int _failedCount;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(OnboardingScanActivity))]
        private int _importRemainingCount;
        [ObservableProperty] private Game? _sidebarSelectedItem;
        [ObservableProperty] private string _searchText = string.Empty;
        [ObservableProperty] private bool _isUpdateBannerVisible;
        [ObservableProperty] private bool _isUpdateCheckingVisible;
        [ObservableProperty] private bool _isUpdateDownloadingVisible;
        [ObservableProperty] private int _updateDownloadProgress;
        [ObservableProperty] private bool _isUpdateErrorVisible;
        [ObservableProperty] private string _updateErrorMessage = string.Empty;
        [ObservableProperty] private bool _isUpdateNoUpdateVisible;
        [ObservableProperty] private bool _isUpdateDevModeVisible;
        [ObservableProperty] private bool _isAdminWarningVisible = IsAdministrator();

        public string AppVersion => $"v{Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "?"}";

        [ObservableProperty]
        private bool _isDebugMode =
#if DEBUG
            true;
#else
            false;
#endif

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(SortLabel))]
        [NotifyPropertyChangedFor(nameof(SortArrowKind))]
        [NotifyPropertyChangedFor(nameof(SortAccessibleName))]
        [NotifyPropertyChangedFor(nameof(ShowFolderSizeTag))]
        [NotifyPropertyChangedFor(nameof(ShowDateAddedTag))]
        private int _selectedSortIndex = 0; // 0=Alphabetic, 1=FolderSize desc, 2=DateAdded desc

        public string SortLabel => SelectedSortIndex switch
        {
            0 => "Alphabetic",
            1 => "Alphabetic",
            2 => "Folder Size",
            3 => "Folder Size",
            4 => "Date Added",
            5 => "Date Added",
            _ => "Alphabetic",
        };

        /// <summary>Down for 0, 2 and 4 (A to Z, largest, newest first), up for 1, 3 and 5.</summary>
        public Lucide.Avalonia.LucideIconKind SortArrowKind => SelectedSortIndex is 1 or 3 or 5
            ? Lucide.Avalonia.LucideIconKind.ArrowUp
            : Lucide.Avalonia.LucideIconKind.ArrowDown;

        public string SortAccessibleName => SelectedSortIndex switch
        {
            1 => "Alphabetic, Z to A",
            2 => "Folder size, largest first",
            3 => "Folder size, smallest first",
            4 => "Date added, newest first",
            5 => "Date added, oldest first",
            _ => "Alphabetic, A to Z",
        };

        public bool ShowFolderSizeTag => SelectedSortIndex == 2 || SelectedSortIndex == 3;
        public bool ShowDateAddedTag => SelectedSortIndex == 4 || SelectedSortIndex == 5;

        /// <summary>
        /// Copy for the cold-start loading panel. Visibility belongs to
        /// <see cref="IsInitialLoading"/>; later work reports through the notice pill
        /// rather than covering the shelf.
        /// </summary>
        public void SetLoadingCopy(string? title = null, string? subtitle = null)
        {
            if (!string.IsNullOrWhiteSpace(title))
                LoadingTitle = title;
            if (subtitle != null)
                LoadingSubtitle = subtitle;
        }

        // ---------------------------------------------------------------------------------
        // Navigation
        // ---------------------------------------------------------------------------------

        [RelayCommand]
        private void RestartToUpdate()
        {
            _services.Updates.ApplyUpdateAndRestart();
        }

        private void OnUpdateStatusChanged()
        {
            _uiDispatcher.Post(() =>
            {
                var s = _services.Updates;
                IsUpdateCheckingVisible = s.Status == UpdateStatus.Checking;
                IsUpdateDownloadingVisible = s.Status == UpdateStatus.Downloading;
                IsUpdateBannerVisible = s.Status == UpdateStatus.Ready;
                IsUpdateNoUpdateVisible = s.Status == UpdateStatus.NoUpdateFound;
                IsUpdateErrorVisible = s.Status == UpdateStatus.Error;
                IsUpdateDevModeVisible = s.Status == UpdateStatus.DevelopmentMode;
                UpdateDownloadProgress = s.DownloadProgress;
                UpdateErrorMessage = s.ErrorMessage ?? string.Empty;
            });
        }

        [RelayCommand]
        private void Back()
        {
            if (IsMediaOverlayOpen)
            {
                IsMediaOverlayOpen = false;
                return;
            }

            if (IsFranchiseOverlayOpen)
            {
                IsFranchiseOverlayOpen = false;
                return;
            }

            if (IsGameSettingsOpen)
            {
                IsGameSettingsOpen = false;
                return;
            }

            IsDetailsVisible = false;
            SidebarSelectedItem = null;
        }

        [RelayCommand]
        private void ToggleSidebar() => IsSidebarCollapsed = !IsSidebarCollapsed;

        // ---------------------------------------------------------------------------------
        // Library Lifecycle
        // ---------------------------------------------------------------------------------

        public async Task LoadLibraryAsync()
        {
            _services.LibraryStorage.EnsureStorageInitialized();

            _appSettings = await _services.AppSettings.LoadAsync();
            _suppressSettingsSave = true;
            ScanOnStartup = _appSettings.ScanOnStartup;
            LaunchSteamSilent = _appSettings.LaunchSteamSilent;
            CloseToTray = _appSettings.CloseToTray ?? false;
            SelectedSortIndex = _appSettings.SelectedSortIndex;
            IsSidebarCollapsed = _appSettings.IsSidebarCollapsed;
            SelectedThemeIndex = Math.Max(0, Array.FindIndex(CodecThemes.Names,
                name => string.Equals(name, _appSettings.Theme, StringComparison.OrdinalIgnoreCase)));
            _suppressSettingsSave = false;
            OnPropertyChanged(nameof(HasCloseBehaviorChoice));
            InitializeSteamIntegration();

            var saved = await _services.LibraryStorage.LoadAsync();
            switch (_services.LibraryStorage.LastLoadOutcome)
            {
                case StorageLoadOutcome.RecoveredFromBackup:
                    IsLibraryRestoredVisible = true;
                    break;
                case StorageLoadOutcome.Unreadable:
                    // The empty shelf is a damaged library, not a fresh install. The original was
                    // set aside on disk, so the session stays hands off: no onboarding, no scan.
                    _isLibraryUnreadable = true;
                    IsLibraryUnreadableVisible = true;
                    break;
            }

            PrepareStartupCoverGames(saved);
            int selectedSortIndex = SelectedSortIndex;
            var sortedSavedGames = await Task.Run(() => GetSortedGames(saved, selectedSortIndex).ToList());

            Games.ReplaceAll(sortedSavedGames);

            // The icon backfill is the first maintenance step. Marking its candidates now lets
            // their rows wait as skeletons instead of showing the cover first; the backfill
            // clears each one when its lookup ends.
            Services.Fetching.GameIconService.MarkPendingLookups(Games);

            IsInitialLoading = false;
            IsOnboardingVisible = Games.Count == 0 && CanOfferOnboarding;
        }

        private bool _isLibraryUnreadable;

        /// <summary>
        /// Onboarding is for a first run. A library that failed to load also leaves an empty
        /// shelf, and offering setup over it would read as "start again".
        /// </summary>
        private bool CanOfferOnboarding => !_appSettings.OnboardingCompleted && !_isLibraryUnreadable;

        [RelayCommand]
        private Task CheckForUpdatesAsync() => _services.Updates.CheckAndDownloadAsync();

        /// <summary>
        /// Runs one whole-library operation with the rest of the shelf closed.
        ///
        /// Doubles as the reentry guard: a second Refresh covers cannot start while the first
        /// is still walking the library, which is how it could be started twice from Settings.
        /// </summary>
        private async Task RunExclusiveAsync(Func<Task> operation)
        {
            if (!IsUiEnabled)
                return;

            IsUiEnabled = false;
            try
            {
                await operation();
            }
            finally
            {
                IsUiEnabled = true;
            }
        }

        /// <summary>
        /// A full reset replaces the process, so the only chance to say what is happening is
        /// before it starts. The overlay is held long enough to be read, which is what the
        /// WinUI build did and the port dropped.
        /// </summary>
        [RelayCommand]
        private async Task ResetApplicationAsync()
        {
            if (IsResetting)
                return;

            IsResetting = true;
            IsUiEnabled = false;
            IsResetConfirmVisible = false;
            IsSettingsVisible = false;
            IsResetErrorVisible = false;

            await Task.Delay(ResetNoticeDurationMs);

            try
            {
                _services.AppReset.StartFullResetAndRestart();
            }
            catch (Exception exception)
            {
                // Reset needs PowerShell to outlive the process it deletes. Without it the
                // service throws a message written to be read, so it must reach the surface
                // rather than take the application down with it.
                Debug.WriteLine($"[Reset] failed: {exception}");
                IsResetting = false;
                IsUiEnabled = true;
                ResetErrorMessage = exception.Message;
                IsResetErrorVisible = true;
            }
        }

        private static bool IsAdministrator()
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }

        public Task StartBackgroundMaintenanceAsync()
            => _backgroundMaintenanceTask ??= _services.ScanResources.RunAsBackgroundAsync(RunBackgroundMaintenanceCoreAsync);

        private async Task RunBackgroundMaintenanceCoreAsync()
        {
            // First: the rail shows skeletons for every icon-less game until this ends, so it
            // must not wait behind the scan, the Steam sync and the image refresh.
            await RunMaintenanceStepAsync("icons", () => BackfillGameIconsAsync(CancellationToken.None));
            await RunMaintenanceStepAsync("install states", RefreshInstallStatesAsync);

            if (_appSettings.OnboardingCompleted && _appSettings.ScanOnStartup && !_isLibraryUnreadable)
                await RunMaintenanceStepAsync("startup scan", ScanGamesOnStartupAsync);

            if (IsSteamConnected)
                await RunMaintenanceStepAsync("Steam sync", () => SyncSteamLibraryCoreAsync(useQr: false, isBackground: true));

            // Hidden games get no artwork refresh and no store warmups until they are restored.
            var librarySnapshot = Games.Where(game => !game.IsHidden).ToList();
            await RunMaintenanceStepAsync("image refresh", () => SilentUpdateImagesAsync(librarySnapshot));
            QueueBackgroundPrefetch(librarySnapshot);

            while (true)
            {
                await Task.Delay(TimeSpan.FromMinutes(30));
                if (IsSteamConnected)
                    await RunMaintenanceStepAsync("Steam achievements", RefreshSteamAchievementsMaintenanceAsync);
            }
        }

        private static async Task RunMaintenanceStepAsync(string name, Func<Task> work)
        {
            try
            {
                await work();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Maintenance] {name} failed: {ex.Message}");
            }
        }

        private void PrepareStartupCoverGames(IReadOnlyList<Game> games)
        {
            StartupCoverGames.Clear();
            var cachedGames = games
                .Where(game => !game.IsHidden && HasLocalStartupCover(game.LibraryCapsuleCache))
                .Take(9)
                .ToList();

            if (cachedGames.Count > 0)
            {
                for (int index = 0; index < 9; index++)
                    StartupCoverGames.Add(cachedGames[index % cachedGames.Count]);
            }

            OnPropertyChanged(nameof(HasStartupCovers));
        }

        private static bool HasLocalStartupCover(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return false;

            try
            {
                if (Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.IsFile)
                    return File.Exists(uri.LocalPath);

                return File.Exists(path);
            }
            catch
            {
                return false;
            }
        }

        public async Task CompleteOnboardingAsync(bool scanOnStartup, bool launchSteamSilent)
        {
            _appSettings.OnboardingCompleted = true;
            _appSettings.ScanOnStartup = scanOnStartup;
            _appSettings.LaunchSteamSilent = launchSteamSilent;
            _suppressSettingsSave = true;
            ScanOnStartup = scanOnStartup;
            LaunchSteamSilent = launchSteamSilent;
            _suppressSettingsSave = false;
            await _services.AppSettings.SaveAsync(_appSettings);
        }

        /// <summary>
        /// Leaving onboarding uncovers the shelf, which was filling behind it the whole time.
        /// One full pass here means it is shown as it is now, whatever was skipped meanwhile.
        /// </summary>
        partial void OnIsOnboardingVisibleChanged(bool value)
        {
            if (!value)
                RefreshLibraryVisibility();
        }

        public Task CancelImportAsync() => _importCoordinator.CancelAndDrainAsync();

        partial void OnIsSidebarCollapsedChanged(bool value)
        {
            if (_suppressSettingsSave) return;
            _appSettings.IsSidebarCollapsed = value;
            _ = _services.AppSettings.SaveAsync(_appSettings);
        }

        /// <summary>The design's place in <see cref="CodecThemes.Names"/>; the settings menu binds to it.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(SelectedThemeName))]
        private int _selectedThemeIndex;

        public string SelectedThemeName => CodecThemes.Names[Math.Clamp(SelectedThemeIndex, 0, CodecThemes.Names.Length - 1)];

        partial void OnSelectedThemeIndexChanged(int value)
        {
            CodecThemes.Apply(SelectedThemeName);
            if (_suppressSettingsSave) return;
            _appSettings.Theme = SelectedThemeName;
            _ = _services.AppSettings.SaveAsync(_appSettings);
        }

        partial void OnScanOnStartupChanged(bool value)
        {
            if (_suppressSettingsSave) return;
            _appSettings.ScanOnStartup = value;
            _ = _services.AppSettings.SaveAsync(_appSettings);
        }

        partial void OnLaunchSteamSilentChanged(bool value)
        {
            if (_suppressSettingsSave) return;
            _appSettings.LaunchSteamSilent = value;
            _ = _services.AppSettings.SaveAsync(_appSettings);
        }

        partial void OnCloseToTrayChanged(bool value)
        {
            if (_suppressSettingsSave) return;
            _appSettings.CloseToTray = value;
            OnPropertyChanged(nameof(HasCloseBehaviorChoice));
            _ = _services.AppSettings.SaveAsync(_appSettings);
        }

        public async Task SetCloseToTrayAsync(bool value)
        {
            _suppressSettingsSave = true;
            CloseToTray = value;
            _suppressSettingsSave = false;
            _appSettings.CloseToTray = value;
            OnPropertyChanged(nameof(HasCloseBehaviorChoice));
            await _services.AppSettings.SaveAsync(_appSettings);
        }

        /// <summary>
        /// Records where the window was left. Routed through the ViewModel's settings copy so
        /// there is still exactly one writer to settings.json.
        /// </summary>
        public void SaveWindowPlacement(int? x, int? y, double width, double height, bool maximized)
        {
            _appSettings.WindowX = x;
            _appSettings.WindowY = y;
            _appSettings.WindowWidth = width;
            _appSettings.WindowHeight = height;
            _appSettings.WindowMaximized = maximized;
            _ = _services.AppSettings.SaveAsync(_appSettings);
        }

        public string? TryLaunchSteamSilent()
        {
            string? path = _appSettings.SteamClientPath;
            if (string.IsNullOrEmpty(path))
                return "Steam client path not found. Run a game scan first.";
            if (!System.IO.File.Exists(path))
                return $"steam.exe not found at:\n{path}";
            try
            {
                _processLauncher.Start(new System.Diagnostics.ProcessStartInfo(path, "-silent") { UseShellExecute = true });
                return null;
            }
            catch (Exception ex)
            {
                return "Steam did not start. Check the path in Options, or start Steam yourself.";
            }
        }

        [RelayCommand]
        private async Task ScanGamesAsync()
        {
            PauseSilentImageUpdate();
            try
            {
                // Onboarding owns the surface while it drives the first scan.
                if (!IsOnboardingOwningScreen)
                    IsOnboardingVisible = false;

                await _importCoordinator.StartScanAsync();
                await _importCoordinator.WaitForIdleAsync();
                await RefreshInstallStatesAsync();

                if (!IsOnboardingScanActive)
                    IsOnboardingVisible = Games.Count == 0 && !IsImportStatusVisible && CanOfferOnboarding;
            }
            finally
            {
                ResumeSilentImageUpdate();
            }
        }

        private async Task ScanGamesOnStartupAsync()
        {
            PauseSilentImageUpdate();
            try
            {
                _isBackgroundStartupScan = true;
                await _importCoordinator.StartScanAsync();
                await _importCoordinator.WaitForIdleAsync();
                await RefreshInstallStatesAsync();
            }
            finally
            {
                ResumeSilentImageUpdate();
            }
        }

        public async Task<ImportEnqueueResult> AddGameCommand(string executablePath)
        {
            IsOnboardingVisible = false;

            // A hidden game never left the library, so the coordinator would call it a
            // duplicate. Picking it again is the player asking for it back.
            Game? hiddenMatch = FindOnlyHiddenGameByExecutable(executablePath);
            if (hiddenMatch != null)
            {
                await RestoreHiddenGameAsync(hiddenMatch);
                return new ImportEnqueueResult(ImportEnqueueResultStatus.Accepted, "Restored a hidden game.");
            }

            var result = await _importCoordinator.EnqueueManualExecutableAsync(executablePath);
            if (!result.IsAccepted && Games.Count == 0)
            {
                IsOnboardingVisible = CanOfferOnboarding;
            }
            if (result.Status == ImportEnqueueResultStatus.Invalid)
            {
                IsGameNotAddedToastVisible = true;
                RenewNotice(NoticeIds.GameNotAdded);
            }
            else if (result.Status == ImportEnqueueResultStatus.Missing)
            {
                IsGameMissingToastVisible = true;
                RenewNotice(NoticeIds.GameMissing);
            }
            else if (result.Status == ImportEnqueueResultStatus.Duplicate)
            {
                IsGameAlreadyAddedToastVisible = true;
                RenewNotice(NoticeIds.GameAlreadyAdded);
            }
            return result;
        }

        /// <summary>
        /// The hidden game the coordinator's duplicate check would hit, using its rule: full
        /// path, executable compared ordinal ignore case. Null when a visible game also uses
        /// that executable, so a real duplicate still answers as one.
        /// </summary>
        private Game? FindOnlyHiddenGameByExecutable(string executablePath)
        {
            if (string.IsNullOrWhiteSpace(executablePath))
                return null;

            string normalizedPath;
            try
            {
                normalizedPath = Path.GetFullPath(executablePath);
            }
            catch
            {
                // The coordinator reports an unusable path itself.
                return null;
            }

            Game? hidden = null;
            foreach (Game game in Games)
            {
                if (!string.Equals(game.Executable, normalizedPath, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!game.IsHidden)
                    return null;
                hidden ??= game;
            }

            return hidden;
        }

        /// <summary>
        /// Add by executable. The import can throw on a file the pipeline cannot read at all,
        /// and without this the exception went to the crash log and the player saw nothing.
        /// </summary>
        [RelayCommand]
        private Task AddGameFromPickerAsync() => RunExclusiveAsync(async () =>
        {
            string? executablePath = await _filePicker.PickExecutableAsync();
            if (executablePath == null)
                return;

            try
            {
                await AddGameCommand(executablePath);
            }
            catch (Exception exception)
            {
                Debug.WriteLine($"[Add] import failed: {exception}");
                ShowActionResult("Could not add that game", "Check that the file still exists and try again.", failed: true);
            }
        });

        [RelayCommand]
        private async Task OpenExternalLinkAsync(string? address)
        {
            // Addresses come unchecked from online databases, and the shell would start any kind.
            if (!Uri.TryCreate(address, UriKind.Absolute, out Uri? uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                return;
            }

            try
            {
                await _windowService.OpenExternalUriAsync(uri);
            }
            catch (Exception exception)
            {
                Debug.WriteLine($"[Link] could not open '{uri}': {exception.Message}");
                ShowActionResult("Could not open that page", "Check that a browser is installed, then try again.", failed: true);
            }
        }

        // ---------------------------------------------------------------------------------
        // Sidebar Search & Filter
        // ---------------------------------------------------------------------------------

        partial void OnSearchTextChanged(string value)
        {
            string normalizedSearchText = NormalizeSearchText(value);

            _sidebarSearchDebounceCts?.Cancel();
            _sidebarSearchDebounceCts?.Dispose();

            var debounceCts = new CancellationTokenSource();
            _sidebarSearchDebounceCts = debounceCts;
            _ = DebounceSidebarSearchAsync(normalizedSearchText, debounceCts);
        }

        private async Task DebounceSidebarSearchAsync(string searchText, CancellationTokenSource debounceCts)
        {
            try
            {
                await Task.Delay(SidebarSearchDebounceDelayMs, debounceCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            void ApplySearch()
            {
                if (!ReferenceEquals(_sidebarSearchDebounceCts, debounceCts))
                    return;

                bool searchChanged = !string.Equals(_appliedSearchText, searchText, StringComparison.Ordinal);
                _appliedSearchText = searchText;
                _appliedSearchTokens = searchText.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                _sidebarSearchDebounceCts = null;
                debounceCts.Dispose();
                RefreshSidebarFilteredGames(searchChanged);
                RefreshDisplayedGames();
            }

            if (_uiDispatcher.CheckAccess)
                ApplySearch();
            else
                _uiDispatcher.Post(ApplySearch);
        }

        private bool _isLibraryChangePending;

        private void Games_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            SyncLibraryGameSubscriptions(e);

            // Load, sort and dedupe replace everything, and the shelf has to show the result
            // in the same frame.
            if (e.Action == NotifyCollectionChangedAction.Reset)
            {
                ApplyLibraryChange();
                return;
            }

            // Single adds come in bursts during imports. Each used to re-sort and re-diff the
            // whole shelf; one pass per dispatcher turn shows the same result.
            ScheduleLibraryChange();
        }

        private void ScheduleLibraryChange()
        {
            if (_isLibraryChangePending)
                return;

            _isLibraryChangePending = true;
            _uiDispatcher.Post(ApplyPendingLibraryChange, UiDispatchPriority.Background);
        }

        /// <summary>A pass that ran in the meantime has already shown what this one would.</summary>
        private void ApplyPendingLibraryChange()
        {
            if (_isLibraryChangePending)
                ApplyLibraryChange();
        }

        /// <summary>
        /// Runs during a Steam sync as well. Skipping it then kept every game a scan committed
        /// alongside the sync off the shelf, and left the empty state standing over a full one.
        /// The pass is coalesced per dispatcher turn, so the sync's batches cost one pass each.
        /// </summary>
        private void ApplyLibraryChange()
        {
            _isLibraryChangePending = false;
            RefreshHiddenGames();
            RefreshLibraryVisibility();
        }

        private void SyncLibraryGameSubscriptions(NotifyCollectionChangedEventArgs e)
        {
            if (e.Action == NotifyCollectionChangedAction.Reset)
            {
                foreach (var game in _trackedLibraryGames)
                    game.PropertyChanged -= LibraryGame_PropertyChanged;

                _trackedLibraryGames.Clear();
                foreach (var game in Games)
                    TrackLibraryGame(game);
                return;
            }

            if (e.OldItems != null)
            {
                foreach (Game game in e.OldItems)
                {
                    game.PropertyChanged -= LibraryGame_PropertyChanged;
                    _trackedLibraryGames.Remove(game);
                }
            }

            if (e.NewItems != null)
            {
                foreach (Game game in e.NewItems)
                    TrackLibraryGame(game);
            }
        }

        private void TrackLibraryGame(Game game)
        {
            if (_trackedLibraryGames.Add(game))
                game.PropertyChanged += LibraryGame_PropertyChanged;
        }

        private void LibraryGame_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            // Hiding is the player's own act and has to land at once, even while a sync is
            // holding the shelf still. It is rare, so it never adds to the sync's churn.
            if (e.PropertyName == nameof(Game.IsHidden))
            {
                RefreshHiddenGames();
                RefreshLibraryVisibility();
                return;
            }

            // A sync touches many games at once. Rather than refreshing for each, its changes
            // fold into one coalesced pass, so nothing it changes is left off the shelf.
            if (IsSteamSyncing)
            {
                if (e.PropertyName is nameof(Game.IsLibraryCoverReady) or nameof(Game.IsInstalled) or
                    nameof(Game.FolderSize) or nameof(Game.IsSteamOwned) or nameof(Game.IsFullyImported) or
                    nameof(Game.DisplayedAssetsReady))
                {
                    ScheduleLibraryChange();
                }

                return;
            }

            if (e.PropertyName == nameof(Game.IsLibraryCoverReady))
            {
                RefreshLibraryVisibility();
                return;
            }

            // Installing or uninstalling moves a game in or out of the Installed tab. A re-check
            // flips many games at once, so the shelf and the rail follow in one pass.
            if (e.PropertyName == nameof(Game.IsInstalled))
            {
                ScheduleLibraryChange();
                return;
            }

            if (e.PropertyName is nameof(Game.FolderSize) or
                nameof(Game.IsSteamOwned) or nameof(Game.IsFullyImported) or nameof(Game.DisplayedAssetsReady))
            {
                NotifyLibrarySummaryChanged();
            }
        }

        private void RefreshLibraryVisibility()
        {
            NotifyLibraryEmptinessChanged();
            NotifyLibrarySummaryChanged();
            RefreshSidebarFilteredGames();
            RefreshAvailableImportSources();
            RefreshDisplayedGames();
        }

        /// <summary>
        /// The whole chain that decides between the shelf and the empty state. Raising part of
        /// it is how the empty state stayed up over a full library: the Steam paths raised
        /// HasGames and IsEmptyLibrary but never IsEmptyLibraryVisible, which the view binds.
        /// </summary>
        private void NotifyLibraryEmptinessChanged()
        {
            OnPropertyChanged(nameof(HasGames));
            OnPropertyChanged(nameof(IsEmptyLibrary));
            OnPropertyChanged(nameof(IsEmptyLibraryVisible));
            OnPropertyChanged(nameof(IsEmptyViewVisible));
            OnPropertyChanged(nameof(SidebarEmptyMessage));
        }

        private void NotifyLibrarySummaryChanged()
        {
            OnPropertyChanged(nameof(LibraryGameCount));
            OnPropertyChanged(nameof(LibraryGameLabel));
            OnPropertyChanged(nameof(InstalledLibraryGameCount));
            OnPropertyChanged(nameof(NotInstalledLibraryGameCount));
            OnPropertyChanged(nameof(HasNotInstalledLibraryGames));
            OnPropertyChanged(nameof(LibraryTotalSizeText));
            OnPropertyChanged(nameof(LibrarySummaryText));
            _recentGames = null;
            NotifySidebarEmptyChanged();
        }

        private static string FormatLibrarySize(long bytes)
        {
            const double scale = 1024d;
            double megabytes = bytes / (scale * scale);

            if (megabytes < scale)
                return $"{megabytes:F0} MB";

            double gigabytes = megabytes / scale;
            return gigabytes < scale
                ? $"{gigabytes.ToString("F1", CultureInfo.InvariantCulture)} GB"
                : $"{(gigabytes / scale).ToString("F1", CultureInfo.InvariantCulture)} TB";
        }

        private bool _isUpdatingFilters = false;

        private void OnFilterItemSelectionChanged(ImportFilterItem changedItem)
        {
            if (_isUpdatingFilters) return;

            _isUpdatingFilters = true;
            try
            {
                if (changedItem.IsSelected)
                {
                    // Unselect others
                    foreach (var item in AvailableImportSources)
                    {
                        if (item != changedItem)
                        {
                            item.IsSelected = false;
                        }
                    }
                    SelectedImportFilter = changedItem.Name;
                }
                else
                {
                    // If we unselected the active filter, clear the filter name
                    if (SelectedImportFilter == changedItem.Name)
                    {
                        SelectedImportFilter = null;
                    }
                }
            }
            finally
            {
                _isUpdatingFilters = false;
            }

        }

        partial void OnSelectedImportFilterChanged(string? value)
        {
            SynchronizeImportFilterSelection();
            RefreshSidebarFilteredGames();
            RefreshDisplayedGames();
        }

        [RelayCommand]
        private async Task ToggleFavoriteAsync(Game? game)
        {
            if (game == null)
                return;

            game.IsFavorite = !game.IsFavorite;
            RefreshSidebarFilteredGames();
            RefreshDisplayedGames();
            await _services.LibraryStorage.SaveAsync(Games.ToList());
        }

        private void RefreshAvailableImportSources()
        {
            var sources = ReadyLibraryGames
                .Select(g => g.ImportedFromDisplay)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(s => s)
                .ToList();

            var toRemove = AvailableImportSources.Where(item => !sources.Contains(item.Name, StringComparer.OrdinalIgnoreCase)).ToList();
            foreach (var item in toRemove)
            {
                AvailableImportSources.Remove(item);
            }

            foreach (var src in sources)
            {
                if (!AvailableImportSources.Any(item => string.Equals(item.Name, src, StringComparison.OrdinalIgnoreCase)))
                {
                    AvailableImportSources.Add(new ImportFilterItem(src, OnFilterItemSelectionChanged));
                }
            }

            if (sources.Count <= 1 ||
                SelectedImportFilter != null && !sources.Contains(SelectedImportFilter, StringComparer.OrdinalIgnoreCase))
                SelectedImportFilter = null;

            SynchronizeImportFilterSelection();
            OnPropertyChanged(nameof(HasMultipleImportSources));
        }

        private void SynchronizeImportFilterSelection()
        {
            bool wasUpdatingFilters = _isUpdatingFilters;
            _isUpdatingFilters = true;
            try
            {
                foreach (var item in AvailableImportSources)
                {
                    item.IsSelected = string.Equals(
                        item.Name,
                        SelectedImportFilter,
                        StringComparison.OrdinalIgnoreCase);
                }
            }
            finally
            {
                _isUpdatingFilters = wasUpdatingFilters;
            }
        }

        private void RefreshDisplayedGames()
        {
            var filtered = Games.Where(MatchesActiveFilters);
            var sortedFiltered = LibraryTab == 2
                ? filtered.OrderByDescending(game => game.LastPlayedUtc).ThenBy(game => game.Id).ToList()
                : GetSortedGames(filtered).ToList();

            // A wholesale change (filter chip, tab, sort) is one Reset. Dozens of single
            // Remove/Insert notifications leave the shelf's UniformGridLayout with a stale
            // realised range: the covers vanish until a scroll and one card is left misplaced.
            if (IsWholesaleChange(sortedFiltered))
            {
                DisplayedGames.ReplaceAll(sortedFiltered);
                NotifyLibraryEmptinessChanged();
                return;
            }

            // Small edits (a game added or removed) stay incremental so the other cards keep
            // their containers. Membership tells a new game from a moved one without a scan,
            // and a moved game can only be at or after the current index because everything
            // before it is final, so a single add or remove costs one pass.
            var shown = new HashSet<Game>(DisplayedGames, ReferenceEqualityComparer.Instance);
            for (int index = 0; index < sortedFiltered.Count; index++)
            {
                Game game = sortedFiltered[index];
                if (index < DisplayedGames.Count && ReferenceEquals(DisplayedGames[index], game))
                    continue;

                if (shown.Add(game))
                {
                    DisplayedGames.Insert(index, game);
                    continue;
                }

                int currentIndex = IndexOfDisplayedGame(game, index);
                if (currentIndex >= 0)
                {
                    // Not Move: the shelf's UniformGridLayout throws NotImplementedException
                    // on a Move notification.
                    DisplayedGames.RemoveAt(currentIndex);
                    DisplayedGames.Insert(index, game);
                }
                else
                    DisplayedGames.Insert(index, game);
            }

            while (DisplayedGames.Count > sortedFiltered.Count)
                DisplayedGames.RemoveAt(DisplayedGames.Count - 1);

            // Whatever changed the shelf may have changed whether there is one at all, and the
            // empty state must never be left standing over it.
            NotifyLibraryEmptinessChanged();
        }

        // True when the shelf would need more than a couple of single edits, or when the games
        // both lists share change their relative order (a reorder would be Remove/Insert pairs).
        private bool IsWholesaleChange(List<Game> target)
        {
            var targetSet = new HashSet<Game>(target, ReferenceEqualityComparer.Instance);
            var shownSet = new HashSet<Game>(DisplayedGames, ReferenceEqualityComparer.Instance);

            int changed = 0;
            foreach (Game game in DisplayedGames)
            {
                if (!targetSet.Contains(game))
                    changed++;
            }

            foreach (Game game in target)
            {
                if (!shownSet.Contains(game))
                    changed++;
            }

            if (changed > 3)
                return true;

            int shownIndex = 0;
            foreach (Game game in target)
            {
                if (!shownSet.Contains(game))
                    continue;

                while (shownIndex < DisplayedGames.Count && !targetSet.Contains(DisplayedGames[shownIndex]))
                    shownIndex++;

                if (shownIndex >= DisplayedGames.Count || !ReferenceEquals(DisplayedGames[shownIndex], game))
                    return true;

                shownIndex++;
            }

            return false;
        }

        private int IndexOfDisplayedGame(Game game, int startIndex)
        {
            for (int index = startIndex; index < DisplayedGames.Count; index++)
            {
                if (ReferenceEquals(DisplayedGames[index], game))
                    return index;
            }

            return DisplayedGames.IndexOf(game);
        }

        private bool _isRefreshingSidebar;

        // searchApplied is true only for the pass a changed search text causes. That pass moves
        // the selection to the first result; library refreshes keep whatever is selected.
        private void RefreshSidebarFilteredGames(bool searchApplied = false)
        {
            // Selection is mutated on either side of a Reset on the bound collection, and the
            // details switch below can loop back into here. One pass at a time keeps that from
            // re-entering while the list control is still settling.
            if (_isRefreshingSidebar)
                return;

            _isRefreshingSidebar = true;
            try
            {
                RefreshSidebarFilteredGamesCore(searchApplied);
            }
            finally
            {
                _isRefreshingSidebar = false;
            }
        }

        private void RefreshSidebarFilteredGamesCore(bool searchApplied)
        {
            var filteredGames = Games
                .Where(MatchesActiveFilters)
                .OrderBy(SearchRank)
                .ThenByDescending(game => game.IsFavorite)
                .ThenBy(game => game.Name ?? string.Empty, GameNameComparer)
                .ThenBy(game => game.Id)
                .ToList();

            // Synced in place, not Reset, and the selection is left alone: clearing it here and
            // re-selecting below replayed the rail marker's slide-in on every keystroke.
            SidebarFilteredGames.SyncTo(filteredGames);
            NotifySidebarEmptyChanged();

            if (SidebarSelectedItem != null && !filteredGames.Contains(SidebarSelectedItem))
                SidebarSelectedItem = null;

            if (searchApplied && !string.IsNullOrEmpty(_appliedSearchText) && filteredGames.Count > 0)
            {
                Game firstResult = filteredGames[0];

                SidebarSelectedItem = firstResult;

                if (IsDetailsVisible && !ReferenceEquals(SelectedGame, firstResult))
                    OpenGame(firstResult);

                RequestRailReveal(firstResult);
            }
        }

        private bool MatchesSearch(Game game)
        {
            if (_appliedSearchTokens.Length == 0)
                return true;

            string normalizedName = NormalizeSearchText(game.Name);
            return _appliedSearchTokens.All(token => FuzzySearch.Matches(normalizedName, token));
        }

        // A game found only through a slip of the keys sits below the ones typed correctly,
        // since the first result is the one that opens.
        private int SearchRank(Game game)
        {
            if (_appliedSearchTokens.Length == 0)
                return 0;

            string normalizedName = NormalizeSearchText(game.Name);
            return _appliedSearchTokens.All(token => FuzzySearch.ContainsExactly(normalizedName, token)) ? 0 : 1;
        }

        private bool MatchesActiveFilters(Game game)
        {
            return IsReadyForLibrary(game) &&
                   MatchesImportFilter(game) &&
                   MatchesInstallFilter(game) &&
                   MatchesSearch(game);
        }

        // Every view and count of the shelf goes through here, so this is where hidden games
        // leave it. Duplicate checks read Games directly and keep seeing them.
        private bool IsReadyForLibrary(Game game)
            => !game.IsHidden &&
               game.IsLibraryCoverReady &&
               (IsSteamConnected || !game.IsOwnedOnly) &&
               (!game.IsSteamOwned || game.IsFullyImported);

        private bool MatchesImportFilter(Game game)
            => string.IsNullOrEmpty(SelectedImportFilter) ||
               string.Equals(game.ImportedFromDisplay, SelectedImportFilter, StringComparison.OrdinalIgnoreCase);

        // The library tabs carry install filtering now; there is no separate dropdown. A search
        // looks past the Installed tab, so a game that is not installed can still be found.
        private bool MatchesInstallFilter(Game game)
            => LibraryTab switch
            {
                1 => game.IsInstalled || !string.IsNullOrEmpty(_appliedSearchText),
                2 => IsRecentGame(game),
                _ => true
            };

        partial void OnSelectedSortIndexChanged(int value)
        {
            ApplySortToGames();
            if (!_suppressSettingsSave)
            {
                _appSettings.SelectedSortIndex = value;
                _ = _services.AppSettings.SaveAsync(_appSettings);
            }
        }

        private IEnumerable<Game> GetSortedGames(IEnumerable<Game> source) => GetSortedGames(source, SelectedSortIndex);

        private static IEnumerable<Game> GetSortedGames(IEnumerable<Game> source, int selectedSortIndex) => selectedSortIndex switch
        {
            0 => source.OrderByDescending(g => g.IsFavorite).ThenBy(g => g.Name ?? string.Empty, GameNameComparer).ThenBy(g => g.Id),
            1 => source.OrderByDescending(g => g.IsFavorite).ThenByDescending(g => g.Name ?? string.Empty, GameNameComparer).ThenBy(g => g.Id),
            2 => source.OrderByDescending(g => g.IsFavorite).ThenByDescending(g => g.FolderSize).ThenBy(g => g.Id),
            3 => source.OrderByDescending(g => g.IsFavorite).ThenBy(g => g.FolderSize).ThenBy(g => g.Id),
            4 => source.OrderByDescending(g => g.IsFavorite).ThenByDescending(g => g.DateAdded).ThenBy(g => g.Id),
            5 => source.OrderByDescending(g => g.IsFavorite).ThenBy(g => g.DateAdded).ThenBy(g => g.Id),
            _ => source.OrderByDescending(g => g.IsFavorite).ThenBy(g => g.Name ?? string.Empty, GameNameComparer).ThenBy(g => g.Id),
        };

        private void ApplySortToGames()
        {
            var sorted = GetSortedGames(Games).ToList();
            Games.ReplaceAll(sorted);
        }

        /// <summary>
        /// Inserts at the sorted place for every sort. Adding and then re-sorting replaced the
        /// whole collection, and that Reset re-subscribed every game on each import.
        /// </summary>
        private void InsertGameSorted(Game game)
        {
            int sortIndex = SelectedSortIndex;
            int low = 0;
            int high = Games.Count;
            while (low < high)
            {
                int middle = low + (high - low) / 2;
                if (CompareForSort(Games[middle], game, sortIndex) <= 0)
                    low = middle + 1;
                else
                    high = middle;
            }

            Games.Insert(low, game);
        }

        /// <summary>The order <see cref="GetSortedGames(IEnumerable{Game}, int)"/> produces, as one comparison.</summary>
        private static int CompareForSort(Game left, Game right, int selectedSortIndex)
        {
            int favoriteComparison = right.IsFavorite.CompareTo(left.IsFavorite);
            if (favoriteComparison != 0)
                return favoriteComparison;

            int keyComparison = selectedSortIndex switch
            {
                1 => GameNameComparer.Compare(right.Name ?? string.Empty, left.Name ?? string.Empty),
                2 => right.FolderSize.CompareTo(left.FolderSize),
                3 => left.FolderSize.CompareTo(right.FolderSize),
                4 => right.DateAdded.CompareTo(left.DateAdded),
                5 => left.DateAdded.CompareTo(right.DateAdded),
                _ => GameNameComparer.Compare(left.Name ?? string.Empty, right.Name ?? string.Empty),
            };
            if (keyComparison != 0)
                return keyComparison;

            return left.Id.CompareTo(right.Id);
        }

        private static string NormalizeSearchText(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;

            string decomposed = value.Normalize(NormalizationForm.FormD);
            var normalized = new StringBuilder(decomposed.Length);
            bool needsSpace = false;

            foreach (char character in decomposed)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
                    continue;

                if (char.IsLetterOrDigit(character))
                {
                    if (needsSpace && normalized.Length > 0)
                        normalized.Append(' ');

                    normalized.Append(char.ToLowerInvariant(character));
                    needsSpace = false;
                }
                else
                {
                    needsSpace = normalized.Length > 0;
                }
            }

            return normalized.ToString();
        }
    }

    public sealed class FranchiseTimelineItem
    {
        public FranchiseGameRef Entry { get; }
        public bool IsAbove { get; }
        public bool IsBelow => !IsAbove;
        public string ReleaseYearDisplay => Entry.ReleaseDate.HasValue
            ? Entry.ReleaseDate.Value.Year.ToString() : string.Empty;
        public IEnumerable<string> PlatformLogoUris => Game.GetPlatformLogoUris(Entry.Platforms);
        // Show badge for everything except main games
        public string? BadgeText => string.IsNullOrEmpty(Entry.CategoryName) || Entry.CategoryName == "Main Game"
            ? null : Entry.CategoryName.ToUpperInvariant();

        public FranchiseTimelineItem(FranchiseGameRef entry, bool isAbove)
        {
            Entry = entry;
            IsAbove = isAbove;
        }
    }
}
