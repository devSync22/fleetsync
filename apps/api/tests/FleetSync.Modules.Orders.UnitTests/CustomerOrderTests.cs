using System.Reflection;
using FleetSync.Modules.Auth.Contracts;
using FleetSync.Modules.Orders.Application.CustomerOrders;
using FleetSync.Modules.Orders.Domain;
using Microsoft.Extensions.Time.Testing;
using static FleetSync.Modules.Orders.UnitTests.TestData;

namespace FleetSync.Modules.Orders.UnitTests;

/// <summary>The customer side (slice 1): place-order rules, request mapping, tabs and periods, customer responses.</summary>
public sealed class CustomerOrderTests
{
    private static PlaceOrderRequestValidator Validator() => new(new FakeTimeProvider(Now));

    /// <summary>A request that passes every rule; each test breaks one thing.</summary>
    private static PlaceOrderRequest Valid() => new(
        new OrderStopRequest("No. 82, Aluthmawatha Road", "Colombo 15", "Dilini Perera", "077 214 5590"),
        Now.AddDays(2),
        new OrderStopRequest("Lanka Tiles showroom, Wakwella Road", "Galle", "Nadeesha Fernando", "091-222-4410"),
        Now.AddDays(2).AddHours(6),
        new OrderCargoRequest("Ceramic tiles", "pallets", 8000, 16, "1.2 × 1.0 m", "Floor tiles, boxed", ["fragile", "keep-upright"], "Call before arriving."));

    private static IReadOnlyList<string> ErrorsFor(PlaceOrderRequest request) =>
        [.. Validator().Validate(request).Errors.Select(e => e.PropertyName).Distinct()];

    // ───────────── Validator ─────────────

    [Fact]
    public void ValidRequest_Passes()
    {
        Assert.Empty(ErrorsFor(Valid()));
    }

