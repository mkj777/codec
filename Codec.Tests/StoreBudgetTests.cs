using System.Net;
using Codec.Services.Fetching;
using Xunit;

namespace Codec.Tests;

[Trait("Story", "US-050")]
public sealed class StoreBudgetTests
{
    private const string Details = "https://store.steampowered.com/api/appdetails?appids=";
    private readonly List<string> _arrived = [];
    private HttpStatusCode _answer = HttpStatusCode.OK;
    private long _now = 1_000_000;

    [Fact]
    public async Task OnlyAsManyQuestionsAsTheStoreTakes_LeaveThePc()
    {
        (StoreBudget budget, HttpClient http) = Open(most: 3);
        for (int id = 1; id <= 3; id++)
            Assert.Equal(HttpStatusCode.OK, await AskAsync(http, Details + id));

        Assert.Equal(0, budget.Room);
        Assert.False(budget.LeftOpenSince(0));
        Assert.Equal(HttpStatusCode.TooManyRequests, await AskAsync(http, Details + 4));
        Assert.True(budget.LeftOpenSince(_now));
        Assert.Equal(HttpStatusCode.OK, await AskAsync(http, "https://cdn.akamai.steamstatic.com/logo.png"));
        Assert.Equal(4, _arrived.Count);

        _now += StoreBudget.WindowMs;
        Assert.Equal(3, budget.Room);
        Assert.Equal(HttpStatusCode.OK, await AskAsync(http, Details + 4));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task AStoreThatShutThePcOut_IsLeftAlone_AndThenTriedWithOneQuestion(HttpStatusCode refusal)
    {
        (StoreBudget budget, HttpClient http) = Open(most: 10);
        _answer = refusal;
        await AskAsync(http, Details + 1);
        _answer = HttpStatusCode.OK;

        Assert.Equal(HttpStatusCode.TooManyRequests, await AskAsync(http, Details + 2));
        Assert.Single(_arrived);
        Assert.Equal((0, true), (budget.Room, budget.IsShutOut));

        _now += StoreBudget.WindowMs;
        Assert.Equal(1, budget.Room);
        Assert.Equal(HttpStatusCode.OK, await AskAsync(http, Details + 2));
        Assert.Equal((9, false), (budget.Room, budget.IsShutOut));
    }

    private (StoreBudget Budget, HttpClient Http) Open(int most)
    {
        var budget = new StoreBudget(new Network(this), most, () => _now);
        return (budget, new HttpClient(budget));
    }

    private static async Task<HttpStatusCode> AskAsync(HttpClient http, string url)
    {
        using HttpResponseMessage answer = await http.GetAsync(url, TestContext.Current.CancellationToken);
        return answer.StatusCode;
    }

    private sealed class Network(StoreBudgetTests test) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            test._arrived.Add(request.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(test._answer));
        }
    }
}
