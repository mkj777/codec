using Codec.Services.Fetching;
using Codec.Services.Importing;
using Codec.Services.Resolving;
using Codec.Services.Storage;
using Codec.Services.Scanning;
using Codec.Services.Scanning.Scanners;
using Codec.Services.Steam;

namespace Codec.Services
{
    /// <summary>
    /// Composition root that wires all service instances together.
    /// Replaces static service calls with explicit dependency graph.
    /// </summary>
    public sealed class ServiceHost
    {
        // Storage
        public MetadataCache Cache { get; }
        public LibraryStorageService LibraryStorage { get; }
        public AppSettingsService AppSettings { get; }
        public AppResetService AppReset { get; set; }

        // Resolving
        public GameDetailsService GameDetails { get; }
        public GameNameService GameName { get; }

        // Fetching
        public SteamKitService SteamKit { get; }
        public SteamAuthService SteamAuth { get; }
        public SteamLibraryService SteamLibrary { get; }
        public SteamDetailsService SteamDetails { get; }
        public RawgDetailsService RawgDetails { get; }
        public IgdbService Igdb { get; }
        public HltbService Hltb { get; }
        public GameAssetService GameAssets { get; }
        public GridDbService GridDb { get; }
        public OfficialArtService OfficialArt { get; }
        public DisplayedAssetService DisplayedAssets { get; }
        public GameIconService GameIcons { get; }
        public GameImportPipeline GameImportPipeline { get; }
        public SteamStoreService SteamStore { get; }
        public UpdateService Updates { get; }
        public ScanConcurrencyOptions ScanConcurrency { get; }
        public ScanResourceLimiter ScanResources { get; }
        public InstallStateService InstallState { get; }

        public ServiceHost()
        {
            ScanConcurrency = ScanConcurrencyOptions.CreateAdaptive();
            ScanResources = new ScanResourceLimiter(ScanConcurrency);
            InstallState = new InstallStateService(ScanResources);
            Cache = new MetadataCache(ScanResources);
            LibraryStorage = new LibraryStorageService();
            AppSettings = new AppSettingsService();
            AppReset = new AppResetService();

            GameDetails = new GameDetailsService(Cache);
            SteamStore = new SteamStoreService(ScanResources);
            GameName = new GameNameService(GameDetails, maxConcurrentApiRequests: 32, store: SteamStore);

            SteamKit = new SteamKitService(ScanResources);
            SteamAuth = new SteamAuthService(ScanResources, ScanConcurrency);
            SteamLibrary = new SteamLibraryService(SteamAuth, ScanConcurrency);
            SteamDetails = new SteamDetailsService(Cache, SteamKit, ScanResources, SteamStore);
            RawgDetails = new RawgDetailsService(Cache);
            Igdb = new IgdbService(Connections.Open(), ScanResources, SteamStore.PickGameAsync);
            Hltb = new HltbService(Cache);
            GameAssets = new GameAssetService(SteamKit, ScanResources);
            GridDb = new GridDbService(GameAssets, ScanResources);
            OfficialArt = new OfficialArtService(Cache, GameAssets);
            DisplayedAssets = new DisplayedAssetService(GameAssets, GridDb, RawgDetails, SteamStore, SteamScanner.FindSteamRoot, OfficialArt);
            GameIcons = new GameIconService(GameAssets, SteamKit, Igdb, GridDb, SteamScanner.FindSteamRoot, OfficialArt);
            GameImportPipeline = new GameImportPipeline(GameName, GameDetails, SteamDetails, RawgDetails, Igdb, Hltb, DisplayedAssets, ScanResources, GameIcons, Connections.Shared.LeftOpenSince);
            Updates = new UpdateService();

            // Superseded cached art is only deleted once the saved library no longer references it.
            LibraryStorage.Saved += () =>
            {
                string? savedLibrary = LibraryStorage.ReadSavedLibraryText();
                if (savedLibrary != null)
                    GameAssets.CommitPendingPrunes(savedLibrary);
            };
        }
    }
}
