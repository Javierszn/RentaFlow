using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using RentaFlow.Application;
using RentaFlow.Domain;

namespace RentaFlow.Infrastructure;

public sealed class ChargeReportExporter : IChargeReportExporter
{
    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("es-MX");
    private const string MxnFormat = "\"$\"#,##0.00\" MXN\"";
    private static readonly string[] Headers =
    [
        "Propiedad", "Unidad", "Arrendatario", "RFC", "Periodo", "Vencimiento", "Renta MXN", "Mantenimiento MXN",
        "Mora MXN", "Total MXN", "Pagado MXN", "Saldo MXN", "Estatus", "Último pago", "Concepto", "Descripción"
    ];

    public DocumentDownload Export(ChargeReportFormat format, ChargeFilter filter, string organizationName, string? propertyName,
        ChargeReportView report, DateOnly today, CancellationToken ct)
    {
        var fileName = $"corte-cargos-{Iso(today)}";
        var selection = Describe(filter, propertyName);
        return format switch
        {
            ChargeReportFormat.Csv => new(Csv(report, ct), "text/csv; charset=utf-8", fileName + ".csv"),
            ChargeReportFormat.Xlsx => new(Excel(report, organizationName, selection, ct),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName + ".xlsx"),
            _ => new(new MemoryStream(Pdf(report, organizationName, selection, today, ct)),
                "application/pdf", fileName + ".pdf")
        };
    }

    private static MemoryStream Csv(ChargeReportView report, CancellationToken ct)
    {
        var result = new MemoryStream();
        using (var writer = new StreamWriter(result, new UTF8Encoding(true), leaveOpen: true) { NewLine = "\r\n" })
        {
            writer.WriteLine(string.Join(',', Headers));
            foreach (var row in report.Rows)
            {
                ct.ThrowIfCancellationRequested();
                writer.WriteLine(string.Join(',', CsvText.Escape(row.PropertyName), CsvText.Escape(row.UnitCode),
                    CsvText.Escape(row.LeaseTenantName), CsvText.Escape(row.Rfc), row.BillingPeriod, Iso(row.DueDate),
                    InvariantAmount(row.BaseRentAmount), InvariantAmount(row.MaintenanceAmount),
                    InvariantAmount(row.LateFeeAmount), InvariantAmount(row.TotalAmount), InvariantAmount(row.PaidAmount),
                    InvariantAmount(row.BalanceRemaining), CsvText.Escape(BillingLabels.Status(row.Status)),
                    row.LastPaymentAt is { } paid ? BusinessCalendar.LocalTime(paid).ToString("O", CultureInfo.InvariantCulture) : "",
                    CsvText.Escape(row.Concept), CsvText.Escape(row.Description ?? "")));
            }
        }
        result.Position = 0;
        return result;
    }

