using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using RentaFlow.Domain;

namespace RentaFlow.Application;

public enum AssistantMode { Local, Connected }
public enum AssistantIntent { Unknown, Debts, Expirations, ClosedContracts, Finance, AvailableUnits, Reminder }
public sealed record AssistantMetric(string Label, decimal Value, string Unit = "MXN");
public sealed record AssistantRow(string Label, string Detail, decimal? Amount = null, DateOnly? Date = null);
public sealed record AssistantReply(AssistantMode Mode, string Title, string Message, IReadOnlyList<AssistantMetric> Metrics,
    IReadOnlyList<AssistantRow> Rows, string? Draft = null, string? ActionPath = null);

public interface IAssistantService
{
    Task<Result<AssistantReply>> AskAsync(string question, CancellationToken ct);
}

public sealed class LocalAssistant(IAppData data, ReportingService reports, IBusinessClock clock)
{
    private const int RowLimit = 20;
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-MX");
    public Task<Result<AssistantReply>> AnswerAsync(string question, AssistantIntent intent, CancellationToken ct)
    {
        var normalized = Normalize(question);
        var today = clock.Today;
        var month = BillingMonth.From(today);
        if (normalized.Contains("mes pasado", StringComparison.Ordinal))
            month = month.AddMonths(-1);
        foreach (var token in normalized.Split([' ', ',', '?', '¿', '.', ':'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (BillingMonth.TryParse(token, out var requested))
            {
                month = requested;
                break;
            }
        }

        var days = Has(normalized, "60", "sesenta") ? 60 : 30;
        return intent switch
        {
            AssistantIntent.Reminder => DebtsAsync(month, today, overdueOnly: false, reminder: true, ct),
            AssistantIntent.Expirations => ContractDatesAsync(today, days, closed: false, ct),
            AssistantIntent.ClosedContracts => ContractDatesAsync(today, days, closed: true, ct),
            AssistantIntent.AvailableUnits => AvailableAsync(ct),
            AssistantIntent.Finance => FinanceAsync(month, ct),
            AssistantIntent.Debts => DebtsAsync(month, today,
                overdueOnly: Has(normalized, "vencid", "moros", "atrasad"), reminder: false, ct),
            _ => Task.FromResult<Result<AssistantReply>>(new AssistantReply(AssistantMode.Local, "¿Qué quieres consultar?",
                "Prueba con saldos del mes, contratos por vencer o cerrados, ingresos y gastos, unidades disponibles o un recordatorio de cobro.", [], []))
        };
    }

    private async Task<Result<AssistantReply>> DebtsAsync(BillingMonth month, DateOnly today, bool overdueOnly, bool reminder,
        CancellationToken ct)
    {
        var report = await reports.ChargesAsync(new ChargeFilter(month.FirstDay, month.LastDay, ChargeDateField.BillingPeriod,
            null, null), null, ct);
        if (!report.Succeeded)
            return report.Error!;
        var unpaid = report.Value.Rows.Where(x => x.BalanceRemaining > 0 && (!overdueOnly || x.DueDate < today))
            .OrderBy(x => x.DueDate).ThenBy(x => x.LeaseTenantName).ToArray();
        var rows = unpaid.Take(RowLimit).Select(x => new AssistantRow(x.LeaseTenantName,
            $"{x.PropertyName} · {x.UnitCode} · {x.Concept}", x.BalanceRemaining, x.DueDate)).ToArray();
        var draft = reminder
            ? $"Hola [Nombre], te recordamos que el cargo de [Concepto] de la unidad [Unidad] para {month} tiene un saldo de " +
              "[Saldo] MXN y vence el [Fecha]. Si ya realizaste el pago, por favor comparte tu comprobante en RentaFlow. Gracias."
            : null;
        var title = reminder ? "Recordatorio de cobro" : overdueOnly ? $"Cartera vencida · {month}" : $"Saldos pendientes · {month}";
        return new AssistantReply(AssistantMode.Local, title, unpaid.Length == 0 ? "No hay cargos pendientes en este periodo."
            : $"Se muestran {rows.Length} de {unpaid.Length} cargos, ordenados por vencimiento.",
            [new("Saldo pendiente", unpaid.Sum(x => x.BalanceRemaining)), new("Cargos", unpaid.Length, "Count")],
            rows, draft, "/billing");
    }

    private async Task<Result<AssistantReply>> FinanceAsync(BillingMonth month, CancellationToken ct)
    {
        var dashboard = await reports.DashboardAsync(month, null, ct);
        if (!dashboard.Succeeded)
            return dashboard.Error!;
        var value = dashboard.Value;
        var metrics = new List<AssistantMetric>
        {
            new("Ingreso esperado", value.ExpectedMonthlyIncome),
            new("Cobrado", value.CollectedAmount), new("Cartera vencida", value.OverdueBalance)
        };
        if (value.ExpensesTotal is { } spent && value.NetIncome is { } net)
        {
            metrics.Add(new("Gastos", spent));
            metrics.Add(new("Utilidad neta", net));
        }
        return new AssistantReply(AssistantMode.Local, $"Resumen financiero · {month}",
            "El cobrado incluye los pagos y abonos acumulados de los cargos del periodo.", metrics, [], ActionPath: "/reports");
    }

    private async Task<Result<AssistantReply>> ContractDatesAsync(DateOnly today, int days, bool closed, CancellationToken ct)
    {
        var from = today.AddDays(-days);
        var to = today.AddDays(days);
        var contracts = data.Query<Contract>();
        contracts = closed
            ? contracts.Where(x => (x.Status == ContractStatus.Expired || x.Status == ContractStatus.Terminated) &&
                (x.TerminatedOn ?? x.EndDate) >= from && (x.TerminatedOn ?? x.EndDate) <= today)
            : contracts.Where(x => x.StartDate <= today && (x.TerminatedOn ?? x.EndDate) >= today &&
                (x.TerminatedOn ?? x.EndDate) <= to &&
                (x.Status != ContractStatus.Terminated || x.TerminatedOn > today));
        var query =
            from contract in contracts
            join unit in data.Query<Unit>() on contract.UnitId equals unit.Id
            join property in data.Query<Property>() on unit.PropertyId equals property.Id
            join tenant in data.Query<LeaseTenant>() on contract.LeaseTenantId equals tenant.Id
            select new { contract.Id, contract.Status, tenant.BusinessName, property.Name, unit.Code, End = contract.TerminatedOn ?? contract.EndDate };
        var found = await data.ListAsync((closed ? query.OrderByDescending(x => x.End) : query.OrderBy(x => x.End))
            .ThenBy(x => x.Id), ct);
        var rows = found.Take(RowLimit).Select(x => new AssistantRow(x.BusinessName,
            $"{x.Name} · {x.Code}" + (closed ? x.Status == ContractStatus.Expired ? " · Vencido" : " · Terminado" : ""), Date: x.End)).ToArray();
        var title = closed ? $"Contratos vencidos o terminados · Últimos {days} días" : $"Contratos por vencer · {days} días";
        return new AssistantReply(AssistantMode.Local, title,
            $"Se muestran {rows.Length} de {found.Count} contratos, ordenados por fecha de término.",
            [new("Contratos", found.Count, "Count")], rows, ActionPath: "/contracts");
    }

    private async Task<Result<AssistantReply>> AvailableAsync(CancellationToken ct)
    {
        var units = await data.ListAsync(
            from unit in data.Query<Unit>()
            join property in data.Query<Property>() on unit.PropertyId equals property.Id
            where unit.Status == UnitStatus.Available && property.IsActive
            orderby property.Name, unit.Code, unit.Id
            select new { property.Name, unit.Code, unit.Floor, unit.BaseMonthlyRent }, ct);
        var rows = units.Take(RowLimit).Select(x =>
            new AssistantRow(x.Code, $"{x.Name} · Piso {x.Floor.ToString(Spanish)}", x.BaseMonthlyRent)).ToArray();
        return new AssistantReply(AssistantMode.Local, "Unidades disponibles",
            $"Se muestran {rows.Length} de {units.Count} unidades disponibles en propiedades activas.",
            [new("Unidades", units.Count, "Count")], rows, ActionPath: "/properties");
    }

    public static AssistantIntent Classify(string question)
    {
        var text = Normalize(question);
        if (Has(text, "recordatorio", "redact", "mensaje de cobro")) return AssistantIntent.Reminder;
        if (Has(text, "contrat", "arrendamiento"))
        {
            if (Has(text, "por vencer", "por expirar", "por terminar", "por caducar", "por acabar", "a punto de", "proxim",
                    "van a", "va a", "vencera", "expirara", "terminara", "caducara", "acabara", "finalizara"))
                return AssistantIntent.Expirations;
            if (Has(text, "acabo", "acabaron", "acabad", "termino", "terminaron", "terminad", "caduco", "caducaron",
                    "caducad", "vencio", "vencieron",
                    "vencid", "expiro", "expiraron", "expirad", "finalizo", "finalizaron", "finalizad", "cerrad"))
                return AssistantIntent.ClosedContracts;
            if (Has(text, "venc", "expir", "renov", "termin", "caduc", "acab", "finaliz"))
                return AssistantIntent.Expirations;
        }
        if (Regex.IsMatch(text.Trim().Trim('¿', '?', '¡', '!', '.'),
                "^(?:(?:cuales|cuantos|que)\\s+)?(?:ya\\s+)?(?:terminaron|caducad[oa]s?|expiraron|se acab(?:o|aron))$",
                RegexOptions.CultureInvariant))
            return AssistantIntent.ClosedContracts;
        if (Has(text, "disponibl", "desocupad", "vacante")) return AssistantIntent.AvailableUnits;
        if (Has(text, "financ", "ingreso", "gasto", "utilidad", "egreso", "cobrado")) return AssistantIntent.Finance;
        if (Has(text, "debe", "saldo", "cartera", "pendient", "moros", "vencid", "atrasad", "adeud")) return AssistantIntent.Debts;
        return Has(text, "resumen") ? AssistantIntent.Finance : AssistantIntent.Unknown;
    }

    private static bool Has(string text, params string[] fragments) =>
        fragments.Any(fragment => text.Contains(fragment, StringComparison.Ordinal));

    private static string Normalize(string text) =>
        string.Concat(text.ToLowerInvariant().Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));
}

