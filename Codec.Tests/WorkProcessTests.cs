using System.IO.Pipelines;
using Codec.Host;
using Codec.Models;
using Codec.Services;
using Codec.Services.Steam;
using Codec.Services.Storage;
using Xunit;

namespace Codec.Tests;

/// <summary>What the work process and the app say to each other.</summary>
[Collection(nameof(Prd.AppDataCollection))]
public sealed class WorkProcessTests
{
    [Fact(Timeout = 20_000)]
    public async Task ACommandThatMeetsTheEndOfTheWork_GoesBackToTheApp()
    {
        Pipe commands = new(), answers = new();
        Session session = await Session.OpenAsync(new Wire(answers.Writer.AsStream()));
        Task work = session.RunAsync(commands.Reader.AsStream());
        using var heard = new StreamReader(answers.Reader.AsStream());
        await using var told = new StreamWriter(commands.Writer.AsStream()) { AutoFlush = true };

        Assert.Equal("""{"on":"rest"}""", await heard.ReadLineAsync(TestContext.Current.CancellationToken));
        await told.WriteLineAsync($$$"""{"do":"patch","id":"{{{Guid.NewGuid()}}}","set":{"LaunchScript":"\"saved\""}}""");
        await told.WriteLineAsync("""{"do":"scan","again":true}""");
        Assert.Equal(
            """{"on":"again","command":{"do":"scan","again":true}}""",
            await heard.ReadLineAsync(TestContext.Current.CancellationToken));
        Assert.False(work.IsCompleted);

        await told.WriteLineAsync("""{"do":"saved"}""");
        await work.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    [Fact(Timeout = 20_000)]
    public async Task WhenTheAppGoes_TheWorkEndsAtOnce()
    {
        Pipe commands = new(), answers = new();
        Session session = await Session.OpenAsync(new Wire(answers.Writer.AsStream()));
        Task work = session.RunAsync(commands.Reader.AsStream());

        await commands.Writer.CompleteAsync();

        await work.WaitAsync(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
    }

    [Fact(Timeout = 20_000)]
    [Trait("Story", "US-061")]
    [Trait("Story", "US-062")]
    public async Task TheLibraryFollowsTheAccount_AndStaysWhileItsFilesCannotBeRead()
    {
        using MadeUpSteam steam = new MadeUpSteam().License(10).Lent(20).Game(10, "Mine").Game(20, "Lent");
        steam.SignIn(MadeUpSteam.Account);
        steam.Achievements(10, (8, 0b101));
        steam.Write();
        static Game Entry(int id, bool isOwned) => new() { Name = "Game", SteamID = id, ImportedFrom = "Steam", IsSteamOwned = isOwned, IsInstalled = false, IsFullyImported = true };
        List<Game> games = [Entry(10, isOwned: false), Entry(20, isOwned: true), Entry(30, isOwned: true)];
        (games[2].SteamAchievementsUnlocked, games[2].SteamAchievementsTotal) = (1, 5);
        var settings = new AppSettings { SteamId64 = new SteamAccount(1002, "").SteamId64 };

        await SyncAsync(games, settings);

        Assert.Equal([(true, false), (false, true), (false, false)], games.Select(game => (game.IsSteamOwned, game.IsSteamFamily)));
        Assert.Equal(("Player Ü", true), (settings.SteamAccountName, settings.KnowsSteamLibrary));
        Assert.Equal([(2, 8), (null, null), (null, null)], games.Select(game => (game.SteamAchievementsUnlocked, game.SteamAchievementsTotal)));

        File.WriteAllText(steam.LicenseFile, "damaged");
        await SyncAsync(games, settings);

        Assert.Equal([(true, false), (false, true), (false, false)], games.Select(game => (game.IsSteamOwned, game.IsSteamFamily)));
    }

    private static async Task SyncAsync(List<Game> games, AppSettings settings)
    {
        Pipe commands = new(), answers = new();
        var session = new Session(new ServiceHost(), new Wire(answers.Writer.AsStream()), games, settings);
        Task work = session.RunAsync(commands.Reader.AsStream());
        using var heard = new StreamReader(answers.Reader.AsStream());
        await using var told = new StreamWriter(commands.Writer.AsStream()) { AutoFlush = true };
        await told.WriteLineAsync("""{"do":"installs","launcher":"steam"}""");
        while (await heard.ReadLineAsync(TestContext.Current.CancellationToken) is { } line && !line.Contains("\"rest\""))
            Assert.DoesNotContain("fault", line);
        await told.WriteLineAsync("""{"do":"saved"}""");
        await work.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }
}
