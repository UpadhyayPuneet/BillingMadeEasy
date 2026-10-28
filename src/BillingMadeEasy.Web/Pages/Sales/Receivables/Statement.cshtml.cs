using BillingMadeEasy.Core.Billing;
using BillingMadeEasy.Web.Features.Business;
using BillingMadeEasy.Web.Features.Parties;
using BillingMadeEasy.Web.Features.Sales;
using BillingMadeEasy.Web.Infrastructure.Formatting;
using BillingMadeEasy.Web.Infrastructure.Pages;
using Microsoft.AspNetCore.Mvc;

namespace BillingMadeEasy.Web.Pages.Sales.Receivables;

/// <summary>
/// A customer's statement of account for a period: what they are sent at month end, or when they ask
/// "what do we owe you?". It is read from the invoices, receipts and credit notes themselves.
/// </summary>
public sealed class StatementModel(ReceivablesStore receivables, PartyStore parties, BusinessStore business) : TenantPageModel
{
    [BindProperty(SupportsGet = true)] public long PartyId { get; set; }
    [BindProperty(SupportsGet = true)] public DateOnly? From { get; set; }
    [BindProperty(SupportsGet = true)] public DateOnly? To { get; set; }
    /// <summary>The whole account, from the customer's first transaction.</summary>
    [BindProperty(SupportsGet = true)] public bool All { get; set; }

    public PartyDetail Party { get; private set; } = null!;
    public Statement Statement { get; private set; } = null!;
    public Seller? Seller { get; private set; }
    public DateOnly Today => DateOnly.FromDateTime(When.TodayIst());
    public DateOnly PeriodFrom { get; private set; }
    public DateOnly PeriodTo { get; private set; }
    public string? UpiQr { get; private set; }
    public string? BuyerAddress { get; private set; }
    public string? BuyerGstin { get; private set; }
    public bool CanRecord => Can("Sales.Payment.Record");

    /// <summary>Quick periods: label and dates.</summary>
    public IEnumerable<(string Label, DateOnly From, DateOnly To)> Presets
    {
        get
        {
            int fy = DocumentNumber.FinancialYear(Today);
            var monthStart = new DateOnly(Today.Year, Today.Month, 1);
            yield return ("This financial year", new DateOnly(fy, 4, 1), Today);
            yield return ("This month", monthStart, Today);
            yield return ("Last month", monthStart.AddMonths(-1), monthStart.AddDays(-1));
            yield return ("Last financial year", new DateOnly(fy - 1, 4, 1), new DateOnly(fy, 3, 31));
        }
    }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var party = await parties.GetAsync(TenantId, PartyId, ct);
        if (party is null) return NotFound();
        Party = party;

        PeriodTo = All ? Today : To ?? Today;
        PeriodFrom = All ? new DateOnly(1900, 1, 1) : From ?? new DateOnly(DocumentNumber.FinancialYear(PeriodTo), 4, 1);
        if (PeriodFrom > PeriodTo) (PeriodFrom, PeriodTo) = (PeriodTo, PeriodFrom);

        Statement = await receivables.StatementAsync(TenantId, PartyId, PeriodFrom, PeriodTo, Today, ct);
        // Nothing comes before the first transaction, so the statement starts there.
        if (All) PeriodFrom = Statement.Totals.FirstActivity is { } first ? DateOnly.FromDateTime(first) : Today;

        var location = party.Locations.FirstOrDefault(l => l.IsDefault) ?? party.Locations.FirstOrDefault();
        BuyerGstin = location?.Gstin;
        BuyerAddress = (party.Addresses.FirstOrDefault(a => a.IsDefault) ?? party.Addresses.FirstOrDefault())?.OneLine;

        var (profile, accounts) = await business.GetAsync(TenantId, null, ct);
        if (profile is not null) Seller = Features.Sales.Seller.From(profile, accounts);

        // Paying what is due now, net of their advances and credit: one scan settles the account.
        decimal due = Statement.Ageing.Outstanding - Statement.Ageing.Advances - Statement.Ageing.CreditLeft;
        if (due > 0 && Seller?.Bank?.UpiId is { } upi)
            UpiQr = Features.Sales.UpiQr.DataUri(Features.Sales.UpiQr.Link(upi, Seller.LegalName, due, $"Statement {Party.Party.DisplayName}"));
        return Page();
    }

    public string AllLink => Url.Page("/Sales/Receivables/Statement", new { PartyId, all = true })!;

    public string PeriodLink(DateOnly from, DateOnly to) =>
        Url.Page("/Sales/Receivables/Statement", new { PartyId, from = from.ToString("yyyy-MM-dd"), to = to.ToString("yyyy-MM-dd") })!;
}
