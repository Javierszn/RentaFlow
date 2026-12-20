using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using RentaFlow.Application;
using RentaFlow.Domain;

namespace RentaFlow.Infrastructure;

public sealed class FileStorageSettings
{
    public string Root { get; init; } = "App_Data/files";
}

public sealed class LocalFileStorageService : IFileStorageService
{
    private readonly string root;
    private readonly ILogger<LocalFileStorageService> logger;

    public LocalFileStorageService(IOptions<FileStorageSettings> options, IWebHostEnvironment environment,
        ILogger<LocalFileStorageService> logger)
    {
        root = Path.GetFullPath(options.Value.Root, environment.ContentRootPath);
        var webRoot = Path.GetFullPath(environment.WebRootPath ??
            Path.Combine(environment.ContentRootPath, "wwwroot"));
        var relative = Path.GetRelativePath(webRoot, root);
        if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar,
                StringComparison.Ordinal))
            throw new InvalidOperationException("El volumen de archivos debe estar fuera de wwwroot.");
        this.logger = logger;
    }

    public async Task<string> SaveAsync(Guid organizationId, Stream content, FileFormat format, CancellationToken ct)
    {
        var extension = format switch
        {
            FileFormat.Pdf => ".pdf",
            FileFormat.Jpeg => ".jpg",
            FileFormat.Png => ".png",
            FileFormat.Xml => ".xml",
            _ => throw new ArgumentOutOfRangeException(nameof(format))
        };
        var key = Guid.NewGuid().ToString("N") + extension;
        var path = GetPath(organizationId, key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".part";
        try
        {
            await using (var target = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
                await content.CopyToAsync(target, ct);
            File.Move(temp, path);
            return key;
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    public Task<StoredFile?> OpenAsync(Guid organizationId, string key, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var path = GetPath(organizationId, key);
        try
        {
            var content = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
            var extension = Path.GetExtension(key);
            return Task.FromResult<StoredFile?>(new StoredFile(content, MimeType(extension)!, extension));
        }
        catch (FileNotFoundException) { return Task.FromResult<StoredFile?>(null); }
        catch (DirectoryNotFoundException) { return Task.FromResult<StoredFile?>(null); }
    }

    public Task DeleteAsync(Guid organizationId, string key, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        TryDelete(GetPath(organizationId, key));
        return Task.CompletedTask;
    }

    private string GetPath(Guid organizationId, string key)
    {
        var extension = Path.GetExtension(key);
        if (organizationId == Guid.Empty || MimeType(extension) is null || key.Length != 32 + extension.Length ||
            !Guid.TryParseExact(key.AsSpan(0, 32), "N", out _))
            throw new InvalidOperationException("La clave de archivo no es válida.");
        return Path.Combine(root, organizationId.ToString("N"), key);
    }

    private void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "No se pudo limpiar el archivo temporal {FileName}", Path.GetFileName(path));
        }
    }

    private static string? MimeType(string extension) => extension switch
    {
        ".pdf" => "application/pdf",
        ".jpg" => "image/jpeg",
        ".png" => "image/png",
        ".xml" => "application/xml",
        _ => null
    };
}

public sealed class MexicoClock(TimeProvider timeProvider) : IBusinessClock
{
    public DateTimeOffset UtcNow => timeProvider.GetUtcNow();
    public DateOnly Today => DateOnly.FromDateTime(BusinessCalendar.LocalTime(UtcNow).DateTime);
}

public sealed class WhatsAppNotifications : INotificationService
{
    public string CreateWhatsAppReminder(LeaseTenant tenant, string unitCode, RentCharge charge)
    {
        var phone = tenant.WhatsAppPhone.TrimStart('+');
        if (phone.Length == 10)
            phone = "52" + phone;
        var amount = charge.BalanceRemaining.ToString("N2", CultureInfo.GetCultureInfo("es-MX"));
        var due = charge.DueDate.ToString("dd/MM/yyyy", CultureInfo.GetCultureInfo("es-MX"));
        var message = $"Hola {tenant.ContactName}, te recordamos el pago de {charge.Concept} de la unidad {unitCode} del periodo " +
            $"{BillingMonth.From(charge.BillingPeriod)}. El saldo es de ${amount} MXN, con vencimiento el {due}. " +
            "Si ya realizaste el pago, por favor sube tu comprobante en RentaFlow. Gracias.";
        return $"https://wa.me/{phone}?text={Uri.EscapeDataString(message)}";
    }
}

