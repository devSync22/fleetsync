using ClosedXML.Excel;
using FleetSync.Modules.Reports.Application;
using FleetSync.Modules.Reports.Application.Exports;
using FleetSync.Modules.Reports.Domain;

namespace FleetSync.Modules.Reports.UnitTests;

public sealed class ReportFilesTests
{
    private static readonly ReportResponse Report = new(
        "trip-summary",
        "Trip summary",
        new DateOnly(2026, 12, 1),
        new DateOnly(2026, 12, 17),
        "1 – 17 Dec 2026",
        "all bases, all customers",
        null,
        DateTimeOffset.Parse("2026-12-17T05:02:00Z"),
        "Nimal Perera",
        [
            new ReportStat("Trips completed", "186", "With 31 vehicles"),
            new ReportStat("Trips cancelled", "7", "4% of trips closed"),
            new ReportStat("Distance driven", "21,480 km", "From odometer readings"),
            new ReportStat("Revenue", "LKR 5.84M", "182 paid orders"),
        ],
        new ReportChart("Trips completed per day", "trips", [new ReportBar("1", 9), new ReportBar("2", 11)]),
        new ReportTable(
            ["Vehicle type", "Trips", "Distance", "Revenue (LKR)", "Cancelled"],
            [new ReportRow([
                ReportCell.Of("Heavy · 14 t"), ReportCell.Num(112, "112"), ReportCell.Num(15_920, "15,920 km"),
                ReportCell.Num(3_912_400, "3,912,400"), ReportCell.Num(3, "3"),
            ])],
            new ReportRow([
                ReportCell.Of("Total"), ReportCell.Num(186, "186"), ReportCell.Num(21_480, "21,480 km"),
                ReportCell.Num(5_840_000, "5,840,000"), ReportCell.Num(7, "7"),
            ])));

    [Fact]
    public void Subtitle_SaysWhenWhoAndScope() =>
        Assert.Equal("Generated 17 Dec 2026 at 10:32 by Nimal Perera · all bases, all customers", ReportFiles.Subtitle(Report));

    [Fact]
    public void Pdf_IsAPdfNamedAfterTheReportAndPeriod()
    {
        var file = ReportFiles.Write(Report, ExportFormat.Pdf);

        Assert.Equal("trip-summary_2026-12-01_2026-12-17.pdf", file.FileName);
        Assert.Equal(ReportFiles.PdfContentType, file.ContentType);
        Assert.Equal("%PDF"u8.ToArray(), file.Content[..4]);
    }

    [Fact]
    public void Excel_KeepsTheTitleAndNumbersAsNumbers()
    {
        var file = ReportFiles.Write(Report, ExportFormat.Excel);

        Assert.Equal("trip-summary_2026-12-01_2026-12-17.xlsx", file.FileName);
        using var workbook = new XLWorkbook(new MemoryStream(file.Content));
        var sheet = workbook.Worksheet("Report");
        Assert.Equal("Trip summary · 1 – 17 Dec 2026", sheet.Cell(1, 1).GetString());

        var heavy = sheet.CellsUsed().Single(c => c.GetString() == "Heavy · 14 t");
        Assert.Equal(15_920, sheet.Cell(heavy.Address.RowNumber, 3).GetDouble());
        Assert.Equal(3_912_400, sheet.Cell(heavy.Address.RowNumber, 4).GetDouble());
        Assert.Equal(11, workbook.Worksheet("Chart data").Cell(4, 2).GetDouble());
    }
}
