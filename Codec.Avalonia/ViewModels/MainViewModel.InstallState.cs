using Codec.Models;
using Codec.Services.Scanning;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Codec.ViewModels
{
    public partial class MainViewModel
    {
        private readonly SemaphoreSlim _installStateCheckGate = new(1, 1);
        private int _installStateRecheckRequested;

        /// <summary>
        /// Brings every game's installed state in line with the disk, for every source and
        /// without a Steam sign-in. Saves only when something changed. A request that arrives
        /// while a check runs is not dropped: the check runs once more when this one ends,
        /// because the running one may have read the disk before what the caller just changed.
        /// </summary>
        private async Task RefreshInstallStatesAsync()
        {
            if (!await _installStateCheckGate.WaitAsync(0).ConfigureAwait(false))
            {
                Volatile.Write(ref _installStateRecheckRequested, 1);
                return;
            }

            try
            {
                await CheckInstallStatesOnceAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                _installStateCheckGate.Release();
            }

            // After the release, so a request that lost the gate a moment ago is still seen.
            if (Interlocked.Exchange(ref _installStateRecheckRequested, 0) == 1)
                await RefreshInstallStatesAsync().ConfigureAwait(false);
        }

        private async Task CheckInstallStatesOnceAsync()
        {
            // The disk reads run off the UI thread, so they read copies of the bound games.
            List<Game> snapshots = await RunOnUiThreadAsync(CreateDetachedLibrarySnapshot).ConfigureAwait(false);
            var seen = snapshots.ToDictionary(game => game.Id, game => (game.IsInstalled, game.FolderLocation));
            IReadOnlyList<InstallStateUpdate> updates = await _services.InstallState.CheckAsync(snapshots).ConfigureAwait(false);
            if (updates.Count == 0)
                return;

            List<Game> library = await RunOnUiThreadAsync(() =>
            {
                foreach (InstallStateUpdate update in updates)
                {
                    Game? game = Games.FirstOrDefault(item => item.Id == update.GameId);
                    if (game == null || !seen.TryGetValue(game.Id, out var before))
                        continue;

                    // A scan or sync changed this game while the disk was read; the answer
                    // is about what it was, so it is not written over what it is now.
                    if (game.IsInstalled != before.IsInstalled ||
                        !string.Equals(game.FolderLocation, before.FolderLocation, StringComparison.Ordinal))
                    {
                        Volatile.Write(ref _installStateRecheckRequested, 1);
                        continue;
                    }

                    update.ApplyTo(game);
                }

                // One pass for the whole batch; the per-game pass this would have queued is spent.
                ApplyLibraryChange();
                return CreateDetachedLibrarySnapshot();
            }).ConfigureAwait(false);

            await _services.LibraryStorage.SaveAsync(library).ConfigureAwait(false);
        }

        private List<Game> CreateDetachedLibrarySnapshot()
            => Games.Select(game => game.CreateHydrationSnapshot()).ToList();
    }
}
