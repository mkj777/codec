using Codec.Helpers;
using Codec.Models;
using Codec.Services.Scanning.Scanners;
using Codec.Services.Steam;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Codec.Services.Importing
{
    /// <summary>Brings the library in line with the games the Steam account has.</summary>
    public static class SteamLibrary
    {
        /// <summary>
        /// Notes on every entry whether the account owns the game or has it from its family, and returns entries for the games
        /// the library does not have, which the caller adds. An entry is never removed: with its account, the game comes back
        /// as the player left it.
        /// </summary>
        /// <param name="installs">What is installed, so that a game that was there before does not count as just installed.</param>
        public static IReadOnlyList<Game> Take(SteamAccountGames account, IReadOnlyCollection<Game> games, IReadOnlyList<SteamLibraryInstalls>? installs)
        {
            Dictionary<int, SteamGame> known = account.Games.ToDictionary(game => game.AppId);
            var there = new HashSet<int>();
            foreach (Game game in games)
            {
                if (game.SteamID is not int appId)
                    continue;
                SteamGame? found = known.GetValueOrDefault(appId);
                bool standsIn = StandsInForSteam(game, games);
                if (standsIn)
                    there.Add(appId);
                bool isOpen = !account.IsSureAbout(appId);
                bool isOwned = game.IsSteamOwned;
                game.IsSteamOwned = found is { IsFamily: false } ? isOwned || standsIn : isOwned && isOpen;
                game.IsSteamFamily = game.IsSteamLaunchTarget && !game.IsSteamOwned && (found != null || (isOpen && game.IsSteamFamily));
                if (found != null && standsIn)
                    game.SteamAppType = "game";
            }
            return account.Games.Where(game => !there.Contains(game.AppId)).Select(game => Create(game, installs)).ToList();
        }

        /// <summary>
        /// Whether an entry already stands for its game on Steam. One from Epic only does while it is installed and Steam has no
        /// entry of its own.
        /// </summary>
        private static bool StandsInForSteam(Game game, IReadOnlyCollection<Game> games) =>
            !game.IsEpicLaunchTarget || (game.IsInstalled && !games.Any(other => other.IsSteamLaunchTarget && other.SteamID == game.SteamID));

        private static Game Create(SteamGame game, IReadOnlyList<SteamLibraryInstalls>? installs)
        {
            string? folder = installs?.Select(library => library.InstalledFolders.GetValueOrDefault(game.AppId)).FirstOrDefault(path => path != null);
            string store = $"https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/{game.AppId}";
            return new Game
            {
                Name = game.Name,
                SteamID = game.AppId,
                ImportedFrom = PlatformSourceNames.Steam,
                FolderLocation = folder ?? string.Empty,
                MetadataLookupName = GameNameCleaner.TryGetFriendPassBaseName(game.Name, out string baseName) ? baseName : null,
                IsSteamOwned = !game.IsFamily,
                IsSteamFamily = game.IsFamily,
                IsInstalled = folder != null,
                SteamAppType = "game",
                LibraryCapsuleUrl = $"{store}/library_600x900.jpg",
                LibraryHeroUrl = $"{store}/library_hero.jpg",
                SteamPageUrl = $"https://store.steampowered.com/app/{game.AppId}/",
            };
        }

        /// <summary>Takes over when the account last played its games and which achievements it has.</summary>
        /// <param name="isOtherAccount">What is known so far comes from another account, so its achievements do not count.</param>
        public static void TakeProgress(
            IEnumerable<Game> games,
            IReadOnlyDictionary<int, DateTime> lastPlayed,
            IReadOnlyDictionary<int, SteamAchievements> achievements,
            bool isOtherAccount)
        {
            foreach (Game game in games.Where(game => game.SteamID.HasValue && !game.IsEpicLaunchTarget))
            {
                (DateTime?, int?, int?) before = (game.LastPlayedUtc, game.SteamAchievementsUnlocked, game.SteamAchievementsTotal);
                if (lastPlayed.TryGetValue(game.SteamID!.Value, out DateTime played) && (game.LastPlayedUtc is not { } last || played > last))
                    game.LastPlayedUtc = played;
                if (achievements.TryGetValue(game.SteamID.Value, out SteamAchievements? reached))
                    (game.SteamAchievementsUnlocked, game.SteamAchievementsTotal) = (reached.Unlocked, reached.Total);
                else if (isOtherAccount)
                    (game.SteamAchievementsUnlocked, game.SteamAchievementsTotal) = (null, null);
                if (before != (game.LastPlayedUtc, game.SteamAchievementsUnlocked, game.SteamAchievementsTotal))
                    game.SteamAchievementsLastCheckedUtc = DateTime.UtcNow;
            }
        }
    }
}
