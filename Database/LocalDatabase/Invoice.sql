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
	ReceiptImage		VARBINARY(MAX)		NULL,
	ReceiptText			NVARCHAR(1000)		NULL,
	ReceiptAt			DATETIME2			NULL,
	Created				DATETIME2		NOT NULL	CONSTRAINT DF_Invoice_Created DEFAULT GETDATE(),
	CONSTRAINT CK_Invoice_ReceiptXor CHECK (NOT (ReceiptImage IS NOT NULL AND ReceiptText IS NOT NULL))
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
