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
    /// <summary>Where Epic installed one app, and whether that folder still holds files.</summary>
    public sealed record EpicInstall(string InstallLocation, bool IsPopulated);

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

        private readonly Func<string?> _manifestsPathProvider;
        private readonly Func<string?> _launcherPathProvider;
        private readonly IReadOnlyList<string> _launcherInstallDirs;

        public override string PlatformName => PlatformSourceNames.EpicGames;
        public string? DetectedEpicLauncherPath { get; private set; }

        public EpicGamesScanner()
            : this(DiscoverManifestsPath, DiscoverEpicLauncherExecutablePath, LauncherInstallDirs)
        {
        }

        internal EpicGamesScanner(string manifestsPath)
            : this(() => manifestsPath, () => null, Array.Empty<string>())
        {
        }

        internal EpicGamesScanner(string manifestsPath, string? launcherPath)
            : this(() => manifestsPath, () => launcherPath, Array.Empty<string>())
        {
        }

        internal EpicGamesScanner(
            Func<string?> manifestsPathProvider,
            Func<string?> launcherPathProvider,
            IEnumerable<string> launcherInstallDirs)
        {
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

            string? manifestsPath = _manifestsPathProvider();
            if (string.IsNullOrWhiteSpace(manifestsPath) || !Directory.Exists(manifestsPath))
            {
                Debug.WriteLine("? Epic Games manifests directory not found");
                return candidates;
            }

            // Epic is installed from here on: a folder that cannot be listed propagates so the scan
            // reports Epic as unchecked, while one bad manifest only skips that game.
            var (manifests, _) = await ReadManifestsAsync(manifestsPath, cancellationToken).ConfigureAwait(false);
            foreach (EpicManifestInfo manifest in manifests.Where(ShouldImportManifest))
            {
                string installPath = NormalizePath(manifest.InstallLocation!);
                candidates.Add(new GameCandidate(
                    manifest.DisplayName!.Trim(),
                    installPath,
                    PlatformName,
                    EpicAppId: manifest.AppName!.Trim(),
                    ExecutableHintPath: ResolveLaunchExecutable(installPath, manifest.LaunchExecutable)));
                AddKnownPath(installPath);
            }

            return candidates;
        }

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
        /// The games Epic has installed on this machine, read from its manifests the way a scan
        /// reads them. Null when there is no manifest folder to read.
        /// </summary>
        public static Task<EpicInstalls?> ReadInstallsAsync(CancellationToken cancellationToken = default)
            => ReadInstallsAsync(DiscoverManifestsPath(), cancellationToken);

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
                return null;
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
                CatalogItemId: ReadString(root, "CatalogItemId"));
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
            string? CatalogItemId);
    }
}
