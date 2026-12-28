namespace FleetSync.Modules.Reports.Domain;

/// <summary>The four operational reports (reports-plan.md §1). Sent as "trip-summary", "vehicle-utilisation"….</summary>
internal enum ReportType
{
    TripSummary,
    VehicleUtilisation,
    DriverActivity,
    OrdersPayments,
}

/// <summary>Export file formats. Sent as "pdf" and "excel".</summary>
internal enum ExportFormat
{
    Pdf,
    Excel,
}

/// <summary>
/// A report exported as a file. The file is kept as exported (reports-plan.md §2), so downloading it later gives the
/// same numbers even if trips or orders change afterwards. Never edited.
/// </summary>
internal sealed class ReportExport
{
    private ReportExport()
    {
    }

    public Guid Id { get; private set; }

    public ReportType ReportType { get; private set; }

    /// <summary>"Trip summary · 1 – 17 Dec 2026".</summary>
    public string Title { get; private set; } = string.Empty;

    public DateOnly PeriodFrom { get; private set; }

    public DateOnly PeriodTo { get; private set; }

    /// <summary>The home base filter, or null for all bases.</summary>
    public string? Base { get; private set; }

    /// <summary>The customer filter, or null for all customers.</summary>
    public Guid? CustomerUserId { get; private set; }

    public ExportFormat Format { get; private set; }

    public string FileName { get; private set; } = string.Empty;

    public string ContentType { get; private set; } = string.Empty;

    public byte[] Content { get; private set; } = [];

    public Guid CreatedByUserId { get; private set; }

    /// <summary>Copied when exported, so the list needs no call to Auth.</summary>
    public string CreatedByName { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public static ReportExport Create(
        ReportType type,
        string title,
        DateOnly from,
        DateOnly to,
        string? homeBase,
        Guid? customerUserId,
        ExportFormat format,
        string fileName,
        string contentType,
        byte[] content,
        Guid createdByUserId,
        string createdByName,
        DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        ArgumentNullException.ThrowIfNull(content);
        if (to < from)
        {
            throw new ArgumentException("The period ends before it starts.", nameof(to));
        }

        return new ReportExport
        {
            Id = Guid.CreateVersion7(now),
            ReportType = type,
            Title = title.Trim(),
            PeriodFrom = from,
            PeriodTo = to,
            Base = string.IsNullOrWhiteSpace(homeBase) ? null : homeBase.Trim(),
            CustomerUserId = customerUserId,
            Format = format,
            FileName = fileName,
            ContentType = contentType,
            Content = content,
            CreatedByUserId = createdByUserId,
            CreatedByName = createdByName,
            CreatedAt = now,
        };
    }
}
