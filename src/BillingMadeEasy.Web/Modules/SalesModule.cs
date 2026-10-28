using BillingMadeEasy.Core.Modules;
using BillingMadeEasy.Web.Infrastructure.Auth;
using BillingMadeEasy.Web.Infrastructure.Modules;
using Microsoft.AspNetCore.Mvc.ApplicationModels;

namespace BillingMadeEasy.Web.Modules;

/// <summary>GST invoices, payments received and credit notes. The Billing module: on by plan or add-on.</summary>
public sealed class SalesModule : IAppModule
{
    public string Key => ModuleKeys.Billing;

    public string? PagesFolder => "/Sales";

    public IEnumerable<NavItem> Navigation =>
    [
        new("Invoices", "/Sales/Invoices", "receipt_long", "Sales.Invoice.View", Shortcut: "v",
            Keywords: "invoice bill sales tax invoice gst receivable outstanding due"),
        new("New invoice", "/Sales/Invoices/Edit", "post_add", "Sales.Invoice.Create", Keywords: "add create bill invoice sale", Group: "Create"),
        new("Unpaid invoices", "/Sales/Invoices?view=unpaid", "pending_actions", "Sales.Invoice.View", Keywords: "outstanding receivable due collection", Group: "Find"),
        new("Overdue invoices", "/Sales/Invoices?view=overdue", "running_with_errors", "Sales.Invoice.View", Keywords: "late overdue follow up collection", Group: "Find"),
        new("Payments", "/Sales/Payments", "payments", "Sales.Payment.View", Shortcut: "y",
            Keywords: "receipts money received collection upi neft rtgs cheque cash tds advance"),
        new("Record payment", "/Sales/Payments/Record", "price_check", "Sales.Payment.Record", Keywords: "receive money receipt collection paid upi cheque cash", Group: "Create"),
        new("Credit notes", "/Sales/CreditNotes", "assignment_return", "Sales.CreditNote.View", Shortcut: "n",
            Keywords: "credit note sales return goods returned discount after sale refund correction gst s.34"),
        new("Receivables", "/Sales/Receivables", "account_balance_wallet", "Sales.Invoice.View", Shortcut: "o",
            Keywords: "outstanding ageing aging statement ledger debtors who owes collection customer balance"),
    ];

    public void MapEndpoints(IEndpointRouteBuilder api) { }

    public void ConfigurePages(PageConventionCollection conventions)
    {
        conventions.AuthorizeFolder("/Sales/Invoices", Policies.Permission("Sales.Invoice.View"));
        conventions.AuthorizePage("/Sales/Invoices/Edit", Policies.AnyPermission("Sales.Invoice.Create", "Sales.Invoice.Edit"));
        conventions.AuthorizeFolder("/Sales/Payments", Policies.Permission("Sales.Payment.View"));
        conventions.AuthorizePage("/Sales/Payments/Record", Policies.Permission("Sales.Payment.Record"));
        conventions.AuthorizeFolder("/Sales/CreditNotes", Policies.Permission("Sales.CreditNote.View"));
        conventions.AuthorizePage("/Sales/CreditNotes/New", Policies.Permission("Sales.CreditNote.Manage"));
        conventions.AuthorizeFolder("/Sales/Receivables", Policies.Permission("Sales.Invoice.View"));
    }
}
