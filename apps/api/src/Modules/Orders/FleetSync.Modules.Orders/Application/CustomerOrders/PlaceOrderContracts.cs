using System.Text.Json;
using System.Text.RegularExpressions;
using FleetSync.Modules.Orders.Domain;
using FluentValidation;

namespace FleetSync.Modules.Orders.Application.CustomerOrders;

/// <summary>
/// <c>POST /api/customer/orders</c>: the New transport order wizard, in API shape (ISO UTC times, numbers).
/// The customer's company and contact details come from their account, never from this request.
/// </summary>
internal sealed record PlaceOrderRequest(
    OrderStopRequest? Pickup,
    DateTimeOffset? PickupAt,
    OrderStopRequest? Destination,
    DateTimeOffset? DeliverBy,
    OrderCargoRequest? Cargo);

/// <summary>A pickup or destination with the person to contact there (the receiver, for the destination).</summary>
internal sealed record OrderStopRequest(string? Address, string? City, string? ContactName, string? ContactPhone);

/// <summary>
/// The cargo. <see cref="CargoType"/> is what it is ("Ceramic tiles"); <see cref="Packing"/> how it is packed
/// (pallets, cartons, bags, loose-items); <see cref="Handling"/> the ticked needs (fragile, keep-upright…).
/// </summary>
internal sealed record OrderCargoRequest(
    string? CargoType,
    string? Packing,
    decimal? WeightKg,
    decimal? UnitsCount,
    string? UnitsDetail,
    string? Description,
    IReadOnlyList<string>? Handling,
    string? Note);

/// <summary>201 Created: the new order's number (also in the Location header).</summary>
internal sealed record PlacedOrderResponse(string OrderNumber, OrderStatus Status, DateTimeOffset CreatedAt);

/// <summary>
/// The rules of the web's New order wizard (apps/web/src/features/customer-orders/newOrderValidation.ts), plus the
/// column limits. Text limits that a trip copies (unitsDetail, note) use the Trips module's shorter limits so a
/// customer order can always become a trip. Times are checked with the injected clock, the same one the service uses.
/// </summary>
internal sealed partial class PlaceOrderRequestValidator : AbstractValidator<PlaceOrderRequest>
{
    public const int AddressMax = 300;
    public const int CityMax = 100;
    public const int ContactNameMax = 150;
    public const int CargoTypeMax = 100;
    public const int UnitsDetailMax = 100;
    public const int TextMax = 500;
    /// <summary>
    /// These limits are used to prevent invalid values from causing database errors.
    /// The maximum weight is 99,999,999 kg because the database column supports values up to 99,999,999.99.
    /// The maximum quantity is set to 1,000,000 to prevent unusually large or accidental values.
    /// The coordinator reviews each order before providing a quotation.
    /// When assigning a vehicle, the system only allows vehicles
    /// that can carry the entered cargo weight.
    /// </summary>
    public const decimal WeightMaxKg = 99_999_999m;
    public const int UnitsMax = 1_000_000;

    public const string PickupPassedMessage = "The pickup time has already passed. Choose a later time.";
    public const string DeliverByMessage = "Deliver-by must be after the pickup date and time.";

    public const string PhoneHint = "Enter a Sri Lankan phone number, like 077 123 4567 or 011 234 5678.";

    /// <summary>The web's "Keep it to N characters (now M)." wording for every text limit.</summary>
    private static string TooLong(int max, string? value) => $"Keep it to {max} characters (now {value?.Length ?? 0}).";

