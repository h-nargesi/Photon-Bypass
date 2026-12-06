USE FastBypass;
GO

IF OBJECT_ID('PricingPlan') IS NULL
CREATE TABLE PricingPlan (
	Id					INT IDENTITY	NOT NULL	CONSTRAINT PK_PricingPlan_Id PRIMARY KEY,
	GroupId				INT				NOT NULL	CONSTRAINT FK_PricingPlan_GroupId FOREIGN KEY REFERENCES UserGroup (Id),
	Name				VARCHAR(32)		NOT NULL,
	Title				NVARCHAR(50)	NOT NULL,
	Description			NVARCHAR(255)	NOT NULL	CONSTRAINT DF_PricingPlan_Description DEFAULT N'',
	-- C# source: Unicode, so a Persian message inside a script survives the round trip
	CalculatorCode		NVARCHAR(MAX)	NOT NULL,
	Active				BIT				NOT NULL	CONSTRAINT DF_PricingPlan_Active DEFAULT 1,
	-- First-auth lifecycle (Docs/39): the time window starts at the user's first
	-- successful authentication; ActivationDeadlineDays is the panel-enforced
	-- use-it-or-lose-it bound written as the renewal's initial ExpirationDate.
	StartsOnFirstAuth	BIT				NOT NULL	CONSTRAINT DF_PricingPlan_StartsOnFirstAuth DEFAULT 0,
	ActivationDeadlineDays SMALLINT		NULL,
	DaysBase			INT					NULL,
	DaysCeiling			INT					NULL,
	TrafficBase			BIGINT				NULL,
	TrafficCeiling		BIGINT				NULL,
	ConnectionsBase		TINYINT				NULL,
	ConnectionsCeiling	TINYINT				NULL,
	BandwidthBase		INT					NULL,
	BandwidthCeiling	INT					NULL,
	Created				DATETIME		NOT NULL	CONSTRAINT DF_PricingPlan_Created DEFAULT GETDATE(),
	CONSTRAINT UQ_PricingPlan_Group_Name UNIQUE (GroupId, Name),
	CONSTRAINT CK_PricingPlan_Days CHECK (
		(DaysBase IS NULL AND DaysCeiling IS NULL) OR
		(DaysBase >= 1 AND DaysCeiling >= DaysBase AND DaysCeiling % DaysBase = 0)),
	CONSTRAINT CK_PricingPlan_Traffic CHECK (
		(TrafficBase IS NULL AND TrafficCeiling IS NULL) OR
		(TrafficBase >= 1 AND TrafficCeiling >= TrafficBase AND TrafficCeiling % TrafficBase = 0)),
	CONSTRAINT CK_PricingPlan_Connections CHECK (
		(ConnectionsBase IS NULL AND ConnectionsCeiling IS NULL) OR
		(ConnectionsBase >= 1 AND ConnectionsCeiling >= ConnectionsBase AND ConnectionsCeiling % ConnectionsBase = 0)),
	CONSTRAINT CK_PricingPlan_Bandwidth CHECK (
		(BandwidthBase IS NULL AND BandwidthCeiling IS NULL) OR
		(BandwidthBase >= 1 AND BandwidthCeiling >= BandwidthBase AND BandwidthCeiling % BandwidthBase = 0)),
	CONSTRAINT CK_PricingPlan_SomeAxis CHECK (
		DaysBase IS NOT NULL OR TrafficBase IS NOT NULL OR ConnectionsBase IS NOT NULL OR BandwidthBase IS NOT NULL),
	CONSTRAINT CK_PricingPlan_FirstAuth CHECK (
		StartsOnFirstAuth = 0 OR (ActivationDeadlineDays >= 1 AND ActivationDeadlineDays <= 365)),
	-- the renewal columns are SMALLINT / TINYINT: a larger ceiling would overflow at settlement
	CONSTRAINT CK_PricingPlan_AxisRanges CHECK (
		(DaysCeiling IS NULL OR DaysCeiling <= 32767) AND
		(BandwidthCeiling IS NULL OR BandwidthCeiling <= 255))
)
GO