    private static MemoryStream Excel(ChargeReportView report, string organization, string selection, CancellationToken ct)
    {
        using var workbook = new XLWorkbook();
        var summary = workbook.AddWorksheet("Resumen");
        summary.Cell(1, 1).Value = organization;
        summary.Cell(1, 1).Style.Font.Bold = true;
        summary.Cell(2, 1).Value = selection;
        summary.Range("A2:F2").Merge();
        summary.Row(2).Height = 30;
        summary.Cell(2, 1).Style.Alignment.WrapText = true;
        summary.Cell(4, 1).Value = "Cargos";
        summary.Cell(4, 2).Value = report.Summary.TotalCharges;
        var totals = Totals(report);
        for (var i = 0; i < totals.Length; i++)
        {
            summary.Cell(i + 5, 1).Value = totals[i].Label;
            summary.Cell(i + 5, 2).Value = (double)totals[i].Amount;
            summary.Cell(i + 5, 2).Style.NumberFormat.Format = MxnFormat;
        }
        summary.Column(1).Width = 31;
        summary.Columns(2, 6).Width = 19;

        var detail = workbook.AddWorksheet("Detalle");
        detail.SheetView.FreezeRows(1);
        for (var column = 0; column < Headers.Length; column++)
            detail.Cell(1, column + 1).Value = Headers[column];
        var heading = detail.Range(1, 1, 1, Headers.Length);
        heading.Style.Font.Bold = true;
        heading.Style.Font.FontColor = XLColor.White;
        heading.Style.Fill.BackgroundColor = XLColor.FromHtml("#174437");

        var rowNumber = 2;
        foreach (var row in report.Rows)
        {
            ct.ThrowIfCancellationRequested();
            detail.Cell(rowNumber, 1).Value = row.PropertyName;
            detail.Cell(rowNumber, 2).Value = row.UnitCode;
            detail.Cell(rowNumber, 3).Value = row.LeaseTenantName;
            detail.Cell(rowNumber, 4).Value = row.Rfc;
            detail.Cell(rowNumber, 5).Value = row.BillingPeriod;
            detail.Cell(rowNumber, 6).Value = row.DueDate.ToDateTime(TimeOnly.MinValue);
            detail.Cell(rowNumber, 7).Value = (double)row.BaseRentAmount;
            detail.Cell(rowNumber, 8).Value = (double)row.MaintenanceAmount;
            detail.Cell(rowNumber, 9).Value = (double)row.LateFeeAmount;
            detail.Cell(rowNumber, 10).Value = (double)row.TotalAmount;
            detail.Cell(rowNumber, 11).Value = (double)row.PaidAmount;
            detail.Cell(rowNumber, 12).Value = (double)row.BalanceRemaining;
            detail.Cell(rowNumber, 13).Value = BillingLabels.Status(row.Status);
            if (row.LastPaymentAt is { } paid)
                detail.Cell(rowNumber, 14).Value = BusinessCalendar.LocalTime(paid).DateTime;
            detail.Cell(rowNumber, 15).Value = row.Concept;
            detail.Cell(rowNumber, 16).Value = row.Description ?? "";
            rowNumber++;
        }

        detail.Range(1, 1, rowNumber - 1, Headers.Length).SetAutoFilter();
        detail.Cell(rowNumber, 1).Value = "Totales";
        detail.Cell(rowNumber, 7).Value = (double)report.Rows.Sum(x => x.BaseRentAmount);
        detail.Cell(rowNumber, 8).Value = (double)report.Rows.Sum(x => x.MaintenanceAmount);
        detail.Cell(rowNumber, 9).Value = (double)report.Rows.Sum(x => x.LateFeeAmount);
        detail.Cell(rowNumber, 10).Value = (double)report.Summary.ExpectedTotal;
        detail.Cell(rowNumber, 11).Value = (double)report.Summary.CollectedTotal;
        detail.Cell(rowNumber, 12).Value = (double)report.Summary.PendingBalance;
        detail.Range(rowNumber, 1, rowNumber, Headers.Length).Style.Font.Bold = true;
        detail.Columns(7, 12).Style.NumberFormat.Format = MxnFormat;
        detail.Column(6).Style.NumberFormat.Format = "dd/mm/yyyy";
        detail.Column(14).Style.NumberFormat.Format = "dd/mm/yyyy hh:mm";
        detail.Columns(1, Headers.Length).Width = 19;
        detail.Column(1).Width = 29;
        detail.Column(3).Width = 37;

        var result = new MemoryStream();
        workbook.SaveAs(result);
        result.Position = 0;
        return result;
    }