    public PlaceOrderRequestValidator(TimeProvider clock)
    {
        RuleFor(r => r.Pickup).NotNull().WithMessage("Enter the pickup details.");
        When(r => r.Pickup is not null, () =>
        {
            RuleFor(r => r.Pickup!.Address)
                .NotEmpty().WithMessage("Enter the pickup address.")
                .MaximumLength(AddressMax).WithMessage((_, value) => TooLong(AddressMax, value));
            RuleFor(r => r.Pickup!.City)
                .NotEmpty().WithMessage("Choose the pickup city.")
                .MaximumLength(CityMax).WithMessage((_, value) => TooLong(CityMax, value));
            RuleFor(r => r.Pickup!.ContactName)
                .NotEmpty().WithMessage("Enter the contact person’s name.")
                .MaximumLength(ContactNameMax).WithMessage((_, value) => TooLong(ContactNameMax, value));
            RuleFor(r => r.Pickup!.ContactPhone).Cascade(CascadeMode.Stop)
                .NotEmpty().WithMessage("Enter a phone number.")
                .Must(IsSriLankanPhone).WithMessage(PhoneHint);
        });

        RuleFor(r => r.Destination).NotNull().WithMessage("Enter the destination details.");
        When(r => r.Destination is not null, () =>
        {
            RuleFor(r => r.Destination!.Address)
                .NotEmpty().WithMessage("Enter the destination address.")
                .MaximumLength(AddressMax).WithMessage((_, value) => TooLong(AddressMax, value));
            RuleFor(r => r.Destination!.City)
                .NotEmpty().WithMessage("Choose the destination city.")
                .MaximumLength(CityMax).WithMessage((_, value) => TooLong(CityMax, value));
            RuleFor(r => r.Destination!.ContactName)
                .NotEmpty().WithMessage("Enter the receiver’s name.")
                .MaximumLength(ContactNameMax).WithMessage((_, value) => TooLong(ContactNameMax, value));
            RuleFor(r => r.Destination!.ContactPhone).Cascade(CascadeMode.Stop)
                .NotEmpty().WithMessage("Enter a phone number.")
                .Must(IsSriLankanPhone).WithMessage(PhoneHint);
        });

        RuleFor(r => r.PickupAt).Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("Choose a pickup date and time.")
            .Must(at => at > clock.GetUtcNow()).WithMessage(PickupPassedMessage);

        RuleFor(r => r.DeliverBy)
            .Must((r, deliverBy) => deliverBy > r.PickupAt)
            .WithMessage(DeliverByMessage)
            .When(r => r.DeliverBy is not null && r.PickupAt is not null);

        RuleFor(r => r.Cargo).NotNull().WithMessage("Enter the cargo details.");
        When(r => r.Cargo is not null, () =>
        {
            RuleFor(r => r.Cargo!.CargoType)
                .NotEmpty().WithMessage("Choose the cargo type.")
                .MaximumLength(CargoTypeMax).WithMessage((_, value) => TooLong(CargoTypeMax, value));
            RuleFor(r => r.Cargo!.Packing).Cascade(CascadeMode.Stop)
                .NotEmpty().WithMessage("Choose how the cargo is packed.")
                .Must(p => PlaceOrderMapping.Packings.ContainsKey(p!))
                .WithMessage($"Use one of: {string.Join(", ", PlaceOrderMapping.Packings.Keys)}.");
            RuleFor(r => r.Cargo!.WeightKg).Cascade(CascadeMode.Stop)
                .NotNull().WithMessage("Enter the total weight.")
                .GreaterThan(0).WithMessage("Enter a weight above 0 kg, e.g. 8000.")
                .LessThanOrEqualTo(WeightMaxKg).WithMessage($"Enter a weight up to {WeightMaxKg:N0} kg.");
            RuleFor(r => r.Cargo!.UnitsCount).Cascade(CascadeMode.Stop)
                .NotNull().WithMessage("Enter the number of units.")
                .Must(n => n > 0 && n % 1 == 0).WithMessage("Enter a whole number above 0.")
                .LessThanOrEqualTo(UnitsMax).WithMessage($"Enter at most {UnitsMax:N0}.");
            RuleFor(r => r.Cargo!.UnitsDetail)
                .MaximumLength(UnitsDetailMax).WithMessage((_, value) => TooLong(UnitsDetailMax, value));
            RuleFor(r => r.Cargo!.Description)
                .MaximumLength(TextMax).WithMessage((_, value) => TooLong(TextMax, value));
            RuleFor(r => r.Cargo!.Note)
                .MaximumLength(TextMax).WithMessage((_, value) => TooLong(TextMax, value));
            RuleForEach(r => r.Cargo!.Handling)
                .Must(h => h is not null && PlaceOrderMapping.HandlingIds.ContainsKey(h))
                .WithMessage($"Use only: {string.Join(", ", PlaceOrderMapping.HandlingIds.Keys)}.");
            RuleFor(r => r.Cargo!.Handling)
                .Must(list => list!.Distinct().Count() == list!.Count).WithMessage("Each handling need may appear only once.")
                .When(r => r.Cargo!.Handling is not null);
        });
    }

    /// <summary>
    /// A Sri Lankan mobile or landline number (same rule as the web's newOrderValidation.ts), spaces and dashes ignored:
    /// 0 then a non-zero digit and 8 more digits ("077 123 4567", "011 234 5678"), or +94 then a non-zero digit and 8 more
    /// ("+94 77 123 4567").
    /// </summary>
    public static bool IsSriLankanPhone(string? value) => NormalizeSriLankanPhone(value) is not null;

