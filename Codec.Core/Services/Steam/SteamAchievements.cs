using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;

namespace Codec.Services.Steam;

/// <summary>How far the player is with the achievements of a game.</summary>
public sealed record SteamAchievements(int Unlocked, int Total)
{
    /// <summary>
    /// What Steam keeps about a game in <c>appcache\stats</c>: which achievements there are, and which of them the account has.
    /// Null for a game without achievements, and for one whose page Steam has never loaded on this PC.
    /// </summary>
    internal static SteamAchievements? Read(string root, uint account, int appId)
    {
        string folder = Path.Combine(root, "appcache", "stats");
        string schema = Path.Combine(folder, $"UserGameStatsSchema_{appId}.bin");
        string state = Path.Combine(folder, $"UserGameStats_{account}_{appId}.bin");
        if (!File.Exists(schema) || !File.Exists(state))
            return null;
        try
        {
            IReadOnlyList<SteamNode> reached = Values(state);
            int unlocked = 0, total = 0;
            foreach (SteamNode stat in Values(schema).FirstOrDefault(value => value.Name.Equals("stats", StringComparison.OrdinalIgnoreCase))?.Children ?? [])
            {
                if (stat["bits"]?.Children is not { } achievements)
                    continue;
                uint known = achievements.Aggregate(0u, (all, one) => int.TryParse(one.Name, out int bit) && bit is >= 0 and < 32 ? all | 1u << bit : all);
                var has = (uint)(reached.FirstOrDefault(value => value.Name == stat.Name)?["data"]?.ToNumber() ?? 0);
                total += BitOperations.PopCount(known);
                unlocked += BitOperations.PopCount(known & has);
            }
            return total > 0 ? new SteamAchievements(unlocked, total) : null;
        }
        catch (Exception ex) when (SteamCatalog.IsUnreadable(ex))
        {
            Debug.WriteLine($"[SteamAchievements] Achievements of {appId} unreadable: {ex.Message}");
            return null;
        }
    }

    private static IReadOnlyList<SteamNode> Values(string path) =>
        new SteamBinaryReader(SteamCatalog.ReadShared(path)).Block().FirstOrDefault()?.Children ?? [];
}
