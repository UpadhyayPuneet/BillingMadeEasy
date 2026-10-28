using BillingMadeEasy.Data;

namespace BillingMadeEasy.Web.Features.Sales;

/// <summary>Days past due, in the buckets every receivables report uses.</summary>
public class Ageing
{
    public decimal NotDue { get; init; }
    public decimal Days1to30 { get; init; }
    public decimal Days31to60 { get; init; }
    public decimal Days61to90 { get; init; }
    public decimal Over90 { get; init; }
    public decimal Outstanding { get; init; }

    public decimal Overdue => Outstanding - NotDue;
}

public sealed class CustomerBalance : Ageing
{
    public long PartyId { get; init; }
    public string DisplayName { get; init; } = "";
    public int OpenInvoices { get; init; }
    public int? OldestDays { get; init; }
    public decimal Advances { get; init; }
    public decimal CreditLeft { get; init; }
    public decimal Net { get; init; }
    public DateTime? LastPaymentDate { get; init; }
}

public sealed class ReceivablesTotal : Ageing
{
    public int Customers { get; init; }
}

public sealed record ReceivablesPage(IReadOnlyList<CustomerBalance> Rows, ReceivablesTotal Total);

public sealed class StatementTotals
{
    public decimal Opening { get; init; }
    public decimal Debits { get; init; }
    public decimal Credits { get; init; }
    public decimal Closing { get; init; }
    public DateTime? FirstActivity { get; init; }
}

public sealed class StatementEntry
{
    public DateTime EntryDate { get; init; }
    public string Kind { get; init; } = "";
    public long DocumentId { get; init; }
    public string? DocumentNo { get; init; }
    public string? Particulars { get; init; }
    public decimal Debit { get; init; }
    public decimal Credit { get; init; }
    public decimal Balance { get; init; }

    public string? Link => Kind switch
    {
        "Invoice" or "BillOfSupply" => $"/Sales/Invoices/View/{DocumentId}",
        "Receipt" or "ReceiptReversed" => $"/Sales/Payments/View/{DocumentId}",
        "CreditNote" or "CreditNoteCancelled" or "Refund" or "RefundUndone" => $"/Sales/CreditNotes/View/{DocumentId}",
        _ => null,
    };
}

public sealed class StatementAgeing : Ageing
{
    public decimal Advances { get; init; }
    public decimal CreditLeft { get; init; }
}

public sealed class StatementOpenInvoice
{
    public long SalesInvoiceId { get; init; }
    public string InvoiceNumber { get; init; } = "";
    public DateTime InvoiceDate { get; init; }
    public DateTime? DueDate { get; init; }
    public decimal GrandTotal { get; init; }
    public decimal Balance { get; init; }
    public int? DaysOverdue { get; init; }
}

public sealed record Statement(StatementTotals Totals, IReadOnlyList<StatementEntry> Entries, StatementAgeing Ageing, IReadOnlyList<StatementOpenInvoice> OpenInvoices);

public sealed class ReceivablesStore(IDb db)
{
    private static DateTime D(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);

    public Task<ReceivablesPage> BalancesAsync(long tenantId, string view, string? search, DateOnly today, CancellationToken ct) =>
        db.MultipleAsync("dbo.usp_Customer_Balances", new { TenantId = tenantId, View = view, Search = search, Today = D(today) }, async grid =>
        {
            IReadOnlyList<CustomerBalance> rows = (await grid.ReadAsync<CustomerBalance>()).ToList();
            var total = await grid.ReadSingleAsync<ReceivablesTotal>();
            return new ReceivablesPage(rows, total);
        }, ct);

    public Task<Statement> StatementAsync(long tenantId, long partyId, DateOnly from, DateOnly to, DateOnly today, CancellationToken ct) =>
        db.MultipleAsync("dbo.usp_Customer_Statement",
            new { TenantId = tenantId, PartyId = partyId, From = D(from), To = D(to), Today = D(today) }, async grid =>
            {
                var totals = await grid.ReadSingleAsync<StatementTotals>();
                IReadOnlyList<StatementEntry> entries = (await grid.ReadAsync<StatementEntry>()).ToList();
                var ageing = await grid.ReadSingleAsync<StatementAgeing>();
                IReadOnlyList<StatementOpenInvoice> open = (await grid.ReadAsync<StatementOpenInvoice>()).ToList();
                return new Statement(totals, entries, ageing, open);
            }, ct);
}
