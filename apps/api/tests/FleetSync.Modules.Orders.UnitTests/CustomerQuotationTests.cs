using System.Reflection;
using FleetSync.Modules.Orders.Application.Common;
using FleetSync.Modules.Orders.Application.CustomerQuotations;
using FleetSync.Modules.Orders.Domain;
using static FleetSync.Modules.Orders.UnitTests.TestData;

namespace FleetSync.Modules.Orders.UnitTests;

/// <summary>
/// Customer slice 2: answering a quotation (accept / decline, repeats, expiry), when a view counts, the decline
/// reason, the Quotations tabs and the customer's quotation response.
/// </summary>
public sealed class CustomerQuotationTests
{
    // TestData.QuotedOrder(): sent at Now + 1 h, valid until Now + 1 day.
    private static readonly DateTimeOffset Open = Now.AddHours(2);
    private static readonly DateTimeOffset ValidUntil = Now.AddDays(1);

    private static (TransportOrder Order, FareQuotation Quotation) Quoted()
    {
        var order = QuotedOrder();
        return (order, order.CurrentQuotation!);
    }

    // ───────────── Effective status ─────────────

    [Fact]
    public void SentQuotation_IsSentUntilItsValidity_ThenExpired()
    {
        var (_, quotation) = Quoted();

        Assert.Equal(QuotationStatus.Sent, CustomerQuotationRules.EffectiveStatus(quotation, ValidUntil.AddSeconds(-1)));
        Assert.Equal(QuotationStatus.Expired, CustomerQuotationRules.EffectiveStatus(quotation, ValidUntil));
    }