    /// <summary>The number in the one form we save, "0771234567" ("+94 77 123 4567" → "0771234567"); null when invalid.</summary>
    public static string? NormalizeSriLankanPhone(string? value)
    {
        if (value is null)
        {
            return null;
        }

        var compact = value.Replace(" ", string.Empty).Replace("-", string.Empty);
        if (LocalPhone().IsMatch(compact))
        {
            return compact;
        }

        return InternationalPhone().IsMatch(compact) ? "0" + compact[3..] : null;
    }

    [GeneratedRegex(@"^0[1-9]\d{8}$")]
    private static partial Regex LocalPhone();

    [GeneratedRegex(@"^\+94[1-9]\d{8}$")]
    private static partial Regex InternationalPhone();
}

/// <summary>Request values ↔ domain values for customer orders (unit-tested on their own).</summary>
internal static class PlaceOrderMapping
{
    /// <summary>"pallets", "cartons", "bags", "loose-items" → <see cref="CargoType"/>.</summary>
    public static readonly IReadOnlyDictionary<string, CargoType> Packings =
        Enum.GetValues<CargoType>().ToDictionary(t => JsonNamingPolicy.KebabCaseLower.ConvertName(t.ToString()));

    /// <summary>"fragile", "keep-upright", … → one <see cref="CargoHandling"/> flag each.</summary>
    public static readonly IReadOnlyDictionary<string, CargoHandling> HandlingIds =
        Enum.GetValues<CargoHandling>()
            .Where(h => h != CargoHandling.None)
            .ToDictionary(h => JsonNamingPolicy.KebabCaseLower.ConvertName(h.ToString()));

    /// <summary>How each need reads on the coordinator, trip and driver screens (the web form's labels).</summary>
    private static readonly IReadOnlyList<(CargoHandling Flag, string Label)> HandlingLabels =
    [
        (CargoHandling.Fragile, "fragile"),
        (CargoHandling.KeepUpright, "keep upright"),
        (CargoHandling.CoveredTruck, "needs a covered truck"),
        (CargoHandling.ForkliftPickup, "forklift at pickup"),
        (CargoHandling.ForkliftDestination, "forklift at destination"),
        (CargoHandling.LoadingHelp, "loading help needed"),
    ];

    /// <summary>The validated stop as the domain stores it; the phone is saved as "0771234567".</summary>
    public static Location ToLocation(OrderStopRequest stop) =>
        new(
            stop.Address!.Trim(),
            stop.City!.Trim(),
            stop.ContactName!.Trim(),
            PlaceOrderRequestValidator.NormalizeSriLankanPhone(stop.ContactPhone) ?? stop.ContactPhone!.Trim());

    /// <summary>
    /// The validated cargo as the domain stores it. An empty description falls back to the cargo type, so the
    /// coordinator's lists (which show the description) always have a cargo line.
    /// </summary>
    public static CargoDetails ToCargo(OrderCargoRequest cargo)
    {
        var name = cargo.CargoType!.Trim();
        var flags = ToFlags(cargo.Handling);
        return new CargoDetails(
            Packings[cargo.Packing!],
            Blank(cargo.Description) ?? name,
            cargo.WeightKg!.Value,
            (int)cargo.UnitsCount!.Value,
            Blank(cargo.UnitsDetail),
            HandlingText(flags),
            Blank(cargo.Note),
            name,
            flags == CargoHandling.None ? null : flags);
    }

    public static CargoHandling ToFlags(IEnumerable<string>? ids) =>
        (ids ?? []).Aggregate(CargoHandling.None, (all, id) => all | HandlingIds[id]);

    /// <summary>The ticked needs as API ids, in form order ("fragile", "keep-upright").</summary>
    public static IReadOnlyList<string> ToIds(CargoHandling? flags) =>
        flags is { } set ? [.. HandlingIds.Where(h => set.HasFlag(h.Value)).Select(h => h.Key)] : [];

    /// <summary>"Fragile, keep upright", or null when nothing is ticked.</summary>
    public static string? HandlingText(CargoHandling flags)
    {
        var labels = HandlingLabels.Where(l => flags.HasFlag(l.Flag)).Select(l => l.Label).ToList();
        if (labels.Count == 0)
        {
            return null;
        }

        var text = string.Join(", ", labels);
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