    /// <summary>Case name → the field that must fail and how the valid request is broken.</summary>
    private static readonly Dictionary<string, (string Field, Func<PlaceOrderRequest, PlaceOrderRequest> Break)> Broken = new()
    {
        ["Pickup #1"] = ("Pickup", r => r with { Pickup = null }),
        ["Pickup.Address #1"] = ("Pickup.Address", r => r with { Pickup = r.Pickup! with { Address = " " } }),
        ["Pickup.City #1"] = ("Pickup.City", r => r with { Pickup = r.Pickup! with { City = null } }),
        ["Pickup.ContactName #1"] = ("Pickup.ContactName", r => r with { Pickup = r.Pickup! with { ContactName = "" } }),
        ["Pickup.ContactPhone #1"] = ("Pickup.ContactPhone", r => r with { Pickup = r.Pickup! with { ContactPhone = "" } }),
        ["Pickup.ContactPhone #2"] = ("Pickup.ContactPhone", r => r with { Pickup = r.Pickup! with { ContactPhone = "77 214 5590" } }),
        ["Pickup.ContactPhone #3"] = ("Pickup.ContactPhone", r => r with { Pickup = r.Pickup! with { ContactPhone = "0094772145590" } }),
        ["Pickup.Address #2"] = ("Pickup.Address", r => r with { Pickup = r.Pickup! with { Address = new string('a', 301) } }),
        ["Destination #1"] = ("Destination", r => r with { Destination = null }),
        ["Destination.Address #1"] = ("Destination.Address", r => r with { Destination = r.Destination! with { Address = "" } }),
        ["Destination.City #1"] = ("Destination.City", r => r with { Destination = r.Destination! with { City = "" } }),
        ["Destination.ContactName #1"] = ("Destination.ContactName", r => r with { Destination = r.Destination! with { ContactName = " " } }),
        ["Destination.ContactPhone #1"] = ("Destination.ContactPhone", r => r with { Destination = r.Destination! with { ContactPhone = "0772" } }),
        ["PickupAt #1"] = ("PickupAt", r => r with { PickupAt = null }),
        ["PickupAt #2"] = ("PickupAt", r => r with { PickupAt = Now }),
        ["PickupAt #3"] = ("PickupAt", r => r with { PickupAt = Now.AddMinutes(-1), DeliverBy = null }),
        ["DeliverBy #1"] = ("DeliverBy", r => r with { DeliverBy = r.PickupAt }),
        ["DeliverBy #2"] = ("DeliverBy", r => r with { DeliverBy = r.PickupAt!.Value.AddHours(-1) }),
        ["Cargo #1"] = ("Cargo", r => r with { Cargo = null }),
        ["Cargo.CargoType #1"] = ("Cargo.CargoType", r => r with { Cargo = r.Cargo! with { CargoType = "" } }),
        ["Cargo.CargoType #2"] = ("Cargo.CargoType", r => r with { Cargo = r.Cargo! with { CargoType = new string('a', 101) } }),
        ["Cargo.Packing #1"] = ("Cargo.Packing", r => r with { Cargo = r.Cargo! with { Packing = null } }),
        ["Cargo.Packing #2"] = ("Cargo.Packing", r => r with { Cargo = r.Cargo! with { Packing = "crates" } }),
        ["Cargo.Packing #3"] = ("Cargo.Packing", r => r with { Cargo = r.Cargo! with { Packing = "Pallets" } }),
        ["Cargo.WeightKg #1"] = ("Cargo.WeightKg", r => r with { Cargo = r.Cargo! with { WeightKg = null } }),
        ["Cargo.WeightKg #2"] = ("Cargo.WeightKg", r => r with { Cargo = r.Cargo! with { WeightKg = 0 } }),
        ["Cargo.WeightKg #3"] = ("Cargo.WeightKg", r => r with { Cargo = r.Cargo! with { WeightKg = -5 } }),
        ["Cargo.WeightKg #4"] = ("Cargo.WeightKg", r => r with { Cargo = r.Cargo! with { WeightKg = 100_000_000 } }),
        ["Cargo.UnitsCount #1"] = ("Cargo.UnitsCount", r => r with { Cargo = r.Cargo! with { UnitsCount = null } }),
        ["Cargo.UnitsCount #2"] = ("Cargo.UnitsCount", r => r with { Cargo = r.Cargo! with { UnitsCount = 0 } }),
        ["Cargo.UnitsCount #3"] = ("Cargo.UnitsCount", r => r with { Cargo = r.Cargo! with { UnitsCount = 2.5m } }),
        ["Cargo.UnitsDetail #1"] = ("Cargo.UnitsDetail", r => r with { Cargo = r.Cargo! with { UnitsDetail = new string('a', 101) } }),
        ["Cargo.Description #1"] = ("Cargo.Description", r => r with { Cargo = r.Cargo! with { Description = new string('a', 501) } }),
        ["Cargo.Note #1"] = ("Cargo.Note", r => r with { Cargo = r.Cargo! with { Note = new string('a', 501) } }),
        ["Cargo.Handling[1] #1"] = ("Cargo.Handling[1]", r => r with { Cargo = r.Cargo! with { Handling = ["fragile", "glass"] } }),
        ["Cargo.Handling #1"] = ("Cargo.Handling", r => r with { Cargo = r.Cargo! with { Handling = ["fragile", "fragile"] } }),
    };

    public static TheoryData<string> BrokenRequests => [.. Broken.Keys];

    [Theory]
    [MemberData(nameof(BrokenRequests))]
    public void BrokenRequest_FailsOnThatFieldOnly(string brokenCase)
    {
        var (field, breakIt) = Broken[brokenCase];

        var errors = ErrorsFor(breakIt(Valid()));

        Assert.Equal([field], errors);
    }

    [Fact]
    public void MissingValue_GivesOneMessage_NotTwo()
    {
        var result = Validator().Validate(Valid() with { Cargo = Valid().Cargo! with { UnitsCount = null } });

        Assert.Equal("Enter the number of units.", Assert.Single(result.Errors).ErrorMessage);
    }

    [Theory]
    [InlineData("0772145590")]
    [InlineData("077 214 5590")]
    [InlineData("077-214-5590")]
    [InlineData(" 011 2 345 678 ")]
    public void SriLankanPhones_IgnoreSpacesAndDashes(string phone)
    {
        Assert.True(PlaceOrderRequestValidator.IsSriLankanPhone(phone));
    }

