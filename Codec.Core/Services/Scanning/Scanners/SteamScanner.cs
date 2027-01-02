using Gameloop.Vdf;
using Gameloop.Vdf.Linq;
using Codec.Services;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Codec.Services.Scanning.Scanners
{
    /// <summary>
    /// One Steam library: whether it could be read at all, the apps its library list names, and
    /// the install folder, and the size where Steam gives one, of each app that has a manifest and a populated folder in it. An app Steam
    /// is still downloading for the first time is not among them. Manifests
    /// that could not be read are reported by app id where the file name gives one, otherwise as
    /// HasUnreadableManifests, so "no manifest" is never confused with "manifest unreadable".
    /// </summary>
    public sealed record SteamLibraryInstalls(
        string LibraryPath,
        bool IsReachable,
        IReadOnlyCollection<int> ListedAppIds,
        IReadOnlyDictionary<int, string> InstalledFolders,
        IReadOnlyCollection<int>? UnreadableAppIds = null,
        bool HasUnreadableManifests = false,
        IReadOnlyDictionary<int, long>? InstalledSizes = null);

    /// <summary>
    /// Steam launcher integration — reads install path from registry, parses libraryfolders.vdf.
    /// VDF path is cached after first discovery; subsequent scans skip the lookup entirely.
    /// </summary>
    public class SteamScanner : PlatformScanner
    {
        private record SteamLibraryFolder(string Path, List<int> AppIds);
        private record SteamGameInfo(int AppId, string Name, string InstallDir, string LibraryPath, bool IsInstalled, long Size);
        private record ManifestParseResult(List<SteamGameInfo> Games, List<int> UnreadableAppIds, bool HasUnreadableUnknownId);

        public override string PlatformName => "Steam";
        public string? DetectedSteamClientPath { get; private set; }

        /// <summary>Set in StateFlags once every file is there; it stays set while an update waits or loads.</summary>
        private const int FullyInstalled = 4;
        private static readonly TimeSpan ManifestRetryPause = TimeSpan.FromMilliseconds(250);

        private readonly string? _libraryListOverride;
        private string? _cachedVdfPath;

        public SteamScanner()
        {
        }

        /// <summary>Reads the given libraryfolders.vdf instead of the one the registry points at.</summary>
        internal SteamScanner(string libraryListPath) => _libraryListOverride = libraryListPath;

        /// <summary>
        /// Every Steam library on this machine and the games installed in it, read exactly as a
        /// scan reads them. Null when there is no Steam library list to read here.
        /// </summary>
        public async Task<IReadOnlyList<SteamLibraryInstalls>?> ReadLibraryInstallsAsync(CancellationToken cancellationToken = default)
        {
            List<SteamLibraryFolder> folders;
            try
            {
                folders = await ParseLibraryFoldersAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[SteamScanner] Library list unreadable: {ex.Message}");
                return null;
            }

            if (folders.Count == 0)
                return null;

            var libraries = new List<SteamLibraryInstalls>(folders.Count);
            foreach (SteamLibraryFolder folder in folders)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var installed = new Dictionary<int, string>();
                var sizes = new Dictionary<int, long>();
                var unreadableIds = new List<int>();
                bool hasUnreadable = false;
                bool isReachable = Directory.Exists(System.IO.Path.Combine(folder.Path, "steamapps"));
                if (isReachable)
                {
                    try
                    {
                        ManifestParseResult parsed = await ParseAppManifestsAsync(folder.Path).ConfigureAwait(false);
                        unreadableIds.AddRange(parsed.UnreadableAppIds);
                        hasUnreadable = parsed.HasUnreadableUnknownId;
                        foreach (SteamGameInfo game in parsed.Games)
                        {
                            string gameFolderPath = System.IO.Path.Combine(game.LibraryPath, "steamapps", "common", game.InstallDir);
                            if (game.IsInstalled && IsInstallFolderPopulated(gameFolderPath) &&
                                installed.TryAdd(game.AppId, gameFolderPath) && game.Size > 0)
                            {
                                sizes.Add(game.AppId, game.Size);
                            }
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        Debug.WriteLine($"[SteamScanner] Library at {folder.Path} unreadable: {ex.Message}");
                        isReachable = false;
                        installed.Clear();
                    }
                }

                libraries.Add(new SteamLibraryInstalls(folder.Path, isReachable, folder.AppIds, installed, unreadableIds, hasUnreadable, sizes));
            }

            return libraries;
        }

        /// <summary>The folder of a made-up Steam, named by the variable CODEC_STEAM. With it, nothing of the real one is read.</summary>
        public static string? MadeUpRoot => Environment.GetEnvironmentVariable("CODEC_STEAM") is { Length: > 0 } root ? root : null;

        private static string? ReadSteamPath()
        {
            if (MadeUpRoot is { } madeUp)
                return madeUp;
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            return key?.GetValue("SteamPath") as string;
        }

        /// <summary>The Steam client's install folder from HKCU SteamPath, or null when there is none on disk.</summary>
        public static string? FindSteamRoot()
        {
            try
            {
                string? steamPath = ReadSteamPath();
                if (string.IsNullOrWhiteSpace(steamPath))
                    return null;

                string normalized = NormalizePath(steamPath);
                return Directory.Exists(normalized) ? normalized : null;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[SteamScanner] Steam root lookup failed: {ex.Message}");
                return null;
            }
        }

        public override async Task<List<GameCandidate>> ScanAsync(IProgress<string>? progress = null, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var candidates = new List<GameCandidate>();

            var libraryFolders = await ParseLibraryFoldersAsync();
            if (!libraryFolders.Any())
            {
                Debug.WriteLine("? No Steam library folders found");
                return candidates;
            }

            Debug.WriteLine($"? Found {libraryFolders.Count} Steam library folders");

            foreach (var folder in libraryFolders)
            {
                cancellationToken.ThrowIfCancellationRequested();
                _knownLibraryPaths.Add(folder.Path);
            }

            var installedGames = new List<SteamGameInfo>();
            foreach (var folder in libraryFolders)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var parsed = await ParseAppManifestsAsync(folder.Path);
                installedGames.AddRange(parsed.Games);
            }

            Debug.WriteLine($"? Total installed Steam games: {installedGames.Count}");

            foreach (var game in installedGames)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string gameFolderPath = System.IO.Path.Combine(game.LibraryPath, "steamapps", "common", game.InstallDir);
                if (!game.IsInstalled || !IsInstallFolderPopulated(gameFolderPath))
                {
                    Debug.WriteLine($"[SteamScanner] SKIP '{game.Name}' (appid={game.AppId}): not fully installed at {gameFolderPath}");
                    continue;
                }
                string? metadataLookupName = GameNameCleaner.TryGetFriendPassBaseName(game.Name, out string baseName)
                    ? baseName
                    : null;
                candidates.Add(new GameCandidate(game.Name, gameFolderPath, PlatformName, game.AppId, MetadataLookupName: metadataLookupName));
            }

            return candidates;
        }

        public async Task<IReadOnlyDictionary<int, DateTime>> ReadLastPlayedAsync(
            ulong steamId64,
            CancellationToken cancellationToken = default)
        {
            const ulong individualAccountBase = 76561197960265728UL;
            if (steamId64 < individualAccountBase || steamId64 - individualAccountBase > uint.MaxValue)
                return new Dictionary<int, DateTime>();

            try
            {
                string? steamPath = ReadSteamPath();
                if (string.IsNullOrWhiteSpace(steamPath))
                    return new Dictionary<int, DateTime>();

                uint accountId = (uint)(steamId64 - individualAccountBase);
                string localConfigPath = Path.Combine(
                    NormalizePath(steamPath),
                    "userdata",
                    accountId.ToString(),
                    "config",
                    "localconfig.vdf");
                if (!File.Exists(localConfigPath))
                    return new Dictionary<int, DateTime>();

                var result = new Dictionary<int, DateTime>();
                DateTime latestAllowed = DateTime.UtcNow.AddDays(1);
                string[] lines = await File.ReadAllLinesAsync(localConfigPath, cancellationToken).ConfigureAwait(false);
                bool waitingForAppsBlock = false;
                bool inAppsBlock = false;
                int depth = 0;
                int? pendingAppId = null;
                int? currentAppId = null;

                foreach (string rawLine in lines)
                {
                    string line = rawLine.Trim();
                    if (!inAppsBlock)
                    {
                        if (line.Equals("\"apps\"", StringComparison.OrdinalIgnoreCase))
                            waitingForAppsBlock = true;
                        else if (waitingForAppsBlock && line == "{")
                        {
                            inAppsBlock = true;
                            waitingForAppsBlock = false;
                        }
                        continue;
                    }

                    if (line == "{")
                    {
                        depth++;
                        if (depth == 1 && pendingAppId.HasValue)
                            currentAppId = pendingAppId;
                        pendingAppId = null;
                        continue;
                    }

                    if (line == "}")
                    {
                        if (depth == 0)
                            break;
                        if (depth == 1)
                            currentAppId = null;
                        depth--;
                        continue;
                    }

                    if (depth == 0 && line.Length > 2 && line[0] == '"' && line[^1] == '"' &&
                        int.TryParse(line[1..^1], out int appId))
                    {
                        pendingAppId = appId;
                        continue;
                    }

                    if (depth != 1 || !currentAppId.HasValue ||
                        !line.StartsWith("\"LastPlayed\"", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string[] values = line.Split('"', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    if (values.Length < 2 || !long.TryParse(values[^1], out long unixSeconds))
                        continue;

                    DateTime playedUtc = DateTimeOffset.FromUnixTimeSeconds(unixSeconds).UtcDateTime;
                    if (playedUtc.Year >= 2003 && playedUtc <= latestAllowed)
                        result[currentAppId.Value] = playedUtc;
                }

                return result;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[SteamScanner] Last-played lookup failed: {ex.Message}");
                return new Dictionary<int, DateTime>();
            }
        }

        /// <summary>
        /// Returns false when Steam left the install dir behind after uninstall — directory missing,
        /// or present but contains no files at any depth. Walks lazily; bails on the first file found.
        /// </summary>
        internal static bool IsInstallFolderPopulated(string folderPath)
        {
            if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
                return false;

            try
            {
                return Directory.EnumerateFiles(folderPath, "*", SearchOption.AllDirectories).Any();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[SteamScanner] IsInstallFolderPopulated failed for {folderPath}: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Returns the cached VDF path, or discovers it via registry on first call.
        /// HKCU\Software\Valve\Steam\SteamPath always contains the correct Steam install location.
        /// </summary>
        private string? DiscoverVdfPath()
        {
            if (_libraryListOverride != null)
                return File.Exists(_libraryListOverride) ? _libraryListOverride : null;

            if (_cachedVdfPath != null)
                return _cachedVdfPath;

            try
            {
                string? steamPath = ReadSteamPath();
                if (string.IsNullOrWhiteSpace(steamPath))
                {
                    Debug.WriteLine("[SteamScanner] SteamPath registry value not found");
                    return null;
                }

                string normalized = NormalizePath(steamPath);
                string vdfPath = System.IO.Path.Combine(normalized, "steamapps", "libraryfolders.vdf");

                if (!File.Exists(vdfPath))
                {
                    // The HKCU key outlives an uninstall, so only a Steam that is still there and
                    // has run (steamapps exists) is expected to have a library list.
                    if (File.Exists(System.IO.Path.Combine(normalized, "steam.exe")) &&
                        Directory.Exists(System.IO.Path.Combine(normalized, "steamapps")))
                    {
                        throw new FileNotFoundException("Steam is installed but its library list is missing.", vdfPath);
                    }

                    Debug.WriteLine($"[SteamScanner] libraryfolders.vdf not found at: {vdfPath}");
                    return null;
                }

                _cachedVdfPath = vdfPath;
                Debug.WriteLine($"[SteamScanner] VDF path cached: {_cachedVdfPath}");
                return _cachedVdfPath;
            }
            catch (Exception ex) when (ex is not FileNotFoundException)
            {
                Debug.WriteLine($"[SteamScanner] Registry lookup failed: {ex.Message}");
                return null;
            }
        }

        private async Task<List<SteamLibraryFolder>> ParseLibraryFoldersAsync()
        {
            var folders = new List<SteamLibraryFolder>();

            string? vdfPath = DiscoverVdfPath();
            if (vdfPath == null)
                return folders;

            // Set steam client path from vdf location: {steamapps}/libraryfolders.vdf -> {steam root}/steam.exe
            string? steamDir = System.IO.Path.GetDirectoryName(System.IO.Path.GetDirectoryName(vdfPath));
            if (!string.IsNullOrEmpty(steamDir))
            {
                string exe = System.IO.Path.Combine(steamDir, "steam.exe");
                if (File.Exists(exe))
                    DetectedSteamClientPath = exe;
            }

            var processedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                await ParseLibraryDefinitionAsync(vdfPath, folders, processedFiles);
            }
            catch
            {
                // Rediscover next time in case Steam moved.
                _cachedVdfPath = null;
                throw;
            }

            return folders
                .GroupBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
                .Select(group => new SteamLibraryFolder(
                    group.Key,
                    group.SelectMany(f => f.AppIds).Distinct().ToList()))
                .ToList();
        }

        private async Task ParseLibraryDefinitionAsync(string filePath, List<SteamLibraryFolder> accumulator, HashSet<string> processedFiles)
        {
            if (!processedFiles.Add(filePath))
                return;

            // No catch: an unreadable library list means Steam is there but could not be scanned,
            // which the scan must report instead of reading as "no Steam games".
            string content = await File.ReadAllTextAsync(filePath);
            VProperty vdfData = VdfConvert.Deserialize(content);
            string rootKey = vdfData.Key ?? string.Empty;

            if (rootKey.Equals("libraryfolders", StringComparison.OrdinalIgnoreCase) && vdfData.Value is VObject foldersObj)
            {
                foreach (var folder in foldersObj)
                {
                    if (folder.Value is not VObject folderData)
                        continue;

                    string? folderPath = ExtractFolderPath(folderData);
                    if (string.IsNullOrWhiteSpace(folderPath))
                        continue;

                    folderPath = NormalizePath(folderPath);
                    var appIds = ExtractAppIds(folderData);
                    accumulator.Add(new SteamLibraryFolder(folderPath, appIds));
                }
            }
            else if (rootKey.Equals("libraryfolder", StringComparison.OrdinalIgnoreCase) && vdfData.Value is VObject pointerObj)
            {
                string? launcherPath = ExtractLauncherPath(pointerObj);
                string? steamRoot = GetSteamRootFromLauncher(launcherPath);
                if (!string.IsNullOrEmpty(steamRoot))
                {
                    string nested = System.IO.Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
                    if (File.Exists(nested))
                        await ParseLibraryDefinitionAsync(nested, accumulator, processedFiles);
                }
            }
        }

        private static string? ExtractFolderPath(VObject folderData)
        {
            foreach (var property in folderData)
            {
                if (property.Key.Equals("path", StringComparison.OrdinalIgnoreCase))
                    return property.Value?.ToString();
            }

            return null;
        }

        private static List<int> ExtractAppIds(VObject folderData)
        {
            var ids = new List<int>();
            foreach (var property in folderData)
            {
                if (property.Key == "apps" && property.Value is VObject apps)
                {
                    foreach (var app in apps)
                    {
                        if (int.TryParse(app.Key, out int appId))
                            ids.Add(appId);
                    }
                }
            }

            return ids;
        }

        private static string? ExtractLauncherPath(VObject pointerObj)
        {
            foreach (var property in pointerObj)
            {
                if (property.Key.Equals("launcher", StringComparison.OrdinalIgnoreCase))
                    return property.Value?.ToString();
            }

            return null;
        }

        private static string NormalizePath(string rawPath)
        {
            string sanitized = rawPath.Replace('/', System.IO.Path.DirectorySeparatorChar);
            try
            {
                return System.IO.Path.GetFullPath(sanitized);
            }
            catch
            {
                return sanitized;
            }
        }

        private static string? GetSteamRootFromLauncher(string? launcherPath)
        {
            if (string.IsNullOrWhiteSpace(launcherPath))
                return null;

            string normalized = NormalizePath(launcherPath);
            try
            {
                if (normalized.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    return System.IO.Path.GetDirectoryName(normalized);

                return Directory.Exists(normalized) ? normalized : null;
            }
            catch
            {
                return null;
            }
        }

        private async Task<ManifestParseResult> ParseAppManifestsAsync(string libraryPath)
        {
            var games = new List<SteamGameInfo>();
            var unreadableAppIds = new List<int>();
            bool hasUnreadableUnknownId = false;
            string steamAppsPath = System.IO.Path.Combine(libraryPath, "steamapps");

            // Missing is normal (a library on an unplugged drive); unreadable is a failure and propagates.
            if (!Directory.Exists(steamAppsPath))
                return new ManifestParseResult(games, unreadableAppIds, false);

            var manifestFiles = Directory.GetFiles(steamAppsPath, "appmanifest_*.acf");

            foreach (var manifestFile in manifestFiles)
            {
                try
                {
                    VProperty manifest = await ReadManifestAsync(manifestFile).ConfigureAwait(false);

                    if (manifest.Value is VObject manifestData)
                    {
                        int? appId = null;
                        string? name = null;
                        string? installDir = null;
                        bool isInstalled = true;
                        long size = 0;

                        foreach (var property in manifestData)
                        {
                            if (property.Key == "appid" && int.TryParse(property.Value?.ToString(), out int id))
                                appId = id;
                            else if (property.Key == "name")
                                name = property.Value?.ToString();
                            else if (property.Key == "installdir")
                                installDir = property.Value?.ToString();
                            else if (property.Key == "StateFlags" && int.TryParse(property.Value?.ToString(), out int flags))
                                isInstalled = (flags & FullyInstalled) != 0;
                            else if (property.Key == "SizeOnDisk")
                                _ = long.TryParse(property.Value?.ToString(), out size);
                        }

                        if (appId.HasValue && !string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(installDir) &&
                            IsInside(System.IO.Path.Combine(steamAppsPath, "common"), installDir))
                            games.Add(new SteamGameInfo(appId.Value, name, installDir, libraryPath, isInstalled, size));
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"? Error parsing {System.IO.Path.GetFileName(manifestFile)}: {ex.Message}");
                    string idText = System.IO.Path.GetFileNameWithoutExtension(manifestFile)["appmanifest_".Length..];
                    if (int.TryParse(idText, out int unreadableId))
                        unreadableAppIds.Add(unreadableId);
                    else
                        hasUnreadableUnknownId = true;
                }
            }

            return new ManifestParseResult(games, unreadableAppIds, hasUnreadableUnknownId);
        }

        /// <summary>Steam may be writing the manifest right now, so it gets a second try and is never locked.</summary>
        private static async Task<VProperty> ReadManifestAsync(string path)
        {
            async Task<VProperty> Read()
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                return VdfConvert.Deserialize(await reader.ReadToEndAsync().ConfigureAwait(false));
            }

            try
            {
                return await Read().ConfigureAwait(false);
            }
            catch (Exception)
            {
                await Task.Delay(ManifestRetryPause).ConfigureAwait(false);
                return await Read().ConfigureAwait(false);
            }
        }

        private static bool IsInside(string folder, string relativePath)
        {
            string root = System.IO.Path.GetFullPath(folder) + System.IO.Path.DirectorySeparatorChar;
            string target = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, relativePath));
            return target.Length > root.Length && target.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }
    }
}