public sealed class MockPacBillingService : IPacBillingService
{
    public Task<PacStamp> StampAsync(BillingDocument document, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var uuid = Guid.NewGuid();
        var folio = document.Charge.Id.ToString("N").ToUpperInvariant();
        const string series = "DEMO";
        XNamespace cfdi = "http://www.sat.gob.mx/cfd/4";
        XNamespace tfd = "http://www.sat.gob.mx/TimbreFiscalDigital";
        var date = BusinessCalendar.LocalTime(document.IssuedAt)
            .ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
        var amount = document.Charge.TotalAmount.ToString("F2", CultureInfo.InvariantCulture);

        var xml = new XDocument(new XDeclaration("1.0", "utf-8", null),
            new XComment("SIMULACIÓN RentaFlow - Sin validez fiscal. Documento sin sellos ni certificados SAT."),
            new XElement(cfdi + "Comprobante",
                new XAttribute(XNamespace.Xmlns + "cfdi", cfdi),
                new XAttribute(XNamespace.Xmlns + "tfd", tfd),
                new XAttribute("Version", "4.0"), new XAttribute("Serie", series), new XAttribute("Folio", folio),
                new XAttribute("Fecha", date), new XAttribute("Moneda", "MXN"), new XAttribute("SubTotal", amount),
                new XAttribute("Total", amount), new XAttribute("TipoDeComprobante", "I"),
                new XAttribute("Exportacion", "01"), new XAttribute("LugarExpedicion", "78216"),
                new XElement(cfdi + "Emisor", new XAttribute("Rfc", document.Organization.TaxId),
                    new XAttribute("Nombre", document.Organization.Name), new XAttribute("RegimenFiscal", "601")),
                new XElement(cfdi + "Receptor", new XAttribute("Rfc", document.Tenant.Rfc),
                    new XAttribute("Nombre", document.Tenant.BusinessName), new XAttribute("DomicilioFiscalReceptor", "78216"),
                    new XAttribute("RegimenFiscalReceptor", document.Tenant.TaxRegime), new XAttribute("UsoCFDI", document.Tenant.CfdiUse)),
                new XElement(cfdi + "Conceptos", new XElement(cfdi + "Concepto", new XAttribute("ClaveProdServ", "80131500"),
                    new XAttribute("Cantidad", "1"), new XAttribute("ClaveUnidad", "E48"),
                    new XAttribute("Descripcion", $"{document.Charge.Concept} {BillingMonth.From(document.Charge.BillingPeriod)}"),
                    new XAttribute("ValorUnitario", amount), new XAttribute("Importe", amount), new XAttribute("ObjetoImp", "01"))),
                new XElement(cfdi + "Complemento",
                    new XElement(tfd + "TimbreFiscalDigital", new XAttribute("Version", "1.1"),
                        new XAttribute("UUID", uuid.ToString("D").ToUpperInvariant()), new XAttribute("FechaTimbrado", date)))));

        using var bytes = new MemoryStream();
        using (var writer = XmlWriter.Create(bytes, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true }))
            xml.Save(writer);
        return Task.FromResult(new PacStamp(uuid, series, folio, bytes.ToArray()));
    }
}

public sealed class QuestReceiptPdfService : IReceiptPdfService
{
    public byte[] Generate(BillingDocument document, PacStamp? stamp = null)
    {
        var culture = CultureInfo.GetCultureInfo("es-MX");
        string Amount(decimal amount) => amount.ToString("N2", culture) + " MXN";
        var charge = document.Charge;
        var paidAmount = document.Payments.Sum(x => x.Amount);
        return Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.Letter);
            page.Margin(44);
            page.DefaultTextStyle(style => style.FontSize(11));
            page.Header().Column(header =>
            {
                header.Item().Text("Recibo de pago").FontSize(24).SemiBold();
                header.Item().Text(document.Organization.Name);
                header.Item().Text($"RFC {document.Organization.TaxId}");
            });
            page.Content().PaddingTop(28).Column(section =>
            {
                section.Spacing(10);
                section.Item().Text($"Arrendatario: {document.Tenant.BusinessName} ({document.Tenant.Rfc})");
                section.Item().Text($"Periodo: {BillingMonth.From(charge.BillingPeriod)}");
                section.Item().Text($"Referencia: {charge.Id:D}");
                section.Item().Text($"Concepto: {charge.Concept}");
                if (charge.Description is { } description)
                    section.Item().Text(description);
                if (charge.Kind == ChargeKind.MonthlyRent)
                {
                    section.Item().Text($"Renta: {Amount(charge.BaseRentAmount)}");
                    section.Item().Text($"Mantenimiento: {Amount(charge.MaintenanceAmount)}");
                }
                else
                {
                    section.Item().Text($"Importe extraordinario: {Amount(charge.TotalAmount - charge.LateFeeAmount)}");
                }
                section.Item().Text($"Mora: {Amount(charge.LateFeeAmount)}");
                section.Item().Text($"Total del cargo: {Amount(charge.TotalAmount)}");
                section.Item().PaddingTop(6).Text("Desglose de pagos").SemiBold();
                section.Item().Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.RelativeColumn();
                        columns.RelativeColumn();
                        columns.RelativeColumn();
                    });
                    table.Header(header =>
                    {
                        foreach (var label in new[] { "Fecha", "Método", "Importe" })
                            header.Cell().Background("#eaf5ed").Padding(5).Text(label).SemiBold();
                    });
                    foreach (var payment in document.Payments)
                    {
                        table.Cell().Padding(5).Text(BusinessCalendar.LocalTime(payment.PaidAt).ToString("dd/MM/yyyy", culture));
                        table.Cell().Padding(5).Text(BillingLabels.Method(payment.Method));
                        table.Cell().Padding(5).Text(Amount(payment.Amount));
                    }
                });
                section.Item().Text($"Total pagado: {Amount(paidAmount)}").FontSize(16).Bold();
                section.Item().Text($"Saldo pendiente: {Amount(charge.TotalAmount - paidAmount)}").SemiBold();
                if (stamp is not null)
                    section.Item().Text($"Folio simulado {stamp.Series}-{stamp.Folio} · UUID {stamp.Uuid:D}");
            });
            page.Footer().Text("Recibo administrativo. Sin validez como CFDI.").FontSize(9);
        })).GeneratePdf();
    }
}