    [Theory]
    [InlineData("077 123 4567", "0771234567")] // mobile
    [InlineData("011 234 5678", "0112345678")] // landline
    [InlineData("+94 77 123 4567", "0771234567")] // +94 mobile
    [InlineData("+94-11-234-5678", "0112345678")] // +94 landline
    public void SriLankanPhones_AreSavedAs0XXXXXXXXX(string phone, string saved)
    {
        Assert.True(PlaceOrderRequestValidator.IsSriLankanPhone(phone));
        Assert.Equal(saved, PlaceOrderRequestValidator.NormalizeSriLankanPhone(phone));
    }

    [Theory]
    [InlineData("077 123 456")] // too short
    [InlineData("077 123 45678")] // too long
    [InlineData("+94 77 123 456")] // +94, too short
    [InlineData("+94 77 123 45678")] // +94, too long
    [InlineData("0094 77 123 4567")] // starts with 00
    [InlineData("0012345678")] // 0 then 0
    [InlineData("+94 077 123 4567")] // +94 then 0
    [InlineData("077 123 45G7")] // letters
    [InlineData("phone")] // letters
    [InlineData("94 77 123 4567")] // no + and no leading 0
    public void OtherPhones_AreRejected_WithTheHint(string phone)
    {
        Assert.False(PlaceOrderRequestValidator.IsSriLankanPhone(phone));
        Assert.Null(PlaceOrderRequestValidator.NormalizeSriLankanPhone(phone));

        var error = Assert.Single(Validator().Validate(Valid() with { Pickup = Valid().Pickup! with { ContactPhone = phone } }).Errors);
        Assert.Equal(PlaceOrderRequestValidator.PhoneHint, error.ErrorMessage);
        Assert.Equal("Enter a Sri Lankan phone number, like 077 123 4567 or 011 234 5678.", error.ErrorMessage);
    }

    [Theory]
    [InlineData("Pickup.Address", 300)]
    [InlineData("Destination.ContactName", 150)]
    [InlineData("Cargo.Note", 500)]
    public void TooLongText_UsesTheWebWording(string field, int max)
    {
        var tooLong = new string('a', max + 1);
        var request = field switch
        {
            "Pickup.Address" => Valid() with { Pickup = Valid().Pickup! with { Address = tooLong } },
            "Destination.ContactName" => Valid() with { Destination = Valid().Destination! with { ContactName = tooLong } },
            _ => Valid() with { Cargo = Valid().Cargo! with { Note = tooLong } },
        };

        var error = Assert.Single(Validator().Validate(request).Errors);

        Assert.Equal(field, error.PropertyName);
        Assert.Equal($"Keep it to {max} characters (now {max + 1}).", error.ErrorMessage);
    }

    [Fact]
    public void OptionalFields_MayBeLeftOut()
    {
        var request = Valid() with
        {
            DeliverBy = null,
            Cargo = Valid().Cargo! with { UnitsDetail = null, Description = null, Handling = null, Note = null },
        };

        Assert.Empty(ErrorsFor(request));
    }

    // ───────────── Request → domain ─────────────

    [Fact]
    public void Cargo_MapsPackingNameHandlingAndText()
    {
        var cargo = PlaceOrderMapping.ToCargo(Valid().Cargo!);

        Assert.Equal(CargoType.Pallets, cargo.Type);
        Assert.Equal("Ceramic tiles", cargo.Name);
        Assert.Equal("Floor tiles, boxed", cargo.Description);
        Assert.Equal(8000, cargo.WeightKg);
        Assert.Equal(16, cargo.UnitsCount);
        Assert.Equal("1.2 × 1.0 m", cargo.UnitsDetail);
        Assert.Equal(CargoHandling.Fragile | CargoHandling.KeepUpright, cargo.HandlingFlags);
        // Readable text for the coordinator, trip and driver screens (same style as the seed data).
        Assert.Equal("Fragile, keep upright", cargo.Handling);
        Assert.Equal("Call before arriving.", cargo.Note);
    }

