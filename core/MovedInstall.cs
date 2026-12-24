using System;
using Codec.Models;

/// <summary>A standalone game that was uninstalled in one place and turns up in another.</summary>
internal static class MovedInstall
{
    public static bool Matches(Game gone, Game found)
    {
        bool fromLauncher = gone.SteamID.HasValue || found.SteamID.HasValue ||
                            !string.IsNullOrWhiteSpace(gone.EpicAppId) || !string.IsNullOrWhiteSpace(found.EpicAppId);
        if (gone.IsInstalled || fromLauncher || string.IsNullOrWhiteSpace(found.Executable) ||
            string.Equals(gone.Executable, found.Executable, StringComparison.OrdinalIgnoreCase))
            return false;

        return (gone.IgdbId is { } igdb && igdb == found.IgdbId) || (gone.RawgID is { } rawg && rawg == found.RawgID);
    }

    public static void Apply(Game gone, Game found)
    {
        gone.Executable = found.Executable;
        gone.FolderLocation = found.FolderLocation;
        gone.LaunchScript = found.LaunchScript;
        gone.IsInstalled = true;
    }
}
