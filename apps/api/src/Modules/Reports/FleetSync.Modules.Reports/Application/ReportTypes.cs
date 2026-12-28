using FleetSync.Modules.Fleet.Contracts;
using FleetSync.Modules.Reports.Domain;

namespace FleetSync.Modules.Reports.Application;

/// <summary>The API names of the report types and formats, and the labels reports show.</summary>
internal static class ReportTypes
{
    private static readonly Dictionary<string, ReportType> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        ["trip-summary"] = ReportType.TripSummary,
        ["vehicle-utilisation"] = ReportType.VehicleUtilisation,
        ["driver-activity"] = ReportType.DriverActivity,
        ["orders-payments"] = ReportType.OrdersPayments,
    };

    public static bool TryParse(string? value, out ReportType type) =>
        Types.TryGetValue(value?.Trim() ?? string.Empty, out type);

    public static bool TryParseFormat(string? value, out ExportFormat format)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case "pdf":
                format = ExportFormat.Pdf;
                return true;
            case "excel":
                format = ExportFormat.Excel;
                return true;
            default:
                format = default;
                return false;
        }
    }

    public static string Name(ReportType type) => Types.Single(t => t.Value == type).Key;

    public static string FormatName(ExportFormat format) => format == ExportFormat.Pdf ? "pdf" : "excel";

    public static string Title(ReportType type) => type switch
    {
        ReportType.TripSummary => "Trip summary",
        ReportType.VehicleUtilisation => "Vehicle utilisation",
        ReportType.DriverActivity => "Driver activity",
        ReportType.OrdersPayments => "Orders and payments",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    /// <summary>Same labels as the web app ("Heavy · 9 t").</summary>
    public static string VehicleTypeLabel(VehicleType type) => type switch
    {
        VehicleType.Light5t => "Light · 5 t",
        VehicleType.Heavy9t => "Heavy · 9 t",
        VehicleType.Heavy14t => "Heavy · 14 t",
        _ => type.ToString(),
    };
}
