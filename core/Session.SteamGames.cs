using Codec.Models;
using Codec.Services.Importing;
using Codec.Services.Scanning.Scanners;
using Codec.Services.Steam;

namespace Codec.Host;

internal sealed partial class Session
{
    /// <summary>
    /// Takes over what Steam's own files say about the games of its account. Without <paramref name="adds"/> only for games the
    /// library has already. Files that cannot be read change nothing.
    /// </summary>
    private async Task SyncSteamAsync(bool adds)
    {
        await _steamTurn.WaitAsync();
        try
        {
            if (SteamLocalLibrary.Read() is not { } found)
                return;
            IReadOnlyList<SteamLibraryInstalls>? installs = adds ? await new SteamScanner().ReadLibraryInstallsAsync() : null;
            Change(() =>
            {
                IReadOnlyList<Game> added = SteamLibrary.Take(found, _games, installs);
                if (adds)
                {
                    _games.AddRange(added);
                    foreach (Game game in added)
                        Complete(game.Id, isAwaited: false);
                }
                return _games;
            });
            if (!string.IsNullOrEmpty(found.Account.Name))
                _settings.SteamAccountName = found.Account.Name;
            _settings.SteamId64 = found.Account.SteamId64;
            _settings.KnowsSteamLibrary |= found.KnowsEveryPackage;
            ReportSettings();
        }
        finally
        {
            _steamTurn.Release();
        }
    }
}
