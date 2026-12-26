USE FastBypass;
GO

-- Docs/50 §3 (phase 4): the materialized read model of the sequential
-- timeline — exactly one row per VPN account. Shadow phase: no decision
-- path reads it; the hourly materializer computes it beside the PlanState
-- view through the timeline engine and logs every divergence (Docs/50 §7
-- phase 4). Id IS the VpnAccount id (the PlanState view convention).
IF OBJECT_ID('AccountEntitlement') IS NULL
CREATE TABLE AccountEntitlement (
	Id					INT				NOT NULL	CONSTRAINT PK_AccountEntitlement_Id PRIMARY KEY
													CONSTRAINT FK_AccountEntitlement_Id FOREIGN KEY REFERENCES VpnAccount (Id)
													ON DELETE CASCADE,
	-- The head grant (the latest renewal of the legacy cohort, Docs/50 D11);
	-- NULL = the account has no usable grant left.
	CurrentGrantId		INT				NULL,
	-- The current grant's effective end; NULL = unlimited time axis (Docs/29).
	EffectiveExpiry		DATETIME		NULL,
	-- The current grant's remaining traffic; NULL = unlimited (Docs/29).
	EffectiveTrafficLeft BIGINT			NULL,
	Connections			TINYINT			NULL,
	Bandwidth			INT				NULL,
	-- The queue summary (Docs/50 D3): the grants queued behind the current.
	QueuedCount			INT				NOT NULL	CONSTRAINT DF_AccountEntitlement_QueuedCount DEFAULT 0,
	-- NULL = a queued grant's time axis is unlimited.
	QueuedDays			INT				NULL,
	-- NULL = a queued grant's traffic axis is unlimited.
	QueuedTrafficBytes	BIGINT			NULL,
	-- The end of the whole queue as an upper bound (Docs/50 D3); NULL = unbounded.
	TailEndAt			DATETIME		NULL,
	TailTrafficLeft		BIGINT			NULL,
	-- Increments on every change (Docs/50 §3): the versioned idempotent apply
	-- of the phase-7 reconciler compares it with DataPlaneBinding.AppliedVersion.
	[Version]			INT				NOT NULL	CONSTRAINT DF_AccountEntitlement_Version DEFAULT 0,
	Created				DATETIME		NOT NULL	CONSTRAINT DF_AccountEntitlement_Created DEFAULT GETDATE(),
	UpdatedAt			DATETIME		NOT NULL	CONSTRAINT DF_AccountEntitlement_UpdatedAt DEFAULT GETDATE()
)
GO
