using Codec.Models;

namespace Codec.Services
{
    public sealed class MetadataLadder
    {
        private readonly Func<Game, Task> _steam;
        private readonly Func<Game, Task> _hltb;
        private readonly Func<int, Task<int?>> _findIgdbIdBySteamId;
        private readonly Func<Game, Task> _igdb;
        private readonly Func<Game, Task> _rawg;

        public MetadataLadder(
            Func<Game, Task> steam,
            Func<Game, Task> hltb,
            Func<int, Task<int?>> findIgdbIdBySteamId,
            Func<Game, Task> igdb,
            Func<Game, Task> rawg)
        {
            _steam = steam;
            _hltb = hltb;
            _findIgdbIdBySteamId = findIgdbIdBySteamId;
            _igdb = igdb;
            _rawg = rawg;
        }

        /// <summary>False when Steam could not be asked.</summary>
        public async Task<bool> PopulateAsync(Game game, CancellationToken cancellationToken)
        {
            int? steamMetadataId = game.EffectiveSteamMetadataAppId;
            if (steamMetadataId.HasValue)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Task steam = _steam(game);
                await steam.ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                var hltbTask = _hltb(game);
                var igdbIdTask = game.IgdbId.HasValue
                    ? Task.FromResult<int?>(game.IgdbId.Value)
                    : _findIgdbIdBySteamId(steamMetadataId.Value);
                await Task.WhenAll(hltbTask, igdbIdTask).ConfigureAwait(false);

                game.IgdbId = igdbIdTask.Result;
                cancellationToken.ThrowIfCancellationRequested();

                if (game.IgdbId.HasValue)
                    await _igdb(game).ConfigureAwait(false);

                // The real lookup also says whether Steam answered.
                return steam is not Task<bool> { Result: false };
            }

            cancellationToken.ThrowIfCancellationRequested();
            await _hltb(game).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            if (game.IgdbId.HasValue)
                await _igdb(game).ConfigureAwait(false);
            else if (game.RawgID.HasValue)
                await _rawg(game).ConfigureAwait(false);

            return true;
        }
    }
}
