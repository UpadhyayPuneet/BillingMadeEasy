/* 40 · Customer statement
   ------------------------------------------------------------------
   A customer's account for a period, the way they reconcile it with their
   own books: the balance brought forward, every invoice, receipt, credit note
   and refund in date order with a running balance, the balance carried
   forward, and how old what they owe is.

   Nothing is stored; the statement is read from the documents themselves,
   so it always agrees with them:
     invoice issued          debit  (they owe more)
     payment received        credit (money + TDS they deducted)
     payment reversed        debit  on the day it was reversed (a bounced cheque)
     credit note             credit
     credit note cancelled   debit  on the day it was cancelled
     refund paid             debit
     refund undone           credit on the day it was undone
   A reversal shows on its own date instead of erasing the original, so a
   statement sent last month still reconciles with this month's.
   Cancelled invoices never had effect (they can only be cancelled before
   anything is paid against them) and are left out.

   A positive balance is owed by the customer; a negative one is their money
   with you (an advance or credit).

   Safe to run more than once. */
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Customer_Statement
    @TenantId BIGINT,
    @PartyId  BIGINT,
    @From     DATE,
    @To       DATE,
    @Today    DATE
AS
BEGIN
    SET NOCOUNT ON;

    /* Every movement on the account, ever; the period is cut from it below. */
    CREATE TABLE #e
    (
        EntryDate    DATE           NOT NULL,
        Sort         TINYINT        NOT NULL,          -- same day: invoices first, then money in, then corrections
        Kind         VARCHAR(20)    NOT NULL,
        DocumentId   BIGINT         NOT NULL,
        DocumentNo   NVARCHAR(40)   NULL,
        Particulars  NVARCHAR(300)  NULL,
        Debit        DECIMAL(18,2)  NOT NULL,
        Credit       DECIMAL(18,2)  NOT NULL
    );

    INSERT INTO #e
    SELECT i.InvoiceDate, 1, CASE WHEN i.DocumentType = 2 THEN 'BillOfSupply' ELSE 'Invoice' END, i.SalesInvoiceId, i.InvoiceNumber,
           CONCAT(CASE WHEN i.DocumentType = 2 THEN N'Bill of supply' ELSE N'Tax invoice' END,
                  CASE WHEN i.DueDate IS NOT NULL THEN CONCAT(N' · due ', FORMAT(i.DueDate, 'd MMM yyyy', 'en-IN')) END),
           i.GrandTotal, 0
      FROM dbo.tbl_SalesInvoices i
     WHERE i.TenantId = @TenantId AND i.PartyId = @PartyId AND i.Status = 2;

    INSERT INTO #e
    SELECT p.PaymentDate, 2, 'Receipt', p.PaymentId, p.ReceiptNumber,
           CONCAT(CASE p.Mode WHEN 1 THEN N'Cash' WHEN 2 THEN N'UPI' WHEN 3 THEN N'Bank transfer' WHEN 4 THEN N'Cheque' WHEN 5 THEN N'Card' ELSE N'Payment' END,
                  CASE WHEN p.Reference IS NOT NULL THEN N' ' + p.Reference END,
                  CASE WHEN p.TdsAmount > 0 THEN CONCAT(N' · incl. TDS ', FORMAT(p.TdsAmount, 'N2', 'en-IN')) END),
           0, p.Amount + p.TdsAmount
      FROM dbo.tbl_Payments p
     WHERE p.TenantId = @TenantId AND p.PartyId = @PartyId;

    INSERT INTO #e
    SELECT CONVERT(DATE, DATEADD(MINUTE, 330, p.ReversedAtUtc)), 4, 'ReceiptReversed', p.PaymentId, p.ReceiptNumber,
           CONCAT(N'Receipt reversed: ', p.ReverseReason), p.Amount + p.TdsAmount, 0
      FROM dbo.tbl_Payments p
     WHERE p.TenantId = @TenantId AND p.PartyId = @PartyId AND p.Status = 2 AND p.ReversedAtUtc IS NOT NULL;

    INSERT INTO #e
    SELECT c.NoteDate, 3, 'CreditNote', c.CreditNoteId, c.NoteNumber,
           CONCAT(N'Credit note against ', i.InvoiceNumber, N' · ',
                  CASE c.ReasonCode WHEN 1 THEN N'goods returned' WHEN 2 THEN N'discount after sale' WHEN 3 THEN N'deficiency in service'
                                    WHEN 4 THEN N'charged too much' ELSE ISNULL(c.ReasonText, N'other') END),
           0, c.GrandTotal
      FROM dbo.tbl_CreditNotes c
      JOIN dbo.tbl_SalesInvoices i ON i.SalesInvoiceId = c.SalesInvoiceId
     WHERE c.TenantId = @TenantId AND c.PartyId = @PartyId;

    INSERT INTO #e
    SELECT CONVERT(DATE, DATEADD(MINUTE, 330, c.CancelledAtUtc)), 4, 'CreditNoteCancelled', c.CreditNoteId, c.NoteNumber,
           CONCAT(N'Credit note cancelled: ', c.CancelReason), c.GrandTotal, 0
      FROM dbo.tbl_CreditNotes c
     WHERE c.TenantId = @TenantId AND c.PartyId = @PartyId AND c.Status = 3 AND c.CancelledAtUtc IS NOT NULL;

    INSERT INTO #e
    SELECT r.RefundDate, 3, 'Refund', c.CreditNoteId, c.NoteNumber,
           CONCAT(N'Refund paid against ', c.NoteNumber, CASE WHEN r.Reference IS NOT NULL THEN N' · ' + r.Reference END),
           r.Amount, 0
      FROM dbo.tbl_CreditNoteRefunds r
      JOIN dbo.tbl_CreditNotes c ON c.CreditNoteId = r.CreditNoteId
     WHERE r.TenantId = @TenantId AND c.PartyId = @PartyId;

    INSERT INTO #e
    SELECT CONVERT(DATE, DATEADD(MINUTE, 330, r.UndoneAtUtc)), 4, 'RefundUndone', c.CreditNoteId, c.NoteNumber,
           CONCAT(N'Refund undone: ', r.UndoReason), 0, r.Amount
      FROM dbo.tbl_CreditNoteRefunds r
      JOIN dbo.tbl_CreditNotes c ON c.CreditNoteId = r.CreditNoteId
     WHERE r.TenantId = @TenantId AND c.PartyId = @PartyId AND r.IsActive = 0 AND r.UndoneAtUtc IS NOT NULL;

    DECLARE @opening DECIMAL(18,2) = ISNULL((SELECT SUM(Debit - Credit) FROM #e WHERE EntryDate < @From), 0);

    /* 1 · totals for the period */
    SELECT Opening = @opening,
           Debits = ISNULL(SUM(Debit), 0),
           Credits = ISNULL(SUM(Credit), 0),
           Closing = @opening + ISNULL(SUM(Debit - Credit), 0),
           FirstActivity = (SELECT MIN(EntryDate) FROM #e)
      FROM #e WHERE EntryDate BETWEEN @From AND @To;

    /* 2 · the entries, with the running balance */
    SELECT EntryDate, Kind, DocumentId, DocumentNo, Particulars, Debit, Credit,
           Balance = @opening + SUM(Debit - Credit) OVER (ORDER BY EntryDate, Sort, DocumentId, Kind ROWS UNBOUNDED PRECEDING)
      FROM #e
     WHERE EntryDate BETWEEN @From AND @To
     ORDER BY EntryDate, Sort, DocumentId, Kind;

    /* 3 · what is owed today and how old it is (by days past the due date) */
    ;WITH o AS
    (
        SELECT Balance = i.GrandTotal - i.AmountPaid,
               Late = DATEDIFF(DAY, ISNULL(i.DueDate, i.InvoiceDate), @Today)
          FROM dbo.tbl_SalesInvoices i
         WHERE i.TenantId = @TenantId AND i.PartyId = @PartyId AND i.Status = 2 AND i.GrandTotal > i.AmountPaid
    )
    SELECT NotDue   = ISNULL(SUM(CASE WHEN Late <= 0 THEN Balance END), 0),
           Days1to30  = ISNULL(SUM(CASE WHEN Late BETWEEN 1 AND 30 THEN Balance END), 0),
           Days31to60 = ISNULL(SUM(CASE WHEN Late BETWEEN 31 AND 60 THEN Balance END), 0),
           Days61to90 = ISNULL(SUM(CASE WHEN Late BETWEEN 61 AND 90 THEN Balance END), 0),
           Over90     = ISNULL(SUM(CASE WHEN Late > 90 THEN Balance END), 0),
           Outstanding = ISNULL(SUM(Balance), 0),
           Advances = ISNULL((SELECT SUM(p.Amount - ISNULL(a.Applied, 0))
                                FROM dbo.tbl_Payments p
                                LEFT JOIN (SELECT PaymentId, Applied = SUM(Amount) FROM dbo.tbl_PaymentAllocations WHERE IsActive = 1 GROUP BY PaymentId) a
                                       ON a.PaymentId = p.PaymentId
                               WHERE p.TenantId = @TenantId AND p.PartyId = @PartyId AND p.Status = 1), 0),
           CreditLeft = ISNULL((SELECT SUM(dbo.fn_CreditNoteLeft(c.CreditNoteId)) FROM dbo.tbl_CreditNotes c
                                 WHERE c.TenantId = @TenantId AND c.PartyId = @PartyId AND c.Status = 2), 0)
      FROM o;

    /* 4 · the open invoices behind it, oldest first */
    SELECT i.SalesInvoiceId, i.InvoiceNumber, i.InvoiceDate, i.DueDate, i.GrandTotal, Balance = i.GrandTotal - i.AmountPaid,
           DaysOverdue = CASE WHEN DATEDIFF(DAY, ISNULL(i.DueDate, i.InvoiceDate), @Today) > 0 THEN DATEDIFF(DAY, ISNULL(i.DueDate, i.InvoiceDate), @Today) END
      FROM dbo.tbl_SalesInvoices i
     WHERE i.TenantId = @TenantId AND i.PartyId = @PartyId AND i.Status = 2 AND i.GrandTotal > i.AmountPaid
     ORDER BY i.InvoiceDate, i.SalesInvoiceId;

    DROP TABLE #e;
END
GO

/* Who owes what: every customer with an open balance, an advance or credit,
   aged by days past due. The list a business chases payments from. */
CREATE OR ALTER PROCEDURE dbo.usp_Customer_Balances
    @TenantId BIGINT,
    @Today    DATE,
    @Search   NVARCHAR(100) = NULL,
    @View     VARCHAR(12) = 'owing'      -- owing, overdue, credit, all
AS
BEGIN
    SET NOCOUNT ON;
    SET @Search = NULLIF(LTRIM(RTRIM(ISNULL(@Search, ''))), '');
    DECLARE @like NVARCHAR(110) = CONCAT(N'%', @Search, N'%');

    ;WITH inv AS
    (
        SELECT i.PartyId, Balance = i.GrandTotal - i.AmountPaid,
               Late = DATEDIFF(DAY, ISNULL(i.DueDate, i.InvoiceDate), @Today)
          FROM dbo.tbl_SalesInvoices i
         WHERE i.TenantId = @TenantId AND i.Status = 2 AND i.PartyId IS NOT NULL AND i.GrandTotal > i.AmountPaid
    ),
    aged AS
    (
        SELECT PartyId,
               NotDue     = SUM(CASE WHEN Late <= 0 THEN Balance ELSE 0 END),
               Days1to30  = SUM(CASE WHEN Late BETWEEN 1 AND 30 THEN Balance ELSE 0 END),
               Days31to60 = SUM(CASE WHEN Late BETWEEN 31 AND 60 THEN Balance ELSE 0 END),
               Days61to90 = SUM(CASE WHEN Late BETWEEN 61 AND 90 THEN Balance ELSE 0 END),
               Over90     = SUM(CASE WHEN Late > 90 THEN Balance ELSE 0 END),
               Outstanding = SUM(Balance),
               OpenInvoices = COUNT(*),
               OldestDays = MAX(CASE WHEN Late > 0 THEN Late END)
          FROM inv GROUP BY PartyId
    ),
    adv AS
    (
        SELECT p.PartyId, Advances = SUM(p.Amount - ISNULL(a.Applied, 0))
          FROM dbo.tbl_Payments p
          LEFT JOIN (SELECT PaymentId, Applied = SUM(Amount) FROM dbo.tbl_PaymentAllocations WHERE IsActive = 1 GROUP BY PaymentId) a ON a.PaymentId = p.PaymentId
         WHERE p.TenantId = @TenantId AND p.Status = 1 AND p.PartyId IS NOT NULL
         GROUP BY p.PartyId
        HAVING SUM(p.Amount - ISNULL(a.Applied, 0)) > 0
    ),
    cr AS
    (
        SELECT c.PartyId, CreditLeft = SUM(dbo.fn_CreditNoteLeft(c.CreditNoteId))
          FROM dbo.tbl_CreditNotes c
         WHERE c.TenantId = @TenantId AND c.Status = 2 AND c.PartyId IS NOT NULL
         GROUP BY c.PartyId
        HAVING SUM(dbo.fn_CreditNoteLeft(c.CreditNoteId)) > 0
    ),
    lastpay AS
    (
        SELECT PartyId, LastPaymentDate = MAX(PaymentDate)
          FROM dbo.tbl_Payments WHERE TenantId = @TenantId AND Status = 1 AND PartyId IS NOT NULL GROUP BY PartyId
    ),
    v AS
    (
        SELECT pt.PartyId, pt.DisplayName,
               NotDue = ISNULL(g.NotDue, 0), Days1to30 = ISNULL(g.Days1to30, 0), Days31to60 = ISNULL(g.Days31to60, 0),
               Days61to90 = ISNULL(g.Days61to90, 0), Over90 = ISNULL(g.Over90, 0), Outstanding = ISNULL(g.Outstanding, 0),
               OpenInvoices = ISNULL(g.OpenInvoices, 0), g.OldestDays,
               Advances = ISNULL(a.Advances, 0), CreditLeft = ISNULL(c.CreditLeft, 0),
               Net = ISNULL(g.Outstanding, 0) - ISNULL(a.Advances, 0) - ISNULL(c.CreditLeft, 0),
               l.LastPaymentDate
          FROM dbo.tbl_Parties pt
          LEFT JOIN aged g ON g.PartyId = pt.PartyId
          LEFT JOIN adv a ON a.PartyId = pt.PartyId
          LEFT JOIN cr c ON c.PartyId = pt.PartyId
          LEFT JOIN lastpay l ON l.PartyId = pt.PartyId
         WHERE pt.TenantId = @TenantId
           AND (g.PartyId IS NOT NULL OR a.PartyId IS NOT NULL OR c.PartyId IS NOT NULL)
           AND (@Search IS NULL OR pt.DisplayName LIKE @like OR pt.LegalName LIKE @like)
    )
    SELECT *
      FROM v
     WHERE @View = 'all'
        OR (@View = 'owing' AND Outstanding > 0)
        OR (@View = 'overdue' AND Outstanding - NotDue > 0)
        OR (@View = 'credit' AND Advances + CreditLeft > 0)
     ORDER BY CASE WHEN @View = 'credit' THEN Advances + CreditLeft ELSE Outstanding - NotDue END DESC, Outstanding DESC, DisplayName;

    /* Totals across every customer, whatever the view. */
    SELECT NotDue = ISNULL(SUM(CASE WHEN Late <= 0 THEN Balance END), 0),
           Days1to30 = ISNULL(SUM(CASE WHEN Late BETWEEN 1 AND 30 THEN Balance END), 0),
           Days31to60 = ISNULL(SUM(CASE WHEN Late BETWEEN 31 AND 60 THEN Balance END), 0),
           Days61to90 = ISNULL(SUM(CASE WHEN Late BETWEEN 61 AND 90 THEN Balance END), 0),
           Over90 = ISNULL(SUM(CASE WHEN Late > 90 THEN Balance END), 0),
           Outstanding = ISNULL(SUM(Balance), 0),
           Customers = COUNT(DISTINCT PartyId)
      FROM (SELECT i.PartyId, Balance = i.GrandTotal - i.AmountPaid, Late = DATEDIFF(DAY, ISNULL(i.DueDate, i.InvoiceDate), @Today)
              FROM dbo.tbl_SalesInvoices i
             WHERE i.TenantId = @TenantId AND i.Status = 2 AND i.PartyId IS NOT NULL AND i.GrandTotal > i.AmountPaid) x;
END
GO
