USE FastBypass;
GO

-- Docs/52 §9 / Docs/56 D6: the transactional outbox of server application
-- work — one logical work item per (Kind, SourceId, DestinationId): the
-- effect kind, its durable source (a grant: Renewal.Id) and its destination
-- (the account the operation targets: VpnAccount.Id). SourceId/DestinationId
-- carry no foreign keys on purpose: the kind decides what they mean (a revoke
-- kind lands with Docs/50 D5). Status, Run and Attempts carry the
-- three-attempt schedule; NextDueAt is both the retry time while Pending and
-- the claim lease while Running (an expired lease is reclaimed by the next
-- claim). The per-attempt audit lives in the attempt child table.
-- Status literals: 0=Pending, 1=Running, 2=Applied, 3=Failed, 4=Closed.
IF OBJECT_ID('Outbox') IS NULL
CREATE TABLE Outbox (
	Id				INT IDENTITY(1,1)	NOT NULL	CONSTRAINT PK_Outbox_Id PRIMARY KEY,
	Kind			TINYINT				NOT NULL,
	SourceId		INT					NOT NULL,
	DestinationId	INT					NOT NULL,
	Status			TINYINT				NOT NULL	CONSTRAINT DF_Outbox_Status DEFAULT 0,
	Run				INT					NOT NULL	CONSTRAINT DF_Outbox_Run DEFAULT 1,
	Attempts		TINYINT				NOT NULL	CONSTRAINT DF_Outbox_Attempts DEFAULT 0,
	NextDueAt		DATETIME2			NULL,
	AppliedAt		DATETIME2			NULL,
	Reason			NVARCHAR(1000)		NULL,
	Created			DATETIME2			NOT NULL	CONSTRAINT DF_Outbox_Created DEFAULT GETDATE(),
	UpdatedAt		DATETIME2			NOT NULL	CONSTRAINT DF_Outbox_UpdatedAt DEFAULT GETDATE(),
	CONSTRAINT UK_Outbox_WorkKey UNIQUE (Kind, SourceId, DestinationId)
)
GO

IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_Outbox_Status_NextDueAt')
CREATE INDEX IX_Outbox_Status_NextDueAt ON Outbox (Status, NextDueAt)
GO
