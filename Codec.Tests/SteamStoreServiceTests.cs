using System.Net;
using Codec.Models;
using Codec.Services.Fetching;
using Xunit;

namespace Codec.Tests;

[Trait("Story", "US-053")]
public sealed class SteamStoreServiceTests
{
    private const string Answer = """
        {"response":{"store_items":[
          {"success":1,"appid":620,"name":"Portal 2",
           "reviews":{"summary_filtered":{"review_count":394119,"percent_positive":98,"review_score_label":"Overwhelmingly Positive"}},
           "best_purchase_option":{"final_price_in_cents":"199","original_price_in_cents":"999","discount_pct":80}},
          {"success":1,"appid":730,"name":"Counter-Strike 2","is_free":true},
          {"success":15,"appid":1}]}}
        """;

    [Fact]
    public async Task GetAsync_AsksOnceForGamesRequestedTogether()
    {
        var handler = new Handler();
        var store = new SteamStoreService(http: new HttpClient(handler));

        SteamStoreItem?[] items = await Task.WhenAll(store.GetAsync(620), store.GetAsync(730), store.GetAsync(1));

        Assert.Equal(1, handler.Requests);
        Assert.Equal(new SteamStoreItem(false, 199, 999, 80, 394119, 98, "Overwhelmingly Positive"), items[0]);
        Assert.True(items[1]!.IsFree);
        Assert.Null(items[2]);
    }

    [Fact]
    public async Task GetAsync_ReturnsNothingWhenSteamDoesNotAnswer()
    {
        var store = new SteamStoreService(http: new HttpClient(new Handler { Status = HttpStatusCode.TooManyRequests }));

        Assert.Null(await store.GetAsync(620));
    }

    [Fact]
    public void ApplyTo_WritesPriceAndReviews()
    {
        var game = new Game();

        new SteamStoreItem(false, 199, 999, 80, 394119, 98, "Overwhelmingly Positive").ApplyTo(game);

        Assert.Equal("$1.99", game.Price);
        Assert.Equal(" (80% off $9.99)", game.PriceDiscount);
        Assert.Equal("Overwhelmingly Positive", game.DisplaySteamReviewSummary);
        Assert.Equal(394119, game.SteamReviewTotal);
        Assert.Equal(98, game.SteamRating);
    }

    [Fact]
    public void ApplyTo_KeepsWhatSteamDoesNotName()
    {
        var game = new Game { Price = "$9.99", SteamReviewSummary = "90% Very Positive", SteamReviewTotal = 12 };

        new SteamStoreItem(false, null, null, 0, 0, 0, null).ApplyTo(game);

        Assert.Equal("$9.99", game.Price);
        Assert.Equal("90% Very Positive", game.SteamReviewSummary);
        Assert.Equal(12, game.SteamReviewTotal);
    }

    private sealed class Handler : HttpMessageHandler
    {
        public int Requests;
        public HttpStatusCode Status = HttpStatusCode.OK;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Requests);
            return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(Answer) });
        }
    }
}
