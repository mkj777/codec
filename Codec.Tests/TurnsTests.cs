using Codec.Host;
using Codec.Models;
using Xunit;

namespace Codec.Tests;

[Trait("Story", "US-050")]
public sealed class TurnsTests
{
    [Fact]
    public async Task InstalledGamesAreLoadedFirst_ThenThoseThatWerePlayedLast()
    {
        var day = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Game[] games =
        [
            new() { Name = "B never played", IsInstalled = false },
            new() { Name = "Played long ago", IsInstalled = false, LastPlayedUtc = day.AddYears(-3) },
            new() { Name = "A never played", IsInstalled = false },
            new() { Name = "Installed, never played", IsInstalled = true },
            new() { Name = "Played yesterday", IsInstalled = false, LastPlayedUtc = day },
            new() { Name = "Installed and played", IsInstalled = true, LastPlayedUtc = day.AddYears(-1) },
        ];
        var turns = new Turns<(bool, long, string)>(1);
        var order = new List<string>();

        await Task.WhenAll(games.Select(async game =>
        {
            await turns.WaitAsync(Session.RankOf(game));
            order.Add(game.Name);
            turns.Release();
        }));

        Assert.Equal(["Installed and played", "Installed, never played", "Played yesterday", "Played long ago", "A never played", "B never played"], order);
    }

    [Fact]
    public async Task NoMoreWorkAtOnceThanThereArePlaces()
    {
        var turns = new Turns<int>(3);
        int running = 0, most = 0;

        await Task.WhenAll(Enumerable.Range(0, 40).Select(async rank =>
        {
            await turns.WaitAsync(rank);
            lock (turns)
                most = Math.Max(most, ++running);
            await Task.Delay(2);
            lock (turns)
                running--;
            turns.Release();
        }));

        Assert.Equal(3, most);
    }
}
