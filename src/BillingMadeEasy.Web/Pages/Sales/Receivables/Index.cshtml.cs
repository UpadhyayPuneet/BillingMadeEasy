using BillingMadeEasy.Web.Features.Sales;
using BillingMadeEasy.Web.Infrastructure.Formatting;
using BillingMadeEasy.Web.Infrastructure.Pages;
using Microsoft.AspNetCore.Mvc;

namespace BillingMadeEasy.Web.Pages.Sales.Receivables;

/// <summary>Who owes what and for how long: the page payments are chased from.</summary>
public sealed class IndexModel(ReceivablesStore receivables) : TenantPageModel
{
    private static readonly string[] Views = ["owing", "overdue", "credit", "all"];

    [BindProperty(SupportsGet = true)] public string? View { get; set; }
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }

    public ReceivablesPage Result { get; private set; } = new([], new ReceivablesTotal());
    public string CurrentView => View is not null && Views.Contains(View) ? View : "owing";
    public bool CanRecord => Can("Sales.Payment.Record");

    public async Task OnGetAsync(CancellationToken ct) => await LoadAsync(ct);

    public async Task<IActionResult> OnGetRowsAsync(CancellationToken ct)
    {
        await LoadAsync(ct);
        return Partial("_BalanceRows", this);
    }

    public string Link(string? view = "")
    {
        string v = view == "" ? CurrentView : view ?? "owing";
        return Url.Page("/Sales/Receivables/Index", new { view = v == "owing" ? null : v, q = Q })!;
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        Q = string.IsNullOrWhiteSpace(Q) ? null : Q.Trim();
        Result = await receivables.BalancesAsync(TenantId, CurrentView, Q, DateOnly.FromDateTime(When.TodayIst()), ct);
    }
}
