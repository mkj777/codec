using Codec.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Codec.Helpers
{
    /// <summary>
    /// Epic tells its games apart by their id. One that is installed through Epic is a game of its own, even when the same
    /// game is in the library from Steam.
    /// </summary>
    public static class EpicGameDuplicateHelper
    {
        /// <summary>An owned game that is not installed. It stands for no copy on this PC, so it keeps no other game out.</summary>
        public static bool IsOnlyOwned(Game game) => game.IsEpicLaunchTarget && !game.IsInstalled;

        public static bool IsSameId(Game game, string? epicAppId) =>
            !string.IsNullOrWhiteSpace(epicAppId) && string.Equals(game.EpicAppId, epicAppId, StringComparison.OrdinalIgnoreCase);

        /// <summary>Whether the library has this Epic game already, by its id or as a game from elsewhere in the same folder.</summary>
        public static bool IsDuplicateGame(string epicAppId, string? folderLocation, IEnumerable<Game> games) =>
            games.Any(game => IsSameId(game, epicAppId) || (!game.IsEpicLaunchTarget && LiesIn(game, folderLocation)));

        public static bool LiesIn(Game game, string? folder)
        {
            if (Normalize(folder) is not { } root)
                return false;
            return new[] { game.Executable, game.FolderLocation }.Any(path =>
                Normalize(path) is { } normalized && (normalized + Path.DirectorySeparatorChar).StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        }

        private static string? Normalize(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return null;
            try
            {
                return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return null;
            }
        }
    }
}
