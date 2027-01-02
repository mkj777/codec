using System.Diagnostics;
using System.Text.Json;
using Codec.Models;
using Codec.Services.Storage;
using static Codec.Services.Fetching.GameAssetService;

namespace Codec.Services.Fetching;

/// <summary>
/// The art a game gets before the databases are asked. A Battle.net game has its own on this PC. Sundown's server
/// knows which games no database covers well, so another one needs no new version of the app. The other games of
/// Epic's launcher have Epic's art.
/// </summary>
public sealed class OfficialArtService(MetadataCache cache, GameAssetService assets, BattleNetArtService? battleNet = null, EpicArtService? epic = null)
{
    private static readonly TimeSpan ListLifetime = TimeSpan.FromDays(1);
    private Task<Dictionary<string, JsonElement>>? _games;

    public async Task<string?> FindCoverAsync(Game game, CancellationToken cancellationToken = default) =>
        (await FindAsync(game, "cover", "Capsules", cancellationToken).ConfigureAwait(false))?.Path;

    public async Task<string?> FindHeroAsync(Game game, CancellationToken cancellationToken = default) =>
        (await FindAsync(game, "hero", "Heroes", cancellationToken).ConfigureAwait(false))?.Path;

    public async Task<string?> FindLogoAsync(Game game, CancellationToken cancellationToken = default) =>
        (await FindAsync(game, "logo", "Logos", cancellationToken).ConfigureAwait(false))?.Path;

    /// <summary>Null when the server has no icon for this game.</summary>
    public Task<AssetFetchResult?> FindIconAsync(Game game, CancellationToken cancellationToken = default) =>
        FindAsync(game, "icon", "Icons", cancellationToken);

    /// <summary>Loads the list before the first game asks for it.</summary>
    public Task WarmUpAsync() => ListAsync();

    // Steam has official art of its own, and its games must not wait for Sundown's server.
    private async Task<AssetFetchResult?> FindAsync(Game game, string kind, string folder, CancellationToken cancellationToken)
    {
        if (game.SteamID.HasValue)
            return null;
        if (battleNet != null && await battleNet.FindAsync(game, kind, cancellationToken).ConfigureAwait(false) is { } local)
            return new AssetFetchResult(AssetFetchOutcome.Cached, local);
        if (string.IsNullOrWhiteSpace(game.Name) ||
            !(await ListAsync().ConfigureAwait(false)).TryGetValue(game.Name.Trim(), out JsonElement art) ||
            !art.TryGetProperty(kind, out JsonElement address))
        {
            return epic == null ? null : await epic.FindAsync(game, kind, cancellationToken).ConfigureAwait(false);
        }

        string url = CodecServer.Url(address.GetString()!);
        string title = art.GetProperty("names")[0].GetString()!;
        AssetFetchResult found = await assets.CacheImageWithOutcomeAsync(folder, $"official_{title}_{kind}", url, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (found.Path != null)
            MarkAsCurrent(found.Path);
        return found;
    }

    private async Task<Dictionary<string, JsonElement>> ListAsync()
    {
        Task<Dictionary<string, JsonElement>> games = _games ??= LoadAsync();
        try
        {
            return await games.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Art] The list could not be loaded: {ex.Message}");
            _ = Interlocked.CompareExchange(ref _games, null, games);
            return [];
        }
    }

    private async Task<Dictionary<string, JsonElement>> LoadAsync()
    {
        string list = await cache.GetOrFetchAsync("art", CodecServer.Url("/api/art"), ListLifetime).ConfigureAwait(false);
        using JsonDocument document = JsonDocument.Parse(list);
        var games = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (JsonElement game in document.RootElement.Clone().GetProperty("games").EnumerateArray())
        {
            foreach (JsonElement name in game.GetProperty("names").EnumerateArray())
                games[name.GetString()!] = game;
        }
        return games;
    }

    // Another picture has another address, so a file that is already here never gets old.
    private static void MarkAsCurrent(string path)
    {
        try
        {
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
