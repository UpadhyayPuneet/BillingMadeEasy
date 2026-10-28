using BillingMadeEasy.Data;
using BillingMadeEasy.Web.Features.Sales;
using static BillingMadeEasy.Tests.Sql.WebFlow;

namespace BillingMadeEasy.Tests.Sql;

public sealed class SqlStatementTests(SqlDatabaseFixture db) : IClassFixture<SqlDatabaseFixture>
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(5.5));
    private const string Record = "/Sales/Payments/Record";

    private ReceivablesStore Store => new(new SqlDb(new DbOptions { ConnectionString = db.ConnectionString }));

    private static Dictionary<string, string> Cash(SalesSetup.Setup s, string amount, params (long Invoice, string Amount)[] allocations)
    {
        var form = new Dictionary<string, string>
        {
            ["Form.PartyId"] = s.CustomerId.ToString(), ["Form.PaymentDate"] = Today.ToString("yyyy-MM-dd"),
            ["Form.Amount"] = amount, ["Form.Mode"] = "1", ["Form.Reference"] = "",
        };
        for (int i = 0; i < allocations.Length; i++)
        {
            form[$"Form.Allocations[{i}].SalesInvoiceId"] = allocations[i].Invoice.ToString();
            form[$"Form.Allocations[{i}].Amount"] = allocations[i].Amount;
        }
        return form;
    }

    /// <summary>Moves an invoice back in time, as if it had been raised earlier.</summary>
    private Task Backdate(long invoiceId, int days, int dueAfter = 0) =>
        db.ExecuteAsync("""
            UPDATE tbl_SalesInvoices SET InvoiceDate = DATEADD(DAY, -@days, InvoiceDate), DueDate = DATEADD(DAY, @dueAfter - @days, InvoiceDate)
            WHERE SalesInvoiceId = @invoiceId
            """, new { invoiceId, days, dueAfter });

    [SqlFact]
    public async Task The_closing_balance_is_what_is_owed_less_advances_and_ages_by_due_date()
    {
        var s = await SalesSetup.CreateAsync(db);
        long old = await SalesSetup.IssueAsync(s);                         // 10,620, 45 days late
        await Backdate(old, 60, dueAfter: 15);
        long fresh = await SalesSetup.IssueAsync(s, rate: "1000", qty: "1"); // 1,180, not yet late
        await Post(s.Client, Record, Record, Cash(s, "3000", (old, "2620")));  // 380 left as an advance

        var st = await Store.StatementAsync(s.TenantId, s.CustomerId, Today.AddDays(-365), Today, Today, default);
        Assert.Equal(0m, st.Totals.Opening);
        Assert.Equal(11800m, st.Totals.Debits);
        Assert.Equal(3000m, st.Totals.Credits);
        Assert.Equal(8800m, st.Totals.Closing);
        Assert.Equal(st.Ageing.Outstanding - st.Ageing.Advances - st.Ageing.CreditLeft, st.Totals.Closing);
        Assert.Equal(8000m, st.Ageing.Days31to60);
        Assert.Equal(1180m, st.Ageing.NotDue);
        Assert.Equal(380m, st.Ageing.Advances);
        Assert.Equal(st.Totals.Closing, st.Entries[^1].Balance);
        Assert.Equal([old, fresh], st.OpenInvoices.Select(o => o.SalesInvoiceId));
        Assert.Equal(45, st.OpenInvoices[0].DaysOverdue);

        // The receivables list agrees with the statement.
        var list = await Store.BalancesAsync(s.TenantId, "all", null, Today, default);
        var row = Assert.Single(list.Rows, r => r.PartyId == s.CustomerId);
        Assert.Equal(9180m, row.Outstanding);
        Assert.Equal(8000m, row.Overdue);
        Assert.Equal(8800m, row.Net);
        Assert.Contains(s.CustomerId, (await Store.BalancesAsync(s.TenantId, "overdue", null, Today, default)).Rows.Select(r => r.PartyId));
    }

    [SqlFact]
    public async Task A_period_carries_an_opening_balance_and_a_reversal_shows_on_its_own_day()
    {
        var s = await SalesSetup.CreateAsync(db);
        long old = await SalesSetup.IssueAsync(s);
        await Backdate(old, 40, dueAfter: 30);
        string receipt = (await Post(s.Client, Record, Record, Cash(s, "10620", (old, "10620")))).Location();
        Assert.Equal(receipt, (await Post(s.Client, receipt, receipt + "?handler=Reverse", new() { ["reason"] = "Cheque bounced" })).Location());

        // From ten days ago: the invoice is in the opening balance; the receipt and its reversal are both in the period.
        var st = await Store.StatementAsync(s.TenantId, s.CustomerId, Today.AddDays(-10), Today, Today, default);
        Assert.Equal(10620m, st.Totals.Opening);
        Assert.Equal(10620m, st.Totals.Credits);
        Assert.Equal(10620m, st.Totals.Debits);
        Assert.Equal(10620m, st.Totals.Closing);
        Assert.Contains(st.Entries, e => e.Kind == "Receipt" && e.Credit == 10620m);
        Assert.Contains(st.Entries, e => e.Kind == "ReceiptReversed" && e.Debit == 10620m);

        // The page renders the same story, with the customer's name and Dr balances.
        string page = await s.Client.GetStringAsync($"/Sales/Receivables/Statement/{s.CustomerId}?from={Today.AddDays(-10):yyyy-MM-dd}&to={Today:yyyy-MM-dd}");
        Assert.Contains("STATEMENT OF ACCOUNT", page, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Opening balance", page);
        Assert.Contains("Cheque bounced", page);
        Assert.Contains("Dr", page);

        string list = await s.Client.GetStringAsync("/Sales/Receivables");
        Assert.Contains($"/Sales/Receivables/Statement/{s.CustomerId}", list);
    }

    [SqlFact]
    public async Task Another_business_cannot_see_the_statement()
    {
        var s = await SalesSetup.CreateAsync(db);
        var other = await SalesSetup.CreateAsync(db);
        var response = await other.Client.GetAsync($"/Sales/Receivables/Statement/{s.CustomerId}");
        Assert.Equal(System.Net.HttpStatusCode.NotFound, response.StatusCode);
    }
}
