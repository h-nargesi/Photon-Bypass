USE FastBypass;
GO

-- Hot-path indexes (Docs/14 H20, Docs/22 §2). The unique TrafficData (NasId,
-- SessionId) key is the inline table constraint in TrafficData.sql. Run after
-- the table scripts.

-- TrafficData (VpnAccountId, StartSession) INCLUDE (EndSession): Fetch / FetchOpen / chart reads.
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_TrafficData_VpnAccountId_StartSession')
CREATE NONCLUSTERED INDEX IX_TrafficData_VpnAccountId_StartSession
ON TrafficData (VpnAccountId, StartSession) INCLUDE (EndSession);
GO

-- TrafficData (VpnAccountId, Id) INCLUDE (DataIn, DataOut, StartSession): TotalPlanState view cumulative window (ORDER BY Id).
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_TrafficData_VpnAccountId_Id')
CREATE NONCLUSTERED INDEX IX_TrafficData_VpnAccountId_Id
ON TrafficData (VpnAccountId, Id) INCLUDE (DataIn, DataOut, StartSession);
GO

-- Renewal (VpnAccountId): TotalPlanState view window functions.
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_Renewal_VpnAccountId')
CREATE NONCLUSTERED INDEX IX_Renewal_VpnAccountId
ON Renewal (VpnAccountId);
GO

-- History (Target, Created): GetHistory filter.
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_History_Target_Created')
CREATE NONCLUSTERED INDEX IX_History_Target_Created
ON History (Target, Created);
GO

-- History (VpnAccountId): account-scoped event drill-down (Docs/22 D11).
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_History_VpnAccountId')
CREATE NONCLUSTERED INDEX IX_History_VpnAccountId
ON History (VpnAccountId)
WHERE VpnAccountId IS NOT NULL;
GO

-- Wallet-threshold state machine reads (Docs/14 M33): GetLastByTitle groups
-- History by Target for a fixed Title on every wallet settlement and every
-- hourly run — without this index each read is a full table scan.
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_History_Title_Target')
CREATE NONCLUSTERED INDEX IX_History_Title_Target
ON History (Title, Target);
GO

-- Wallet (UserId): GetBalance aggregate.
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_Wallet_UserId')
CREATE NONCLUSTERED INDEX IX_Wallet_UserId
ON Wallet (UserId);
GO

-- Wallet (UserId, Status) INCLUDE (Amount, Direction): the counted-balance
-- aggregate (Docs/15 note 4 — Completed/Rejected rows plus Verifying rows of
-- a user without a rejected purchase) on every dashboard read, receipt review
-- and cascade step. Covers the per-user "has a rejected purchase" probe too.
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_Wallet_UserId_Status')
CREATE NONCLUSTERED INDEX IX_Wallet_UserId_Status
ON Wallet (UserId, Status) INCLUDE (Amount, Direction);
GO

-- Wallet (InvoiceCode): GetInvoice / GenerateNewInvoiceCode lookups. NOT unique on purpose:
-- one invoice spans several wallet rows (debit/credit items); code generation uniqueness is
-- guaranteed by the InvoiceSequence sequence (C4/P0), not by a row-level constraint.
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_Wallet_InvoiceCode')
CREATE NONCLUSTERED INDEX IX_Wallet_InvoiceCode
ON Wallet (InvoiceCode)
WHERE InvoiceCode IS NOT NULL;
GO

-- PanelUser (Owner): GetActiveTargetArea on every non-admin login.
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_PanelUser_Owner')
CREATE NONCLUSTERED INDEX IX_PanelUser_Owner
ON PanelUser (Owner);
GO

-- VpnAccount (UserId): the account switcher / user-list nesting reads.
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_VpnAccount_UserId')
CREATE NONCLUSTERED INDEX IX_VpnAccount_UserId
ON VpnAccount (UserId);
GO

-- VpnAccount (RealmId): per-realm sweeps of the radius reconciliation.
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_VpnAccount_RealmId')
CREATE NONCLUSTERED INDEX IX_VpnAccount_RealmId
ON VpnAccount (RealmId);
GO
