using Codec.Models;
using Codec.Services.Scanning.Scanners;
using Codec.Services.Storage;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Codec.Services.Scanning
{
    /// <summary>
    /// What the local check found wrong about one stored game. A null size, location or
    /// executable stays as it is.
    /// </summary>
    public sealed record InstallStateUpdate(
        Guid GameId,
        bool IsInstalled,
        long? FolderSize,
        string? FolderLocation,
        string? Executable)
    {
        public void ApplyTo(Game game)
        {
            game.ApplyInstallState(IsInstalled);
            if (FolderSize.HasValue)
                game.FolderSize = FolderSize.Value;
            if (FolderLocation != null)
                game.FolderLocation = FolderLocation;
            // A player-chosen executable outranks wherever the install moved to.
            if (Executable != null && !game.UseExecutableOverride)
                game.Executable = Executable;
        }
    }

    /// <summary>What the disk says about one game. A null location means it is where it was stored.</summary>
    internal readonly record struct InstallState(bool IsInstalled, long? InstalledSize = null, string? FolderLocation = null);

    /// <summary>
    /// Checks the installed state of every game against the disk, using what each launcher's
    /// scanner reads: Steam manifests across all libraries, the files of Epic's launchers, Battle.net's list, and the folder or
    /// executable for Riot, heuristic and manually added games. No sign-in is needed.
    /// </summary>
    /// <remarks>
    /// A drive or Steam library that cannot be reached is not an uninstall: a game whose install
    /// could only live there keeps the state it has until the location can be read again.
    /// </remarks>
    public sealed class InstallStateService
    {
        private const long MaximumUninstallRemainderBytes = 500L * 1024L * 1024L;
        private readonly ScanResourceLimiter _resourceLimiter;
        private readonly Func<CancellationToken, Task<IReadOnlyList<SteamLibraryInstalls>?>> _readSteamLibraries;
        private readonly Func<CancellationToken, Task<EpicInstalls?>> _readEpicInstalls;
        private readonly string? _battleNetList;

        public InstallStateService(ScanResourceLimiter resourceLimiter)
            : this(
                resourceLimiter,
                ct => new SteamScanner().ReadLibraryInstallsAsync(ct),
                ct => EpicGamesScanner.ReadInstallsAsync(ct),
                BattleNetFiles.ProductList)
        {
        }

        internal InstallStateService(ScanResourceLimiter resourceLimiter, string steamLibraryListPath, string epicManifestsPath, string? epicRoot = null, string? battleNetList = null)
            : this(
                resourceLimiter,
                ct => new SteamScanner(steamLibraryListPath).ReadLibraryInstallsAsync(ct),
                ct => EpicGamesScanner.ReadInstallsAsync(epicManifestsPath, epicRoot, ct),
                battleNetList)
        {
        }

        internal InstallStateService(
            ScanResourceLimiter resourceLimiter,
            Func<CancellationToken, Task<IReadOnlyList<SteamLibraryInstalls>?>> readSteamLibraries,
            Func<CancellationToken, Task<EpicInstalls?>> readEpicInstalls,
            string? battleNetList = null)
        {
            _resourceLimiter = resourceLimiter;
            _readSteamLibraries = readSteamLibraries;
            _readEpicInstalls = readEpicInstalls;
            _battleNetList = battleNetList;
        }

        /// <summary>
        /// Returns an update for each game whose stored state no longer matches the disk, and
        /// nothing for the rest. <paramref name="games"/> must be detached copies: this runs off
        /// the UI thread and only reads them. Hidden games are left out.
        /// </summary>
        public async Task<IReadOnlyList<InstallStateUpdate>> CheckAsync(IReadOnlyList<Game> games, CancellationToken cancellationToken = default)
        {
            List<Game> visible = games.Where(game => !game.IsHidden).ToList();
            IReadOnlyList<SteamLibraryInstalls>? steamLibraries = visible.Any(game => game.IsSteamLaunchTarget)
                ? await _readSteamLibraries(cancellationToken).ConfigureAwait(false)
                : null;
            EpicInstalls? epicInstalls = visible.Any(game => game.IsEpicLaunchTarget)
                ? await _readEpicInstalls(cancellationToken).ConfigureAwait(false)
                : null;
            var battleNetInstalls = _battleNetList != null && visible.Any(game => game.IsBattleNetLaunchTarget)
                ? await BattleNetScanner.ReadInstallsAsync(_battleNetList, cancellationToken).ConfigureAwait(false)
                : null;

            var updates = new List<InstallStateUpdate>();
            foreach (Game game in visible)
            {
                cancellationToken.ThrowIfCancellationRequested();
                InstallState? state;
                if (game.IsSteamLaunchTarget)
                    state = EvaluateSteam(game, steamLibraries);
                else if (game.IsEpicLaunchTarget)
                    state = await EvaluateEpicAsync(game, epicInstalls, cancellationToken).ConfigureAwait(false);
                else if (game.IsBattleNetLaunchTarget)
                    state = await EvaluateBattleNetAsync(game, battleNetInstalls, cancellationToken).ConfigureAwait(false);
                else if (game.IsHeuristicScan)
                    state = await EvaluateHeuristicAsync(game, cancellationToken).ConfigureAwait(false);
                else
                    state = EvaluateByPath(game);

                InstallStateUpdate? update = state.HasValue ? CreateUpdate(game, state.Value) : null;
                if (update != null)
                    updates.Add(update);
            }

            return updates;
        }

        /// <summary>
        /// A Steam game is installed when a reachable library has its manifest and a populated
        /// install folder, the same test a scan applies. Null when the answer is not known: no
        /// Steam library list, or the game could be in a library that cannot be read right now.
        /// Steam's own size counts for a new install and where none is known; a measured one includes mods and stays.
        /// </summary>
        internal static InstallState? EvaluateSteam(Game game, IReadOnlyList<SteamLibraryInstalls>? libraries)
        {
            if (libraries == null || !game.SteamID.HasValue)
                return null;

            int appId = game.SteamID.Value;
            string? foundElsewhere = null;
            long? size = null;
            foreach (SteamLibraryInstalls library in libraries)
            {
                if (!library.IsReachable || !library.InstalledFolders.TryGetValue(appId, out string? folder))
                    continue;
                long? installedSize = (!game.IsInstalled || game.FolderSize <= 0) &&
                    library.InstalledSizes?.TryGetValue(appId, out long bytes) == true ? bytes : null;
                if (PathsEqual(folder, game.FolderLocation))
                    return new InstallState(true, installedSize);
                if (foundElsewhere == null)
                    (foundElsewhere, size) = (folder, installedSize);
            }

            if (foundElsewhere != null)
                return new InstallState(true, size, foundElsewhere);

            foreach (SteamLibraryInstalls library in libraries)
            {
                // An unreadable manifest may be this game's: unknown, not uninstalled.
                if (library.UnreadableAppIds?.Contains(appId) == true ||
                    (library.HasUnreadableManifests &&
                     (library.ListedAppIds.Contains(appId) || IsUnder(game.FolderLocation, library.LibraryPath))))
                {
                    return null;
                }

                if (!library.IsReachable &&
                    (library.ListedAppIds.Contains(appId) || IsUnder(game.FolderLocation, library.LibraryPath)))
                {
                    return null;
                }
            }

            return IsDriveReachable(game.FolderLocation) ? new InstallState(false) : null;
        }

        private async Task<InstallState?> EvaluateEpicAsync(Game game, EpicInstalls? installs, CancellationToken cancellationToken)
        {
            if (installs == null)
                return null;

            if (installs.ByAppName.TryGetValue(game.EpicAppId!.Trim(), out EpicInstall? install))
            {
                if (install.IsInstalled)
                    return await InstalledAtAsync(game, install.InstallLocation, cancellationToken).ConfigureAwait(false);

                return IsDriveReachable(install.InstallLocation) ? new InstallState(false) : null;
            }

            // Epic removes what it wrote on uninstall, but something unreadable may be this game's.
            return installs.HasUnreadableManifests ? null : new InstallState(false);
        }

        /// <summary>
        /// Battle.net's word counts. While an update waits or runs, its list still calls the game installed, and a game it does
        /// not list any more was removed.
        /// </summary>
        private async Task<InstallState?> EvaluateBattleNetAsync(
            Game game, IReadOnlyDictionary<string, (string Folder, bool IsInstalled)>? installs, CancellationToken cancellationToken)
        {
            if (installs == null)
                return null;
            if (!installs.TryGetValue(game.BattleNetUid!, out var install) || !install.IsInstalled)
                return new InstallState(false);
            if (!IsDriveReachable(install.Folder))
                return null;
            return Directory.Exists(install.Folder)
                ? await InstalledAtAsync(game, install.Folder, cancellationToken).ConfigureAwait(false)
                : new InstallState(false);
        }

        /// <summary>Epic and Battle.net name no size, so a game that has just arrived is measured.</summary>
        private async Task<InstallState?> InstalledAtAsync(Game game, string folder, CancellationToken cancellationToken)
        {
            long? size = null;
            if (!game.IsInstalled)
            {
                FolderSizeResult measured = await _resourceLimiter.RunFolderSizeAsync(
                    ct => FolderSizeService.TryCalculateAsync(folder, ct), cancellationToken).ConfigureAwait(false);
                size = measured.Success ? measured.Size : null;
            }
            return new InstallState(true, size, folder);
        }

        private async Task<InstallState?> EvaluateHeuristicAsync(Game game, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(game.FolderLocation))
                return new InstallState(false);

            if (!Directory.Exists(game.FolderLocation))
                return IsDriveReachable(game.FolderLocation) ? new InstallState(false) : null;

            FolderSizeResult result = await _resourceLimiter.RunFolderSizeAsync(
                ct => FolderSizeService.TryCalculateAsync(game.FolderLocation, ct), cancellationToken).ConfigureAwait(false);
            if (!result.Success)
                return null;

            bool isDrasticallyReduced = game.FolderSize > 0 &&
                result.Size <= MaximumUninstallRemainderBytes &&
                result.Size <= game.FolderSize / 10;
            bool isInstalled = result.Size > 0 && !isDrasticallyReduced;
            return new InstallState(isInstalled, isInstalled ? result.Size : null);
        }

        /// <summary>
        /// Riot games live in their folder under Riot Games; manually added games are their
        /// executable, or their folder when there is none.
        /// </summary>
        private static InstallState? EvaluateByPath(Game game)
        {
            bool checksExecutable = !game.IsRiotLaunchTarget && !string.IsNullOrWhiteSpace(game.Executable);
            string? target = checksExecutable ? game.Executable : game.FolderLocation;
            if (string.IsNullOrWhiteSpace(target) || !IsDriveReachable(target))
                return null;

            bool isInstalled;
            try
            {
                isInstalled = checksExecutable
                    ? File.Exists(target)
                    : SteamScanner.IsInstallFolderPopulated(target);
            }
            catch
            {
                return null;
            }

            return new InstallState(isInstalled);
        }

        private static InstallStateUpdate? CreateUpdate(Game game, InstallState state)
        {
            string? movedTo = state.FolderLocation != null && !PathsEqual(state.FolderLocation, game.FolderLocation)
                ? state.FolderLocation
                : null;
            string? executable = movedTo != null ? RebaseExecutable(game, movedTo) : null;
            long? folderSize = state.InstalledSize.HasValue && state.InstalledSize.Value != game.FolderSize
                ? state.InstalledSize
                : null;

            if (game.IsInstalled == state.IsInstalled && movedTo == null && folderSize == null)
                return null;

            return new InstallStateUpdate(game.Id, state.IsInstalled, folderSize, movedTo, executable);
        }

        /// <summary>The stored executable at the same place inside the moved install, when it is there.</summary>
        private static string? RebaseExecutable(Game game, string movedTo)
        {
            if (game.UseExecutableOverride ||
                string.IsNullOrWhiteSpace(game.Executable) ||
                string.IsNullOrWhiteSpace(game.FolderLocation))
            {
                return null;
            }

            try
            {
                string relative = Path.GetRelativePath(game.FolderLocation, game.Executable);
                if (Path.IsPathRooted(relative) || relative.StartsWith("..", StringComparison.Ordinal))
                    return null;

                string moved = Path.Combine(movedTo, relative);
                return File.Exists(moved) ? moved : null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// False only when the drive or share the path is on is not there. A path with no
        /// readable root gives no evidence of a missing drive.
        /// </summary>
        private static bool IsDriveReachable(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return true;

            try
            {
                string? root = Path.GetPathRoot(Path.GetFullPath(path));
                return string.IsNullOrEmpty(root) || Directory.Exists(root);
            }
            catch
            {
                return true;
            }
        }

        private static bool IsUnder(string? path, string folder)
        {
            string? normalizedPath = Normalize(path);
            string? normalizedFolder = Normalize(folder);
            return normalizedPath != null && normalizedFolder != null &&
                normalizedPath.StartsWith(normalizedFolder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        private static bool PathsEqual(string? left, string? right)
        {
            string? normalizedLeft = Normalize(left);
            return normalizedLeft != null && string.Equals(normalizedLeft, Normalize(right), StringComparison.OrdinalIgnoreCase);
        }

        private static string? Normalize(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return null;

            try
            {
                return Path.GetFullPath(path.Trim()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch
            {
                return path.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
        }
    }
}