    private static byte[] Pdf(ChargeReportView report, string organization, string selection, DateOnly today, CancellationToken ct) =>
        Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4.Landscape());
            page.Margin(26);
            page.DefaultTextStyle(style => style.FontSize(8));
            page.Header().PaddingBottom(12).Column(column =>
            {
                column.Spacing(4);
                column.Item().Text("Corte ejecutivo de cobranza").FontSize(21).Bold().FontColor("#174437");
                column.Item().Text($"{organization} · {Iso(today)} · {report.Summary.TotalCharges} cargos").FontSize(10);
                column.Item().Text(selection).FontSize(9);
                column.Item().Text(string.Join("   ·   ", Totals(report).Select(x => $"{x.Label} {Peso(x.Amount)}"))).SemiBold();
            });
            page.Content().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn(1.55f);
                    columns.RelativeColumn(1.8f);
                    columns.RelativeColumn(1.15f);
                    columns.RelativeColumn(1.1f);
                    columns.RelativeColumn();
                    columns.RelativeColumn();
                    columns.RelativeColumn();
                    columns.RelativeColumn(1.2f);
                    columns.RelativeColumn(1.1f);
                });
                table.Header(header =>
                {
                    foreach (var label in new[] { "Propiedad / Unidad", "Arrendatario / RFC", "Periodo / Vence",
                        "Renta / Mant. / Mora", "Total", "Pagado", "Saldo", "Estatus", "Último pago" })
                        header.Cell().Background("#eaf5ed").Padding(4).Text(label).SemiBold();
                });
                foreach (var row in report.Rows)
                {
                    ct.ThrowIfCancellationRequested();
                    table.Cell().Element(Cell).Text(row.PropertyName + "\n" + row.UnitCode + "\n" + row.Concept);
                    table.Cell().Element(Cell).Text(row.LeaseTenantName + "\n" + row.Rfc);
                    table.Cell().Element(Cell).Text(row.BillingPeriod + "\n" + Iso(row.DueDate));
                    table.Cell().Element(Cell).AlignRight()
                        .Text(string.Join("\n", Peso(row.BaseRentAmount), Peso(row.MaintenanceAmount), Peso(row.LateFeeAmount)));
                    table.Cell().Element(Cell).AlignRight().Text(Peso(row.TotalAmount));
                    table.Cell().Element(Cell).AlignRight().Text(Peso(row.PaidAmount));
                    table.Cell().Element(Cell).AlignRight().Text(Peso(row.BalanceRemaining));
                    table.Cell().Element(Cell).Text(BillingLabels.Status(row.Status));
                    table.Cell().Element(Cell).Text(row.LastPaymentAt is { } paid
                        ? BusinessCalendar.LocalTime(paid).ToString("dd/MM/yyyy", Culture) : "—");
                }
                if (report.Rows.Count == 0)
                    table.Cell().ColumnSpan(9).Padding(6).Text("Sin cargos para los filtros seleccionados.");
            });
            page.Footer().PaddingTop(8).AlignRight().Text(text =>
            {
                text.Span("MXN · Página ");
                text.CurrentPageNumber();
            });
        })).GeneratePdf();

    private static IContainer Cell(IContainer cell) => cell.BorderBottom(1).BorderColor("#e3ebe5").Padding(4);

    private static (string Label, decimal Amount)[] Totals(ChargeReportView report)
    {
        var summary = report.Summary;
        (string Label, decimal Amount)[] totals = [("Esperado", summary.ExpectedTotal), ("Cobrado", summary.CollectedTotal),
            ("Saldo pendiente", summary.PendingBalance), ("Vencido", summary.OverdueBalance)];
        return report.ExpensesTotal is { } expenses && report.NetIncome is { } net
            ? [.. totals, ("Gastos", expenses), ("Utilidad neta", net)] : totals;
    }

    private static string Describe(ChargeFilter filter, string? property)
    {
        var field = filter.DateField switch
        {
            ChargeDateField.PaidAt => "Último pago",
            ChargeDateField.BillingPeriod => "Inicio del periodo",
            _ => "Vencimiento"
        };
        var dates = (filter.From, filter.To) switch
        {
            ({ } from, { } to) => $"{Iso(from)} a {Iso(to)}",
            ({ } from, null) => $"Desde {Iso(from)}",
            (null, { } to) => $"Hasta {Iso(to)}",
            _ => "Histórico completo"
        };
        var status = filter.Status is { } selected ? BillingLabels.Status(selected) : "Todos los estatus";
        return $"{field} · {dates} · {property ?? "Todas las propiedades"} · {status}";
    }

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string InvariantAmount(decimal amount) => amount.ToString("F2", CultureInfo.InvariantCulture);
    private static string Peso(decimal amount) => amount.ToString("C2", Culture);
}

internal static class BillingLabels
{
    public static string Status(ChargeStatus status) => status switch
    {
        ChargeStatus.Pending => "Pendiente",
        ChargeStatus.UnderReview => "En revisión",
        ChargeStatus.Paid => "Pagado",
        ChargeStatus.Rejected => "Rechazado",
        ChargeStatus.Overdue => "Vencido",
        ChargeStatus.PartiallyPaid => "Abono parcial",
        _ => status.ToString()
    };

    public static string Method(PaymentMethod method) => method switch
    {
        PaymentMethod.Transfer => "Transferencia",
        PaymentMethod.Cash => "Efectivo",
        PaymentMethod.Card => "Tarjeta",
        PaymentMethod.Check => "Cheque",
        _ => method.ToString()
    };
}

