using Codec.Helpers;
using Codec.Services.Scanning.Scanners;
using Codec.Services.Storage;
using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace Codec.Services.Scanning
{
    /// <summary>
    /// Remembers which folders were checked to the end and what came out, so that the next scan
    /// needs neither the network nor another look into them until something in them changes.
    /// </summary>
    public sealed class ScanCache
    {
        private const string CacheFileName = "scan-cache.json";
        private const int CurrentCacheVersion = 5;
        /// <summary>How long a folder without a known game is left alone before it is looked up again.</summary>
        private static readonly TimeSpan RejectionLifetime = TimeSpan.FromDays(1);
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            TypeInfoResolver = CodecJson.Resolver
        };

        private readonly ConcurrentDictionary<string, CachedScanResult> _entries;

        private ScanCache(Dictionary<string, CachedScanResult> entries, JsonFileStore store)
        {
            _entries = new ConcurrentDictionary<string, CachedScanResult>(entries, StringComparer.OrdinalIgnoreCase);
            _store = store;
        }

        private readonly JsonFileStore _store;

        public static Task<ScanCache> LoadAsync() => LoadAsync(GetCachePath());

        internal static Task<ScanCache> LoadAsync(string path) => Task.Run(() => Load(path));

        private static ScanCache Load(string path)
        {
            var store = new JsonFileStore(path);
            try
            {
                // A missing or unreadable cache only costs a slower scan, so either way start empty.
                var payload = store.Load<List<CachedScanResult>>(JsonOptions) ?? new List<CachedScanResult>();

                var deduped = payload
                    .Where(entry => entry is not null && !string.IsNullOrWhiteSpace(entry.FolderPath))
                    .GroupBy(entry => entry.FolderPath, StringComparer.OrdinalIgnoreCase)
                    .Select(group => group.OrderByDescending(e => e.CachedAtUtc).First())
                    .Select(NormalizeCachedSource)
                    .ToDictionary(entry => entry.FolderPath, StringComparer.OrdinalIgnoreCase);

                Debug.WriteLine($"Loaded scan cache with {deduped.Count} entries ({store.LastLoadOutcome})");
                return new ScanCache(deduped, store);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Scan cache load failed: {ex.Message}");
                return new ScanCache(new Dictionary<string, CachedScanResult>(StringComparer.OrdinalIgnoreCase), store);
            }
        }

        public bool TryGetValid(GameCandidate candidate, out CachedScanResult result)
        {
            result = null!;
            if (!_entries.TryGetValue(candidate.FolderPath, out var entry))
            {
                return false;
            }

            if (entry.CacheVersion != CurrentCacheVersion ||
                (entry.IsRejected && DateTime.UtcNow - entry.CachedAtUtc > RejectionLifetime))
            {
                _entries.TryRemove(candidate.FolderPath, out _);
                return false;
            }

            if (!string.Equals(entry.EpicAppId, candidate.EpicAppId, StringComparison.OrdinalIgnoreCase))
            {
                _entries.TryRemove(candidate.FolderPath, out _);
                return false;
            }

            if (!string.Equals(entry.MetadataLookupName, candidate.MetadataLookupName, StringComparison.OrdinalIgnoreCase))
            {
                _entries.TryRemove(candidate.FolderPath, out _);
                return false;
            }

            bool hasExecutable = !string.IsNullOrWhiteSpace(entry.ExecutablePath);
            bool hasLaunchScript = !string.IsNullOrWhiteSpace(entry.LaunchScriptPath)
                && File.Exists(entry.LaunchScriptPath);
            bool candidateHasLaunchScript = !string.IsNullOrWhiteSpace(candidate.LaunchScriptPath)
                && File.Exists(candidate.LaunchScriptPath);

            if (candidateHasLaunchScript &&
                !string.Equals(entry.LaunchScriptPath, candidate.LaunchScriptPath, StringComparison.OrdinalIgnoreCase))
            {
                _entries.TryRemove(candidate.FolderPath, out _);
                return false;
            }

            if (!Directory.Exists(entry.FolderPath) ||
                (hasExecutable && !File.Exists(entry.ExecutablePath)) ||
                (!hasExecutable && !hasLaunchScript && !CanTrustMissingExecutable(entry)))
            {
                _entries.TryRemove(candidate.FolderPath, out _);
                return false;
            }

            if (entry.DirectoryTimestampUtcTicks > 0)
            {
                long? currentDirTimestamp = TimestampUtility.GetDirectoryTimestamp(entry.FolderPath);
                if (!currentDirTimestamp.HasValue || currentDirTimestamp.Value > entry.DirectoryTimestampUtcTicks)
                {
                    _entries.TryRemove(candidate.FolderPath, out _);
                    return false;
                }
            }

            if (entry.ExecutableTimestampUtcTicks > 0)
            {
                long? currentExeTimestamp = TimestampUtility.GetFileTimestamp(entry.ExecutablePath);
                if (!currentExeTimestamp.HasValue || currentExeTimestamp.Value > entry.ExecutableTimestampUtcTicks)
                {
                    _entries.TryRemove(candidate.FolderPath, out _);
                    return false;
                }
            }

            result = entry;
            return true;
        }

        public void Reject(GameCandidate candidate, string executablePath) =>
            Upsert(candidate, candidate.Name, executablePath, null, null, candidate.LaunchScriptPath, isRejected: true);

        public void Upsert(GameCandidate candidate, string resolvedName, string executablePath, int? steamId, int? rawgId, string? launchScriptPath, int? igdbId = null, bool isRejected = false)
        {
            long? dirTimestamp = TimestampUtility.GetDirectoryTimestamp(candidate.FolderPath);
            long? exeTimestamp = TimestampUtility.GetFileTimestamp(executablePath);

            dirTimestamp ??= 0;
            exeTimestamp ??= 0;

            _entries[candidate.FolderPath] = new CachedScanResult
            {
                CacheVersion = CurrentCacheVersion,
                FolderPath = candidate.FolderPath,
                ExecutablePath = executablePath,
                GameName = resolvedName,
                ImportSource = PlatformSourceNames.NormalizeImportSource(candidate.Source),
                SteamAppId = steamId,
                MetadataLookupName = candidate.MetadataLookupName,
                EpicAppId = candidate.EpicAppId,
                RawgId = rawgId,
                IgdbId = igdbId,
                LaunchScriptPath = launchScriptPath,
                DirectoryTimestampUtcTicks = dirTimestamp.Value,
                ExecutableTimestampUtcTicks = exeTimestamp.Value,
                CachedAtUtc = DateTime.UtcNow,
                IsRejected = isRejected
            };
        }

        public async Task SaveAsync()
        {
            try
            {
                byte[] content = JsonSerializer.SerializeToUtf8Bytes(_entries.Values.ToArray(), JsonOptions);
                if (await _store.WriteAsync(content).ConfigureAwait(false))
                    Debug.WriteLine($"Persisted scan cache with {_entries.Count} entries");
                else
                    Debug.WriteLine($"Scan cache save failed: {_store.LastSaveError?.Message}");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Scan cache save failed: {ex.Message}");
            }
        }

        private static string GetCachePath()
        {
            string baseDir = AppDataPaths.Root;
            Directory.CreateDirectory(baseDir);
            return Path.Combine(baseDir, CacheFileName);
        }

        public sealed record CachedScanResult
        {
            public int CacheVersion { get; init; }
            public required string FolderPath { get; init; }
            public required string ExecutablePath { get; init; }
            public required string GameName { get; init; }
            public required string ImportSource { get; init; }
            public int? SteamAppId { get; init; }
            public string? MetadataLookupName { get; init; }
            public string? EpicAppId { get; init; }
            public int? RawgId { get; init; }
            public int? IgdbId { get; init; }
            public string? LaunchScriptPath { get; init; }
            public long DirectoryTimestampUtcTicks { get; init; }
            public long ExecutableTimestampUtcTicks { get; init; }
            public DateTime CachedAtUtc { get; init; }
            public bool IsRejected { get; init; }
        }

        private static CachedScanResult NormalizeCachedSource(CachedScanResult entry) =>
            entry with { ImportSource = PlatformSourceNames.NormalizeImportSource(entry.ImportSource) };

        private static bool CanTrustMissingExecutable(CachedScanResult entry) =>
            entry.SteamAppId.HasValue ||
            !string.IsNullOrWhiteSpace(entry.EpicAppId) ||
            string.Equals(entry.ImportSource, PlatformSourceNames.RiotGames, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(entry.ImportSource, PlatformSourceNames.Steam, StringComparison.OrdinalIgnoreCase);

        private static class TimestampUtility
        {
            public static long? GetDirectoryTimestamp(string path)
            {
                try
                {
                    if (!Directory.Exists(path))
                    {
                        return null;
                    }
                    return Directory.GetLastWriteTimeUtc(path).Ticks;
                }
                catch
                {
                    return null;
                }
            }

            public static long? GetFileTimestamp(string path)
            {
                try
                {
                    if (!File.Exists(path))
                    {
                        return null;
                    }
                    return File.GetLastWriteTimeUtc(path).Ticks;
                }
                catch
                {
                    return null;
                }
            }
        }
    }
}
