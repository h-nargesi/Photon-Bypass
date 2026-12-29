USE FastBypass;
GO

IF OBJECT_ID('Invoice') IS NULL
CREATE TABLE Invoice (
	Code				INT				NOT NULL	CONSTRAINT PK_Invoice_Code PRIMARY KEY,
	-- Docs/22 D8: the invoice belongs to the paying panel user.
	UserId				INT				NOT NULL	CONSTRAINT FK_Invoice_UserId FOREIGN KEY REFERENCES PanelUser (Id),
	-- Docs/22 §2: the VPN account a plan invoice renews; NULL on wallet-topup
	-- invoices and on new-account invoices that only resolve at settlement.
	VpnAccountId		INT					NULL	CONSTRAINT FK_Invoice_VpnAccountId FOREIGN KEY REFERENCES VpnAccount (Id),
	Kind				TINYINT			NOT NULL	CONSTRAINT DF_Invoice_Kind DEFAULT 0,
	Title				NVARCHAR(127)	NOT NULL,
	TotalPrice			INT				NOT NULL,
	WalletDeduction		INT				NOT NULL	CONSTRAINT DF_Invoice_WalletDeduction DEFAULT 0,
	Payable				INT				NOT NULL	CONSTRAINT DF_Invoice_Payable DEFAULT 0,
	Action				NVARCHAR(400)		NULL,
	PlanId				INT					NULL,
	QuoteUsers			TINYINT				NULL,
	QuoteDays			SMALLINT			NULL,
	QuoteTraffic		BIGINT				NULL,
	QuoteBandwidth		INT					NULL,
	QuoteBandwidthBurst	INT					NULL,
	-- First-auth twin of the quote snapshot (Docs/39): the plan's lifecycle flag
	-- and its activation deadline, fixed at issue like every Quote column.
	QuoteStartsOnFirstAuth BIT				NULL,
	QuoteActivationDeadlineDays SMALLINT	NULL,
	ActorId				INT					NULL,
	Status				TINYINT			NOT NULL	CONSTRAINT DF_Invoice_Status DEFAULT 0,
	-- Docs/56 D2: the purchase outcome, independent of the payment status
	-- (Docs/52 §3). NULL = unset: an unexecuted purchase, a non-purchase
	-- invoice, and every pre-finance invoice (the Docs/55 §3 cohorts).
	PurchaseOutcome		TINYINT			NULL,
	-- Docs/56 D3: the numeric receipt amount in Toman, equal to Payable when
	-- set (the Phase 2 submission/edit paths write it; historical reviewed
	-- receipts keep NULL — their amount was the Payable snapshot).
	ReceiptAmount		INT					NULL,
	ReceiptImage		VARBINARY(MAX)		NULL,
	ReceiptText			NVARCHAR(1000)		NULL,
	ReceiptAt			DATETIME2			NULL,
	Created				DATETIME2		NOT NULL	CONSTRAINT DF_Invoice_Created DEFAULT GETDATE(),
	CONSTRAINT CK_Invoice_ReceiptXor CHECK (NOT (ReceiptImage IS NOT NULL AND ReceiptText IS NOT NULL)),
	CONSTRAINT CK_Invoice_ReceiptAmount CHECK (ReceiptAmount IS NULL OR ReceiptAmount = Payable)
)
GO

IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_Invoice_UserId_Status')
CREATE INDEX IX_Invoice_UserId_Status ON Invoice (UserId, Status)
GO

IF COL_LENGTH('Invoice', 'PlanId') IS NULL
ALTER TABLE Invoice ADD
	PlanId				INT					NULL,
	QuoteUsers			TINYINT				NULL,
	QuoteDays			SMALLINT			NULL,
	QuoteTraffic		BIGINT				NULL,
	QuoteBandwidth		INT					NULL,
	ActorId				INT					NULL
GO

-- Burst axis of the quote snapshot (Docs/37): same type as QuoteBandwidth.
IF COL_LENGTH('Invoice', 'QuoteBandwidthBurst') IS NULL
ALTER TABLE Invoice ADD
	QuoteBandwidthBurst	INT					NULL
GO

-- First-auth twin of the quote snapshot (Docs/39): pre-fa invoices stay NULL.
IF COL_LENGTH('Invoice', 'QuoteStartsOnFirstAuth') IS NULL
ALTER TABLE Invoice ADD
	QuoteStartsOnFirstAuth BIT				NULL,
	QuoteActivationDeadlineDays SMALLINT	NULL
GO

-- Docs/56 D2: the purchase outcome column (guarded add for databases created
-- before the finance release). No backfill: every existing row stays unset —
-- the Docs/55 §3 cohort rule (the historical approved receipts and the two
-- inert half-states are never stamped).
IF COL_LENGTH('Invoice', 'PurchaseOutcome') IS NULL
ALTER TABLE Invoice ADD
	PurchaseOutcome		TINYINT			NULL
GO

-- Docs/56 D3: the numeric receipt amount with its equality check. Historical
-- receipts keep NULL (already reviewed; the snapshot amount was the truth).
IF COL_LENGTH('Invoice', 'ReceiptAmount') IS NULL
ALTER TABLE Invoice ADD
	ReceiptAmount		INT					NULL
GO

IF COL_LENGTH('Invoice', 'ReceiptAmount') IS NOT NULL
   AND NOT EXISTS (SELECT * FROM sys.check_constraints WHERE name = 'CK_Invoice_ReceiptAmount')
ALTER TABLE Invoice ADD CONSTRAINT CK_Invoice_ReceiptAmount
	CHECK (ReceiptAmount IS NULL OR ReceiptAmount = Payable)
GO

-- Docs/55 D2 / Docs/56 §3: the boundary safety net. A receipt submitted in the
-- window after the last pre-deploy cleanup and before the finance deploy sits
-- in Verifying at cutover, and the OLD counting rule already counted its
-- credit. The block resolves that residual terminally, in three steps:
-- 1. stamp PurchaseOutcome = Delivered (0) on a still-Verifying PLAN invoice
--    whose renewal already ran (its credit row paid a renewal through
--    Renewal.WalletCredit) — the still-Verifying predicate keeps the
--    historical 78 approved receipts unstamped (Docs/55 F6);
-- 2. flip every Verifying wallet credit row that carries an invoice code to
--    Completed;
-- 3. flip every remaining Verifying invoice to Completed.
-- No rows are created — no double credit, debit or grant. Idempotent: once
-- flipped, the Verifying predicates find nothing. Status literals:
-- Invoice 0=Pending, 1=Completed, 4=Verifying; Kind 2=Plan.
UPDATE i
SET    i.PurchaseOutcome = 0 /* PurchaseOutcome.Delivered */
FROM   Invoice i
WHERE  i.Status = 4 /* Verifying */
   AND  i.PurchaseOutcome IS NULL
   AND  i.Kind = 2 /* Plan */
   AND  EXISTS (SELECT 1
                FROM   Renewal rn
                     JOIN Wallet w ON w.Id = rn.WalletCredit
                WHERE  w.InvoiceCode = i.Code)
GO

UPDATE w
SET    w.Status = 1 /* Completed */
FROM   Wallet w
WHERE  w.Status = 4 /* Verifying */
   AND  w.InvoiceCode IS NOT NULL
GO

UPDATE Invoice
SET    Status = 1 /* Completed */
WHERE  Status = 4 /* Verifying */
GO
