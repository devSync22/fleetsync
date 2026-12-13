using FleetSync.Modules.Notifications.Infrastructure.Push;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace FleetSync.Modules.Notifications.UnitTests;

/// <summary>Which tickets are checked when, and which phones come back as not registered. The DB step is PushDeliveryService.DeactivateAsync.</summary>
public sealed class PushReceiptCheckerTests
{
    private readonly ManualClock _clock = new();
    private readonly FakeReceipts _expo = new();

    [Fact]
    public async Task Nothing_is_asked_before_15_minutes()
    {
        var checker = Checker();
        checker.Track([new PushTicket("t1", "phone-1")]);

        _clock.Advance(PushReceiptChecker.ReceiptDelay - TimeSpan.FromSeconds(1));

        Assert.Empty(await checker.TakeNotRegisteredAsync(_expo, CancellationToken.None));
        Assert.Empty(_expo.Asked);
        Assert.Equal(1, checker.PendingCount);
    }

    [Fact]
    public async Task Due_tickets_are_asked_once_and_only_DeviceNotRegistered_phones_are_returned()
    {
        var checker = Checker();
        checker.Track([new PushTicket("t1", "phone-1"), new PushTicket("t2", "phone-2"), new PushTicket("t3", "phone-1")]);
        _clock.Advance(TimeSpan.FromMinutes(5));
        checker.Track([new PushTicket("later", "phone-3")]);
        _expo.NotRegistered = ["t1", "t3"];

        _clock.Advance(PushReceiptChecker.ReceiptDelay - TimeSpan.FromMinutes(5));
        var tokens = await checker.TakeNotRegisteredAsync(_expo, CancellationToken.None);

        Assert.Equal(["phone-1"], tokens); // one phone, two tickets
        Assert.Equal(["t1", "t2", "t3"], Assert.Single(_expo.Asked));
        Assert.Equal(1, checker.PendingCount); // "later" is not due yet

        Assert.Empty(await checker.TakeNotRegisteredAsync(_expo, CancellationToken.None));
        Assert.Single(_expo.Asked); // nothing due: Expo isn't called
    }

    [Fact]
    public void Tracking_stops_at_capacity()
    {
        var checker = Checker();

        checker.Track(Enumerable.Range(0, PushReceiptChecker.Capacity + 5).Select(i => new PushTicket($"t{i}", "phone")).ToList());

        Assert.Equal(PushReceiptChecker.Capacity, checker.PendingCount);
    }

    private PushReceiptChecker Checker() =>
        new(new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), _clock, NullLogger<PushReceiptChecker>.Instance);

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class FakeReceipts : IExpoPushClient
    {
        public List<string> NotRegistered { get; set; } = [];

        public List<IReadOnlyList<string>> Asked { get; } = [];

        public Task<ExpoSendResult> SendAsync(IReadOnlyList<ExpoPushMessage> messages, CancellationToken cancellationToken) =>
            Task.FromResult(ExpoSendResult.None);

        public Task<IReadOnlyList<string>> GetNotRegisteredReceiptsAsync(IReadOnlyList<string> ticketIds, CancellationToken cancellationToken)
        {
            Asked.Add(ticketIds);
            return Task.FromResult<IReadOnlyList<string>>(ticketIds.Where(NotRegistered.Contains).ToList());
        }
    }
}
