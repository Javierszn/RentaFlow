using RentaFlow.Domain;

namespace RentaFlow.Application;

public sealed class ChargeService(IAppData data, LeasingQueries queries, ICurrentUserService current, IBusinessClock clock,
    IFileStorageService files, IPacBillingService pac, IReceiptPdfService pdf, INotificationService notifications)
{
    public const int MaxReceiptBytes = 5 * 1024 * 1024;

    public async Task<IReadOnlyList<ChargeView>> ListAsync(BillingMonth? month, Guid? contractId, Page page, CancellationToken ct)
    {
        var charges = queries.Charges();
        if (month is { } period)
            charges = charges.Where(x => x.BillingPeriod == period.FirstDay);
        if (contractId is { } contract)
            charges = charges.Where(x => x.ContractId == contract);
        var rows = await data.ListAsync(page.Apply(charges.OrderByDescending(x => x.BillingPeriod).ThenBy(x => x.Id)), ct);
        return rows.Select(ChargeView.From).ToArray();
    }

    public async Task<Result<ChargeView>> GetAsync(Guid id, CancellationToken ct)
    {
        var charge = await FindAsync(id, false, ct);
        return charge is null ? Error.NotFound("el cargo") : ChargeView.From(charge);
    }

    public async Task<Result<ChargeView>> SubmitAsync(Guid id, string fileName, long length, Stream source, CancellationToken ct)
    {
        var charge = await FindAsync(id, true, ct);
        if (charge is null)
            return Error.NotFound("el cargo");
        if (!charge.CanSubmitReceipt)
            return Error.Conflict("charge.receipt", "El cargo no admite un comprobante en su estado actual.");

        if (length is < 1 or > MaxReceiptBytes)
            return InvalidReceipt();
        using var checkedContent = new MemoryStream((int)length);
        var buffer = new byte[64 * 1024];
        int read;
        while ((read = await source.ReadAsync(buffer, ct)) > 0)
        {
            if (checkedContent.Length + read > MaxReceiptBytes)
                return InvalidReceipt();
            checkedContent.Write(buffer, 0, read);
        }
        if (checkedContent.Length != length ||
            DetectFormat(fileName, checkedContent.GetBuffer().AsSpan(0, (int)length)) is not { } format)
            return InvalidReceipt();

        checkedContent.Position = 0;
        var key = await files.SaveAsync(charge.OrganizationId, checkedContent, format, ct);
        var error = charge.SubmitReceipt(key, clock.UtcNow);
        if (error is null && await data.TrySaveAsync(ct))
            return ChargeView.From(charge);
        await files.DeleteAsync(charge.OrganizationId, key, CancellationToken.None);
        return error is null ? Error.ConcurrentWrite : Error.Conflict(error);
    }

    public async Task<Result<ChargeView>> ReviewAsync(Guid id, string? rejectionReason, CancellationToken ct)
    {
        var charge = await FindAsync(id, true, ct);
        if (charge is null)
            return Error.NotFound("el cargo");
        if (current.UserId is not { } reviewer || current.Role is not (UserRole.Admin or UserRole.Accountant))
            return new Error("auth.forbidden", "El usuario no puede revisar pagos.", ErrorKind.Forbidden);
        var error = rejectionReason is null ? charge.ApprovePayment(reviewer, clock.UtcNow)
            : charge.RejectPayment(reviewer, rejectionReason);
        if (error is not null)
            return Error.Conflict(error);
        return await data.TrySaveAsync(ct) ? ChargeView.From(charge) : Error.ConcurrentWrite;
    }

    public async Task<Result<DocumentDownload>> GetReceiptAsync(Guid id, CancellationToken ct)
    {
        var charge = await FindAsync(id, false, ct);
        if (charge?.ReceiptFileKey is null)
            return Error.NotFound("el comprobante");
        return await OpenAsync(charge.OrganizationId, charge.ReceiptFileKey, $"comprobante-{charge.Id:N}", ct);
    }

    public async Task<Result<DocumentDownload>> GetPaymentPdfAsync(Guid id, CancellationToken ct)
    {
        var charge = await FindAsync(id, false, ct);
        if (charge is null)
            return Error.NotFound("el cargo");
        if (charge.Status != ChargeStatus.Paid)
            return Error.Conflict("charge.unpaid", "El recibo de pago requiere un cargo pagado.");

        var invoice = await FindInvoiceAsync(charge.Id, ct);
        if (invoice?.PdfFileKey is { } key)
            return await OpenAsync(charge.OrganizationId, key, $"recibo-{charge.Id:N}", ct);

        var document = await BuildDocumentAsync(charge, ct);
        return new DocumentDownload(new MemoryStream(pdf.Generate(document)), "application/pdf", $"recibo-{charge.Id:N}.pdf");
    }

    public async Task<Result<InvoiceView>> IssueInvoiceAsync(Guid id, CancellationToken ct)
    {
        var charge = await FindAsync(id, false, ct);
        if (charge is null)
            return Error.NotFound("el cargo");
        if (charge.Status != ChargeStatus.Paid)
            return Error.Conflict("charge.unpaid", "La factura requiere un cargo pagado.");

        var existing = await FindInvoiceAsync(id, ct);
        if (existing is not null)
            return InvoiceView.From(existing);
        var document = await BuildDocumentAsync(charge, ct);
        var invoice = new Invoice(charge);
        invoice.Request();
        var stamp = await pac.StampAsync(document, ct);
        using var xml = new MemoryStream(stamp.Xml);
        using var receipt = new MemoryStream(pdf.Generate(document, stamp));
        var xmlKey = await files.SaveAsync(charge.OrganizationId, xml, FileFormat.Xml, ct);
        string pdfKey;
        try
        {
            pdfKey = await files.SaveAsync(charge.OrganizationId, receipt, FileFormat.Pdf, ct);
        }
        catch
        {
            await files.DeleteAsync(charge.OrganizationId, xmlKey, CancellationToken.None);
            throw;
        }

        var error = invoice.Stamp(stamp.Uuid, stamp.Series, stamp.Folio, xmlKey, pdfKey, clock.UtcNow);
        if (error is null)
        {
            data.Add(invoice);
            if (await data.TrySaveAsync(ct))
                return InvoiceView.From(invoice);
        }

        await files.DeleteAsync(charge.OrganizationId, xmlKey, CancellationToken.None);
        await files.DeleteAsync(charge.OrganizationId, pdfKey, CancellationToken.None);
        if (error is not null)
            return Error.Conflict(error);

        var winner = await FindInvoiceAsync(id, ct);
        return winner is null ? Error.ConcurrentWrite : InvoiceView.From(winner);
    }

    public async Task<Result<InvoiceView>> GetInvoiceAsync(Guid id, CancellationToken ct)
    {
        if (await FindAsync(id, false, ct) is null)
            return Error.NotFound("la factura");
        var invoice = await FindInvoiceAsync(id, ct);
        return invoice is null ? Error.NotFound("la factura") : InvoiceView.From(invoice);
    }

    public async Task<Result<DocumentDownload>> GetInvoiceXmlAsync(Guid id, CancellationToken ct)
    {
        var charge = await FindAsync(id, false, ct);
        if (charge is null)
            return Error.NotFound("la factura");
        var invoice = await FindInvoiceAsync(id, ct);
        return invoice?.XmlFileKey is { } key
            ? await OpenAsync(charge.OrganizationId, key, $"cfdi-demo-{invoice.Folio}", ct)
            : Error.NotFound("la factura");
    }

    public async Task<Result<string>> WhatsAppAsync(Guid id, CancellationToken ct)
    {
        var charge = await FindAsync(id, false, ct);
        if (charge is null)
            return Error.NotFound("el cargo");
        var tenant = await FindTenantAsync(charge, ct);
        var unitCode = await data.FirstAsync(
            from contract in data.Query<Contract>()
            join unit in data.Query<Unit>() on contract.UnitId equals unit.Id
            where contract.Id == charge.ContractId
            select unit.Code, ct) ?? throw new InvalidOperationException("El cargo perdió su unidad.");
        return notifications.CreateWhatsAppReminder(tenant, unitCode, charge);
    }

    private Task<RentCharge?> FindAsync(Guid id, bool tracked, CancellationToken ct) =>
        data.FirstAsync(queries.Charges(tracked).Where(x => x.Id == id), ct);

    private Task<Invoice?> FindInvoiceAsync(Guid id, CancellationToken ct) =>
        data.FirstAsync(data.Query<Invoice>().Where(x => x.RentChargeId == id), ct);

    private async Task<LeaseTenant> FindTenantAsync(RentCharge charge, CancellationToken ct) =>
        await data.FirstAsync(from contract in data.Query<Contract>()
            join tenant in data.Query<LeaseTenant>() on contract.LeaseTenantId equals tenant.Id
            where contract.Id == charge.ContractId
            select tenant, ct) ?? throw new InvalidOperationException("El cargo perdió su arrendatario.");

    private async Task<BillingDocument> BuildDocumentAsync(RentCharge charge, CancellationToken ct)
    {
        var organization = await data.FirstAsync(data.Query<Organization>(), ct) ??
            throw new InvalidOperationException("El cargo perdió su organización.");
        return new BillingDocument(organization, await FindTenantAsync(charge, ct), charge, clock.UtcNow);
    }

    private async Task<Result<DocumentDownload>> OpenAsync(Guid organizationId, string key, string fileName,
        CancellationToken ct)
    {
        var file = await files.OpenAsync(organizationId, key, ct);
        return file is null ? Error.NotFound("el archivo") : new DocumentDownload(file.Content, file.ContentType,
            fileName + file.Extension);
    }

    private static Error InvalidReceipt() =>
        Error.Invalid("receipt.format", "Envía un comprobante PDF, JPG o PNG de hasta 5 MB con una firma válida.");

    private static FileFormat? DetectFormat(string fileName, ReadOnlySpan<byte> content)
    {
        ReadOnlySpan<byte> png = [137, 80, 78, 71, 13, 10, 26, 10];
        ReadOnlySpan<byte> jpeg = [255, 216, 255];
        return Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".pdf" when content.StartsWith("%PDF-"u8) => FileFormat.Pdf,
            ".jpg" or ".jpeg" when content.StartsWith(jpeg) => FileFormat.Jpeg,
            ".png" when content.StartsWith(png) => FileFormat.Png,
            _ => null
        };
    }
}

