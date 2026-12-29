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
-- flag at settlement (the quote value, like the invoice's twin column of
-- Docs/39). A queued first-auth grant's deadline counts from the moment it
-- actually reaches the head, so the transition service needs the number, not
-- just the stored date.
IF COL_LENGTH('Renewal', 'ActivationDeadlineDays') IS NULL
ALTER TABLE Renewal ADD
	ActivationDeadlineDays	SMALLINT		NULL
GO

-- Docs/50 phase 7 (2026-12-26): AppliedAt — when the grant was pushed to its data plane
-- (NULL = not yet); UsageAtStart — the account's cumulative usage when the grant started
-- (the grant's usage = the cumulative total minus this offset).
IF COL_LENGTH('Renewal', 'AppliedAt') IS NULL
ALTER TABLE Renewal ADD
	AppliedAt				DATETIME		NULL,
	UsageAtStart			BIGINT			NULL
GO

-- Backfill, idempotent (the WHERE finds nothing on a second run):
-- 1. every non-terminal row was pushed at its settlement by the previous release
--    (production holds no queued grant), so AppliedAt = Created;
-- 2. a sequential head's offset keeps its current remaining. An x-ui head carries its own
--    usage in TrafficUsed (the counter was reset at its push), so the offset is the
--    account's TrafficData total minus TrafficUsed. A Radius head never writes TrafficUsed;
--    its usage is the sessions since it started, so the offset is the total of the sessions
--    before its start. Queued rows get no offset yet.
UPDATE Renewal
SET    AppliedAt = Created
WHERE  AppliedAt IS NULL
   AND (State IS NULL OR State IN (1, 2))
GO

UPDATE head
SET    head.UsageAtStart = CASE
           WHEN head.TrafficUsed > 0 THEN ISNULL(total.Used, 0) - head.TrafficUsed
           ELSE ISNULL(before_start.Used, 0)
       END
FROM   Renewal head
OUTER APPLY (SELECT SUM(td.DataIn + td.DataOut) AS Used
             FROM   TrafficData td
             WHERE  td.VpnAccountId = head.VpnAccountId) total
OUTER APPLY (SELECT SUM(td.DataIn + td.DataOut) AS Used
             FROM   TrafficData td
             WHERE  td.VpnAccountId = head.VpnAccountId
               AND  td.StartSession < COALESCE(head.StartAt, head.Created)) before_start
WHERE  head.State = 2
   AND head.UsageAtStart IS NULL
   AND NOT EXISTS (SELECT 1 FROM Renewal ahead
                   WHERE ahead.VpnAccountId = head.VpnAccountId
                     AND ahead.Id < head.Id
                     AND ahead.State IN (1, 2))
GO
