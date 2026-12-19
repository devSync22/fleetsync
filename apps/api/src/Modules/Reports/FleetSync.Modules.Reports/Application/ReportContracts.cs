using FluentValidation;

namespace FleetSync.Modules.Reports.Application;

// ---- Requests -----------------------------------------------------------------------------------------------------

/// <summary>GET /api/reports/{type}: the period (Sri Lankan days, both included) and the optional filters.</summary>
internal sealed record ReportQuery(DateOnly? From, DateOnly? To, string? Base, Guid? CustomerId);

/// <summary>POST /api/reports/exports.</summary>
/// <param name="Type">"trip-summary", "vehicle-utilisation", "driver-activity" or "orders-payments".</param>
/// <param name="Format">"pdf" or "excel".</param>
internal sealed record CreateExportRequest(
    string? Type, DateOnly? From, DateOnly? To, string? Base, Guid? CustomerId, string? Format);

/// <summary>GET /api/reports/exports.</summary>
internal sealed record ExportListQuery(int? Limit);

internal static class ReportRules
{
    public const int BaseMaxLength = 120;

    public static void Period<T>(AbstractValidator<T> validator, Func<T, DateOnly?> from, Func<T, DateOnly?> to)
    {
        validator.RuleFor(r => from(r)).NotNull().OverridePropertyName("from")
            .WithMessage("Choose the first day of the period.");
        validator.RuleFor(r => to(r)).NotNull().OverridePropertyName("to")
            .WithMessage("Choose the last day of the period.");
        validator.RuleFor(r => to(r))
            .Must((r, end) => end >= from(r)).WithMessage("The period must end on or after its first day.")
            .Must((r, end) => end!.Value.DayNumber - from(r)!.Value.DayNumber + 1 <= ReportPeriod.MaxDays)
            .WithMessage($"A report covers at most {ReportPeriod.MaxDays} days.")
            .OverridePropertyName("to")
            .When(r => from(r) is not null && to(r) is not null);
    }
}

internal sealed class ReportQueryValidator : AbstractValidator<ReportQuery>
{
    public ReportQueryValidator()
    {
        ReportRules.Period(this, r => r.From, r => r.To);
        RuleFor(r => r.Base).MaximumLength(ReportRules.BaseMaxLength);
    }
}

internal sealed class CreateExportRequestValidator : AbstractValidator<CreateExportRequest>
{
    public CreateExportRequestValidator()
    {
        RuleFor(r => r.Type)
            .Must(type => ReportTypes.TryParse(type, out _))
            .WithMessage("Choose trip-summary, vehicle-utilisation, driver-activity or orders-payments.");
        RuleFor(r => r.Format)
            .Must(format => ReportTypes.TryParseFormat(format, out _))
            .WithMessage("Choose pdf or excel.");
        ReportRules.Period(this, r => r.From, r => r.To);
        RuleFor(r => r.Base).MaximumLength(ReportRules.BaseMaxLength);
    }
}

internal sealed class ExportListQueryValidator : AbstractValidator<ExportListQuery>
{
    public ExportListQueryValidator() =>
        RuleFor(r => r.Limit).InclusiveBetween(1, 50).When(r => r.Limit is not null);
}

// ---- Responses ----------------------------------------------------------------------------------------------------

/// <summary>GET /api/reports/options: what the Base and Customer filters offer.</summary>
internal sealed record ReportOptionsResponse(IReadOnlyList<string> Bases, IReadOnlyList<ReportCustomerOption> Customers);

internal sealed record ReportCustomerOption(Guid Id, string Name);

/// <summary>
/// A generated report, ready to show: the page, the PDF and the Excel file all use these values (reports-plan.md §3).
/// </summary>
/// <param name="Scope">"all bases, all customers" or "Colombo depot, Kandy Builders".</param>
/// <param name="ScopeNote">Why a filter was not applied, e.g. "Orders have no base, so the base filter doesn't apply."</param>
internal sealed record ReportResponse(
    string Type,
    string Title,
    DateOnly From,
    DateOnly To,
    string PeriodLabel,
    string Scope,
    string? ScopeNote,
    DateTimeOffset GeneratedAt,
    string GeneratedBy,
    IReadOnlyList<ReportStat> Stats,
    ReportChart Chart,
    ReportTable Table);

internal sealed record ReportStat(string Label, string Value, string Note);

/// <param name="Unit">For the tooltip: "trips", "vehicles", "orders".</param>
internal sealed record ReportChart(string Title, string Unit, IReadOnlyList<ReportBar> Bars);

internal sealed record ReportBar(string Label, decimal Value);

internal sealed record ReportTable(IReadOnlyList<string> Columns, IReadOnlyList<ReportRow> Rows, ReportRow? Total);

internal sealed record ReportRow(IReadOnlyList<ReportCell> Cells);

/// <summary>A table cell: the text shown, and the number behind it (Excel keeps it as a number).</summary>
internal sealed record ReportCell(string Text, decimal? Number = null)
{
    public static ReportCell Of(string text) => new(text);

    public static ReportCell Num(decimal value, string text) => new(text, value);
}

/// <summary>One exported report, for Recent exports.</summary>
/// <param name="Format">"pdf" or "excel".</param>
internal sealed record ReportExportResponse(
    Guid Id,
    string Type,
    string Title,
    string Format,
    string FileName,
    string CreatedByName,
    DateTimeOffset CreatedAt);
