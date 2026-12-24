using Codec.Helpers;
using Codec.Services.Fetching;
using Codec.Services.Importing;
using Codec.Services.Logging;
using Codec.Services.Resolving;
using Codec.Services.Scanning.Scanners;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Threading.Channels;

namespace Codec.Services.Scanning
{
    /// <summary>A game the scan found and is sure enough about to import.</summary>
    public sealed record ValidatedScanCandidate(
        int? SteamAppId,
        string GameName,
        int? RawgId,
        string ImportSource,
        string ExecutablePath,
        string FolderLocation,
        string? LaunchScriptPath = null,
        int? IgdbId = null,
        string? EpicAppId = null,
        ScanLogBatch? LogBatch = null,
        string? MetadataLookupName = null);

    /// <summary>
    /// What the import coordinator needs from a scan. A seam so its outcome reporting can be
    /// tested without touching the disk, the registry or the network.
    /// </summary>
    public interface IGameScanSource
    {
        string? DetectedSteamClientPath { get; }
        string? DetectedEpicLauncherPath { get; }

        /// <param name="sourceFailed">
        /// Called with a source name whenever a source could not be checked, so a scanner that
        /// failed is not mistaken for one that found nothing. May be called from any thread.
        /// </param>
        /// <param name="candidateFailed">
        /// Called for a game the scan found but could not check or read, so the player can be
        /// told which ones are missing. May be called from any thread.
        /// </param>
        IAsyncEnumerable<ValidatedScanCandidate> ScanIncrementallyAsync(
            CancellationToken cancellationToken = default,
            IProgress<string>? progress = null,
            Stopwatch? clickStopwatch = null,
            Action<string>? sourceFailed = null,
            Action<ImportIssue>? candidateFailed = null);
    }

    public class GameScanner : IGameScanSource
    {
        internal const string GameLookupSourceName = "Game lookup";

        /// <summary>One scan: whom it reports to, and what it has counted for the summary in its log.</summary>
        private sealed class ScanRun(ScanCache cache, IProgress<string>? progress, Action<string>? sourceFailed, Action<ImportIssue>? candidateFailed)
        {
            public ScanCache Cache { get; } = cache;
            public IProgress<string>? Progress { get; } = progress;
            public Action<string>? SourceFailed { get; } = sourceFailed;
            public Action<ImportIssue>? CandidateFailed { get; } = candidateFailed;

            public int Candidates;
            public int SteamGames;
            public int CacheHits;
            public int NewValidated;
            public int RejectedNoExe;
            public int RejectedMetadata;
            public int RejectedIgdbYear;
            public int SkippedUtility;
            public long SteamLookupTotalMs;
            public int SteamLookupCount;
            public long IgdbLookupTotalMs;
            public int IgdbLookupCount;
            public long RawgFallbackTotalMs;
            public int RawgFallbackCount;
            public long ExeDetectionTotalMs;
            public int ExeDetectionCount;
        }

        private readonly IReadOnlyList<PlatformScanner> _launchers;
        private readonly HeuristicScanner _folders;
        private readonly GameNameService _gameName;
        private readonly IgdbService _igdb;
        private readonly ScanResourceLimiter? _resourceLimiter;
        private readonly ScanConcurrencyOptions _concurrency;
        private readonly SteamScanner _steamScanner = new();
        private readonly EpicGamesScanner _epicScanner = new();

        public string? DetectedSteamClientPath => _steamScanner.DetectedSteamClientPath;
        public string? DetectedEpicLauncherPath => _epicScanner.DetectedEpicLauncherPath;

        public GameScanner(GameNameService gameName, IgdbService igdb, ScanResourceLimiter? resourceLimiter = null)
        {
            _gameName = gameName;
            _igdb = igdb;
            _resourceLimiter = resourceLimiter;
            _concurrency = resourceLimiter?.Options ?? ScanConcurrencyOptions.CreateAdaptive();
            _launchers = [_steamScanner, _epicScanner, new RiotGamesScanner()];
            _folders = new HeuristicScanner(_concurrency);
        }

        internal GameScanner(GameNameService gameName, IgdbService igdb, IReadOnlyList<PlatformScanner> launchers, HeuristicScanner folders)
            : this(gameName, igdb)
        {
            _launchers = launchers;
            _folders = folders;
        }