    [Fact]
    public void Cargo_WithoutDescriptionOrHandling_FallsBackToTheName()
    {
        var cargo = PlaceOrderMapping.ToCargo(
            new OrderCargoRequest(" Cement ", "loose-items", 2500, 3, " ", "  ", [], null));

        Assert.Equal(CargoType.LooseItems, cargo.Type);
        Assert.Equal("Cement", cargo.Name);
        Assert.Equal("Cement", cargo.Description);
        Assert.Null(cargo.UnitsDetail);
        Assert.Null(cargo.HandlingFlags);
        Assert.Null(cargo.Handling);
        Assert.Null(cargo.Note);
    }

    [Fact]
    public void Packings_AreTheWebIds()
    {
        Assert.Equal(["pallets", "bags", "cartons", "loose-items"], PlaceOrderMapping.Packings.Keys);
    }

    [Fact]
    public void HandlingIds_AreTheWebIds_AndRoundTrip()
    {
        string[] web = ["fragile", "keep-upright", "covered-truck", "forklift-pickup", "forklift-destination", "loading-help"];

        Assert.Equal(web, PlaceOrderMapping.HandlingIds.Keys);
        Assert.Equal(web, PlaceOrderMapping.ToIds(PlaceOrderMapping.ToFlags(web)));
        Assert.Equal(
            "Fragile, keep upright, needs a covered truck, forklift at pickup, forklift at destination, loading help needed",
            PlaceOrderMapping.HandlingText(PlaceOrderMapping.ToFlags(web)));
        Assert.Empty(PlaceOrderMapping.ToIds(null));
    }

    [Fact]
    public void Stops_AreTrimmed_AndThePhoneIsSavedAs0XXXXXXXXX()
    {
        var location = PlaceOrderMapping.ToLocation(new OrderStopRequest(" No. 5 ", " Galle ", " Nadeesha ", " 091 222 4410 "));
        var international = PlaceOrderMapping.ToLocation(new OrderStopRequest("No. 5", "Galle", "Nadeesha", "+94 77 123 4567"));

        Assert.Equal(new Location("No. 5", "Galle", "Nadeesha", "0912224410"), location);
        Assert.Equal("0771234567", international.ContactPhone);
    }

    // ───────────── Customer scope ─────────────

    private sealed class FakeDirectory(CustomerProfile? profile) : ICustomerDirectory
    {
        public Task<CustomerProfile?> FindCustomerAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(profile);
    }

    private static readonly Guid CompanyId = Guid.Parse("019a0000-0000-7000-8000-0000000000d1");

