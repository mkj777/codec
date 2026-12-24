using System.Text.Json.Nodes;
using SteamKit2;

namespace Codec.Steam;

/// <summary>Where a game's cover, hero, logo and icon live. Only the product info names them for newer games.</summary>
internal static class StoreAssets
{
    private const int BatchSize = 100;
    private const string Store = "https://shared.akamai.steamstatic.com/store_item_assets/steam/apps";
    private const string Community = "https://shared.fastly.steamstatic.com/community_assets/images/apps";

    public static async Task<JsonObject> LookUp(SteamConnection steam, uint[] apps)
    {
        await steam.Open();
        var found = new JsonObject();
        foreach (var batch in apps.Distinct().Chunk(BatchSize))
        {
            var requests = batch.Select(app => new SteamApps.PICSRequest(app));
            var reply = await steam.Apps.PICSGetProductInfo(requests, []).ToTask();
            foreach (var part in reply.Results ?? [])
                foreach (var (id, app) in part.Apps)
                    found[id.ToString()] = Describe(id, app.KeyValues["common"]);
        }
        return found;
    }

    private static JsonObject Describe(uint id, KeyValue common) => new()
    {
        ["name"] = common["name"].AsString(),
        ["type"] = common["type"].AsString()?.ToLowerInvariant(),
        ["cover"] = Art(id, common, "library_capsule"),
        ["hero"] = Art(id, common, "library_hero"),
        ["logo"] = Art(id, common, "library_logo"),
        ["icon"] = Icon(id, common),
    };

    private static string? Art(uint id, KeyValue common, string kind)
    {
        var art = common["library_assets_full"][kind];
        foreach (var size in (string[])["image2x", "image"])
            if (art[size]["english"].AsString() is { Length: > 0 } path)
                return $"{Store}/{id}/{path}";
        return null;
    }

    private static string? Icon(uint id, KeyValue common)
    {
        if (common["clienticon"].AsString() is { Length: > 0 } icon) return $"{Community}/{id}/{icon}.ico";
        return common["icon"].AsString() is { Length: > 0 } small ? $"{Community}/{id}/{small}.jpg" : null;
    }
}