        /// <summary>
        /// Finds the installed games. All parts run side by side and every game comes out as soon as
        /// it is certain, so the games of a launcher do not wait for the search through the folders.
        /// </summary>
        public async IAsyncEnumerable<ValidatedScanCandidate> ScanIncrementallyAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken = default,
            IProgress<string>? progress = null,
            Stopwatch? clickStopwatch = null,
            Action<string>? sourceFailed = null,
            Action<ImportIssue>? candidateFailed = null)
        {
            Stopwatch stopwatch = clickStopwatch ?? Stopwatch.StartNew();
            LogSession("=== STARTING COMPLETE GAME LIBRARY SCAN ===");
            LogSession($"Concurrency: heuristic={_concurrency.HeuristicWorkers}, validation={_concurrency.ValidationWorkers}, import={_concurrency.ImportWorkers}, network={_concurrency.NetworkOperations}, disk={_concurrency.DiskOperations}, folderSize={_concurrency.FolderSizeOperations}");

            var run = new ScanRun(await ScanCache.LoadAsync().ConfigureAwait(false), progress, sourceFailed, candidateFailed);
            var candidates = Channel.CreateUnbounded<GameCandidate>();
            var games = Channel.CreateBounded<ValidatedScanCandidate>(new BoundedChannelOptions(_concurrency.ValidationBufferCapacity) { SingleReader = true });

            // Lets an early exit stop the work even when the scan itself was not cancelled.
            // Disposed once the work ends, since it may outlive this method.
            var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            Task work = Task.WhenAll(
                FindCandidatesAsync(candidates.Writer, run, stop.Token),
                ValidateCandidatesAsync(candidates.Reader, games.Writer, run, stop.Token));
            _ = work.ContinueWith(_ => stop.Dispose(), TaskScheduler.Default);

            bool isComplete = false;
            try
            {
                await foreach (ValidatedScanCandidate game in games.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
                {
                    yield return game;
                }

                await work.ConfigureAwait(false);
                isComplete = true;
            }
            finally
            {
                if (!isComplete)
                {
                    try
                    {
                        stop.Cancel();
                    }
                    catch (ObjectDisposedException)
                    {
                        // The work already ended.
                    }

                    // A moment for finished lookups to reach the cache. Not unbounded: a lookup
                    // without a token would hold the cancel up to the HTTP timeout. A late write is
                    // only lost from the cache, and that folder is validated again next scan.
                    await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(2))).ConfigureAwait(false);
                    LogSession("  Scan ended early, kept what was validated");
                }

                // Saved on every exit. Safe because an entry only lets the next scan skip
                // re-validating its folder, never skip yielding it, and a folder this scan did not
                // reach keeps whatever entry it loaded with.
                await run.Cache.SaveAsync().ConfigureAwait(false);
            }