    [Fact]
    public async Task Scope_BuildsTheSnapshotFromCompanyAndUser()
    {
        var scope = new CustomerScope(new FakeDirectory(
            new CustomerProfile(Customer, "Dilini Perera", "dilini@lankatiles.lk", "077 214 5590", true, CompanyId, "Lanka Tiles PLC")));

        var result = await scope.ResolveAsync(Customer, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(CompanyId, result.Value.CompanyId);
        Assert.Equal(new CustomerSnapshot("Lanka Tiles PLC", "Dilini Perera", "077 214 5590", "dilini@lankatiles.lk"), result.Value.Snapshot);
    }

    public static TheoryData<CustomerProfile?> NotUsableProfiles => new()
    {
        null,
        new CustomerProfile(Customer, "Dilini Perera", "d@x.lk", null, IsActive: false, CompanyId, "Lanka Tiles PLC"),
        new CustomerProfile(Customer, "Dilini Perera", "d@x.lk", null, IsActive: true, CompanyId: null, CompanyName: null),
    };

    [Theory]
    [MemberData(nameof(NotUsableProfiles))]
    public async Task Scope_NoCustomer_NoCompany_OrInactive_IsProfileMissing(CustomerProfile? profile)
    {
        var result = await new CustomerScope(new FakeDirectory(profile)).ResolveAsync(Customer, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("orders.customer_profile_missing", result.Error.Code);
        Assert.Equal(403, result.Error.StatusCode);
    }

    // ───────────── Tabs and periods ─────────────

    [Fact]
    public void Tabs_MatchTheWebMyOrdersTabs()
    {
        Assert.Equal(["all", "pending-review", "quoted", "in-progress", "completed", "declined"], CustomerOrderTabs.Ids);
        Assert.Null(CustomerOrderTabs.Statuses("all"));
        Assert.Equal([OrderStatus.PendingReview], CustomerOrderTabs.Statuses("pending-review"));
        Assert.Equal([OrderStatus.Quoted], CustomerOrderTabs.Statuses("quoted"));
        Assert.Equal(
            [OrderStatus.Accepted, OrderStatus.TripScheduled, OrderStatus.InProgress],
            CustomerOrderTabs.Statuses("in-progress"));
        Assert.Equal([OrderStatus.Completed], CustomerOrderTabs.Statuses("completed"));
        Assert.Equal([OrderStatus.Declined], CustomerOrderTabs.Statuses("declined"));
    }

    [Theory]
    [InlineData("last-30-days", "2026-10-18")]
    [InlineData("last-3-months", "2026-08-17")]
    [InlineData("last-12-months", "2025-11-17")]
    [InlineData("all-time", null)]
    public void Periods_StartWhereTheWebMockStarts(string period, string? firstDay)
    {
        var today = new DateOnly(2026, 11, 17);

        Assert.Equal(firstDay is null ? null : DateOnly.Parse(firstDay), CustomerOrderPeriods.FirstDay(period, today));
    }

    [Theory]
    [InlineData("everything", null, "Tab")]
    [InlineData(null, "forever", "Period")]
    public void ListQuery_RejectsUnknownTabsAndPeriods(string? tab, string? period, string field)
    {
        var result = new CustomerOrderListQueryValidator().Validate(new CustomerOrderListQuery(tab, null, period, null, null));

        Assert.Equal(field, Assert.Single(result.Errors).PropertyName);
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(null, 0)]
    [InlineData(null, 101)]
    public void ListQuery_RejectsBadPaging(int? page, int? pageSize)
    {
        Assert.False(new CustomerOrderListQueryValidator().Validate(new CustomerOrderListQuery(null, null, null, page, pageSize)).IsValid);
    }

    [Fact]
    public void ListQuery_DefaultsToAllTabAllTime20PerPage()
    {
        var query = new CustomerOrderListQuery(null, null, null, null, null);

        Assert.True(new CustomerOrderListQueryValidator().Validate(query).IsValid);
        Assert.Equal(("all", "all-time", 1, 20), (query.TabOrDefault, query.PeriodOrDefault, query.PageOrDefault, query.PageSizeOrDefault));
    }

    // ───────────── Customer responses ─────────────

    [Fact]
    public void CustomerResponses_HideCoordinatorFields()
    {
        string[] coordinatorOnly = ["ViewCount", "FirstViewedAt", "LastViewedAt", "Draft", "ReviewedByUserId", "Version"];

        var names = AllPropertyNames(typeof(CustomerOrderDetailResponse))
            .Concat(AllPropertyNames(typeof(CustomerOrderListItem)))
            .ToList();

        Assert.Empty(names.Intersect(coordinatorOnly));
    }

    [Fact]
    public void Detail_ShowsTheCurrentQuotationAndCargo_ForAQuotedOrder()
    {
        var response = CustomerOrderDetailService.ToResponse(QuotedOrder());

        Assert.Equal(OrderStatus.Quoted, response.Status);
        Assert.Equal(27660, response.Amount);
        Assert.Equal("QT-2026-0001", response.Quotation!.QuotationNumber);
        Assert.Equal(3, response.Quotation.Lines.Count);
        // An order from before the customer side: no name or flags, so the description stands in.
        Assert.Equal("Ceramic tiles", response.Cargo.CargoType);
        Assert.Empty(response.Cargo.Handling);
        Assert.Equal(OrderEventType.Submitted, response.History[0].Type);
    }

    /// <summary>Property names of a response record and the records it contains, recursively.</summary>
    private static IEnumerable<string> AllPropertyNames(Type type, HashSet<Type>? seen = null)
    {
        seen ??= [];
        if (!seen.Add(type) || type.Namespace?.StartsWith("FleetSync", StringComparison.Ordinal) != true || type.IsEnum)
        {
            yield break;
        }

        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            yield return property.Name;
            var inner = property.PropertyType.IsGenericType
                ? property.PropertyType.GetGenericArguments()[0]
                : Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            foreach (var name in AllPropertyNames(inner, seen))
            {
                yield return name;
            }
        }
    }
}
