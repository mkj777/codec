using System.IO.Pipelines;
using Codec.Host;
using Xunit;

namespace Codec.Tests;

/// <summary>What the work process and the app say to each other.</summary>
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
        await told.WriteLineAsync("""{"do":"steam","code":true}""");
        Assert.Equal(
            """{"on":"again","command":{"do":"steam","code":true}}""",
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
}
