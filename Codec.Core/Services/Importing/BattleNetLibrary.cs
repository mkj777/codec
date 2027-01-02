using Codec.Helpers;
using Codec.Models;
using Codec.Services.Scanning.Scanners;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Codec.Services.Importing
{
    /// <summary>Brings the library in line with the games Battle.net knows.</summary>
    public static class BattleNetLibrary
    {
        /// <summary>
        /// The entry that stands for a Battle.net game, up to date with its folder and its start name. That is the one with its
        /// uid, else what the folder search had found in its folder, else a new one, which the caller adds. Null for a game that
        /// is in the library from elsewhere in the same folder, or that is new while none are wanted.
        /// </summary>
        /// <param name="all">Every game of Battle.net, to tell which edition in a shared folder an entry belongs to.</param>
        /// <param name="twins">Other entries of the same game. What the player had set on them is taken over, so they can go.</param>
        public static Game? Take(
            BattleNetGame found, IReadOnlyList<BattleNetGame> all, IReadOnlyCollection<Game> games, bool adds, out IReadOnlyList<Game> twins)
        {
            Game? game = games.FirstOrDefault(item => item.IsBattleNetLaunchTarget && string.Equals(item.BattleNetUid, found.Uid, StringComparison.OrdinalIgnoreCase));
            List<Game> plain = found.IsInstalled
                ? games.Where(item => item.IsHeuristicScan && EditionOf(item, all)?.Uid == found.Uid).OrderBy(item => item.IsHidden).ToList()
                : [];
            if (game == null && plain.Count > 0)
            {
                game = plain[0];
                plain.RemoveAt(0);
                (game.ImportedFrom, game.BattleNetUid, game.Name, game.MetadataLookupName) = (PlatformSourceNames.BattleNet, found.Uid, found.Name, found.LookupName);
            }
            twins = plain;
            if (game == null)
            {
                if (!adds || games.Any(item => !item.IsBattleNetLaunchTarget && EpicGameDuplicateHelper.LiesIn(item, found.Folder)))
                    return null;
                game = new Game
                {
                    Name = found.Name,
                    ImportedFrom = PlatformSourceNames.BattleNet,
                    BattleNetUid = found.Uid,
                    MetadataLookupName = found.LookupName,
                    IsInstalled = found.IsInstalled,
                    LacksDetails = true,
                };
            }

            foreach (Game twin in plain)
                game.TakePlayerChoicesFrom(twin);
            (game.BattleNetStartName, game.BattleNetSharesStart) = (found.StartName, found.SharesStart);
            if (found.IsInstalled)
                game.FolderLocation = found.Folder;
            return game;
        }

        /// <summary>The installed game whose folder an entry lies in. One beside the editions, in the folder they share, counts for the first of them.</summary>
        private static BattleNetGame? EditionOf(Game item, IReadOnlyList<BattleNetGame> all) =>
            all.Where(game => game.IsInstalled && EpicGameDuplicateHelper.LiesIn(item, game.Folder)).MaxBy(game => game.Folder.Length) ??
            all.FirstOrDefault(game => game.IsInstalled && EpicGameDuplicateHelper.LiesIn(item, game.Root));
    }
}
