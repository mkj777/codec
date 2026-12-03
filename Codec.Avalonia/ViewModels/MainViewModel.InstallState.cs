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

        /// <summary>
        /// Brings every game's installed state in line with the disk, for every source and
        /// without a Steam sign-in. Saves only when something changed.
        /// </summary>
        private async Task RefreshInstallStatesAsync()
        {
            if (!await _installStateCheckGate.WaitAsync(0).ConfigureAwait(false))
                return;

            try
            {
                // The disk reads run off the UI thread, so they read copies of the bound games.
                List<Game> snapshots = await RunOnUiThreadAsync(CreateDetachedLibrarySnapshot).ConfigureAwait(false);
                IReadOnlyList<InstallStateUpdate> updates = await _services.InstallState.CheckAsync(snapshots).ConfigureAwait(false);
                if (updates.Count == 0)
                    return;

                List<Game> library = await RunOnUiThreadAsync(() =>
                {
                    foreach (InstallStateUpdate update in updates)
                    {
                        Game? game = Games.FirstOrDefault(item => item.Id == update.GameId);
                        if (game != null)
                            update.ApplyTo(game);
                    }

                    // One pass for the whole batch; the per-game pass this would have queued is spent.
                    ApplyLibraryChange();
                    return Games.ToList();
                }).ConfigureAwait(false);

                await _services.LibraryStorage.SaveAsync(library).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                _installStateCheckGate.Release();
            }
        }
    }
}
