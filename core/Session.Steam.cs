using Codec.Models;
using Codec.Services.Importing;
using Codec.Services.Scanning.Scanners;
using Codec.Services.Steam;

namespace Codec.Host;

internal sealed partial class Session
{
    private readonly SemaphoreSlim _steamTurn = new(1, 1);

    /// <summary>
    /// Takes over what Steam's own files say about the games of its account and how far the player is with them. Without <paramref name="adds"/> only for games the
    /// library has already. Files that cannot be read change nothing.
    /// </summary>
    private async Task SyncSteamAsync(bool adds)
    {
        await _steamTurn.WaitAsync();
        try
        {
            if (SteamLocalLibrary.Read() is not { } found)
                return;
            var scanner = new SteamScanner();
            IReadOnlyList<SteamLibraryInstalls>? installs = adds ? await scanner.ReadLibraryInstallsAsync() : null;
            IReadOnlyDictionary<int, DateTime> lastPlayed = await scanner.ReadLastPlayedAsync(found.Account.SteamId64);
            IEnumerable<int> appIds = Read(() => _games.Select(game => game.SteamID).OfType<int>().ToList()).Concat(found.Games.Select(game => game.AppId));
            IReadOnlyDictionary<int, SteamAchievements> achievements = SteamLocalLibrary.ReadAchievements(found.Account, appIds);
            bool isOtherAccount = _settings.SteamId64 is { } before && before != found.Account.SteamId64;
            Change(() =>
            {
                IReadOnlyList<Game> added = SteamLibrary.Take(found, _games, installs);
                if (adds)
                {
                    _games.AddRange(added);
                    foreach (Game game in added)
                        Complete(game.Id, isAwaited: false);
                }
                SteamLibrary.TakeProgress(_games, lastPlayed, achievements, isOtherAccount);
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
