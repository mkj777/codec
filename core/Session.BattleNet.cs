using Codec.Models;
using Codec.Services.Importing;
using Codec.Services.Scanning.Scanners;

namespace Codec.Host;

internal sealed partial class Session
{
    private readonly SemaphoreSlim _battleNetTurn = new(1, 1);

    /// <summary>Takes over what Battle.net says about its games. Without <paramref name="adds"/> only games the library has already.</summary>
    private async Task SyncBattleNetAsync(bool adds)
    {
        await _battleNetTurn.WaitAsync();
        try
        {
            Dictionary<string, (string, string)?> known = Read(() => _games
                .Where(game => game.IsBattleNetLaunchTarget && game.BattleNetStartName != null)
                .GroupBy(game => game.BattleNetUid!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(same => same.Key, same => ((string, string)?)(same.First().Name, same.First().BattleNetStartName!), StringComparer.OrdinalIgnoreCase));
            IReadOnlyList<BattleNetGame> found = await BattleNetScanner.ReadGamesAsync(uid => known.GetValueOrDefault(uid));
            Change(() => found.Select(game => TakeBattleNet(game, found, adds)).OfType<Game>().ToList());
        }
        finally
        {
            _battleNetTurn.Release();
        }
    }

    private Game? TakeBattleNet(BattleNetGame found, IReadOnlyList<BattleNetGame> all, bool adds)
    {
        if (BattleNetLibrary.Take(found, all, _games, adds, out IReadOnlyList<Game> twins) is not { } game)
            return null;
        foreach (Game twin in twins)
            Remove(twin);
        if (!_games.Contains(game))
        {
            _games.Add(game);
            _arriving.Add(game.Id);
        }
        return game;
    }
}
