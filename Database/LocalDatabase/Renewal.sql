USE FastBypass;
GO

IF OBJECT_ID('Renewal') IS NULL
CREATE TABLE Renewal (
	Id					INT IDENTITY	NOT NULL	CONSTRAINT PK_Renewal_Id PRIMARY KEY,
	-- Docs/22 D5: renewals stack on one VPN account; the realm truth is
	-- VpnAccount.RealmId (the old RestrictedRealmId snapshot column is gone).
	VpnAccountId		INT				NOT NULL	CONSTRAINT FK_Renewal_VpnAccountId FOREIGN KEY REFERENCES VpnAccount (Id)
													ON DELETE CASCADE,
	SimultaneousUser	TINYINT				NULL,
	TrafficLimit		BIGINT				NULL,
	TimeLimitInDays		SMALLINT			NULL,
	RateLimitInMeg		TINYINT				NULL,
	-- Burst rate above RateLimitInMeg (Docs/37 D1): NULL = no burst.
	RateLimitBurstInMeg TINYINT				NULL,
	WalletDebit			INT				NOT NULL	CONSTRAINT FK_Renewal_WalletDebit FOREIGN KEY REFERENCES Wallet (Id),
	WalletCredit		INT					NULL	CONSTRAINT FK_Renewal_WalletCredit FOREIGN KEY REFERENCES Wallet (Id),
	Comment				NVARCHAR(255)		NULL,
	-- x-ui traffic state (Docs/17 D6/D14): counter anchor and decision-truth columns.
	LastSeenCounter		BIGINT				NULL,
	LastPollTime		DATETIME			NULL,
	TrafficUsed			BIGINT			NOT NULL	CONSTRAINT DF_Renewal_TrafficUsed DEFAULT 0,
	LastActiveTime		DATETIME			NULL,
	-- Stacked plan state (Docs/17 D16, amended Docs/39 D7): frozen once at
	-- purchase; the first writer is PlanApplication, the activation job is the
	-- second (a first-auth renewal's ExpirationDate starts as the activation
	-- deadline and is corrected once from the router's end-time). NULL = no limit.
	ExpirationDate		DATETIME			NULL,
	CumulativeTrafficLeft BIGINT			NULL,
	-- First-auth lifecycle (Docs/39): FirstAuth marks the renewal, ActivationDate
	-- is stamped when the router's end-time is first observed (NULL = pending).
	FirstAuth			BIT				NOT NULL	CONSTRAINT DF_Renewal_FirstAuth DEFAULT 0,
	ActivationDate		DATETIME			NULL,
	Created				DATETIME		NOT NULL	CONSTRAINT DF_Renewal_Created DEFAULT GETDATE()
)
GO

IF EXISTS (SELECT * FROM sys.columns c WHERE c.object_id = OBJECT_ID('Renewal') AND c.name = 'SimultaneousUser' AND c.is_nullable = 0) BEGIN
	ALTER TABLE Renewal ALTER COLUMN SimultaneousUser TINYINT NULL
END
GO

-- Burst axis (Docs/37): NULL = no burst — a pre-burst row keeps the old behaviour.
IF COL_LENGTH('Renewal', 'RateLimitBurstInMeg') IS NULL
ALTER TABLE Renewal ADD
	RateLimitBurstInMeg TINYINT NULL
GO

-- First-auth lifecycle (Docs/39): existing rows keep the assigned semantics.
IF COL_LENGTH('Renewal', 'FirstAuth') IS NULL
ALTER TABLE Renewal ADD
	FirstAuth			BIT				NOT NULL	CONSTRAINT DF_Renewal_FirstAuth DEFAULT 0,
	ActivationDate		DATETIME			NULL
GO

-- Sequential timeline (Docs/50 D1, phase 5): the row's place in the queue.
-- NULL = the legacy cohort (pre-sequential rows): the last NULL row of an
-- account is its head with the stacked merged limits, earlier ones are
-- consumed (D11); a set state marks rows written by the sequential settlement
-- — the engine maps them with their own limits.
IF COL_LENGTH('Renewal', 'State') IS NULL
ALTER TABLE Renewal ADD
	State				TINYINT			NULL
GO

-- Docs/50 D11 (phase 9): the cohort backfill. Every renewal written before the
-- sequential settlement (State NULL) is legacy under the merged policy. The
-- latest NULL row of an account is its head with the stacked merged limits and
-- STAYS NULL — the permanent marker of a migrated grant (never refundable, D5);
-- every earlier NULL row is marked Consumed (3). A pending first-auth head is
-- left alone with its deadline; a row the sequential settlement wrote (a set
-- State) is never touched. Idempotent: once the earlier rows carry a state the
-- WHERE clause finds nothing.
UPDATE earlier
SET    earlier.State = 3
FROM   Renewal earlier
WHERE  earlier.State IS NULL
   AND EXISTS (SELECT 1
               FROM   Renewal newer
               WHERE  newer.VpnAccountId = earlier.VpnAccountId
                  AND newer.Id > earlier.Id
                  AND newer.State IS NULL)
GO

-- Docs/50 D8 (phase 7): the observed start of a grant — stamped by the transition
-- service when a queued grant reaches the head. NULL = the grant never needed one
-- (a head at purchase starts at Created). Freezing the start matters: a grant
-- promoted by its predecessor's TRAFFIC end would otherwise slide forward with
-- every evaluation (the engine dates a traffic boundary at "now").
IF COL_LENGTH('Renewal', 'StartAt') IS NULL
ALTER TABLE Renewal ADD
	StartAt					DATETIME		NULL
GO

-- Docs/50 D8: the first-auth activation deadline in days, snapshotted beside the
-- flag at settlement (the quote value, like Invoice.QuoteActivationDeadlineDays).
-- A queued first-auth grant's deadline counts from the moment it actually reaches
-- the head, so the transition service needs the number, not just the stored date.
IF COL_LENGTH('Renewal', 'ActivationDeadlineDays') IS NULL
ALTER TABLE Renewal ADD
	ActivationDeadlineDays	SMALLINT		NULL
GO
