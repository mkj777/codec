using Codec.Services.Fetching;
using Xunit;

namespace Codec.Tests;

[Trait("Story", "US-050")]
public sealed class CollectedLookupTests
{
    [Fact]
    public async Task HundredsOfQuestions_AreAskedInFewLargeOnes_OneAfterTheOther()
    {
        var sizes = new List<int>();
        int running = 0;
        var lookup = new CollectedLookup<string>(async ids =>
        {
            Assert.Equal(1, Interlocked.Increment(ref running));
            sizes.Add(ids.Count);
            await Task.Delay(5);
            Interlocked.Decrement(ref running);
            return ids.Where(id => id != 7).ToDictionary(id => id, id => $"app {id}");
        }, most: 100, TimeSpan.FromMilliseconds(50));

        var answers = await Task.WhenAll(Enumerable.Range(1, 250).Select(id => lookup.AskAsync((uint)id)));

        Assert.Equal([100, 100, 50], sizes);
        Assert.Equal(("app 250", false), answers[249]);
        Assert.Equal((null, false), answers[6]);
    }

    [Fact]
    public async Task WithoutAnAnswer_TheQuestionsFail_AndTheNextOnesAreAskedAgain()
    {
        int asked = 0;
        var lookup = new CollectedLookup<string>(ids => ++asked switch
        {
            1 => Task.FromResult<IReadOnlyDictionary<uint, string>?>(null),
            2 => Task.FromException<IReadOnlyDictionary<uint, string>?>(new TaskCanceledException()),
            _ => Task.FromResult<IReadOnlyDictionary<uint, string>?>(ids.ToDictionary(id => id, _ => "there")),
        }, most: 100, TimeSpan.FromMilliseconds(1));

        Assert.Equal((null, true), await lookup.AskAsync(1));
        Assert.Equal((null, true), await lookup.AskAsync(1));
        Assert.Equal(("there", false), await lookup.AskAsync(1));
    }
}