    // ───────────── Answers ─────────────

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OpenQuotation_TakesEitherAnswer(bool accept)
    {
        var answer = accept ? QuotationAnswer.Accept : QuotationAnswer.Decline;
        var (order, quotation) = Quoted();

        Assert.Equal(AnswerOutcome.Apply, CustomerQuotationRules.Decide(order, quotation, answer, Open));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AtOrAfterItsValidity_EitherAnswerIsExpired_EvenBeforeTheJobRuns(bool accept)
    {
        var answer = accept ? QuotationAnswer.Accept : QuotationAnswer.Decline;
        var (order, quotation) = Quoted();

        Assert.Equal(AnswerOutcome.Expired, CustomerQuotationRules.Decide(order, quotation, answer, ValidUntil));
        Assert.Equal(AnswerOutcome.Expired, CustomerQuotationRules.Decide(order, quotation, answer, ValidUntil.AddDays(3)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AfterTheJobExpiredIt_EitherAnswerIsExpired(bool accept)
    {
        var answer = accept ? QuotationAnswer.Accept : QuotationAnswer.Decline;
        var (order, quotation) = Quoted();
        order.ExpireQuotation(ValidUntil.AddMinutes(1));

        Assert.Equal(OrderStatus.QuotationExpired, order.Status);
        Assert.Equal(AnswerOutcome.Expired, CustomerQuotationRules.Decide(order, quotation, answer, ValidUntil.AddMinutes(2)));
    }

    [Fact]
    public void AcceptingAgain_IsUnchanged_EvenAfterTheValidity()
    {
        var (order, quotation) = Quoted();
        order.AcceptQuotation(Open);

        Assert.Equal(AnswerOutcome.Unchanged, CustomerQuotationRules.Decide(order, quotation, QuotationAnswer.Accept, Open.AddMinutes(1)));
        Assert.Equal(AnswerOutcome.Unchanged, CustomerQuotationRules.Decide(order, quotation, QuotationAnswer.Accept, ValidUntil.AddDays(1)));
    }

    [Fact]
    public void DecliningAgain_IsUnchanged()
    {
        var (order, quotation) = Quoted();
        order.DeclineQuotation("Too expensive", Open);

        Assert.Equal(AnswerOutcome.Unchanged, CustomerQuotationRules.Decide(order, quotation, QuotationAnswer.Decline, Open.AddMinutes(1)));
    }

    [Fact]
    public void TheOtherAnswer_IsAnswered()
    {
        var (accepted, acceptedQuotation) = Quoted();
        accepted.AcceptQuotation(Open);
        var (declined, declinedQuotation) = Quoted();
        declined.DeclineQuotation("Too expensive", Open);

        Assert.Equal(AnswerOutcome.Answered, CustomerQuotationRules.Decide(accepted, acceptedQuotation, QuotationAnswer.Decline, Open));
        Assert.Equal(AnswerOutcome.Answered, CustomerQuotationRules.Decide(declined, declinedQuotation, QuotationAnswer.Accept, Open));
    }

    [Fact]
    public void AcceptedOrder_StaysAwaitingPayment_DeclinedOrder_Closes()
    {
        var (accepted, _) = Quoted();
        accepted.AcceptQuotation(Open);
        var (declined, quotation) = Quoted();
        declined.DeclineQuotation("Too expensive", Open);

        Assert.Equal((OrderStatus.Accepted, OrderPaymentStatus.AwaitingPayment), (accepted.Status, accepted.PaymentStatus));
        Assert.Equal((OrderStatus.Declined, OrderPaymentStatus.NoPayment), (declined.Status, declined.PaymentStatus));
        Assert.Equal("Too expensive", quotation.DeclineReason);
    }

    // ───────────── Views ─────────────

    [Fact]
    public void AView_CountsOnlyWhileTheQuotationCanBeAnswered()
    {
        var (order, quotation) = Quoted();

        Assert.True(CustomerQuotationRules.CountsAsView(order, quotation, Open));
        Assert.False(CustomerQuotationRules.CountsAsView(order, quotation, ValidUntil));

        order.AcceptQuotation(Open);
        Assert.False(CustomerQuotationRules.CountsAsView(order, quotation, Open.AddMinutes(1)));
    }

    [Fact]
    public void EveryView_Counts_ButOnlyTheFirstGoesIntoTheHistory()
    {
        var (order, quotation) = Quoted();

        order.RecordQuotationViewed(Open);
        order.RecordQuotationViewed(Open.AddMinutes(5));

        Assert.Equal(2, quotation.ViewCount);
        Assert.Single(order.Events, e => e.Type == OrderEventType.QuotationOpened);
    }

    // ───────────── Decline reason ─────────────

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void DeclineReason_IsRequired(string? reason)
    {
        var result = new DeclineQuotationRequestValidator().Validate(new DeclineQuotationRequest(reason));

        Assert.Equal("Reason", Assert.Single(result.Errors).PropertyName);
    }

    [Fact]
    public void DeclineReason_IsAtMost500Characters_AfterTrimming()
    {
        var validator = new DeclineQuotationRequestValidator();

        Assert.True(validator.Validate(new DeclineQuotationRequest($"  {new string('a', 500)}  ")).IsValid);
        Assert.False(validator.Validate(new DeclineQuotationRequest(new string('a', 501))).IsValid);
    }

    // ───────────── Quotations tabs ─────────────

    [Fact]
    public void Tabs_AreTheWebTabs()
    {
        Assert.Equal(["awaiting", "accepted", "declined", "expired", "all"], CustomerQuotationTabs.Ids);
    }

    [Theory]
    [InlineData("Sent", false, "awaiting")]
    [InlineData("Sent", true, "expired")]
    [InlineData("Accepted", true, "accepted")]
    [InlineData("Declined", false, "declined")]
    [InlineData("Expired", true, "expired")]
    public void EachQuotation_CountsUnderItsEffectiveTab(string status, bool pastValidity, string tab)
    {
        Assert.Equal(tab, CustomerQuotationTabs.TabOf(Enum.Parse<QuotationStatus>(status), pastValidity));
    }

    [Fact]
    public void TabFilters_UseTheEffectiveStatus()
    {
        var (_, open) = Quoted();
        var (acceptedOrder, accepted) = Quoted();
        acceptedOrder.AcceptQuotation(Open);
        var (declinedOrder, declined) = Quoted();
        declinedOrder.DeclineQuotation("No", Open);
        var (expiredOrder, expired) = Quoted();
        expiredOrder.ExpireQuotation(ValidUntil);
        var all = new[] { open, accepted, declined, expired }.AsQueryable();

        // Before the validity: the open one is awaiting.
        Assert.Equal([open], CustomerQuotationTabs.InTab(all, "awaiting", Open));
        Assert.Equal([accepted], CustomerQuotationTabs.InTab(all, "accepted", Open));
        Assert.Equal([declined], CustomerQuotationTabs.InTab(all, "declined", Open));
        Assert.Equal([expired], CustomerQuotationTabs.InTab(all, "expired", Open));
        Assert.Equal(4, CustomerQuotationTabs.InTab(all, "all", Open).Count());

        // After it: the open one (still "sent" in storage) has moved to expired.
        Assert.Empty(CustomerQuotationTabs.InTab(all, "awaiting", ValidUntil));
        Assert.Equal([open, expired], CustomerQuotationTabs.InTab(all, "expired", ValidUntil));
    }

    [Fact]
    public void ListQuery_DefaultsToAwaiting_20PerPage_AndRejectsBadValues()
    {
        var validator = new CustomerQuotationListQueryValidator();
        var defaults = new CustomerQuotationListQuery(null, null, null);

        Assert.True(validator.Validate(defaults).IsValid);
        Assert.Equal(("awaiting", 1, 20), (defaults.TabOrDefault, defaults.PageOrDefault, defaults.PageSizeOrDefault));
        Assert.False(validator.Validate(new CustomerQuotationListQuery("pending", null, null)).IsValid);
        Assert.False(validator.Validate(new CustomerQuotationListQuery(null, 0, null)).IsValid);
        Assert.False(validator.Validate(new CustomerQuotationListQuery(null, null, 101)).IsValid);
    }

    // ───────────── Response ─────────────

    [Fact]
    public void Response_ShowsTheEffectiveStatus_TheSender_AndWhatWasQuoted()
    {
        var (order, quotation) = Quoted();

        var open = CustomerQuotationService.ToResponse(order, quotation, Open, "Nimal Perera");
        var late = CustomerQuotationService.ToResponse(order, quotation, ValidUntil, senderName: null);

        Assert.Equal(QuotationStatus.Sent, open.Status);
        Assert.Equal(new QuotationSenderResponse("Nimal Perera", "Operational Coordinator"), open.SentBy);
        Assert.Equal(27660, open.Total);
        Assert.Equal(["Distance charge", "Load charge", "Loading and unloading"], open.Lines.Select(l => l.Label));
        Assert.Equal("Nugegoda", open.Order.Pickup.City);
        Assert.Equal(OrderPaymentStatus.AwaitingPayment, open.PaymentStatus);
        Assert.Equal(QuotationStatus.Expired, late.Status);
        Assert.Null(late.SentBy);
    }

    [Fact]
    public void Response_HidesCoordinatorFields()
    {
        string[] coordinatorOnly = ["ViewCount", "FirstViewedAt", "LastViewedAt", "Draft", "PreparedByUserId", "ReviewedByUserId"];

        var names = typeof(CustomerQuotationDetailResponse).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Concat(typeof(CustomerQuotationListItem).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            .Select(p => p.Name);

        Assert.Empty(names.Intersect(coordinatorOnly));
    }

    // ───────────── Errors and settings ─────────────

    [Fact]
    public void NewErrors_Are409_WithStableCodes()
    {
        var expired = OrderErrors.QuotationExpired("ORD-1049");
        var answered = OrderErrors.QuotationAnswered("ORD-1049", "accepted");

        Assert.Equal(("orders.quotation_expired", 409), (expired.Code, expired.StatusCode));
        Assert.Equal(("orders.quotation_answered", 409), (answered.Code, answered.StatusCode));
        Assert.Equal("accepted", answered.Extensions!["quotationStatus"]);
    }

    [Fact]
    public void ExpiryJob_RunsEveryMinute_In100sByDefault()
    {
        var settings = new OrdersOptions().QuotationExpiry;

        Assert.Equal((true, 60, 100), (settings.Enabled, settings.IntervalSeconds, settings.BatchSize));
    }
}

/// <summary>Times cut to what PostgreSQL stores, so a response matches the value read back later.</summary>
public sealed class StoredTimeTests
{
    [Fact]
    public void Truncate_KeepsWholeMicroseconds_AndTheOffset()
    {
        var value = new DateTimeOffset(2026, 12, 21, 10, 15, 21, TimeSpan.Zero).AddTicks(1_877_951);

        var stored = FleetSync.Modules.Orders.Application.Common.StoredTime.Truncate(value);

        Assert.Equal(value.AddTicks(-1), stored);
        Assert.Equal(0, stored.Ticks % 10);
        Assert.Equal(TimeSpan.Zero, stored.Offset);
        Assert.Equal(stored, FleetSync.Modules.Orders.Application.Common.StoredTime.Truncate(stored));
    }
}