-- Re-run on a database created from an earlier draft of this table (Docs/29):
-- the CREATE above is skipped, so the later changes arrive here. Each block
-- is a no-op once it has run.
IF EXISTS (SELECT 1 FROM sys.columns
           WHERE object_id = OBJECT_ID('PricingPlan') AND name = 'CalculatorCode' AND system_type_id = 47)
ALTER TABLE PricingPlan ALTER COLUMN CalculatorCode NVARCHAR(MAX) NOT NULL
GO

IF OBJECT_ID('PricingPlan') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints
                    WHERE name = 'CK_PricingPlan_AxisRanges' AND parent_object_id = OBJECT_ID('PricingPlan'))
ALTER TABLE PricingPlan ADD CONSTRAINT CK_PricingPlan_AxisRanges CHECK (
	(DaysCeiling IS NULL OR DaysCeiling <= 32767) AND
	(BandwidthCeiling IS NULL OR BandwidthCeiling <= 255))
GO

-- First-auth lifecycle (Docs/39): existing rows keep the assigned semantics.
IF COL_LENGTH('PricingPlan', 'StartsOnFirstAuth') IS NULL
ALTER TABLE PricingPlan ADD
	StartsOnFirstAuth	BIT				NOT NULL	CONSTRAINT DF_PricingPlan_StartsOnFirstAuth DEFAULT 0,
	ActivationDeadlineDays SMALLINT		NULL
GO

IF OBJECT_ID('PricingPlan') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints
                    WHERE name = 'CK_PricingPlan_FirstAuth' AND parent_object_id = OBJECT_ID('PricingPlan'))
ALTER TABLE PricingPlan ADD CONSTRAINT CK_PricingPlan_FirstAuth CHECK (
	StartsOnFirstAuth = 0 OR (ActivationDeadlineDays >= 1 AND ActivationDeadlineDays <= 365))
GO

IF OBJECT_ID('PricingPlanRealm') IS NULL
CREATE TABLE PricingPlanRealm (
	PlanId				INT				NOT NULL	CONSTRAINT FK_PricingPlanRealm_PlanId FOREIGN KEY REFERENCES PricingPlan (Id),
	RealmId				INT				NOT NULL	CONSTRAINT FK_PricingPlanRealm_RealmId FOREIGN KEY REFERENCES Realm (Id),
	CONSTRAINT PK_PricingPlanRealm PRIMARY KEY (PlanId, RealmId)
)
GO

-- Money unit standard (Docs/35) + burst axis (Docs/37): the calculator emits
-- Toman and carries the burst axis. A database seeded before either change
-- still carries an older script on its 'website' row (the seed itself is
-- gone — the plan is created manually, develop 0cdfb4d); the guard matches
-- every pre-burst script text so the refresh runs once and never touches an
-- operator-edited script: the hezar-toman fragment of Docs/35, or the Toman
-- fragment without the burst axis (the NOT LIKE arm). The literal is the
-- burst twin of WebsitePlanCalculator.Source — pinned by
-- PriceCalculatorTest.WebsiteScript_SeedMirrorMatchesSource.
IF EXISTS (SELECT 1 FROM PricingPlan
           WHERE Name = 'website'
             AND (CalculatorCode LIKE N'%Price = 60 + users * 10 + (int)packages * 50%'
                  OR (CalculatorCode LIKE N'%Price = 60000 + users * 10000 + (int)packages * 50000%'
                      AND CalculatorCode NOT LIKE N'%BandwidthBurst%')))
UPDATE PricingPlan SET CalculatorCode =
N'using PhotonBypass.Domain.Plan;

public class Calculator : IPlanCalculator
{
    public PlanQuote Compute(PlanCalcInput input)
    {
		var traffic = input.TrafficBytes;
		var users = input.Users ?? 1;
		var packages = traffic / 1073741824 / 25 ?? 0;

		return new PlanQuote
		{
			Price = 60000 + users * 10000 + (int)packages * 50000,
			Days = checked((short)(60 + (int)packages * 30 - 5 * Fine(users))),
			TrafficBytes = traffic,
			Connections = checked((byte)users),
			Bandwidth = null,
			BandwidthBurst = null,
		};
    }

    static int Fine(int users)
    {
		if (users <= 1) return 0;
		if (users >= 5) return users + 3;
		return (int)(4.5 * users - 3 - users * users / 2.0);
    }
}
'
WHERE Name = 'website'
GO
