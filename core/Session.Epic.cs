using Codec.Models;
using Codec.Services.Importing;
using Codec.Services.Scanning.Scanners;

namespace Codec.Host;

internal sealed partial class Session
{
    private readonly SemaphoreSlim _epicTurn = new(1, 1);

    /// <summary>Takes over what Epic's launchers say about their games. Without <paramref name="adds"/> only games the library has already.</summary>
    private async Task SyncEpicAsync(bool adds)
    {
        await _epicTurn.WaitAsync();
        try
        {
            IReadOnlyList<EpicGame> found = await EpicGamesScanner.ReadGamesAsync();
            Change(() => found.Select(epic => TakeEpic(epic, adds)).OfType<Game>().ToList());
        }
        finally
        {
            _epicTurn.Release();
        }
    }

    private Game? TakeEpic(EpicGame epic, bool adds)
    {
        if (EpicLibrary.Take(epic, _games, adds, out IReadOnlyList<Game> twins) is not { } game)
            return null;
        foreach (Game twin in twins)
            Remove(twin);
        if (!_games.Contains(game))
        {
            _games.Add(game);
            Complete(game.Id, isAwaited: false);
        }
        return game;
    }
}
