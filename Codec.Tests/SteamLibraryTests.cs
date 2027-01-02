using Codec.Models;
using Codec.Services.Importing;
using Codec.Services.Scanning.Scanners;
using Codec.Services.Steam;
using Xunit;

namespace Codec.Tests;

[Trait("Story", "US-061")]
public sealed class SteamLibraryTests
{
    private static SteamAccountGames Account(params SteamGame[] games) => new(new SteamAccount(1001, "Player"), games, true, new HashSet<int>());
    private static SteamGame Own(int id) => new(id, $"Game {id}", IsFamily: false);
    private static SteamGame Family(int id) => new(id, $"Game {id}", IsFamily: true);
    private static Game Entry(int? id, bool isOwned = false, bool isFamily = false, bool isInstalled = false, string source = "Steam") =>
        new() { Name = "Mine", SteamID = id, ImportedFrom = source, IsSteamOwned = isOwned, IsSteamFamily = isFamily, IsInstalled = isInstalled };

    private static (bool, bool) Rights(Game game) => (game.IsSteamOwned, game.IsSteamFamily);

    [Fact]
    public void GamesTheLibraryDoesNotHave_ComeAsOwnedOrOfTheFamily()
    {
        SteamLibraryInstalls[] installs = [new(@"D:\", true, [], new Dictionary<int, string> { [2] = @"D:\steamapps\common\Two" })];

        IReadOnlyList<Game> added = SteamLibrary.Take(Account(Own(1), Family(2)), [], installs);

        Assert.Equal([(true, false), (false, true)], added.Select(Rights));
        Assert.All(added, game => Assert.True(game.IsSteamLaunchTarget));
        Assert.Equal((false, ""), (added[0].IsInstalled, added[0].FolderLocation));
        Assert.Equal((true, @"D:\steamapps\common\Two"), (added[1].IsInstalled, added[1].FolderLocation));
        Assert.True(added[0].CanInstall);
    }

    [Fact]
    public void WhatTheLibraryHas_IsFoundAgainAndStaysAsThePlayerLeftIt()
    {
        Game known = Entry(1, isOwned: true);
        (known.IsFavorite, known.SteamAchievementsUnlocked, known.SteamAchievementsTotal) = (true, 3, 9);
        Game elsewhere = Entry(2, isInstalled: true, source: "Heuristic Scan");
        Game epic = Entry(3, isInstalled: true, source: "Epic Games");
        epic.EpicAppId = "Otter";

        IReadOnlyList<Game> added = SteamLibrary.Take(Account(Own(1), Own(2), Own(3)), [known, elsewhere, epic], null);

        Assert.Empty(added);
        Assert.Equal((true, 3, 9, "Mine"), (known.IsFavorite, known.SteamAchievementsUnlocked, known.SteamAchievementsTotal, known.Name));
        Assert.True(elsewhere.IsAlsoOwnedOnSteam);

        elsewhere.IsSteamOwned = false;
        Assert.Empty(SteamLibrary.Take(Account(Family(2)), [elsewhere], null));
        Assert.Equal((false, false), Rights(elsewhere));
    }

    [Fact]
    public void AGameOnlyOwnedOnEpic_DoesNotStandInForSteam()
    {
        Game epic = Entry(3, source: "Epic Games");
        epic.EpicAppId = "Otter";

        Assert.Equal(3, Assert.Single(SteamLibrary.Take(Account(Own(3)), [epic], null)).SteamID);
        Assert.Equal((false, false), Rights(epic));
    }

    [Fact]
    public void AFamilyGameThatIsBought_BecomesOwned_AndOneThatIsGivenBackBelongsToTheFamilyAgain()
    {
        Game game = Entry(1, isFamily: true);

        SteamLibrary.Take(Account(Own(1)), [game], null);
        Assert.Equal((true, false), Rights(game));
        SteamLibrary.Take(Account(Family(1)), [game], null);
        Assert.Equal((false, true), Rights(game));
    }

    [Fact]
    [Trait("Story", "US-063")]
    public void WithAnotherAccount_ItsGamesAreOwned_AndTheOthersComeBackWithTheirs()
    {
        Game first = Entry(1, isOwned: true), second = Entry(2), lent = Entry(3, isFamily: true);
        first.IsFavorite = true;
        Game[] library = [first, second, lent];

        SteamLibrary.Take(Account(Own(2)), library, null);
        Assert.Equal([(false, false), (true, false), (false, false)], library.Select(Rights));
        SteamLibrary.Take(Account(Own(1), Family(3)), library, null);
        Assert.Equal([(true, false), (false, false), (false, true)], library.Select(Rights));
        Assert.True(first.IsFavorite);
    }

    [Fact]
    public void WhileSteamDoesNotKnowEverything_NothingIsTakenAway()
    {
        Game owned = Entry(1, isOwned: true), lent = Entry(2, isFamily: true);
        SteamAccountGames partial = Account(Own(5)) with { KnowsEveryPackage = false };

        SteamLibrary.Take(partial, [owned, lent], null);
        Assert.Equal([(true, false), (false, true)], new[] { owned, lent }.Select(Rights));

        SteamLibrary.Take(partial with { KnowsEveryPackage = true, UnknownApps = new HashSet<int> { 1 } }, [owned, lent], null);
        Assert.Equal([(true, false), (false, false)], new[] { owned, lent }.Select(Rights));
    }

    [Fact]
    public void AnOwnedGame_DoesNotTurnIntoOneOfTheFamily_WhileItsPackageIsUnknown()
    {
        Game owned = Entry(1, isOwned: true);

        SteamLibrary.Take(Account(Family(1)) with { KnowsEveryPackage = false }, [owned], null);

        Assert.Equal((true, false), Rights(owned));
    }

    [Fact]
    [Trait("Story", "US-062")]
    public void Progress_IsTakenOver_AndThatOfAnotherAccountGoes()
    {
        var early = new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc);
        Game known = Entry(1, isOwned: true), unread = Entry(2, isOwned: true);
        known.LastPlayedUtc = early;
        (unread.SteamAchievementsUnlocked, unread.SteamAchievementsTotal) = (4, 10);
        var reached = new Dictionary<int, SteamAchievements> { [1] = new(3, 9) };
        var played = new Dictionary<int, DateTime> { [1] = early.AddDays(-1), [2] = early };

        SteamLibrary.TakeProgress([known, unread], played, reached, isOtherAccount: false);

        Assert.Equal((early, 3, 9), (known.LastPlayedUtc, known.SteamAchievementsUnlocked, known.SteamAchievementsTotal));
        Assert.Equal((early, 4, 10), (unread.LastPlayedUtc, unread.SteamAchievementsUnlocked, unread.SteamAchievementsTotal));

        SteamLibrary.TakeProgress([known, unread], played, reached, isOtherAccount: true);

        Assert.Equal((3, 9), (known.SteamAchievementsUnlocked, known.SteamAchievementsTotal));
        Assert.Null(unread.SteamAchievementsTotal);
    }
}
