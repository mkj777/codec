using CommunityToolkit.Mvvm.ComponentModel;
using Codec.Helpers;
using Codec.Services;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;

namespace Codec.Models
{
    public enum ControllerSupportLevel
    {
        Unknown,
        NotListed,
        Partial,
        Full
    }

    public partial class Game : ObservableObject
    {
        private const string NotAvailableText = "Not Available";
        private static readonly Dictionary<string, int> PlatformDisplayOrder = new(StringComparer.OrdinalIgnoreCase)
        {
            ["windows"] = 0,
            ["playstation"] = 1,
            ["xbox"] = 2,
            ["nintendo-switch"] = 3,
            ["macos"] = 4,
            ["linux"] = 5,
            ["ios"] = 6,
            ["android"] = 7
        };

        [SetsRequiredMembers]
        public Game()
        {
            // Initialize “required” strings to non-null defaults
            Name = string.Empty;
            Executable = string.Empty;
            FolderLocation = string.Empty;
            ImportedFrom = string.Empty;
        }

        // basic information
        [ObservableProperty] private Guid id = Guid.NewGuid();
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(DateAddedDisplay))]
        private DateTime dateAdded = DateTime.Now;
        [ObservableProperty] private DateTime? lastPlayedUtc;
        /// <summary>When a game that was known before was last installed; null for one that was there from the start.</summary>
        [ObservableProperty] private DateTime? installedUtc;
        [ObservableProperty] private DateTime? steamAchievementsLastCheckedUtc;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(LaunchOptionsDisplay))]
        [NotifyPropertyChangedFor(nameof(CanLaunch))]
        private string executable;
        [ObservableProperty] private string folderLocation;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(FolderSizeDisplay))]
        private long folderSize;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(FavoriteToolTip))]
        [NotifyPropertyChangedFor(nameof(FavoriteOpacity))]
        private bool isFavorite;
        // Hidden games stay in the library on purpose: every duplicate check still sees them,
        // so no scan or sync adds them back. Only what the player sees leaves them out.
        [ObservableProperty] private bool isHidden;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ImportedFromDisplay))]
        [NotifyPropertyChangedFor(nameof(LaunchOptionsDisplay))]
        [NotifyPropertyChangedFor(nameof(CanLaunch))]
        [NotifyPropertyChangedFor(nameof(CanInstall))]
        [NotifyPropertyChangedFor(nameof(IsAlsoOwnedOnSteam))]
        [NotifyPropertyChangedFor(nameof(IsHeuristicScan))]
        private string importedFrom;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsOwnedOnly))]
        [NotifyPropertyChangedFor(nameof(IsNotInstalled))]
        [NotifyPropertyChangedFor(nameof(CanLaunch))]
        [NotifyPropertyChangedFor(nameof(CanInstall))]
        [NotifyPropertyChangedFor(nameof(SidebarOpacity))]
        private bool isInstalled = true;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsOwnedOnly))]
        [NotifyPropertyChangedFor(nameof(CanInstall))]
        [NotifyPropertyChangedFor(nameof(IsAlsoOwnedOnSteam))]
        private bool isSteamOwned;

        /// <summary>Not the player's own on Steam, but playable because someone in the Steam family owns it.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsOwnedOnly))]
        [NotifyPropertyChangedFor(nameof(CanInstall))]
        private bool isSteamFamily;

        [ObservableProperty] private string? steamAppType;

        // Display-only property that shows just the platform name without the path
        public string ImportedFromDisplay
        {
            get
            {
                string normalized = PlatformSourceNames.NormalizeImportSource(ImportedFrom);
                if (string.IsNullOrWhiteSpace(normalized))
                {
                    return string.Empty;
                }

                return normalized.StartsWith(PlatformSourceNames.Steam, StringComparison.OrdinalIgnoreCase)
                    ? PlatformSourceNames.Steam
                    : normalized;
            }
        }

        // external IDs
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(LaunchOptionsDisplay))]
        [NotifyPropertyChangedFor(nameof(CanLaunch))]
        [NotifyPropertyChangedFor(nameof(CanInstall))]
        [NotifyPropertyChangedFor(nameof(EffectiveSteamMetadataAppId))]
        [NotifyPropertyChangedFor(nameof(UsesAlternateMetadataLookupName))]
        [NotifyPropertyChangedFor(nameof(IsAlsoOwnedOnSteam))]
        private int? steamID;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(EffectiveSteamMetadataAppId))]
        private int? steamMetadataAppId;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(LaunchOptionsDisplay))]
        [NotifyPropertyChangedFor(nameof(CanLaunch))]
        private string? epicAppId;

        /// <summary>With the item id and the app id, how the new Epic Games Launcher names a game it can install.</summary>
        [ObservableProperty]
        private string? epicNamespace;

        [ObservableProperty]
        private string? epicItemId;

        /// <summary>How Battle.net tells its games apart, and the other name it starts this one under.</summary>
        [ObservableProperty]
        private string? battleNetUid;

        [ObservableProperty]
        private string? battleNetStartName;

        /// <summary>Another installed edition starts under the same name, so Battle.net has to be told first which one is meant.</summary>
        [ObservableProperty]
        private bool battleNetSharesStart;

        [ObservableProperty] private int? rawgID;
        [ObservableProperty] private string? rawgSlug;
        [property: JsonPropertyName("IgdbId")]
        [ObservableProperty] private int? igdbId;
        [ObservableProperty] private int? gridDbId;

        // game details
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(EffectiveMetadataLookupName))]
        [NotifyPropertyChangedFor(nameof(EffectiveSteamMetadataAppId))]
        [NotifyPropertyChangedFor(nameof(UsesAlternateMetadataLookupName))]
        private string name;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(EffectiveMetadataLookupName))]
        [NotifyPropertyChangedFor(nameof(EffectiveSteamMetadataAppId))]
        [NotifyPropertyChangedFor(nameof(UsesAlternateMetadataLookupName))]
        private string? metadataLookupName;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasPublisher))]
        private string? publisher;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasDeveloper))]
        private string? developer;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsIgdbTaxonomyChecked))]
        [NotifyPropertyChangedFor(nameof(HasIgdbGenres))]
        [NotifyPropertyChangedFor(nameof(HasThemes))]
        [NotifyPropertyChangedFor(nameof(HasGameModes))]
        [NotifyPropertyChangedFor(nameof(HasAnyIgdbTaxonomy))]
        private List<string>? genres;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsIgdbTaxonomyChecked))]
        [NotifyPropertyChangedFor(nameof(HasIgdbGenres))]
        [NotifyPropertyChangedFor(nameof(HasThemes))]
        [NotifyPropertyChangedFor(nameof(HasGameModes))]
        [NotifyPropertyChangedFor(nameof(HasAnyIgdbTaxonomy))]
        private List<string>? themes;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsIgdbTaxonomyChecked))]
        [NotifyPropertyChangedFor(nameof(HasIgdbGenres))]
        [NotifyPropertyChangedFor(nameof(HasThemes))]
        [NotifyPropertyChangedFor(nameof(HasGameModes))]
        [NotifyPropertyChangedFor(nameof(HasAnyIgdbTaxonomy))]
        private List<string>? gameModes;
        [ObservableProperty] private List<string>? categories;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasPrice))]
        private string? price;
        [ObservableProperty] private string? priceDiscount;
        [ObservableProperty] private string? description;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(PlatformLogoUris))]
        private List<string>? platforms;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasReleaseDate))]
        private DateTime? releaseDate;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasOriginalReleaseDate))]
        [NotifyPropertyChangedFor(nameof(OriginalReleaseDisplay))]
        private DateTime? originalReleaseDate;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(OriginalReleaseDisplay))]
        private string? originalGameName;
        [ObservableProperty] private int? igdbVersionParentId;
        [ObservableProperty] private int? igdbCategory;
        [ObservableProperty] private string? igdbCategoryName;
        [ObservableProperty] private string? franchiseName;
        [ObservableProperty] private int? igdbFranchiseId;
        [ObservableProperty] private List<FranchiseGameRef>? franchiseGames;
        [ObservableProperty] private double? steamRating;
        [ObservableProperty] private string? steamReviewSummary;
        [ObservableProperty] private int? steamReviewTotal;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasSteamAchievementProgress))]
        [NotifyPropertyChangedFor(nameof(SteamAchievementProgressDisplay))]
        private int? steamAchievementsUnlocked;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasSteamAchievementProgress))]
        [NotifyPropertyChangedFor(nameof(SteamAchievementProgressDisplay))]
        private int? steamAchievementsTotal;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasAgeRating))]
        private string? ageRating;
        [ObservableProperty] private int? timeToCompleteMainStory;
        [ObservableProperty] private int? timeToCompleteCompletionist;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasControllerInfo))]
        [NotifyPropertyChangedFor(nameof(ControllerSupportDisplay))]
        private ControllerSupportLevel controllerSupport;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasControllerRecommendation))]
        private bool isControllerRecommended;
        [ObservableProperty] private bool isFullyImported;
        /// <summary>Sundown's server could not be reached when the details were loaded, so they have to be loaded once more.</summary>
        [ObservableProperty] private bool lacksDetails;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(DisplayedAssetsReady))]
        private bool hasHeroAssetSource;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(DisplayedAssetsReady))]
        private bool hasLogoAssetSource;

        public IEnumerable<string> PlatformLogoUris => GetPlatformLogoUris(Platforms);

        public static IEnumerable<string> GetPlatformLogoUris(IEnumerable<string>? platforms)
            => (platforms ?? Enumerable.Empty<string>())
                .Select(GetPlatformLogo)
                .Where(p => p is not null)
                .DistinctBy(p => p!.Key, StringComparer.OrdinalIgnoreCase)
                .OrderBy(p => p!.Order)
                .Select(p => p!.LogoUri);

        [JsonIgnore]
        public bool HasPublisher => !string.IsNullOrWhiteSpace(Publisher);

        [JsonIgnore]
        public bool HasDeveloper => !string.IsNullOrWhiteSpace(Developer);

        [JsonIgnore]
        public bool HasPrice => !string.IsNullOrWhiteSpace(Price);

        [JsonIgnore]
        public bool HasReleaseDate => ReleaseDate.HasValue;

        [JsonIgnore]
        public bool HasAgeRating => !IsUnavailableText(AgeRating, "Not Rated");

        [JsonIgnore]
        public bool HasSteamReviews => HasSteamReview;

        [JsonIgnore]
        public bool HasMainStory => HasCompletionTime(TimeToCompleteMainStory);

        [JsonIgnore]
        public bool HasCompletionist => HasCompletionTime(TimeToCompleteCompletionist);

        public string DisplayAgeRating => IsUnavailableText(AgeRating, "Not Rated")
            ? NotAvailableText
            : AgeRating!;

        public double AgeRatingOpacity => GetAvailabilityOpacity(!IsUnavailableText(AgeRating, "Not Rated"));

        public string DisplaySteamReview => HasSteamReview
            ? $"{SteamReviewSummary} ({SteamReviewTotal})"
            : NotAvailableText;

        public string DisplaySteamReviewSummary => HasSteamReview
            ? GetSteamReviewDescription(SteamReviewSummary!)
            : NotAvailableText;

        public string DisplaySteamReviewCount
        {
            get
            {
                if (!HasSteamReview)
                {
                    return string.Empty;
                }

                string total = SteamReviewTotal!.Value.ToString("N0", CultureInfo.InvariantCulture);
                return SteamRating.HasValue
                    ? FormattableString.Invariant($"{SteamRating.Value:0}% of {total} reviews")
                    : $"{total} reviews";
            }
        }

        public double SteamReviewOpacity => GetAvailabilityOpacity(HasSteamReview);

        [JsonIgnore]
        public bool HasSteamAchievementProgress =>
            SteamAchievementsTotal is > 0 && SteamAchievementsUnlocked.HasValue;

        [JsonIgnore]
        public string SteamAchievementProgressDisplay => HasSteamAchievementProgress
            ? $"{SteamAchievementsUnlocked}/{SteamAchievementsTotal}"
            : string.Empty;

        public string DisplayMainStory => FormatCompletionTime(TimeToCompleteMainStory);

        public double MainStoryOpacity => GetAvailabilityOpacity(HasCompletionTime(TimeToCompleteMainStory));

        public string DisplayCompletionist => FormatCompletionTime(TimeToCompleteCompletionist);

        public double CompletionistOpacity => GetAvailabilityOpacity(HasCompletionTime(TimeToCompleteCompletionist));

        public bool HasControllerInfo => ControllerSupport != ControllerSupportLevel.Unknown;

        [JsonIgnore]
        public bool IsIgdbTaxonomyChecked => Genres != null && Themes != null && GameModes != null;

        [JsonIgnore]
        public bool HasIgdbGenres => IsIgdbTaxonomyChecked && Genres!.Count > 0;

        [JsonIgnore]
        public bool HasThemes => IsIgdbTaxonomyChecked && Themes!.Count > 0;

        [JsonIgnore]
        public bool HasGameModes => IsIgdbTaxonomyChecked && GameModes!.Count > 0;

        [JsonIgnore]
        public bool HasAnyIgdbTaxonomy => HasIgdbGenres || HasThemes || HasGameModes;

        public bool HasControllerRecommendation => IsControllerRecommended;

        public string ControllerSupportDisplay => ControllerSupport switch
        {
            ControllerSupportLevel.Full => "Full support",
            ControllerSupportLevel.Partial => "Partial support",
            ControllerSupportLevel.NotListed => "No support listed",
            _ => string.Empty
        };

        public bool IsRemakeOrRemaster => IgdbCategory is 8 or 9;

        [JsonIgnore]
        public int? EffectiveSteamMetadataAppId => SteamMetadataAppId ?? (UsesAlternateMetadataLookupName ? null : SteamID);

        [JsonIgnore]
        public string EffectiveMetadataLookupName => GameNameCleaner.GetMetadataLookupName(Name, MetadataLookupName);

        [JsonIgnore]
        public bool UsesAlternateMetadataLookupName
        {
            get
            {
                string displayName = GameNameCleaner.RemoveTrailingDomainTag(Name);
                string metadataName = EffectiveMetadataLookupName;
                return !string.IsNullOrWhiteSpace(metadataName) &&
                       !string.Equals(displayName, metadataName, StringComparison.OrdinalIgnoreCase);
            }
        }

        [JsonIgnore]
        public string FavoriteToolTip => IsFavorite ? "Remove from favorites" : "Add to favorites";

        [JsonIgnore]
        public double FavoriteOpacity => IsFavorite ? 1d : 0.62d;

        public bool HasOriginalReleaseDate => OriginalReleaseDate.HasValue;

        public string OriginalReleaseDisplay
        {
            get
            {
                if (!OriginalReleaseDate.HasValue)
                {
                    return string.Empty;
                }

                string year = OriginalReleaseDate.Value.Year.ToString();
                return $"Originally released: {year}";
            }
        }

        // game assets with cache for offline first, effective path resolution
        //
        // Bindings, sorts and filters read these properties many times for every change
        // notification, and each read used to ask the disk. A cached file that was found is
        // trusted for a moment, so a burst of reads costs one check. A missing file is never
        // remembered: one that lands after a download has to count at once, announced or not.
        internal const long AssetProbeLifetimeMs = 2000;

        private AssetProbe? _capsuleSourceProbe;
        private AssetProbe? _heroSourceProbe;
        private AssetProbe? _logoSourceProbe;
        private AssetProbe? _capsuleFileProbe;
        private AssetProbe? _heroFileProbe;
        private AssetProbe? _logoFileProbe;

        private sealed record AssetProbe(string Path, string? Url, string? Source, long CheckedAt)
        {
            public bool IsFreshFor(string? path, string? url, long now)
                => string.Equals(Path, path, StringComparison.Ordinal) &&
                   string.Equals(Url, url, StringComparison.Ordinal) &&
                   now - CheckedAt < AssetProbeLifetimeMs;
        }

        private static string? ResolveAssetSource(ref AssetProbe? probe, string? cachePath, string? url, string? placeholderRelativePath = null)
        {
            long now = Environment.TickCount64;
            AssetProbe? known = probe;
            if (known != null && known.IsFreshFor(cachePath, url, now))
            {
                return known.Source;
            }

            if (AssetUriResolver.TryResolveToUsableUriString(cachePath, out string cached))
            {
                probe = new AssetProbe(cachePath!, url, cached, now);
                return cached;
            }

            probe = null;
            return AssetUriResolver.ResolveImageSource(null, url, placeholderRelativePath);
        }

        private static bool HasLocalAsset(ref AssetProbe? probe, string? path)
        {
            long now = Environment.TickCount64;
            AssetProbe? known = probe;
            if (known != null && known.IsFreshFor(path, null, now))
            {
                return true;
            }

            bool exists = HasLocalAsset(path);
            probe = exists ? new AssetProbe(path!, null, null, now) : null;
            return exists;
        }

        // library_capsule
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(LibraryCapsule))]
        [property: JsonPropertyName("LibCapsuleUrl")]
        private string? libraryCapsuleUrl;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(LibraryCapsule))]
        [NotifyPropertyChangedFor(nameof(DisplayedAssetsReady))]
        [NotifyPropertyChangedFor(nameof(IsLibraryCoverReady))]
        [NotifyPropertyChangedFor(nameof(RailIconCover))]
        [NotifyPropertyChangedFor(nameof(ShowsRailIconPlaceholder))]
        [property: JsonPropertyName("LibCapsuleCache")]
        private string? libraryCapsuleCache;
        private const string PlaceholderLibraryCapsuleRelativePath = "Assets/noCover.png";
        [JsonIgnore]
        public string LibraryCapsule => WithCapsuleRevision(
            ResolveAssetSource(ref _capsuleSourceProbe, LibraryCapsuleCache, LibraryCapsuleUrl, PlaceholderLibraryCapsuleRelativePath)!);
        [JsonIgnore]
        public bool IsLibraryCoverReady => HasLocalAsset(ref _capsuleFileProbe, LibraryCapsuleCache);

        // A cover re-downloaded to the same path produces the same source string, and an equal
        // value never reaches the image control or the tint sampler. The revision makes the
        // string differ; file readers take Uri.LocalPath, which drops the query again.
        private int _capsuleRevision;

        private string WithCapsuleRevision(string source)
            => _capsuleRevision > 0 && source.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
                ? $"{source}?v={_capsuleRevision}"
                : source;

        public void NotifyLibraryCapsuleChanged()
        {
            // The same path was written again, so nothing about it can be taken as known.
            _capsuleSourceProbe = null;
            _capsuleFileProbe = null;
            _capsuleRevision++;
            OnPropertyChanged(nameof(LibraryCapsule));
            OnPropertyChanged(nameof(IsLibraryCoverReady));
            OnPropertyChanged(nameof(RailIconCover));
            OnPropertyChanged(nameof(ShowsRailIconPlaceholder));
        }

        // library_hero
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(LibraryHero))]
        [property: JsonPropertyName("LibHeroUrl")]
        private string? libraryHeroUrl;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(LibraryHero))]
        [NotifyPropertyChangedFor(nameof(DisplayedAssetsReady))]
        [NotifyPropertyChangedFor(nameof(HeroNamesGame))]
        [property: JsonPropertyName("LibHeroCache")]
        private string? libraryHeroCache;
        [JsonIgnore]
        public string? LibraryHero => ResolveAssetSource(ref _heroSourceProbe, LibraryHeroCache, LibraryHeroUrl);

        // library_logo
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(LibraryLogo))]
        [NotifyPropertyChangedFor(nameof(HasLogo))]
        [property: JsonPropertyName("LibLogoUrl")]
        private string? libraryLogoUrl;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(LibraryLogo))]
        [NotifyPropertyChangedFor(nameof(HasLogo))]
        [NotifyPropertyChangedFor(nameof(DisplayedAssetsReady))]
        [NotifyPropertyChangedFor(nameof(HeroNamesGame))]
        [property: JsonPropertyName("LibLogoCache")]
        private string? libraryLogoCache;
        [JsonIgnore]
        public string? LibraryLogo => ResolveAssetSource(ref _logoSourceProbe, LibraryLogoCache, LibraryLogoUrl);
        [JsonIgnore]
        public bool HasLogo => !string.IsNullOrWhiteSpace(LibraryLogoUrl) || !string.IsNullOrWhiteSpace(LibraryLogoCache);
        public bool DisplayedAssetsReady => HasRequiredDisplayedAssetsCached();
        /// <summary>Epic's wide art has the title in it, unless a logo comes with it.</summary>
        public bool HeroNamesGame =>
            string.IsNullOrEmpty(LibraryLogoCache) && Path.GetFileName(LibraryHeroCache)?.StartsWith("epic_", StringComparison.Ordinal) == true;

        // library_icon
        //
        // Only a cached file counts; there is no remote source to show while it downloads.
        // A path whose file is gone reads as no icon, and the next backfill fetches it again.
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(LibraryIcon))]
        [NotifyPropertyChangedFor(nameof(IsLibraryIconReady))]
        [NotifyPropertyChangedFor(nameof(RailIconCover))]
        [NotifyPropertyChangedFor(nameof(ShowsRailIconPlaceholder))]
        [NotifyPropertyChangedFor(nameof(ShowsRailIconSkeleton))]
        [property: JsonPropertyName("LibIconCache")]
        private string? libraryIconCache;
        [JsonIgnore]
        public string? LibraryIcon => WithIconRevision(ResolveAssetSource(ref _iconSourceProbe, LibraryIconCache, null));
        [JsonIgnore]
        public bool IsLibraryIconReady => HasLocalAsset(ref _iconFileProbe, LibraryIconCache);

        /// <summary>
        /// True while an icon lookup for this game is queued or running, this session only.
        /// It is what lets the rail tell "the icon is on its way" from "there is no icon": a
        /// missing icon is never stored, so without it the two look the same.
        /// </summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(RailIconCover))]
        [NotifyPropertyChangedFor(nameof(ShowsRailIconPlaceholder))]
        [NotifyPropertyChangedFor(nameof(ShowsRailIconSkeleton))]
        [property: JsonIgnore]
        private bool isIconLookupPending;

        /// <summary>
        /// The rail shows the cover in the icon's square once a game is known to have no icon.
        /// While a lookup is still out, the square waits as a skeleton instead, so the row does
        /// not show the cover first and then swap it for the icon.
        /// </summary>
        [JsonIgnore]
        public string? RailIconCover => !IsLibraryIconReady && !IsIconLookupPending && IsLibraryCoverReady ? LibraryCapsule : null;

        [JsonIgnore]
        public bool ShowsRailIconPlaceholder => !IsLibraryIconReady && !IsIconLookupPending && !IsLibraryCoverReady;

        [JsonIgnore]
        public bool ShowsRailIconSkeleton => !IsLibraryIconReady && IsIconLookupPending;

        private AssetProbe? _iconSourceProbe;
        private AssetProbe? _iconFileProbe;
        private int _iconRevision;

        private string? WithIconRevision(string? source)
            => source != null && _iconRevision > 0 && source.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
                ? $"{source}?v={_iconRevision}"
                : source;

        public void NotifyLibraryIconChanged()
        {
            // Same as the cover: the path was written again, so nothing about it is known.
            _iconSourceProbe = null;
            _iconFileProbe = null;
            _iconRevision++;
            OnPropertyChanged(nameof(LibraryIcon));
            OnPropertyChanged(nameof(IsLibraryIconReady));
            OnPropertyChanged(nameof(RailIconCover));
            OnPropertyChanged(nameof(ShowsRailIconPlaceholder));
            OnPropertyChanged(nameof(ShowsRailIconSkeleton));
        }

        // media
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasMedia))]
        [NotifyPropertyChangedFor(nameof(PrimaryMedia))]
        [NotifyPropertyChangedFor(nameof(MediaCount))]
        [NotifyPropertyChangedFor(nameof(MediaPreviewItems))]
        [NotifyPropertyChangedFor(nameof(HasAdditionalMedia))]
        [NotifyPropertyChangedFor(nameof(HasMultipleMedia))]
        [NotifyPropertyChangedFor(nameof(AdditionalMediaDisplay))]
        private List<string> media = new();

        [JsonIgnore]
        public bool HasMedia => Media?.Count > 0;

        [JsonIgnore]
        public string? PrimaryMedia => Media?.FirstOrDefault();

        [JsonIgnore]
        public int MediaCount => Media?.Count ?? 0;

        [JsonIgnore]
        public IEnumerable<string> MediaPreviewItems => Media?.Take(3) ?? Enumerable.Empty<string>();

        [JsonIgnore]
        public bool HasAdditionalMedia => MediaCount > 3;

        /// <summary>Whether the media overlay has anywhere to step to.</summary>
        [JsonIgnore]
        public bool HasMultipleMedia => MediaCount > 1;

        [JsonIgnore]
        public string AdditionalMediaDisplay => $"+{Math.Max(0, MediaCount - 3)}";

        // external links
        [ObservableProperty] private string? officialWebsiteUrl;
        [ObservableProperty] private string? steamPageUrl;
        [ObservableProperty] private string? rawgUrl;
        [ObservableProperty] private string? igdbUrl;
        [ObservableProperty] private string? hltbUrl;

        // Maps a raw platform string to a canonical key, asset, and fixed display order.
        private static PlatformLogoInfo? GetPlatformLogo(string? platform)
        {
            if (string.IsNullOrWhiteSpace(platform))
            {
                return null;
            }

            var normalized = platform.Trim().ToLowerInvariant();

            if (normalized.Contains("pc") || normalized.Contains("windows"))
            {
                return CreatePlatformLogo("windows", AssetUriResolver.ResolveBundledAssetUri("Assets/Platforms/windows_logo.png"));
            }

            if (normalized.Contains("playstation"))
            {
                return CreatePlatformLogo("playstation", AssetUriResolver.ResolveBundledAssetUri("Assets/Platforms/playstation_logo.png"));
            }

            if (normalized.Contains("xbox"))
            {
                return CreatePlatformLogo("xbox", AssetUriResolver.ResolveBundledAssetUri("Assets/Platforms/xbox_logo.png"));
            }

            if (normalized.Contains("nintendo") || normalized.Contains("switch"))
            {
                return CreatePlatformLogo("nintendo-switch", AssetUriResolver.ResolveBundledAssetUri("Assets/Platforms/NintendoSwitch_logo.png"));
            }

            if (normalized.Contains("mac"))
            {
                return CreatePlatformLogo("macos", AssetUriResolver.ResolveBundledAssetUri("Assets/Platforms/MacOS_logo.png"));
            }

            if (normalized.Contains("linux"))
            {
                return CreatePlatformLogo("linux", AssetUriResolver.ResolveBundledAssetUri("Assets/Platforms/linux_logo.png"));
            }

            if (normalized.Contains("ios"))
            {
                return CreatePlatformLogo("ios", AssetUriResolver.ResolveBundledAssetUri("Assets/Platforms/iOS_logo.png"));
            }

            if (normalized.Contains("android"))
            {
                return CreatePlatformLogo("android", AssetUriResolver.ResolveBundledAssetUri("Assets/Platforms/android_logo.png"));
            }

            return null;
        }

        private static PlatformLogoInfo CreatePlatformLogo(string key, string logoUri)
            => new(key, logoUri, PlatformDisplayOrder[key]);

        private sealed record PlatformLogoInfo(string Key, string LogoUri, int Order);

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(LaunchOptionsDisplay))]
        [NotifyPropertyChangedFor(nameof(HasCustomLaunchScript))]
        [NotifyPropertyChangedFor(nameof(HasCustomLaunchOptions))]
        [NotifyPropertyChangedFor(nameof(CanLaunch))]
        private string? _launchScript;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(LaunchOptionsDisplay))]
        [NotifyPropertyChangedFor(nameof(HasCustomLaunchScript))]
        [NotifyPropertyChangedFor(nameof(HasCustomLaunchOptions))]
        [NotifyPropertyChangedFor(nameof(CanLaunch))]
        private bool _useLaunchScriptOverride;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(LaunchOptionsDisplay))]
        [NotifyPropertyChangedFor(nameof(HasCustomLaunchOptions))]
        [NotifyPropertyChangedFor(nameof(CanLaunch))]
        private bool _useExecutableOverride;

        [JsonIgnore]
        public bool HasCustomLaunchScript =>
            !string.IsNullOrWhiteSpace(LaunchScript) &&
            (UseLaunchScriptOverride || !IsPlatformLaunchScriptTarget);

        [JsonIgnore]
        public bool HasCustomLaunchOptions => HasCustomLaunchScript || UseExecutableOverride;

        [JsonIgnore]
        public bool CanLaunch
        {
            get
            {
                if (IsHeuristicScan && !IsInstalled)
                {
                    return false;
                }

                if (HasCustomLaunchScript && HasExistingFile(LaunchScript))
                {
                    return true;
                }

                if (UseExecutableOverride && HasExistingFile(Executable))
                {
                    return true;
                }

                if ((IsSteamLaunchTarget || IsEpicLaunchTarget) && IsInstalled)
                {
                    return true;
                }

                if (IsRiotLaunchTarget && HasExistingFile(LaunchScript))
                {
                    return true;
                }

                return HasExistingFile(Executable);
            }
        }

        /// <summary>A file to start is set but is not there: Play stays pressable so it can say so.</summary>
        [JsonIgnore]
        public bool HasBrokenLaunchTarget =>
            !CanLaunch && !CanInstall &&
            (!string.IsNullOrWhiteSpace(Executable) || !string.IsNullOrWhiteSpace(LaunchScript));

        [JsonIgnore]
        public string LaunchOptionsDisplay
        {
            get
            {
                if (HasCustomLaunchScript)
                {
                    return LaunchScript!;
                }

                if (UseExecutableOverride && !string.IsNullOrWhiteSpace(Executable))
                {
                    return Executable;
                }

                if (IsSteamLaunchTarget)
                {
                    return "Launches through Steam";
                }

                if (IsEpicLaunchTarget)
                {
                    return "Launches through Epic Games";
                }

                if (IsRiotLaunchTarget)
                {
                    return "Launches through Riot Games";
                }

                return !string.IsNullOrWhiteSpace(Executable)
                    ? Executable
                    : "No launch target selected";
            }
        }

        [JsonIgnore]
        public bool IsSteamLaunchTarget =>
            SteamID.HasValue &&
            !string.IsNullOrWhiteSpace(ImportedFrom) &&
            ImportedFrom.StartsWith("Steam", StringComparison.OrdinalIgnoreCase);

        [JsonIgnore]
        public bool IsAlsoOwnedOnSteam => IsSteamOwned && SteamID.HasValue && !IsSteamLaunchTarget;

        [JsonIgnore]
        public bool IsOwnedOnly => (IsSteamOwned || IsSteamFamily) && !IsInstalled;

        [JsonIgnore]
        public bool IsNotInstalled => !IsInstalled;

        /// <summary>
        /// True when a scanned standalone game is this uninstalled entry installed somewhere else:
        /// same metadata identity, a different executable, and no launcher id that would say so.
        /// </summary>
        public bool IsMovedInstallOf(Game scanned)
        {
            if (IsInstalled || SteamID.HasValue || HasLauncherId ||
                scanned.SteamID.HasValue || !string.IsNullOrWhiteSpace(scanned.EpicAppId))
                return false;

            if (string.IsNullOrWhiteSpace(scanned.Executable) ||
                string.Equals(Executable, scanned.Executable, StringComparison.OrdinalIgnoreCase))
                return false;

            return (IgdbId.HasValue && IgdbId == scanned.IgdbId) ||
                   (RawgID.HasValue && RawgID == scanned.RawgID);
        }

        public void MoveInstallTo(Game scanned)
        {
            Executable = scanned.Executable;
            FolderLocation = scanned.FolderLocation;
            LaunchScript = scanned.LaunchScript;
            IsInstalled = true;
        }

        [JsonIgnore]
        public bool IsHeuristicScan => string.Equals(
            PlatformSourceNames.NormalizeImportSource(ImportedFrom),
            PlatformSourceNames.HeuristicScan,
            StringComparison.OrdinalIgnoreCase);

        [JsonIgnore]
        public bool CanInstall => IsOwnedOnly && IsSteamLaunchTarget;

        /// <summary>A rail row of a game that is not installed reads quieter, whatever its source.</summary>
        [JsonIgnore]
        public double SidebarOpacity => IsNotInstalled ? 0.48d : 1d;

        [JsonIgnore]
        public bool IsEpicLaunchTarget =>
            !string.IsNullOrWhiteSpace(EpicAppId) &&
            PlatformSourceNames.IsEpicGames(ImportedFrom);

        [JsonIgnore]
        public bool IsBattleNetLaunchTarget =>
            !string.IsNullOrWhiteSpace(BattleNetUid) &&
            string.Equals(ImportedFrom, PlatformSourceNames.BattleNet, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Its launcher tells it apart by an id of its own. Such a game is an entry of its own, even when the library has the
        /// same game from Steam.
        /// </summary>
        [JsonIgnore]
        public bool IsOwnEntry => IsEpicLaunchTarget || IsBattleNetLaunchTarget;

        private bool HasLauncherId => !string.IsNullOrWhiteSpace(EpicAppId) || !string.IsNullOrWhiteSpace(BattleNetUid);

        [JsonIgnore]
        public bool IsRiotLaunchTarget =>
            !string.IsNullOrWhiteSpace(ImportedFrom) &&
            ImportedFrom.Equals("Riot Games", StringComparison.OrdinalIgnoreCase);

        private bool IsPlatformLaunchScriptTarget => IsRiotLaunchTarget;

        private static bool HasExistingFile(string? filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return false;
            }

            try
            {
                return File.Exists(filePath);
            }
            catch
            {
                return false;
            }
        }

        private bool HasRequiredDisplayedAssetsCached()
        {
            bool hasCover = HasLocalAsset(ref _capsuleFileProbe, LibraryCapsuleCache);
            bool hasHero = HasLocalAsset(ref _heroFileProbe, LibraryHeroCache);
            bool hasLogo = !HasLogoAssetSource || HasLocalAsset(ref _logoFileProbe, LibraryLogoCache);
            return hasCover && hasHero && hasLogo;
        }

        private static bool HasLocalAsset(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            try
            {
                if (Uri.TryCreate(path, UriKind.Absolute, out var parsed) && parsed.IsFile)
                {
                    return File.Exists(parsed.LocalPath);
                }

                return File.Exists(path);
            }
            catch
            {
                return false;
            }
        }

        partial void OnAgeRatingChanged(string? value)
        {
            OnPropertyChanged(nameof(DisplayAgeRating));
            OnPropertyChanged(nameof(AgeRatingOpacity));
        }

        partial void OnSteamReviewSummaryChanged(string? value)
        {
            OnPropertyChanged(nameof(DisplaySteamReview));
            OnPropertyChanged(nameof(DisplaySteamReviewSummary));
            OnPropertyChanged(nameof(DisplaySteamReviewCount));
            OnPropertyChanged(nameof(SteamReviewOpacity));
            OnPropertyChanged(nameof(HasSteamReviews));
        }

        partial void OnSteamReviewTotalChanged(int? value)
        {
            OnPropertyChanged(nameof(DisplaySteamReview));
            OnPropertyChanged(nameof(DisplaySteamReviewSummary));
            OnPropertyChanged(nameof(DisplaySteamReviewCount));
            OnPropertyChanged(nameof(SteamReviewOpacity));
        }

        partial void OnSteamRatingChanged(double? value)
            => OnPropertyChanged(nameof(DisplaySteamReviewCount));

        partial void OnTimeToCompleteMainStoryChanged(int? value)
        {
            OnPropertyChanged(nameof(DisplayMainStory));
            OnPropertyChanged(nameof(MainStoryOpacity));
            OnPropertyChanged(nameof(HasMainStory));
        }

        partial void OnTimeToCompleteCompletionistChanged(int? value)
        {
            OnPropertyChanged(nameof(DisplayCompletionist));
            OnPropertyChanged(nameof(CompletionistOpacity));
            OnPropertyChanged(nameof(HasCompletionist));
        }

        private bool HasSteamReview =>
            !IsUnavailableText(SteamReviewSummary, "N/A") &&
            SteamReviewTotal is > 0;

        private static string GetSteamReviewDescription(string summary)
        {
            string normalized = summary.Trim();
            int percentIndex = normalized.IndexOf('%');

            if (percentIndex > 0 &&
                double.TryParse(
                    normalized[..percentIndex].Trim(),
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out _))
            {
                string description = normalized[(percentIndex + 1)..].Trim();
                return string.IsNullOrWhiteSpace(description) ? normalized : description;
            }

            return normalized;
        }

        private static bool HasCompletionTime(int? seconds) => seconds is > 0;

        private static double GetAvailabilityOpacity(bool isAvailable) => isAvailable ? 1d : 0.6d;

        private static bool IsUnavailableText(string? value, params string[] placeholders)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return true;
            }

            string normalized = value.Trim();
            if (normalized.Equals(NotAvailableText, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            foreach (string placeholder in placeholders)
            {
                if (normalized.Equals(placeholder, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static string FormatCompletionTime(int? seconds)
        {
            if (seconds is not > 0)
            {
                return NotAvailableText;
            }

            double hours = seconds.Value / 3600d;
            double rounded = Math.Round(hours * 2, MidpointRounding.AwayFromZero) / 2d;

            if (rounded <= 0)
            {
                return NotAvailableText;
            }

            bool isHalfHour = Math.Abs(rounded - Math.Round(rounded)) > 0.001;
            if (!isHalfHour)
            {
                int whole = (int)Math.Round(rounded);
                return whole == 1 ? "1 Hour" : $"{whole} Hours";
            }

            int wholePart = (int)Math.Floor(rounded);
            return wholePart <= 0 ? "½ Hour" : $"{wholePart}½ Hours";
        }

        /// <summary>Takes over what the disk says, and when a game came back.</summary>
        public void ApplyInstallState(bool isInstalled)
        {
            if (isInstalled && !IsInstalled)
                InstalledUtc = DateTime.UtcNow;
            IsInstalled = isInstalled;
        }

        public Game CreateHydrationSnapshot()
        {
            return new Game
            {
                Id = Id,
                DateAdded = DateAdded,
                LastPlayedUtc = LastPlayedUtc,
                InstalledUtc = InstalledUtc,
                SteamAchievementsLastCheckedUtc = SteamAchievementsLastCheckedUtc,
                Executable = Executable,
                FolderLocation = FolderLocation,
                FolderSize = FolderSize,
                IsFavorite = IsFavorite,
                IsHidden = IsHidden,
                ImportedFrom = ImportedFrom,
                IsInstalled = IsInstalled,
                IsSteamOwned = IsSteamOwned,
                IsSteamFamily = IsSteamFamily,
                SteamAppType = SteamAppType,
                SteamID = SteamID,
                SteamMetadataAppId = SteamMetadataAppId,
                EpicAppId = EpicAppId,
                EpicNamespace = EpicNamespace,
                EpicItemId = EpicItemId,
                BattleNetUid = BattleNetUid,
                BattleNetStartName = BattleNetStartName,
                BattleNetSharesStart = BattleNetSharesStart,
                RawgID = RawgID,
                RawgSlug = RawgSlug,
                IgdbId = IgdbId,
                GridDbId = GridDbId,
                Name = Name,
                MetadataLookupName = MetadataLookupName,
                Publisher = Publisher,
                Developer = Developer,
                Genres = Genres == null ? null : new List<string>(Genres),
                Themes = Themes == null ? null : new List<string>(Themes),
                GameModes = GameModes == null ? null : new List<string>(GameModes),
                Categories = Categories == null ? null : new List<string>(Categories),
                Price = Price,
                PriceDiscount = PriceDiscount,
                Description = Description,
                Platforms = Platforms == null ? null : new List<string>(Platforms),
                ReleaseDate = ReleaseDate,
                OriginalReleaseDate = OriginalReleaseDate,
                OriginalGameName = OriginalGameName,
                IgdbVersionParentId = IgdbVersionParentId,
                IgdbCategory = IgdbCategory,
                IgdbCategoryName = IgdbCategoryName,
                FranchiseName = FranchiseName,
                IgdbFranchiseId = IgdbFranchiseId,
                FranchiseGames = FranchiseGames == null ? null : new List<FranchiseGameRef>(FranchiseGames),
                SteamRating = SteamRating,
                SteamReviewSummary = SteamReviewSummary,
                SteamReviewTotal = SteamReviewTotal,
                SteamAchievementsUnlocked = SteamAchievementsUnlocked,
                SteamAchievementsTotal = SteamAchievementsTotal,
                AgeRating = AgeRating,
                TimeToCompleteMainStory = TimeToCompleteMainStory,
                TimeToCompleteCompletionist = TimeToCompleteCompletionist,
                ControllerSupport = ControllerSupport,
                IsControllerRecommended = IsControllerRecommended,
                IsFullyImported = IsFullyImported,
                LacksDetails = LacksDetails,
                HasHeroAssetSource = HasHeroAssetSource,
                HasLogoAssetSource = HasLogoAssetSource,
                LibraryCapsuleUrl = LibraryCapsuleUrl,
                LibraryCapsuleCache = LibraryCapsuleCache,
                LibraryHeroUrl = LibraryHeroUrl,
                LibraryHeroCache = LibraryHeroCache,
                LibraryLogoUrl = LibraryLogoUrl,
                LibraryLogoCache = LibraryLogoCache,
                LibraryIconCache = LibraryIconCache,
                Media = new List<string>(Media),
                OfficialWebsiteUrl = OfficialWebsiteUrl,
                SteamPageUrl = SteamPageUrl,
                RawgUrl = RawgUrl,
                IgdbUrl = IgdbUrl,
                HltbUrl = HltbUrl,
                LaunchScript = LaunchScript,
                UseLaunchScriptOverride = UseLaunchScriptOverride,
                UseExecutableOverride = UseExecutableOverride
            };
        }

        public void ApplyHydrationSnapshot(Game source)
        {
            if (source == null)
            {
                return;
            }

            DateAdded = source.DateAdded;
            LastPlayedUtc = source.LastPlayedUtc;
            InstalledUtc = source.InstalledUtc;
            SteamAchievementsLastCheckedUtc = source.SteamAchievementsLastCheckedUtc;
            Executable = source.Executable;
            FolderLocation = source.FolderLocation;
            FolderSize = source.FolderSize;
            IsFavorite = source.IsFavorite;
            IsHidden = source.IsHidden;
            ImportedFrom = source.ImportedFrom;
            IsInstalled = source.IsInstalled;
            IsSteamOwned = source.IsSteamOwned;
            IsSteamFamily = source.IsSteamFamily;
            SteamAppType = source.SteamAppType;
            SteamID = source.SteamID;
            SteamMetadataAppId = source.SteamMetadataAppId;
            EpicAppId = source.EpicAppId;
            EpicNamespace = source.EpicNamespace;
            EpicItemId = source.EpicItemId;
            BattleNetUid = source.BattleNetUid;
            BattleNetStartName = source.BattleNetStartName;
            BattleNetSharesStart = source.BattleNetSharesStart;
            RawgID = source.RawgID;
            RawgSlug = source.RawgSlug;
            IgdbId = source.IgdbId;
            GridDbId = source.GridDbId;
            Name = source.Name;
            MetadataLookupName = source.MetadataLookupName;
            Publisher = source.Publisher;
            Developer = source.Developer;
            Genres = source.Genres == null ? null : new List<string>(source.Genres);
            Themes = source.Themes == null ? null : new List<string>(source.Themes);
            GameModes = source.GameModes == null ? null : new List<string>(source.GameModes);
            Categories = source.Categories == null ? null : new List<string>(source.Categories);
            Price = source.Price;
            PriceDiscount = source.PriceDiscount;
            Description = source.Description;
            Platforms = source.Platforms == null ? null : new List<string>(source.Platforms);
            ReleaseDate = source.ReleaseDate;
            OriginalReleaseDate = source.OriginalReleaseDate;
            OriginalGameName = source.OriginalGameName;
            IgdbVersionParentId = source.IgdbVersionParentId;
            IgdbCategory = source.IgdbCategory;
            IgdbCategoryName = source.IgdbCategoryName;
            FranchiseName = source.FranchiseName;
            IgdbFranchiseId = source.IgdbFranchiseId;
            FranchiseGames = source.FranchiseGames == null ? null : new List<FranchiseGameRef>(source.FranchiseGames);
            SteamRating = source.SteamRating;
            SteamReviewSummary = source.SteamReviewSummary;
            SteamReviewTotal = source.SteamReviewTotal;
            SteamAchievementsUnlocked = source.SteamAchievementsUnlocked;
            SteamAchievementsTotal = source.SteamAchievementsTotal;
            AgeRating = source.AgeRating;
            TimeToCompleteMainStory = source.TimeToCompleteMainStory;
            TimeToCompleteCompletionist = source.TimeToCompleteCompletionist;
            ControllerSupport = source.ControllerSupport;
            IsControllerRecommended = source.IsControllerRecommended;
            HasHeroAssetSource = source.HasHeroAssetSource;
            HasLogoAssetSource = source.HasLogoAssetSource;
            LibraryCapsuleUrl = source.LibraryCapsuleUrl;
            LibraryCapsuleCache = source.LibraryCapsuleCache;
            LibraryHeroUrl = source.LibraryHeroUrl;
            LibraryHeroCache = source.LibraryHeroCache;
            LibraryLogoUrl = source.LibraryLogoUrl;
            LibraryLogoCache = source.LibraryLogoCache;
            LibraryIconCache = source.LibraryIconCache;
            Media = new List<string>(source.Media);
            OfficialWebsiteUrl = source.OfficialWebsiteUrl;
            SteamPageUrl = source.SteamPageUrl;
            RawgUrl = source.RawgUrl;
            IgdbUrl = source.IgdbUrl;
            HltbUrl = source.HltbUrl;
            LaunchScript = source.LaunchScript;
            UseLaunchScriptOverride = source.UseLaunchScriptOverride;
            UseExecutableOverride = source.UseExecutableOverride;
            IsFullyImported = source.IsFullyImported;
            LacksDetails = source.LacksDetails;
        }

        public string FolderSizeDisplay
        {
            get
            {
                if (FolderSize <= 0) return "0 MB";
                double sizeInMb = FolderSize / (1024.0 * 1024.0);
                if (sizeInMb >= 1000)
                {
                    return FormattableString.Invariant($"{Math.Round(sizeInMb / 1024.0, MidpointRounding.AwayFromZero):F0} GB");
                }
                return FormattableString.Invariant($"{sizeInMb:F0} MB");
            }
        }

        public string DateAddedDisplay => DateAdded.ToString("MMM dd, yyyy", CultureInfo.InvariantCulture);
    }

    public sealed record FranchiseGameRef(
        int IgdbId,
        string Name,
        DateTime? ReleaseDate,
        DateTime? OriginalReleaseDate,
        string? CategoryName,
        string? CoverUrl,
        int? IgdbCategory,
        List<string>? Platforms
    );
}
