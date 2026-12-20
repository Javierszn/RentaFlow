using System.Text.RegularExpressions;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using RentaFlow.Application;
using RentaFlow.Domain;
using RentaFlow.Infrastructure.Persistence;

namespace RentaFlow.Infrastructure;

public sealed class DatabaseSettings
{
    public bool ApplyMigrations { get; init; }
    public bool SeedDemo { get; init; }
    public BootstrapSettings? Bootstrap { get; init; }
}

public sealed class BootstrapSettings
{
    public Guid OrganizationId { get; init; }
    public string Name { get; init; } = "";
    public string TaxId { get; init; } = "";
    public string AdminName { get; init; } = "";
    public string AdminEmail { get; init; } = "";
    public string AdminPassword { get; init; } = "";
}

public sealed class DbInitializer(RentaFlowDbContext db, TenantScope scope, IBusinessClock clock,
    IPasswordHasher passwords, IFileStorageService files, IPacBillingService pac, IReceiptPdfService pdf)
{
    public static readonly Guid DemoOrganizationId = Guid.Parse("d92f079a-5fd9-4c11-8b29-b5828c391843");

    public async Task BootstrapAsync(BootstrapSettings input, CancellationToken ct)
    {
        if (input.OrganizationId == Guid.Empty || input.OrganizationId == DemoOrganizationId ||
            !ValidLength(input.Name, 200) || !ValidLength(input.AdminName, 150) ||
            !Regex.IsMatch(input.TaxId, InputRules.RfcPattern) ||
            !(await new UserValidator().ValidateAsync(
                new UserRequest(input.AdminEmail, input.AdminPassword, input.AdminName, UserRole.Admin), ct)).IsValid)
            throw new InvalidOperationException("La configuración Database:Bootstrap es inválida.");

        scope.UseOrganization(input.OrganizationId);
        if (await db.AnyAsync(db.Query<Organization>(), ct))
            return;

        db.Add(new Organization(input.OrganizationId, input.Name.Trim(), input.TaxId, clock.UtcNow));
        db.Add(new User(input.OrganizationId, input.AdminEmail, passwords.Hash(input.AdminPassword), input.AdminName,
            UserRole.Admin, clock.UtcNow));
        await SaveInitializationAsync(ct);
    }

    public async Task SeedDemoAsync(CancellationToken ct)
    {
        var organizationId = DemoOrganizationId;
        scope.UseOrganization(organizationId);
        if (await db.AnyAsync(db.Query<Organization>(), ct))
            return;

        var now = clock.UtcNow;
        var today = clock.Today;
        var month = BillingMonth.From(today);
        var organization = new Organization(organizationId, "Inmobiliaria Potosina Demo S.A. de C.V.", "IPD240101L18", now,
            trackExpenses: true);
        var admin = NewUser("admin@rentaflow.demo", "RentaFlow!Admin2026", "Mariana Torres", UserRole.Admin);
        var accountant = NewUser("contabilidad@rentaflow.demo", "RentaFlow!Contabilidad2026", "José Luis Rangel", UserRole.Accountant);
        var tenantUser1 = NewUser("oficinas@rentaflow.demo", "RentaFlow!Oficinas2026", "Gabriela Medina", UserRole.Tenant);
        var tenantUser2 = NewUser("consultorios@rentaflow.demo", "RentaFlow!Consultorios2026", "Daniela Rivera", UserRole.Tenant);
        var tenant1 = new LeaseTenant(organizationId, tenantUser1.Id, "Soluciones del Altiplano S.A. de C.V.", "SAL2103053H8",
            "601", "G03", tenantUser1.FullName, tenantUser1.Email, "4441230101");
        var tenant2 = new LeaseTenant(organizationId, tenantUser2.Id, "Clínica Lomas Integral S.C.", "CLI2208308X4",
            "601", "G03", tenantUser2.FullName, tenantUser2.Email, "4441230102");
        var tenant3 = new LeaseTenant(organizationId, null, "Arquitectura Tangamanga S.A. de C.V.", "ATA2004147M2",
            "601", "G03", "Carlos Silva", "arquitectura@rentaflow.demo", "4441230103");

        var tower = new Property(organizationId, "Torre Bonadea Corporativo", "Av. Sierra Vista 1305, Lomas 4a Sección",
            "San Luis Potosí", 8);
        var plaza = new Property(organizationId, "Plaza Médica Lomas", "Av. Himalaya 725, Lomas 3a Sección",
            "San Luis Potosí", 3);
        var units = new[]
        {
            NewUnit(tower, "OF-201", 2, 72.50m, 18_500m, 1_950m),
            NewUnit(tower, "OF-402", 4, 116.20m, 28_500m, 2_700m),
            NewUnit(tower, "OF-601", 6, 141m, 32_000m, 3_150m),
            NewUnit(tower, "OF-702", 7, 128m, 31_500m, 3_000m),
            NewUnit(plaza, "LOC-PB1", 0, 58m, 13_800m, 1_300m),
            NewUnit(plaza, "CON-104", 1, 34.60m, 9_400m, 930m),
            NewUnit(plaza, "CON-203", 2, 46m, 11_500m, 1_050m),
            NewUnit(plaza, "CON-302", 3, 51m, 12_800m, 1_140m, true)
        };

        var contracts = new[]
        {
            NewContract(units[0], tenant1, 170, 5, LateFeeType.Percentage, 4m),
            NewContract(units[1], tenant3, 18, 28, LateFeeType.Fixed, 850m),
            NewContract(units[4], tenant1, 235, 1, LateFeeType.Fixed, 650m),
            NewContract(units[5], tenant2, 24, 8, LateFeeType.Percentage, 3.5m),
            NewContract(units[6], tenant2, 286, 12, LateFeeType.Fixed, 550m)
        };

        db.AddRange(organization, admin, accountant, tenantUser1, tenantUser2, tenant1, tenant2, tenant3, tower, plaza);
        db.AddRange(units);
        db.AddRange(contracts);
        db.AddRange(
            new Expense(organizationId, tower.Id, ExpenseCategory.Mantenimiento, "Servicio preventivo de elevadores",
                6800m, month.FirstDay, "MTTO-ELEV", accountant.Id, now),
            new Expense(organizationId, tower.Id, ExpenseCategory.Vigilancia, "Turno nocturno de vigilancia",
                8450m, month.FirstDay.AddDays(Math.Min(today.Day - 1, 4)), "SEG-01", accountant.Id, now),
            new Expense(organizationId, plaza.Id, ExpenseCategory.Limpieza, "Limpieza de áreas comunes",
                3200m, month.FirstDay.AddDays(Math.Min(today.Day - 1, 5)), "LIMP-01", accountant.Id, now),
            new Expense(organizationId, plaza.Id, ExpenseCategory.Servicios, "Alumbrado de estacionamiento",
                1850.50m, month.FirstDay.AddDays(Math.Min(today.Day - 1, 6)), null, accountant.Id, now),
            new Expense(organizationId, null, ExpenseCategory.Impuestos, "Cuota administrativa",
                910m, month.FirstDay.AddDays(Math.Min(today.Day - 1, 8)), null, accountant.Id, now));

        using var sample = new MemoryStream(DemoTransferPdf());
        var proof = await files.SaveAsync(organizationId, sample, FileFormat.Pdf, ct);
        sample.Position = 0;
        var reviewProof = await files.SaveAsync(organizationId, sample, FileFormat.Pdf, ct);

        for (var offset = -5; offset < 0; offset++)
        {
            var historical = new RentCharge(contracts[0], month.AddMonths(offset));
            var paidAt = now.AddMonths(offset);
            historical.SubmitReceipt(proof, paidAt);
            var (payment, _) = historical.ApprovePayment(accountant.Id,
                new PaymentDetails(historical.BalanceRemaining, PaymentMethod.Transfer, paidAt));
            db.Add(payment!);
            db.Add(historical);
        }

        var paid = new RentCharge(contracts[0], month);
        paid.SubmitReceipt(proof, now.AddMinutes(-20));
        var (demoPayment, _) = paid.ApprovePayment(accountant.Id,
            new PaymentDetails(paid.BalanceRemaining, PaymentMethod.Transfer, now.AddMinutes(-5)));
        db.Add(demoPayment!);
        db.Add(paid);

        var underReview = new RentCharge(contracts[3], month);
        underReview.SubmitReceipt(reviewProof, now.AddMinutes(-12));
        db.Add(underReview);

        var pending = new RentCharge(contracts[1], today.Day <= 28 ? month : month.AddMonths(1));
        db.Add(pending);

        var overdue = new RentCharge(contracts[2], today.Day > 1 ? month : month.AddMonths(-1));
        overdue.ApplyLateFee(contracts[2].Terms.CalculateLateFee(overdue.BaseRentAmount), today);
        db.Add(overdue);
        var partial = new RentCharge(contracts[4], month);
        var (advance, _) = partial.RecordPayment(accountant.Id, new PaymentDetails(3_000m, PaymentMethod.Cash, now));
        db.AddRange(partial, advance!);

        var document = new BillingDocument(organization, tenant1, paid, now, [demoPayment!]);
        var stamp = await pac.StampAsync(document, ct);
        using var xml = new MemoryStream(stamp.Xml);
        using var receipt = new MemoryStream(pdf.Generate(document, stamp));
        var xmlKey = await files.SaveAsync(organizationId, xml, FileFormat.Xml, ct);
        var pdfKey = await files.SaveAsync(organizationId, receipt, FileFormat.Pdf, ct);
        var invoice = new Invoice(paid);
        invoice.Request();
        invoice.Stamp(stamp.Uuid, stamp.Series, stamp.Folio, xmlKey, pdfKey, now);
        db.Add(invoice);
        await SaveInitializationAsync(ct);

        User NewUser(string email, string password, string name, UserRole role) =>
            new(organizationId, email, passwords.Hash(password), name, role, now);

        Unit NewUnit(Property property, string code, int floor, decimal area, decimal rent, decimal maintenance, bool repair = false) =>
            new(organizationId, property.Id, code, floor, area, rent, maintenance, repair);

        Contract NewContract(Unit unit, LeaseTenant tenant, int remainingDays, int due, LateFeeType type, decimal fee)
        {
            unit.Occupy();
            return new Contract(organizationId, unit.Id, tenant.Id, month.AddMonths(-7).FirstDay,
                today.AddDays(remainingDays), new LeaseTerms(unit.BaseMonthlyRent, unit.DefaultMaintenanceFee,
                    due, type, fee, unit.BaseMonthlyRent), today);
        }
    }

    private async Task SaveInitializationAsync(CancellationToken ct)
    {
        if (await db.TrySaveAsync(ct))
            return;
        db.ResetTracking();
        if (!await db.AnyAsync(db.Query<Organization>(), ct))
            throw new InvalidOperationException("La inicialización de la organización no se pudo completar.");
    }

    private static bool ValidLength(string value, int max) => value.Trim().Length is > 0 && value.Trim().Length <= max;

    private static byte[] DemoTransferPdf() => Document.Create(container => container.Page(page =>
    {
        page.Size(PageSizes.Letter);
        page.Margin(50);
        page.Content().Column(content =>
        {
            content.Spacing(12);
            content.Item().Text("Comprobante de transferencia de demostración").FontSize(21).Bold();
            content.Item().Text("Inmobiliaria Potosina Demo · San Luis Potosí");
            content.Item().Text("Archivo de muestra para el flujo de revisión de pagos.");
        });
    })).GeneratePdf();
}

