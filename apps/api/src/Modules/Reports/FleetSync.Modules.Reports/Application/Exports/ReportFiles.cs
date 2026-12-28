using System.Globalization;
using ClosedXML.Excel;
using FleetSync.Modules.Reports.Application.Common;
using FleetSync.Modules.Reports.Domain;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace FleetSync.Modules.Reports.Application.Exports;

/// <summary>A report written as a file.</summary>
internal sealed record ReportFile(string FileName, string ContentType, byte[] Content);

/// <summary>
/// Writes a <see cref="ReportResponse"/> as PDF (QuestPDF, Community licence) or Excel (ClosedXML), with the same
/// numbers the page shows (reports-plan.md §2).
/// </summary>
internal static class ReportFiles
{
    public const string PdfContentType = "application/pdf";
    public const string ExcelContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    // FleetSync colours (Figma "FMS Colours"): text, muted, border, accent, background.
    private const string Text = "#111827";
    private const string Muted = "#6B7280";
    private const string Border = "#E3E6EB";
    private const string Accent = "#4F46E5";
    private const string Canvas = "#F4F5F7";

    static ReportFiles()
    {
        // Free for individuals, students and organisations under USD 1M revenue (questpdf.com/license).
        QuestPDF.Settings.License = LicenseType.Community;
        // Use a fallback glyph instead of failing on a character the font lacks.
        QuestPDF.Settings.ThrowOnMissingTextGlyphs = false;
    }

    public static ReportFile Write(ReportResponse report, ExportFormat format)
    {
        var baseName = $"{report.Type}_{report.From:yyyy-MM-dd}_{report.To:yyyy-MM-dd}";
        return format == ExportFormat.Pdf
            ? new ReportFile($"{baseName}.pdf", PdfContentType, Pdf(report))
            : new ReportFile($"{baseName}.xlsx", ExcelContentType, Excel(report));
    }

    /// <summary>"Generated 17 Dec 2026 at 10:32 by Nimal Perera · all bases, all customers".</summary>
    public static string Subtitle(ReportResponse report) =>
        $"Generated {LocalTime.DayOf(report.GeneratedAt).ToString("d MMM yyyy", CultureInfo.InvariantCulture)} at " +
        $"{LocalTime.TimeOf(report.GeneratedAt)} by {report.GeneratedBy} · {report.Scope}";

    public static string Title(ReportResponse report) => $"{report.Title} · {report.PeriodLabel}";

    // ---- PDF -------------------------------------------------------------------------------------------------------

    private static byte[] Pdf(ReportResponse report) =>
        Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(36);
            page.DefaultTextStyle(style => style.FontSize(10).FontColor(Text));

            page.Header().Column(header =>
            {
                header.Item().Text("FleetSync · Operational report").FontSize(9).FontColor(Muted);
                header.Item().PaddingTop(4).Text(Title(report)).FontSize(18).SemiBold();
                header.Item().PaddingTop(2).Text(Subtitle(report)).FontSize(9).FontColor(Muted);
                if (report.ScopeNote is { } note)
                {
                    header.Item().PaddingTop(2).Text(note).FontSize(9).FontColor(Muted).Italic();
                }
            });

            page.Content().PaddingTop(16).Column(content =>
            {
                content.Spacing(18);

                content.Item().Row(row =>
                {
                    row.Spacing(8);
                    foreach (var stat in report.Stats)
                    {
                        row.RelativeItem().Background(Canvas).Padding(10).Column(card =>
                        {
                            card.Item().Text(stat.Label).FontSize(8).FontColor(Muted);
                            card.Item().PaddingTop(2).Text(stat.Value).FontSize(14).SemiBold();
                            card.Item().PaddingTop(2).Text(stat.Note).FontSize(8).FontColor(Muted);
                        });
                    }
                });

                content.Item().Column(chart =>
                {
                    chart.Item().Text(report.Chart.Title).FontSize(11).SemiBold();
                    var bars = report.Chart.Bars;
                    var max = bars.Count == 0 ? 0m : bars.Max(b => b.Value);
                    chart.Item().PaddingTop(8).Height(110).Row(row =>
                    {
                        row.Spacing(bars.Count > 20 ? 1 : 3);
                        foreach (var bar in bars)
                        {
                            var height = max <= 0 ? 0f : (float)(bar.Value / max) * 90f;
                            row.RelativeItem().AlignBottom().Column(column =>
                            {
                                if (bars.Count <= 31)
                                {
                                    column.Item().AlignCenter().Text(Number(bar.Value)).FontSize(6).FontColor(Muted);
                                }

                                column.Item().Height(Math.Max(height, 0.5f)).Background(bar.Value > 0 ? Accent : Border);
                            });
                        }
                    });
                    chart.Item().PaddingTop(2).Row(row =>
                    {
                        row.Spacing(bars.Count > 20 ? 1 : 3);
                        foreach (var bar in bars)
                        {
                            row.RelativeItem().AlignCenter().Text(bar.Label).FontSize(bars.Count > 20 ? 5 : 7).FontColor(Muted);
                        }
                    });
                });

                content.Item().Table(table =>
                {
                    var columns = report.Table.Columns;
                    table.ColumnsDefinition(definition =>
                    {
                        definition.RelativeColumn(2);
                        for (var i = 1; i < columns.Count; i++)
                        {
                            definition.RelativeColumn();
                        }
                    });

                    table.Header(header =>
                    {
                        for (var i = 0; i < columns.Count; i++)
                        {
                            var cell = header.Cell().Background(Canvas).BorderBottom(1).BorderColor(Border).PaddingVertical(5).PaddingHorizontal(6);
                            (i == 0 ? cell.AlignLeft() : cell.AlignRight()).Text(columns[i]).FontSize(8).FontColor(Muted);
                        }
                    });

                    foreach (var row in report.Table.Rows)
                    {
                        TableRow(table, row, bold: false);
                    }

                    if (report.Table.Total is { } total)
                    {
                        TableRow(table, total, bold: true);
                    }
                });

                if (report.Table.Rows.Count == 0)
                {
                    content.Item().Text("Nothing to show for this period.").FontColor(Muted);
                }
            });

