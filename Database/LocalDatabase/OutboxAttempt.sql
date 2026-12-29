USE FastBypass;
GO

-- Docs/52 §9 / Docs/56 D6: the per-attempt audit of an outbox work item — one
-- row per attempt outcome, kept across runs: reactivation (Continue) starts
-- Run + 1 with Attempts back at zero, and the earlier runs' history stays
-- here. Outcome literals: 0=Succeeded, 1=Failed, 2=Uncertain (ack lost —
-- the next attempt's handler reconciles against the server before re-sending).
IF OBJECT_ID('OutboxAttempt') IS NULL
CREATE TABLE OutboxAttempt (
	Id				INT IDENTITY(1,1)	NOT NULL	CONSTRAINT PK_OutboxAttempt_Id PRIMARY KEY,
	OutboxId		INT					NOT NULL	CONSTRAINT FK_OutboxAttempt_OutboxId FOREIGN KEY REFERENCES Outbox (Id)
													ON DELETE CASCADE,
	Run				INT					NOT NULL,
	Attempt			TINYINT				NOT NULL,
	Outcome			TINYINT				NOT NULL,
	Reason			NVARCHAR(1000)		NULL,
	At				DATETIME2			NOT NULL	CONSTRAINT DF_OutboxAttempt_At DEFAULT GETDATE()
)
GO

IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_OutboxAttempt_OutboxId')
CREATE INDEX IX_OutboxAttempt_OutboxId ON OutboxAttempt (OutboxId)
GO
