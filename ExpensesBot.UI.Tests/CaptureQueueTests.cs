using System.Net;
using System.Text;
using ExpensesBot.UI.Services;
using FluentAssertions;

namespace ExpensesBot.UI.Tests.Services;

/// <summary>The Android app's queue of bank notifications: nothing is lost offline, nothing is sent twice.</summary>
public class CaptureQueueTests
{
    private sealed class MemoryStore : ICaptureStore
    {
        public CaptureState State { get; set; } = new();
        public int Saves { get; private set; }
        public CaptureState Load() => State;
        public void Save(CaptureState state) { State = state; Saves++; }
    }

    private sealed class Server : HttpMessageHandler
    {
        public bool Offline { get; set; }
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public List<string> Received { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Offline)
                throw new HttpRequestException("no network");

            Received.Add(await request.Content!.ReadAsStringAsync(ct));
            var body = Status == HttpStatusCode.OK
                ? """{"status":"created","transaction":{"id":1,"amountMinor":500000,"currency":"AMD","occurredAtUtc":"2026-11-29T09:00:00Z","createdAtUtc":"2026-11-29T09:00:00Z","note":"SAS","type":0}}"""
                : """{"detail":"nope"}""";
            return new HttpResponseMessage(Status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private readonly MemoryStore _store = new();
    private readonly Server _server = new();
    private bool _signedIn = true;

    private CaptureQueue Queue() => new(
        () => new ExpensesApiClient(new HttpClient(_server) { BaseAddress = new Uri("http://api/") }),
        _store, () => _signedIn, TimeProvider.System);

    [Fact]
    public async Task ANotification_IsSent_AndRememberedWithWhatWasRecorded()
    {
        var queue = Queue();
        await queue.EnqueueAsync("Idram", "Payment 5,000 AMD SAS");

        _server.Received.Should().ContainSingle().Which.Should().Contain("Payment 5,000 AMD SAS");
        queue.Recent.Should().ContainSingle().Which.Should().Match<CapturedNotification>(n =>
            n.Status == "created" && n.Summary == "5,000 AMD · SAS" && n.App == "Idram");
        _store.State.Pending.Should().BeEmpty();
    }

    [Fact]
    public async Task Offline_ItWaits_AndGoesOutInOrderLater()
    {
        _server.Offline = true;
        var queue = Queue();
        await queue.EnqueueAsync("Idram", "first");
        await queue.EnqueueAsync("Idram", "second");

        queue.Recent.Select(r => r.Status).Should().Equal("queued", "queued");
        _store.State.Pending.Select(p => p.Text).Should().Equal("first", "second");

        // The app restarts: the queue comes back from the store.
        _server.Offline = false;
        var restarted = Queue();
        await restarted.SendPendingAsync();

        _server.Received.Should().HaveCount(2);
        _server.Received[0].Should().Contain("first");
        _store.State.Pending.Should().BeEmpty();
        restarted.Recent.Should().HaveCount(2).And.OnlyContain(r => r.Status == "created");
    }

    [Fact]
    public async Task SignedOut_NothingLeaves_AndARefusalIsNotRetriedForever()
    {
        _signedIn = false;
        var queue = Queue();
        await queue.EnqueueAsync("Idram", "waits for sign-in");
        _server.Received.Should().BeEmpty();

        _signedIn = true;
        _server.Status = HttpStatusCode.BadRequest;
        await queue.SendPendingAsync();
        queue.Recent.Should().ContainSingle().Which.Status.Should().Be("error");
        _store.State.Pending.Should().BeEmpty("a request the server rejects won't get better by asking again");

        _server.Status = HttpStatusCode.ServiceUnavailable;
        await queue.EnqueueAsync("Idram", "server down");
        _store.State.Pending.Should().ContainSingle("a busy server is asked again later");
    }
}
