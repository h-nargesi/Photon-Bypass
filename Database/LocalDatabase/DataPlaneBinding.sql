USE FastBypass;
GO

-- Docs/50 §3 (phase 6): the data-plane binding of one account — the x-ui
-- counter anchor (Docs/17 D6: the cumulative counter's epoch) and its last
-- poll time (Docs/43 D6: the freshness signal). A counter belongs to a client
-- on one server, never to a purchase, so the anchor moves here from Renewal.
-- The phase-7 reconciler adds ExternalId/AppliedVersion with its own guarded
-- block when the versioned apply lands.
IF OBJECT_ID('DataPlaneBinding') IS NULL
CREATE TABLE DataPlaneBinding (
	Id				INT IDENTITY(1,1)	NOT NULL	CONSTRAINT PK_DataPlaneBinding_Id PRIMARY KEY,
	-- One binding per account: the client identity is per account; a realm move
	-- re-bases the anchor (the server-change path of Docs/17 D10).
	AccountId		INT					NOT NULL	CONSTRAINT UQ_DataPlaneBinding_AccountId UNIQUE
													CONSTRAINT FK_DataPlaneBinding_AccountId FOREIGN KEY REFERENCES VpnAccount (Id)
													ON DELETE CASCADE,
	ServerId		INT					NULL,
	-- The last seen cumulative x-ui counter; NULL = the first poll charges everything.
	CounterAnchor	BIGINT				NULL,
	LastPollAt		DATETIME			NULL,
	Created			DATETIME			NOT NULL	CONSTRAINT DF_DataPlaneBinding_Created DEFAULT GETDATE(),
	UpdatedAt		DATETIME			NOT NULL	CONSTRAINT DF_DataPlaneBinding_UpdatedAt DEFAULT GETDATE()
)
GO

-- Docs/50 D11 (the anchor phase, idempotent): copy the counter anchor of each
-- account's LATEST renewal — the x-ui rows written before this phase. Accounts
-- whose anchor already lives here, or never had one, are skipped; new anchors
-- are written to the binding directly.
INSERT INTO DataPlaneBinding (AccountId, ServerId, CounterAnchor, LastPollAt)
SELECT head.VpnAccountId, NULL, head.LastSeenCounter, head.LastPollTime
FROM Renewal head
WHERE head.Id = (SELECT MAX(r.Id) FROM Renewal r WHERE r.VpnAccountId = head.VpnAccountId)
  AND (head.LastSeenCounter IS NOT NULL OR head.LastPollTime IS NOT NULL)
  AND NOT EXISTS (SELECT 1 FROM DataPlaneBinding b WHERE b.AccountId = head.VpnAccountId)
GO
