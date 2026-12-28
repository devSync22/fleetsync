using FleetSync.Modules.Reports.Application.Common;
using FleetSync.Modules.Reports.Domain;
using FleetSync.Modules.Reports.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FleetSync.Modules.Reports.Application.Exports;

/// <summary>
/// Export Report (use case): generates the report, writes the file, keeps it, and lists and serves kept files
/// (reports-plan.md §2–§3).
/// </summary>
internal sealed class ReportExportService(ReportsDbContext db, ReportService reports, TimeProvider clock)
{
    public const int DefaultLimit = 5;

    public async Task<ReportExportResponse> CreateAsync(CreateExportRequest request, Guid userId, CancellationToken cancellationToken)
    {
        // The validator has already checked the type, format and period.
        ReportTypes.TryParse(request.Type, out var type);
        ReportTypes.TryParseFormat(request.Format, out var format);
        var from = request.From!.Value;
        var to = request.To!.Value;

        var report = await reports.GenerateAsync(type, from, to, request.Base, request.CustomerId, userId, cancellationToken);
        var file = ReportFiles.Write(report, format);

        var export = ReportExport.Create(
            type,
            ReportFiles.Title(report),
            from,
            to,
            // Keep only the filters the report applied (reports-plan.md §1).
            type == ReportType.OrdersPayments ? null : request.Base,
            type == ReportType.VehicleUtilisation ? null : request.CustomerId,
            format,
            file.FileName,
            file.ContentType,
            file.Content,
            userId,
            report.GeneratedBy,
            clock.GetUtcNow());

        db.ReportExports.Add(export);
        await db.SaveChangesAsync(cancellationToken);
        return ToResponse(export);
    }

    public async Task<IReadOnlyList<ReportExportResponse>> ListAsync(int? limit, CancellationToken cancellationToken)
    {
        // Project without the file bytes.
        var rows = await db.ReportExports.AsNoTracking()
            .OrderByDescending(e => e.CreatedAt)
            .Take(limit ?? DefaultLimit)
            .Select(e => new { e.Id, e.ReportType, e.Title, e.Format, e.FileName, e.CreatedByName, e.CreatedAt })
            .ToListAsync(cancellationToken);

        return rows
            .Select(e => new ReportExportResponse(
                e.Id, ReportTypes.Name(e.ReportType), e.Title, ReportTypes.FormatName(e.Format), e.FileName, e.CreatedByName, e.CreatedAt))
            .ToList();
    }

    public async Task<Result<ReportFile>> GetFileAsync(Guid id, CancellationToken cancellationToken)
    {
        var file = await db.ReportExports.AsNoTracking()
            .Where(e => e.Id == id)
            .Select(e => new ReportFile(e.FileName, e.ContentType, e.Content))
            .SingleOrDefaultAsync(cancellationToken);

        return file is null ? ReportErrors.ExportNotFound(id) : file;
    }

    private static ReportExportResponse ToResponse(ReportExport e) =>
        new(e.Id, ReportTypes.Name(e.ReportType), e.Title, ReportTypes.FormatName(e.Format), e.FileName, e.CreatedByName, e.CreatedAt);
}
