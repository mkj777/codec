using Codec.Helpers;
using Codec.Models;
using Codec.Services.Scanning.Scanners;
using System.Collections.Generic;
using System.Linq;

namespace Codec.Services.Importing
{
    /// <summary>Brings the library in line with the games Epic knows.</summary>
    public static class EpicLibrary
    {
        /// <summary>
        /// The entry that stands for an Epic game, up to date with its ids and its folder. That is the one with its id, else
        /// what the folder search had found in its folder, else a new one, which the caller adds. Null for a game that the
        /// library has from elsewhere, or that is new while none are wanted.
        /// </summary>
        /// <param name="twins">Other entries of the same game. What the player had set on them is taken over, so they can go.</param>
        public static Game? Take(EpicGame epic, IReadOnlyCollection<Game> games, bool adds, out IReadOnlyList<Game> twins)
        {
            Game? game = games.FirstOrDefault(item => item.IsEpicLaunchTarget && EpicGameDuplicateHelper.IsSameId(item, epic.AppName));
            List<Game> plain = epic.IsInstalled
                ? games.Where(item => item.IsHeuristicScan && EpicGameDuplicateHelper.LiesIn(item, epic.Folder)).OrderBy(item => item.IsHidden).ToList()
                : [];
            if (game == null && plain.Count > 0)
            {
                game = plain[0];
                plain.RemoveAt(0);
                (game.ImportedFrom, game.EpicAppId, game.Name) = (PlatformSourceNames.EpicGames, epic.AppName, epic.Name);
            }
            twins = plain;
            if (game == null)
            {
                if (!adds || EpicGameDuplicateHelper.IsDuplicateGame(epic.AppName, epic.Folder, games))
                    return null;
                game = new Game
                {
                    Name = epic.Name,
                    ImportedFrom = PlatformSourceNames.EpicGames,
                    EpicAppId = epic.AppName,
                    IsInstalled = epic.IsInstalled,
                    LacksDetails = true,
                };
            }

            foreach (Game twin in plain)
                game.TakePlayerChoicesFrom(twin);
            (game.EpicNamespace, game.EpicItemId) = (epic.Namespace, epic.ItemId);
            if (epic.Folder != null)
            {
                game.FolderLocation = epic.Folder;
                if (!game.UseExecutableOverride && epic.Executable != null)
                    game.Executable = epic.Executable;
            }
            return game;
        }
    }
}