            page.Footer().AlignRight().Text(text =>
            {
                text.DefaultTextStyle(style => style.FontSize(8).FontColor(Muted));
                text.Span("Page ");
                text.CurrentPageNumber();
                text.Span(" of ");
                text.TotalPages();
            });
        })).GeneratePdf();

    private static void TableRow(TableDescriptor table, ReportRow row, bool bold)
    {
        for (var i = 0; i < row.Cells.Count; i++)
        {
            var cell = table.Cell().BorderBottom(1).BorderColor(Border).PaddingVertical(5).PaddingHorizontal(6);
            var text = (i == 0 ? cell.AlignLeft() : cell.AlignRight()).Text(row.Cells[i].Text);
            if (bold)
            {
                text.SemiBold();
            }
        }
    }

    private static string Number(decimal value) => value.ToString("#,0.#", CultureInfo.InvariantCulture);

    // ---- Excel -----------------------------------------------------------------------------------------------------

    private static byte[] Excel(ReportResponse report)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Report");

        sheet.Cell(1, 1).Value = Title(report);
        sheet.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(14);
        sheet.Cell(2, 1).Value = Subtitle(report);
        sheet.Cell(2, 1).Style.Font.SetFontColor(XLColor.Gray);
        var line = 3;
        if (report.ScopeNote is { } note)
        {
            sheet.Cell(line, 1).Value = note;
            sheet.Cell(line, 1).Style.Font.SetItalic();
            line++;
        }

        line++;
        sheet.Cell(line, 1).Value = "Summary";
        sheet.Cell(line, 1).Style.Font.SetBold();
        line++;
        foreach (var stat in report.Stats)
        {
            sheet.Cell(line, 1).Value = stat.Label;
            sheet.Cell(line, 2).Value = stat.Value;
            sheet.Cell(line, 3).Value = stat.Note;
            sheet.Cell(line, 3).Style.Font.SetFontColor(XLColor.Gray);
            line++;
        }

        line++;
        var headerRow = line;
        for (var i = 0; i < report.Table.Columns.Count; i++)
        {
            var cell = sheet.Cell(headerRow, i + 1);
            cell.Value = report.Table.Columns[i];
            cell.Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml(Canvas));
            if (i > 0)
            {
                cell.Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);
            }
        }

        line++;
        foreach (var row in report.Table.Rows)
        {
            WriteRow(sheet, line++, row, bold: false);
        }

        if (report.Table.Total is { } total)
        {
            WriteRow(sheet, line++, total, bold: true);
        }

        sheet.Columns().AdjustToContents(headerRow, line);
        sheet.Column(1).Width = Math.Max(sheet.Column(1).Width, 24);

        var chart = workbook.Worksheets.Add("Chart data");
        chart.Cell(1, 1).Value = report.Chart.Title;
        chart.Cell(1, 1).Style.Font.SetBold();
        chart.Cell(2, 1).Value = "Label";
        chart.Cell(2, 2).Value = report.Chart.Unit;
        chart.Range(2, 1, 2, 2).Style.Font.SetBold();
        for (var i = 0; i < report.Chart.Bars.Count; i++)
        {
            chart.Cell(i + 3, 1).Value = report.Chart.Bars[i].Label;
            chart.Cell(i + 3, 2).Value = report.Chart.Bars[i].Value;
        }

        chart.Columns().AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    /// <summary>Numbers stay numbers (so the sheet can sum them); "1,240 km" keeps its unit as a number format.</summary>
    private static void WriteRow(IXLWorksheet sheet, int line, ReportRow row, bool bold)
    {
        for (var i = 0; i < row.Cells.Count; i++)
        {
            var source = row.Cells[i];
            var cell = sheet.Cell(line, i + 1);
            if (source.Number is { } number)
            {
                cell.Value = number;
                cell.Style.NumberFormat.Format = source.Text.EndsWith(" km", StringComparison.Ordinal) ? "#,##0 \"km\"" : "#,##0";
            }
            else
            {
                cell.Value = source.Text;
                if (i > 0)
                {
                    cell.Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);
                }
            }

            if (bold)
            {
                cell.Style.Font.SetBold();
            }
        }
    }
}
