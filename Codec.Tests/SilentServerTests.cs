using System.Net;
using Codec.Services.Fetching;
using Xunit;

namespace Codec.Tests;

public sealed class SilentServerTests
{
    private int _knocks;

    public static TheoryData<Exception> NobodyThere =>
    [
        new HttpRequestException(HttpRequestError.ConnectionError),
        new HttpRequestException(HttpRequestError.NameResolutionError),
        new TaskCanceledException("connect", new TimeoutException())
    ];

    [Theory]
    [MemberData(nameof(NobodyThere), DisableDiscoveryEnumeration = true)]
    public async Task AServerThatCannotBeReached_IsAskedAgainOnlyAfterAPause(Exception nobody)
    {
        using var door = Door(_ => throw nobody, pauseMs: 300);

        await Assert.ThrowsAnyAsync<Exception>(() => Ask(door));
        await Assert.ThrowsAsync<HttpRequestException>(() => Ask(door));
        Assert.Equal(1, _knocks);

        await Task.Delay(400, TestContext.Current.CancellationToken);
        await Assert.ThrowsAnyAsync<Exception>(() => Ask(door));
        Assert.Equal(2, _knocks);
    }

    [Fact]
    public async Task APlayerWhoSearchesAgain_IsNotHeldBackByThePause()
    {
        bool isBack = false;
        var server = new SilentServer(new Network(_ => Task.FromResult(
            isBack ? new HttpResponseMessage() : throw new HttpRequestException(HttpRequestError.ConnectionError))));
        using var door = new HttpMessageInvoker(server);
        await Assert.ThrowsAsync<HttpRequestException>(() => Ask(door));

        isBack = true;
        await Assert.ThrowsAsync<HttpRequestException>(() => Ask(door));
        server.AskAgain();

        Assert.Equal(HttpStatusCode.OK, (await Ask(door)).StatusCode);
    }

    [Fact]
    public async Task OtherServers_AreStillAsked()
    {
        using var door = Door(request => CodecServer.IsAskedBy(request) ? throw new HttpRequestException(HttpRequestError.ConnectionError) : new HttpResponseMessage());

        await Assert.ThrowsAsync<HttpRequestException>(() => Ask(door));

        Assert.Equal(HttpStatusCode.OK, (await Ask(door, "https://store.steampowered.com/")).StatusCode);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task OneLostQuestionAmongAnswers_SilencesNobody(HttpStatusCode answer)
    {
        var lost = new TaskCompletionSource<HttpResponseMessage>();
        bool isFirst = true;
        using var door = new HttpMessageInvoker(new SilentServer(new Network(_ =>
        {
            (bool first, isFirst) = (isFirst, false);
            return first ? lost.Task : Task.FromResult(new HttpResponseMessage(answer));
        })));

        Task<HttpResponseMessage> question = Ask(door);
        await Task.Delay(30, TestContext.Current.CancellationToken);
        await Ask(door);
        lost.SetException(new HttpRequestException(HttpRequestError.ConnectionError));
        await Assert.ThrowsAsync<HttpRequestException>(() => question);

        Assert.Equal(answer, (await Ask(door)).StatusCode);
    }

    [Fact]
    public async Task AnUnansweredQuestion_IsRemembered_AndAnAnswerIsNot()
    {
        HttpStatusCode? answer = HttpStatusCode.OK;
        var server = new SilentServer(new Network(_ => Task.FromResult(
            new HttpResponseMessage(answer ?? throw new HttpRequestException(HttpRequestError.ConnectionError)))));
        using var door = new HttpMessageInvoker(server);

        await Ask(door);
        Assert.False(server.LeftOpenSince(0));

        answer = HttpStatusCode.ServiceUnavailable;
        await Ask(door);
        Assert.True(server.LeftOpenSince(0));

        await Task.Delay(40, TestContext.Current.CancellationToken);
        long later = Environment.TickCount64;
        Assert.False(server.LeftOpenSince(later));

        answer = null;
        await Assert.ThrowsAsync<HttpRequestException>(() => Ask(door));
        Assert.True(server.LeftOpenSince(later));

        await Task.Delay(40, TestContext.Current.CancellationToken);
        later = Environment.TickCount64;
        await Assert.ThrowsAsync<HttpRequestException>(() => Ask(door));
        Assert.True(server.LeftOpenSince(later));
    }

    [Theory]
    [InlineData(429, "/api/igdb/multiquery", true)]
    [InlineData(502, "/api/igdb/multiquery", true)]
    [InlineData(504, "/api/rawg/search?term=Hades", true)]
    [InlineData(503, "/api/hltb/search?term=Hades", true)]
    [InlineData(502, "/api/hltb/search?term=Hades", false)]
    [InlineData(404, "/api/rawg/details?id=1", false)]
    public async Task ABusyDatabase_LeavesTheQuestionOpen_AndARefusalDoesNot(int status, string path, bool isOpen)
    {
        var server = new SilentServer(new Network(_ => Task.FromResult(new HttpResponseMessage((HttpStatusCode)status))));
        using var door = new HttpMessageInvoker(server);

        await Ask(door, CodecServer.Url(path));

        Assert.Equal(isOpen, server.LeftOpenSince(0));
    }

    private HttpMessageInvoker Door(Func<HttpRequestMessage, HttpResponseMessage> answer, int pauseMs = 10_000) =>
        new(new SilentServer(new Network(request =>
        {
            _knocks++;
            return Task.FromResult(answer(request));
        }), pauseMs));

    private static Task<HttpResponseMessage> Ask(HttpMessageInvoker door, string? address = null) =>
        door.SendAsync(new HttpRequestMessage(HttpMethod.Get, address ?? CodecServer.Url("/api/art")), TestContext.Current.CancellationToken);

    private sealed class Network(Func<HttpRequestMessage, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => answer(request);
    }
}
