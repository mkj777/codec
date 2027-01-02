using Codec.Helpers;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Codec.Services.Scanning.Scanners
{
    /// <summary>Where Epic installed one app, and whether it is there: not while it is only on its way, and not once its folder is empty.</summary>
    public sealed record EpicInstall(string InstallLocation, bool IsInstalled);

    /// <summary>
    /// A game as Epic knows it. The namespace and the item id are there when the new launcher has it, which needs both to
    /// install or uninstall it.
    /// </summary>
    public sealed record EpicGame(
        string AppName, string Name, string? Namespace, string? ItemId, string? Folder, string? Executable, bool IsInstalled);

    /// <summary>
    /// Epic's installed apps by app name. A manifest that could not be read leaves its app
    /// unknown, so its absence from the list is no proof of an uninstall.
    /// </summary>
    public sealed record EpicInstalls(IReadOnlyDictionary<string, EpicInstall> ByAppName, bool HasUnreadableManifests);

    /// <summary>
    /// Epic Games launcher integration - JSON manifest parsing.
    /// </summary>
    public class EpicGamesScanner : PlatformScanner
    {
        private const string DefaultEpicManifestsPath = @"C:\ProgramData\Epic\EpicGamesLauncher\Data\Manifests";
        private const string EpicLauncherRegistryKey = @"SOFTWARE\WOW6432Node\Epic Games\EpicGamesLauncher";
        private const string UninstallRegistryKey = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";

        private static readonly string[] LauncherInstallDirs =
        {
            @"C:\Program Files (x86)\Epic Games\Launcher",
            @"C:\Program Files\Epic Games\Launcher"
        };

        private static readonly string[] NonGameCategories = { "addons", "engines", "plugins" };

        private readonly Func<string?> _manifestsPathProvider;
        private readonly Func<string?> _launcherPathProvider;
        private readonly IReadOnlyList<string> _launcherInstallDirs;
        private readonly Func<string?> _rootProvider;

        public override string PlatformName => PlatformSourceNames.EpicGames;
        public string? DetectedEpicLauncherPath { get; private set; }

        public EpicGamesScanner()
            : this(DiscoverManifestsPath, DiscoverEpicLauncherExecutablePath, LauncherInstallDirs, EpicLauncherFiles.FindRoot)
        {
        }

        internal EpicGamesScanner(string manifestsPath)
            : this(() => manifestsPath, () => null, Array.Empty<string>())
        {
        }

        internal static EpicGamesScanner OfBothLaunchers(string manifestsPath, string root) =>
            new(() => manifestsPath, () => null, [], () => root);

        internal EpicGamesScanner(string manifestsPath, string? launcherPath)
            : this(() => manifestsPath, () => launcherPath, Array.Empty<string>())
        {
        }

        internal EpicGamesScanner(
            Func<string?> manifestsPathProvider,
            Func<string?> launcherPathProvider,
            IEnumerable<string> launcherInstallDirs,
            Func<string?>? rootProvider = null)
        {
            _rootProvider = rootProvider ?? (() => null);
            _manifestsPathProvider = manifestsPathProvider;
            _launcherPathProvider = launcherPathProvider;
            _launcherInstallDirs = launcherInstallDirs.ToArray();
        }

        public override async Task<List<GameCandidate>> ScanAsync(IProgress<string>? progress = null, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var candidates = new List<GameCandidate>();

            DetectedEpicLauncherPath = NormalizeExistingFile(_launcherPathProvider());
            AddKnownPath(Path.GetDirectoryName(DetectedEpicLauncherPath));

            foreach (var dir in _launcherInstallDirs)
            {
                if (Directory.Exists(dir))
                {
                    AddKnownPath(dir);
                }
            }

            // Epic is installed from here on: without the new launcher, a folder that cannot be listed propagates
            // so the scan reports Epic as unchecked, while one bad manifest only skips that game.
            string? root = _rootProvider();
            var passedOver = new List<string>();
            foreach (EpicGame game in await ReadGamesAsync(_manifestsPathProvider(), root, cancellationToken, passedOver).ConfigureAwait(false))
            {
                if (!game.IsInstalled || game.Folder is not { } folder)
                    continue;
                candidates.Add(new GameCandidate(
                    game.Name,
                    folder,
                    PlatformName,
                    EpicAppId: game.AppName,
                    ExecutableHintPath: game.Executable));
                AddKnownPath(folder);
            }

            // What Epic put there and does not count as a game must not turn up as a folder with one either.
            foreach (string folder in passedOver)
                AddKnownPath(folder);
            if (root != null)
            {
                foreach (EpicInstallation installation in (await EpicLauncherFiles.ReadInstallationsAsync(root, cancellationToken).ConfigureAwait(false)).All)
                {
                    if (installation.Folder != null)
                        AddKnownPath(NormalizePath(installation.Folder));
                }
            }

            return candidates;
        }

        /// <summary>The installed games of both launchers and the owned ones that are not installed.</summary>
        public static Task<IReadOnlyList<EpicGame>> ReadGamesAsync(CancellationToken cancellationToken = default)
            => ReadGamesAsync(DiscoverManifestsPath(), EpicLauncherFiles.FindRoot(), cancellationToken);

        /// <summary>
        /// The new launcher wins for a game both name. An entry its catalog does not know is left out, since it could
        /// be an add-on. <paramref name="passedOver"/> takes the folders of the old launcher's apps that are no games.
        /// </summary>
        internal static async Task<IReadOnlyList<EpicGame>> ReadGamesAsync(
            string? manifestsPath, string? root, CancellationToken cancellationToken, ICollection<string>? passedOver = null)
        {
            var games = new Dictionary<string, EpicGame>(StringComparer.OrdinalIgnoreCase);
            var named = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (root != null)
            {
                EpicInstallations installations = await EpicLauncherFiles.ReadInstallationsAsync(root, cancellationToken).ConfigureAwait(false);
                IReadOnlyList<EpicOwned> owned = await EpicLauncherFiles.ReadOwnedAsync(root, cancellationToken).ConfigureAwait(false);
                IReadOnlyDictionary<string, EpicItem> catalog = installations.All.Count + owned.Count > 0
                    ? await EpicLauncherFiles.ReadCatalogAsync(root, cancellationToken).ConfigureAwait(false)
                    : new Dictionary<string, EpicItem>();
                EpicItem? GameOf(string? space, string? itemId) =>
                    itemId != null && !string.Equals(space, "ue", StringComparison.OrdinalIgnoreCase) &&
                    catalog.TryGetValue(itemId, out EpicItem? item) && item.IsGame ? item : null;

                foreach (EpicInstallation installation in installations.All.OrderBy(installation => installation.IsInstalled))
                {
                    named.Add(installation.ArtifactId);
                    if (installation.IsPartOfAnother || installation.Folder == null || GameOf(installation.Namespace, installation.ItemId) is not { } item)
                        continue;
                    string folder = NormalizePath(installation.Folder);
                    string? name = owned.FirstOrDefault(game => IsSame(game.ArtifactId, installation.ArtifactId))?.Title ??
                        item.Title ?? EpicLauncherFiles.FindInstalledName(installation.ArtifactId);
                    if (name == null)
                        continue;
                    bool isInstalled = installation.IsInstalled && IsInstallFolderPopulated(folder);
                    games[installation.ArtifactId] = new EpicGame(
                        installation.ArtifactId, name, installation.Namespace, installation.ItemId,
                        isInstalled ? folder : null, isInstalled ? ResolveLaunchExecutable(folder, installation.Executable) : null, isInstalled);
                }

                foreach (EpicOwned game in owned)
                {
                    string? itemId = game.ItemId ??
                        catalog.Values.FirstOrDefault(item => item.AppIds.Contains(game.ArtifactId, StringComparer.OrdinalIgnoreCase))?.Id;
                    string? space = game.Namespace ?? (itemId != null && catalog.TryGetValue(itemId, out EpicItem? known) ? known.Namespace : null);
                    if (GameOf(space, itemId) is { } item && (game.Title ?? item.Title) is { } name)
                        games.TryAdd(game.ArtifactId, new EpicGame(game.ArtifactId, name, space, itemId, null, null, false));
                }
            }

            if (!string.IsNullOrWhiteSpace(manifestsPath) && Directory.Exists(manifestsPath))
            {
                List<EpicManifestInfo> manifests = [];
                try
                {
                    (manifests, _) = await ReadManifestsAsync(manifestsPath, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (root != null && ex is IOException or UnauthorizedAccessException)
                {
                    Debug.WriteLine($"[EpicGamesScanner] Manifest folder unreadable: {ex.Message}");
                }

                foreach (EpicManifestInfo manifest in manifests.Where(ShouldImportManifest))
                {
                    string appName = manifest.AppName!.Trim();
                    if (named.Contains(appName))
                        continue;
                    string folder = NormalizePath(manifest.InstallLocation!);
                    if (!IsGameManifest(manifest, folder))
                    {
                        passedOver?.Add(folder);
                        continue;
                    }
                    games[appName] = new EpicGame(
                        appName, manifest.DisplayName!.Trim(), null, null, folder, ResolveLaunchExecutable(folder, manifest.LaunchExecutable), true);
                }
            }

            return [.. games.Values];
        }

        private static bool IsSame(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// The exe Epic launches for an installed app, read from its manifest: LaunchExecutable
        /// under InstallLocation. Null when there is no manifest for it or the file is gone.
        /// </summary>
        public static async Task<string?> FindLaunchExecutableAsync(string epicAppId, string? manifestsPath = null, CancellationToken cancellationToken = default)
        {
            manifestsPath ??= DiscoverManifestsPath();
            if (string.IsNullOrWhiteSpace(epicAppId) || string.IsNullOrWhiteSpace(manifestsPath) || !Directory.Exists(manifestsPath))
            {
                return null;
            }

            var (manifests, _) = await ReadManifestsAsync(manifestsPath, cancellationToken).ConfigureAwait(false);
            EpicManifestInfo? manifest = manifests.Find(manifest =>
                !string.IsNullOrWhiteSpace(manifest.InstallLocation) &&
                string.Equals(manifest.AppName?.Trim(), epicAppId.Trim(), StringComparison.OrdinalIgnoreCase));
            return manifest is null
                ? null
                : ResolveLaunchExecutable(NormalizePath(manifest.InstallLocation!), manifest.LaunchExecutable);
        }

        /// <summary>
        /// The games both of Epic's launchers have on this machine, read the way a scan reads them. Null when there is
        /// neither of them.
        /// </summary>
        public static Task<EpicInstalls?> ReadInstallsAsync(CancellationToken cancellationToken = default)
            => ReadInstallsAsync(DiscoverManifestsPath(), EpicLauncherFiles.FindRoot(), cancellationToken);

        internal static async Task<EpicInstalls?> ReadInstallsAsync(string? manifestsPath, string? root, CancellationToken cancellationToken)
        {
            EpicInstalls? old = await ReadInstallsAsync(manifestsPath, cancellationToken).ConfigureAwait(false);
            if (root == null)
                return old;

            EpicInstallations current = await EpicLauncherFiles.ReadInstallationsAsync(root, cancellationToken).ConfigureAwait(false);
            var installs = new Dictionary<string, EpicInstall>(old?.ByAppName ?? new Dictionary<string, EpicInstall>(), StringComparer.OrdinalIgnoreCase);
            foreach (EpicInstallation installation in current.All.OrderBy(installation => installation.IsInstalled))
            {
                string folder = NormalizePath(installation.Folder ?? string.Empty);
                installs[installation.ArtifactId] = new EpicInstall(folder, installation.IsInstalled && IsInstallFolderPopulated(folder));
            }

            return new EpicInstalls(installs, current.HasUnreadable || old?.HasUnreadableManifests == true);
        }

        internal static async Task<EpicInstalls?> ReadInstallsAsync(string? manifestsPath, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(manifestsPath) || !Directory.Exists(manifestsPath))
            {
                return null;
            }

            List<EpicManifestInfo> manifests;
            bool hasUnreadableManifests;
            try
            {
                (manifests, hasUnreadableManifests) = await ReadManifestsAsync(manifestsPath, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Debug.WriteLine($"[EpicGamesScanner] Manifest folder unreadable: {ex.Message}");
                return new EpicInstalls(new Dictionary<string, EpicInstall>(), HasUnreadableManifests: true);
            }

            var installs = new Dictionary<string, EpicInstall>(StringComparer.OrdinalIgnoreCase);
            foreach (EpicManifestInfo manifest in manifests)
            {
                if (!manifest.IsApplication ||
                    string.IsNullOrWhiteSpace(manifest.AppName) ||
                    string.IsNullOrWhiteSpace(manifest.InstallLocation))
                {
                    continue;
                }

                string installPath = NormalizePath(manifest.InstallLocation);
                installs[manifest.AppName.Trim()] = new EpicInstall(installPath, IsInstallFolderPopulated(installPath));
            }

            return new EpicInstalls(installs, hasUnreadableManifests);
        }

        /// <summary>
        /// The manifests of all apps Epic has installed, and whether one could not be read. While an
        /// update waits or runs, Epic keeps an app's manifest in "Pending", next to those of apps that
        /// are only being installed; its own list of installed apps tells the two apart.
        /// </summary>
        private static async Task<(List<EpicManifestInfo> Manifests, bool HasUnreadable)> ReadManifestsAsync(string manifestsPath, CancellationToken cancellationToken)
        {
            bool hasUnreadable = false;
            List<EpicManifestInfo> manifests = await ReadAllAsync(Directory.GetFiles(manifestsPath, "*.item")).ConfigureAwait(false);

            string pendingPath = Path.Combine(manifestsPath, "Pending");
            string[] pendingFiles = Directory.Exists(pendingPath) ? Directory.GetFiles(pendingPath, "*.item") : [];
            if (pendingFiles.Length > 0)
            {
                HashSet<string> installed = await ReadInstalledAppNamesAsync(manifestsPath, cancellationToken).ConfigureAwait(false);
                installed.ExceptWith(manifests.Select(manifest => manifest.AppName ?? string.Empty));
                manifests.AddRange((await ReadAllAsync(pendingFiles).ConfigureAwait(false))
                    .Where(manifest => manifest.AppName != null && installed.Contains(manifest.AppName)));
            }

            return (manifests, hasUnreadable);

            async Task<List<EpicManifestInfo>> ReadAllAsync(string[] files)
            {
                var read = new List<EpicManifestInfo>();
                foreach (string file in files)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        read.Add(await ReadManifestAsync(file, cancellationToken).ConfigureAwait(false));
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                    {
                        Debug.WriteLine($"[EpicGamesScanner] Reading {Path.GetFileName(file)} failed: {ex.Message}");
                        hasUnreadable = true;
                    }
                }

                return read;
            }
        }

        /// <summary>The apps in Epic's own list, which lies beside the launcher's data. Empty when it cannot be read.</summary>
        private static async Task<HashSet<string>> ReadInstalledAppNamesAsync(string manifestsPath, CancellationToken cancellationToken)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string list = Path.GetFullPath(Path.Combine(manifestsPath, "..", "..", "..", "UnrealEngineLauncher", "LauncherInstalled.dat"));
                using JsonDocument document = JsonDocument.Parse(await File.ReadAllTextAsync(list, cancellationToken).ConfigureAwait(false));
                foreach (JsonElement app in document.RootElement.GetProperty("InstallationList").EnumerateArray())
                {
                    if (ReadString(app, "AppName") is { Length: > 0 } name)
                        names.Add(name);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException)
            {
                Debug.WriteLine($"[EpicGamesScanner] Installed apps unreadable: {ex.Message}");
            }

            return names;
        }

        private static async Task<EpicManifestInfo> ReadManifestAsync(string manifestFile, CancellationToken cancellationToken)
        {
            string jsonContent = await File.ReadAllTextAsync(manifestFile, cancellationToken).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(jsonContent);
            var root = doc.RootElement;

            return new EpicManifestInfo(
                DisplayName: ReadString(root, "DisplayName"),
                InstallLocation: ReadString(root, "InstallLocation"),
                AppName: ReadString(root, "AppName"),
                LaunchExecutable: ReadString(root, "LaunchExecutable"),
                IsApplication: ReadBool(root, "bIsApplication"),
                IsManaged: ReadBool(root, "bIsManaged"),
                CatalogNamespace: ReadString(root, "CatalogNamespace"),
                CatalogItemId: ReadString(root, "CatalogItemId"),
                Categories: ReadStrings(root, "AppCategories"));
        }

        /// <summary>The old launcher also lists engines, add-ons and tools as applications.</summary>
        private static bool IsGameManifest(EpicManifestInfo manifest, string folder)
        {
            if (string.Equals(manifest.CatalogNamespace, "ue", StringComparison.OrdinalIgnoreCase) ||
                manifest.Categories.Any(category => NonGameCategories.Contains(category, StringComparer.OrdinalIgnoreCase)))
            {
                return false;
            }

            var candidate = new GameCandidate(manifest.DisplayName!.Trim(), folder, PlatformSourceNames.EpicGames);
            return !NonGameSoftwareCatalog.IsNonGameCandidate(candidate) &&
                !GameContentHeuristics.ShouldIgnoreCandidate(candidate.Name, folder, candidate.Source, hasSteamAppId: false);
        }

        private static bool ShouldImportManifest(EpicManifestInfo manifest)
        {
            if (!manifest.IsApplication)
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(manifest.AppName) ||
                string.IsNullOrWhiteSpace(manifest.DisplayName) ||
                string.IsNullOrWhiteSpace(manifest.InstallLocation))
            {
                return false;
            }

            return IsInstallFolderPopulated(NormalizePath(manifest.InstallLocation));
        }

        /// <summary>
        /// Returns false when Epic left a manifest behind after uninstall: directory missing,
        /// or present but containing no files at any depth.
        /// </summary>
        private static bool IsInstallFolderPopulated(string folderPath)
        {
            if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            {
                return false;
            }

            try
            {
                return Directory.EnumerateFiles(folderPath, "*", SearchOption.AllDirectories).Any();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[EpicGamesScanner] IsInstallFolderPopulated failed for {folderPath}: {ex.Message}");
                return false;
            }
        }

        private static string? ResolveLaunchExecutable(string installPath, string? launchExecutable)
        {
            if (string.IsNullOrWhiteSpace(launchExecutable))
            {
                return null;
            }

            string candidate = launchExecutable.Trim().Trim('"');
            if (!Path.IsPathRooted(candidate))
            {
                candidate = Path.Combine(installPath, candidate);
            }

            candidate = NormalizePath(candidate);
            return File.Exists(candidate) ? candidate : null;
        }

        private static string? DiscoverManifestsPath()
        {
            if (EpicLauncherFiles.MadeUpRoot is { } madeUp)
                return Path.Combine(madeUp, "Manifests");

            string? appDataPath = TryReadRegistryValue(EpicLauncherRegistryKey, "AppDataPath");
            string? manifestPath = TryBuildManifestPath(appDataPath);
            if (!string.IsNullOrWhiteSpace(manifestPath))
            {
                return manifestPath;
            }

            return DefaultEpicManifestsPath;
        }

        private static string? TryBuildManifestPath(string? appDataPath)
        {
            if (string.IsNullOrWhiteSpace(appDataPath))
            {
                return null;
            }

            string normalized = NormalizePath(appDataPath.Trim().Trim('"'));
            string directoryName = Path.GetFileName(normalized.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            return string.Equals(directoryName, "Manifests", StringComparison.OrdinalIgnoreCase)
                ? normalized
                : Path.Combine(normalized, "Manifests");
        }

        private static string? DiscoverEpicLauncherExecutablePath()
        {
            if (EpicLauncherFiles.MadeUpRoot != null)
                return null;

            string? fromUninstall = DiscoverLauncherFromUninstallRegistry();
            if (!string.IsNullOrWhiteSpace(fromUninstall))
            {
                return fromUninstall;
            }

            foreach (string dir in LauncherInstallDirs)
            {
                string? launcher = TryFindLauncherUnderRoot(dir);
                if (!string.IsNullOrWhiteSpace(launcher))
                {
                    return launcher;
                }
            }

            return null;
        }

        private static string? DiscoverLauncherFromUninstallRegistry()
        {
            try
            {
                using var uninstall = Registry.LocalMachine.OpenSubKey(UninstallRegistryKey);
                if (uninstall == null)
                {
                    return null;
                }

                foreach (string subKeyName in uninstall.GetSubKeyNames())
                {
                    using var appKey = uninstall.OpenSubKey(subKeyName);
                    string? displayName = appKey?.GetValue("DisplayName") as string;
                    if (string.IsNullOrWhiteSpace(displayName) ||
                        !displayName.Contains("Epic Games Launcher", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string? displayIcon = NormalizeExecutablePath(appKey?.GetValue("DisplayIcon") as string);
                    if (!string.IsNullOrWhiteSpace(displayIcon) && File.Exists(displayIcon))
                    {
                        return displayIcon;
                    }

                    string? installLocation = appKey?.GetValue("InstallLocation") as string;
                    string? launcher = TryFindLauncherUnderRoot(installLocation);
                    if (!string.IsNullOrWhiteSpace(launcher))
                    {
                        return launcher;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[EpicGamesScanner] Launcher uninstall registry lookup failed: {ex.Message}");
            }

            return null;
        }

        private static string? TryFindLauncherUnderRoot(string? root)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                return null;
            }

            string normalizedRoot = NormalizePath(root.Trim().Trim('"'));
            var candidates = new[]
            {
                Path.Combine(normalizedRoot, "Portal", "Binaries", "Win64", "EpicGamesLauncher.exe"),
                Path.Combine(normalizedRoot, "Launcher", "Portal", "Binaries", "Win64", "EpicGamesLauncher.exe"),
                Path.Combine(normalizedRoot, "EpicGamesLauncher.exe")
            };

            foreach (string candidate in candidates)
            {
                string? existing = NormalizeExistingFile(candidate);
                if (!string.IsNullOrWhiteSpace(existing))
                {
                    return existing;
                }
            }

            return null;
        }

        private static string? NormalizeExecutablePath(string? rawPath)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
            {
                return null;
            }

            string candidate = rawPath.Trim().Trim('"');
            int exeIndex = candidate.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exeIndex >= 0)
            {
                candidate = candidate.Substring(0, exeIndex + 4);
            }

            return NormalizePath(candidate);
        }

        private static string? NormalizeExistingFile(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return null;
            }

            string normalized = NormalizePath(path);
            return File.Exists(normalized) ? normalized : null;
        }

        private static string? TryReadRegistryValue(string subKeyPath, string valueName)
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(subKeyPath);
                return key?.GetValue(valueName) as string;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[EpicGamesScanner] Registry lookup failed for {subKeyPath}\\{valueName}: {ex.Message}");
                return null;
            }
        }

        private void AddKnownPath(string? path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            {
                return;
            }

            if (!_knownLibraryPaths.Contains(path, StringComparer.OrdinalIgnoreCase))
            {
                _knownLibraryPaths.Add(path);
            }
        }

        private static string? ReadString(JsonElement root, string propertyName)
        {
            if (!root.TryGetProperty(propertyName, out var property))
            {
                return null;
            }

            return property.ValueKind == JsonValueKind.String
                ? property.GetString()
                : property.ToString();
        }

        private static string[] ReadStrings(JsonElement root, string propertyName) =>
            root.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.Array
                ? [.. property.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.String).Select(item => item.GetString()!)]
                : [];

        private static bool ReadBool(JsonElement root, string propertyName)
        {
            if (!root.TryGetProperty(propertyName, out var property))
            {
                return false;
            }

            return property.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.String => bool.TryParse(property.GetString(), out bool value) && value,
                _ => false
            };
        }

        private static string NormalizePath(string rawPath)
        {
            string sanitized = rawPath.Replace('/', Path.DirectorySeparatorChar);
            try
            {
                return Path.GetFullPath(sanitized);
            }
            catch
            {
                return sanitized;
            }
        }

        private sealed record EpicManifestInfo(
            string? DisplayName,
            string? InstallLocation,
            string? AppName,
            string? LaunchExecutable,
            bool IsApplication,
            bool IsManaged,
            string? CatalogNamespace,
            string? CatalogItemId,
            string[] Categories);
    }
}
