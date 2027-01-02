using Codec.Host;
using Codec.Services.Importing;
using Xunit;

namespace Codec.Tests;

[Trait("Story", "US-004")]
public sealed class ScanEndTests
{
    private static GameImportStatusSnapshot Status(bool isActive, ScanOutcome outcome, int added = 0) =>
        new(isActive, isActive, string.Empty, 0, 0, added, 0, 0, outcome);

    [Theory]
    [InlineData(ScanOutcome.Completed)]
    [InlineData(ScanOutcome.Incomplete)]
    public void ASearch_IsOverOnlyWhenTheOwnedGamesAreThereToo(ScanOutcome outcome)
    {
        var end = new ScanEnd();
        end.Hold();

        Assert.True(end.Tell(Status(isActive: false, outcome, added: 40)).IsActive);
        Assert.Equal((true, 2, 40), Seen(end.Arrive(left: 2, added: 0)));
        Assert.Equal((true, 1, 41), Seen(end.Arrive(left: 1, added: 1)));
        Assert.Equal((true, 0, 41), Seen(end.Arrive(left: 0, added: 0)));

        GameImportStatusSnapshot over = Assert.IsType<GameImportStatusSnapshot>(end.Release());
        Assert.Equal((false, 0, 41), Seen(over));
        Assert.Equal(outcome, over.Outcome);
        Assert.False(end.Tell(over).IsActive);
    }

    [Fact]
    public void ASearchNobodyWaitsFor_AndOneThatStopped_EndAtOnce()
    {
        var end = new ScanEnd();
        Assert.False(end.Tell(Status(isActive: false, ScanOutcome.Completed)).IsActive);
        Assert.Null(end.Arrive(left: 1, added: 1));

        end.Hold();
        Assert.False(end.Tell(Status(isActive: false, ScanOutcome.Stopped)).IsActive);
        Assert.Null(end.Release());
    }

    private static (bool, int, int) Seen(GameImportStatusSnapshot? status) => (status!.IsActive, status.QueuedCount, status.AddedCount);
}