            progress?.Report("Scan complete.");
            LogSummary(run, stopwatch.Elapsed);
        }

        /// <summary>
        /// Asks all launchers at once, then searches the folders none of them answers for. Every
        /// candidate goes out the moment it is found.
        /// </summary>
        private async Task FindCandidatesAsync(ChannelWriter<GameCandidate> candidates, ScanRun run, CancellationToken cancellationToken)
        {
            Exception? failure = null;
            try
            {
                var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                void Found(GameCandidate candidate)
                {
                    // Steam tells its games apart by id, and two of them may share a folder.
                    if (!candidate.SteamAppId.HasValue)
                    {
                        lock (folders)
                        {
                            if (!folders.Add(candidate.FolderPath))
                                return;
                        }
                    }

                    Interlocked.Increment(ref run.Candidates);
                    candidates.TryWrite(candidate);
                }

                await Task.WhenAll(_launchers.Select(launcher => Task.Run(
                    async () =>
                    {
                        var scan = await ScanPlatformScannerAsync(launcher, run.Progress, run.SourceFailed, cancellationToken).ConfigureAwait(false);
                        scan.Candidates.ForEach(Found);
                    },
                    cancellationToken))).ConfigureAwait(false);

                List<string> launcherFolders = _launchers
                    .SelectMany(launcher => launcher.KnownLibraryPaths)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                run.Progress?.Report("Scanning standard installation directories...");
                var stopwatch = Stopwatch.StartNew();
                int found = 0;
                try
                {
                    await _folders.ScanAsync(
                        launcherFolders,
                        candidate =>
                        {
                            Interlocked.Increment(ref found);
                            Found(candidate);
                        },
                        cancellationToken).ConfigureAwait(false);
                    LogSession($"  {HeuristicScanner.SourceName}: {found} candidates in {stopwatch.ElapsedMilliseconds}ms ({launcherFolders.Count} launcher folders left out)");
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    LogSession($"  {HeuristicScanner.SourceName} FAILED: {ex.Message}");
                    run.SourceFailed?.Invoke(HeuristicScanner.SourceName);
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                candidates.Complete(failure);
            }
        }

        private async Task ValidateCandidatesAsync(ChannelReader<GameCandidate> candidates, ChannelWriter<ValidatedScanCandidate> games, ScanRun run, CancellationToken cancellationToken)
        {
            Exception? failure = null;
            try
            {
                var options = new ParallelOptions
                {
                    CancellationToken = cancellationToken,
                    MaxDegreeOfParallelism = _concurrency.ValidationWorkers
                };
                await Parallel.ForEachAsync(candidates.ReadAllAsync(cancellationToken), options, async (candidate, ct) =>
                {
                    run.Progress?.Report($"Validating {candidate.Name}");
                    if (await ValidateCandidateSafelyAsync(candidate, run, ct).ConfigureAwait(false) is { } game)
                        await games.WriteAsync(game, ct).ConfigureAwait(false);
                }).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                games.Complete(failure);
            }
        }

        /// <summary>
        /// One candidate's validation, fenced off from the rest: one bad install folder must not end
        /// the scan for every other game.
        /// </summary>
        private async Task<ValidatedScanCandidate?> ValidateCandidateSafelyAsync(GameCandidate candidate, ScanRun run, CancellationToken cancellationToken)
        {
            try
            {
                return candidate.SteamAppId.HasValue
                    ? ValidateSteamCandidate(candidate, run)
                    : await ValidateCandidateAsync(candidate, run, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogSession($"  Validation FAILED for '{candidate.Name}' ({candidate.FolderPath}): {ex.GetType().Name}: {ex.Message}");
                run.CandidateFailed?.Invoke(new ImportIssue(DisplayName(candidate), GameImportPipeline.ClassifyFailure(ex)));
                return null;
            }
        }

        /// <summary>Steam names the game and starts it, so there is nothing to look up.</summary>
        private static ValidatedScanCandidate? ValidateSteamCandidate(GameCandidate candidate, ScanRun run)
        {
            var batch = new ScanLogBatch(candidate.Name, candidate.Source);
            if (IsUtility(candidate, batch, run))
                return null;

            string executablePath = TryGetSteamGameExe(candidate.FolderPath);
            batch.Log($"CANDIDATE folder='{candidate.FolderPath}' exe='{Path.GetFileName(executablePath)}'");
            run.Cache.Upsert(candidate, candidate.Name, executablePath, candidate.SteamAppId, null, candidate.LaunchScriptPath);
            Interlocked.Increment(ref run.SteamGames);
            return new ValidatedScanCandidate(
                candidate.SteamAppId,
                candidate.Name,
                null,
                candidate.Source,
                executablePath,
                candidate.FolderPath,
                candidate.LaunchScriptPath,
                EpicAppId: candidate.EpicAppId,
                LogBatch: batch,
                MetadataLookupName: candidate.MetadataLookupName);
        }

        private static bool IsUtility(GameCandidate candidate, ScanLogBatch batch, ScanRun run)
        {
            if (!NonGameSoftwareCatalog.IsNonGameCandidate(candidate) &&
                !GameContentHeuristics.ShouldIgnoreCandidate(candidate.Name, candidate.FolderPath, candidate.Source, candidate.SteamAppId.HasValue))
            {
                return false;
            }

            batch.Flush("– SKIPPED", "utility/non-game heuristic");
            Interlocked.Increment(ref run.SkippedUtility);
            return true;
        }

        private static string DisplayName(GameCandidate candidate)
        {
            if (!string.IsNullOrWhiteSpace(candidate.Name))
                return candidate.Name.Trim();

            string folder = Path.GetFileName(candidate.FolderPath?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) ?? string.Empty);
            return string.IsNullOrWhiteSpace(folder) ? "Unknown game" : folder;
        }

        private async Task<ValidatedScanCandidate?> ValidateCandidateAsync(GameCandidate candidate, ScanRun run, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var batch = new ScanLogBatch(candidate.Name, candidate.Source);
            batch.Log($"CANDIDATE folder='{candidate.FolderPath}'");
            if (IsUtility(candidate, batch, run))
                return null;

            if (await TryUseCacheAsync(candidate, batch, run, cancellationToken).ConfigureAwait(false) is { } cached)
                return cached;

            // The search for the program and the question to IGDB run side by side.
            Task<LocalProgram> programSearch = FindProgramAsync(candidate, run, cancellationToken);
            bool isRiotSource = string.Equals(candidate.Source, PlatformSourceNames.RiotGames, StringComparison.OrdinalIgnoreCase);
            var igdbSw = Stopwatch.StartNew();
            Task<(int? Id, int? ReleaseYear)>? igdbSearch = isRiotSource
                ? null
                : _igdb.FindIgdbMatchByNameAsync(candidate.Name, CopyrightYearsAsync(programSearch));

            LocalProgram program;
            try
            {
                program = await programSearch.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                batch.Flush("✗ REJECTED", $"exe-detect error: {ex.GetType().Name}: {ex.Message}");
                Interlocked.Increment(ref run.RejectedNoExe);
                return null;
            }

            bool isHeuristicSource = IsHeuristicSource(candidate.Source);
            string executablePath = program.Path;
            if (string.IsNullOrEmpty(executablePath) && !HasLaunchTarget(candidate))
            {
                batch.Flush("✗ REJECTED", isHeuristicSource ? "no exe" : "no platform launch target");
                Interlocked.Increment(ref run.RejectedNoExe);
                return null;
            }
            if (isHeuristicSource)
            {
                batch.Log($"EXECUTABLE path='{executablePath}'");
            }
            if (GameContentHeuristics.IsBlockedExecutable(executablePath))
            {
                batch.Flush("– SKIPPED", $"blocked exe '{Path.GetFileName(executablePath)}'");
                Interlocked.Increment(ref run.SkippedUtility);
                return null;
            }

            LogExecutableCopyright(batch, executablePath, program.Copyright);

            int? steamId = null;
            int? igdbId = null;
            int? rawgId = null;
            bool lookupFailed = false;
            bool steamMatchUnverified = false;

            if (igdbSearch != null)
            {
                bool igdbCallFailed = false;
                try
                {
                    igdbId = (await igdbSearch.ConfigureAwait(false)).Id;
                    if (igdbId.HasValue)
                        steamId = await _igdb.FindSteamIdByIgdbIdAsync(igdbId.Value).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    batch.Log($"IGDB-VALIDATE FAILED: {ex.Message}");
                    igdbCallFailed = true;
                    lookupFailed = true;
                }
                finally
                {
                    Interlocked.Add(ref run.IgdbLookupTotalMs, igdbSw.ElapsedMilliseconds);
                    Interlocked.Increment(ref run.IgdbLookupCount);
                }

                // An IGDB failure is not a verdict: skip the year check it would have made, but
                // still try Steam and RAWG, as the import pipeline does.
                if (!igdbId.HasValue && !igdbCallFailed && program.Copyright.Years.Count > 0)
                {
                    batch.Flush("✗ REJECTED", $"no IGDB release-year match for exe©{string.Join("/", program.Copyright.Years.Order())}");
                    Interlocked.Increment(ref run.RejectedMetadata);
                    Interlocked.Increment(ref run.RejectedIgdbYear);
                    return null;
                }

                if (!igdbId.HasValue && isHeuristicSource)
                {
                    var steamSw = Stopwatch.StartNew();
                    try
                    {
                        var found = await _gameName.FindGameIdsAsync(executablePath, nameHint: candidate.Name).ConfigureAwait(false);
                        if (found.steamId.HasValue)
                        {
                            var checkedMatch = await _gameName.TrySteamAppMatchLocalGameAsync(found.steamId.Value, candidate.Name, executablePath, cancellationToken).ConfigureAwait(false);
                            if (checkedMatch.Outcome == GameNameService.SteamAppMatchOutcome.Matched)
                            {
                                steamId = found.steamId;
                            }
                            else if (checkedMatch.Outcome == GameNameService.SteamAppMatchOutcome.LookupFailed)
                            {
                                // A failed call is no verdict against the id the local files named.
                                // Keep it, but the match is unverified, so the scan is not clean.
                                batch.Log($"STEAM-FALLBACK unverified steam={found.steamId}, lookup failed");
                                steamId = found.steamId;
                                lookupFailed = true;
                                steamMatchUnverified = true;
                            }
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                    {
                        batch.Log($"STEAM-FALLBACK FAILED: {ex.Message}");
                        lookupFailed = true;
                    }
                    finally
                    {
                        Interlocked.Add(ref run.SteamLookupTotalMs, steamSw.ElapsedMilliseconds);
                        Interlocked.Increment(ref run.SteamLookupCount);
                    }
                }

                if (!igdbId.HasValue && !steamId.HasValue)
                {
                    var rawgSw = Stopwatch.StartNew();
                    var rawg = await ValidateAndFetchRawgIdAsync(batch, candidate.Name).ConfigureAwait(false);
                    rawgId = rawg.Id;
                    lookupFailed |= rawg.Failed;
                    Interlocked.Add(ref run.RawgFallbackTotalMs, rawgSw.ElapsedMilliseconds);
                    Interlocked.Increment(ref run.RawgFallbackCount);
                }
            }

            if (!steamId.HasValue && !igdbId.HasValue && !rawgId.HasValue &&
                isHeuristicSource && !candidate.HasStrongGameSignals)
            {
                batch.Flush("✗ REJECTED", $"no IGDB/RAWG match{(lookupFailed ? ", lookup failed" : string.Empty)}");
                Interlocked.Increment(ref run.RejectedMetadata);
                // Rejected because a lookup failed, not because it is not a game: the scan
                // could not check this folder, and must not read as a clean result.
                // Not listed for the player: without the lookup this folder is not known to be
                // a game at all, and offline that would list every unconfirmed folder.
                if (lookupFailed)
                    run.SourceFailed?.Invoke(GameLookupSourceName);
                return null;
            }

            if (steamMatchUnverified)
                run.SourceFailed?.Invoke(GameLookupSourceName);

            batch.Log($"VALIDATED steam={steamId?.ToString() ?? "-"} epic={candidate.EpicAppId ?? "-"} igdb={igdbId?.ToString() ?? "-"} rawg={rawgId?.ToString() ?? "-"}");
            run.Cache.Upsert(candidate, candidate.Name, executablePath, steamId, rawgId, candidate.LaunchScriptPath, igdbId);
            Interlocked.Increment(ref run.NewValidated);
            return new ValidatedScanCandidate(
                steamId, candidate.Name, rawgId, candidate.Source, executablePath,
                candidate.FolderPath, candidate.LaunchScriptPath, igdbId, candidate.EpicAppId,
                batch, candidate.MetadataLookupName);
        }

        private async Task<ValidatedScanCandidate?> TryUseCacheAsync(GameCandidate candidate, ScanLogBatch batch, ScanRun run, CancellationToken cancellationToken)
        {
            if (!run.Cache.TryGetValid(candidate, out var cached))
                return null;

            string? staleReason = null;
            if (!cached.IgdbId.HasValue && !string.IsNullOrEmpty(cached.ExecutablePath) &&
                _gameName.TryGetExeCopyrightYears(cached.ExecutablePath).Count > 0)
            {
                staleReason = "missing IGDB year validation";
            }
            else if (cached.SteamAppId.HasValue &&
                (await _gameName.TrySteamAppMatchLocalGameAsync(cached.SteamAppId.Value, candidate.Name, cached.ExecutablePath, cancellationToken).ConfigureAwait(false)).Outcome
                    == GameNameService.SteamAppMatchOutcome.Mismatched)
            {
                staleReason = $"rejected cached steam={cached.SteamAppId}";
            }

            if (staleReason != null)
            {
                batch.Log($"CACHE-STALE {staleReason}");
                run.Cache.Invalidate(candidate.FolderPath);
                return null;
            }

            batch.Log($"CACHE-HIT (cached {cached.CachedAtUtc:u})");
            Interlocked.Increment(ref run.CacheHits);
            return new ValidatedScanCandidate(
                cached.SteamAppId, cached.GameName, cached.RawgId,
                cached.ImportSource, cached.ExecutablePath, cached.FolderPath,
                cached.LaunchScriptPath, cached.IgdbId, cached.EpicAppId,
                batch, cached.MetadataLookupName);
        }

        /// <summary>The file that starts the game, empty where a launcher does, and what it says about its copyright.</summary>
        private sealed record LocalProgram(string Path, GameNameService.ExeCopyrightInfo Copyright);

        private async Task<LocalProgram> FindProgramAsync(GameCandidate candidate, ScanRun run, CancellationToken cancellationToken)
        {
            var stopwatch = Stopwatch.StartNew();
            try
            {
                Task<LocalProgram> Find(CancellationToken ct) => Task.Run(
                    () =>
                    {
                        string path = ShouldUseFullExecutableDetection(candidate)
                            ? ExecutableDetector.ExecuteDetectionFunnel(candidate.FolderPath, candidate.Name)
                            : TryGetExecutableHint(candidate);
                        return new LocalProgram(path, path.Length > 0 ? _gameName.TryGetExeCopyrightInfo(path) : GameNameService.ExeCopyrightInfo.Empty);
                    },
                    ct);

                return _resourceLimiter is null
                    ? await Find(cancellationToken).ConfigureAwait(false)
                    : await _resourceLimiter.RunDiskAsync(Find, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                Interlocked.Add(ref run.ExeDetectionTotalMs, stopwatch.ElapsedMilliseconds);
                Interlocked.Increment(ref run.ExeDetectionCount);
            }
        }

        private static async Task<IReadOnlySet<int>?> CopyrightYearsAsync(Task<LocalProgram> program) =>
            (await program.ConfigureAwait(false)).Copyright.Years;

        private static bool HasLaunchTarget(GameCandidate candidate) =>
            CanTrustMissingExecutable(candidate) ||
            (!string.IsNullOrWhiteSpace(candidate.LaunchScriptPath) && File.Exists(candidate.LaunchScriptPath));

        internal static void LogSession(string line)
        {
            Debug.WriteLine(line);
            ScanLogFile.WriteSession(line);
        }

        private static void LogSummary(ScanRun run, TimeSpan elapsed)
        {
            Line($"Scanner time:     {elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)}s");
            Line($"Candidates:       {run.Candidates}");
            Line($"Games yielded:    {run.SteamGames + run.CacheHits + run.NewValidated} (Steam: {run.SteamGames}, cache: {run.CacheHits}, validated: {run.NewValidated})");
            Line($"Rejected:         {run.RejectedNoExe + run.RejectedMetadata + run.SkippedUtility} (no-exe: {run.RejectedNoExe}, metadata: {run.RejectedMetadata}, IGDB-year: {run.RejectedIgdbYear}, utility: {run.SkippedUtility})");
            Lookups("ExeDetect:     ", run.ExeDetectionTotalMs, run.ExeDetectionCount);
            Lookups("IGDB lookup:   ", run.IgdbLookupTotalMs, run.IgdbLookupCount);
            Lookups("Steam fallback:", run.SteamLookupTotalMs, run.SteamLookupCount);
            Lookups("RAWG fallback: ", run.RawgFallbackTotalMs, run.RawgFallbackCount);

            static void Lookups(string name, long totalMs, int count)
            {
                if (count > 0)
                    Line($"  {name} {totalMs}ms aggregate ({count} calls)");
            }

            static void Line(string line)
            {
                Debug.WriteLine(line);
                ScanLogFile.WriteSummary(line);
            }
        }

        internal static bool ShouldUseFullExecutableDetection(GameCandidate candidate) =>
            !candidate.SteamAppId.HasValue &&
            string.IsNullOrWhiteSpace(candidate.EpicAppId) &&
            IsHeuristicSource(candidate.Source);

        internal static bool CanTrustMissingExecutable(GameCandidate candidate) =>
            candidate.SteamAppId.HasValue ||
            !string.IsNullOrWhiteSpace(candidate.EpicAppId) ||
            string.Equals(candidate.Source, "Riot Games", StringComparison.OrdinalIgnoreCase);

        internal static bool CanTrustMissingExecutable(string? source) =>
            string.Equals(source, "Riot Games", StringComparison.OrdinalIgnoreCase);

        private static bool IsHeuristicSource(string? source) =>
            string.Equals(source, "Heuristic Scan", StringComparison.OrdinalIgnoreCase);

        internal static async Task<(PlatformScanner Scanner, List<GameCandidate> Candidates, long ElapsedMs, int Count)> ScanPlatformScannerAsync(
            PlatformScanner scanner,
            IProgress<string>? progress,
            Action<string>? sourceFailed,
            CancellationToken cancellationToken)
        {
            var scannerSw = Stopwatch.StartNew();
            int count = 0;
            var candidates = new List<GameCandidate>();

            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report($"Scanning {scanner.PlatformName}...");
                candidates = await scanner.ScanAsync(progress, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                count = candidates.Count;
                scannerSw.Stop();
                LogSession($"  {scanner.PlatformName}: {count} games in {scannerSw.ElapsedMilliseconds}ms");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                scannerSw.Stop();
                throw;
            }
            catch (Exception ex)
            {
                // A scanner's own timeout lands here too: one source failing must not end the scan.
                scannerSw.Stop();
                LogSession($"  {scanner.PlatformName} FAILED in {scannerSw.ElapsedMilliseconds}ms: {ex.Message}");
                progress?.Report($"Warning: {scanner.PlatformName} scan failed");
                sourceFailed?.Invoke(scanner.PlatformName);
            }

            return (scanner, candidates, scannerSw.ElapsedMilliseconds, count);
        }

        private async Task<(int? Id, bool Failed)> ValidateAndFetchRawgIdAsync(ScanLogBatch batch, string gameName)
        {
            try
            {
                return (await _gameName.FindRawgIdByNameAsync(gameName), false);
            }
            catch (Exception ex)
            {
                batch.Log($"RAWG validation failed: {ex.Message}");
                return (null, true);
            }
        }

        private static void LogExecutableCopyright(ScanLogBatch batch, string executablePath, GameNameService.ExeCopyrightInfo copyright)
        {
            string exeName = string.IsNullOrWhiteSpace(executablePath)
                ? "-"
                : Path.GetFileName(executablePath);
            string years = copyright.Years.Count > 0
                ? string.Join("/", copyright.Years.Order())
                : "-";
            string text = string.IsNullOrWhiteSpace(copyright.Text)
                ? "-"
                : TruncateForDebug(copyright.Text!, 260);

            batch.Log($"EXE-COPYRIGHT exe='{exeName}' source={copyright.Source} years={years} text=\"{text}\"");
        }

        private static string TruncateForDebug(string value, int maxLength)
        {
            if (string.IsNullOrEmpty(value) || value.Length <= maxLength)
            {
                return value;
            }

            return value.Substring(0, maxLength).TrimEnd() + "...";
        }

        private static string TryGetExecutableHint(GameCandidate candidate)
        {
            if (string.IsNullOrWhiteSpace(candidate.ExecutableHintPath))
            {
                return string.Empty;
            }

            try
            {
                string normalized = Path.GetFullPath(candidate.ExecutableHintPath);
                return File.Exists(normalized) ? normalized : string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        /// <summary>
        /// Fast exe resolution for Steam games: scans root of install dir only, picks largest
        /// non-utility exe. No recursive heuristic funnel needed — Steam handles launching.
        /// </summary>
        private static string TryGetSteamGameExe(string folderPath)
        {
            if (!Directory.Exists(folderPath))
                return string.Empty;

            try
            {
                var skip = new[] { "uninstall", "setup", "install", "vcredist", "vc_redist", "directx", "dxsetup", "crashpad", "crashreport", "crashhandler", "unitycrashhandler", "redist" };
                var exes = Directory.GetFiles(folderPath, "*.exe", SearchOption.TopDirectoryOnly)
                    .Where(f => !skip.Any(s => Path.GetFileNameWithoutExtension(f).Contains(s, StringComparison.OrdinalIgnoreCase)))
                    .OrderByDescending(f => new FileInfo(f).Length)
                    .ToList();

                return exes.Count > 0 ? exes[0] : string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }
    }
}
