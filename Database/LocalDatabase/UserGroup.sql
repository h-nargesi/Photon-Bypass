USE FastBypass;
GO

IF OBJECT_ID('UserGroup') IS NULL
CREATE TABLE UserGroup (
	Id			INT IDENTITY	NOT NULL	CONSTRAINT PK_UserGroup_Id PRIMARY KEY,
	-- Stable identifier. "website" is the system group and cannot be deleted.
	Code		VARCHAR(32)		NOT NULL	CONSTRAINT UK_UserGroup_Code UNIQUE,
	Title		NVARCHAR(50)	NOT NULL,
	-- Docs/56 D4 (amending Docs/28): mandatory floor, always <= 0, default 0.
	-- A negative value is the group's credit facility; 0 = no facility.
	Threshold	INT				NOT NULL	CONSTRAINT DF_UserGroup_Threshold DEFAULT 0
											CONSTRAINT CK_UserGroup_Threshold CHECK (Threshold <= 0),
	Created		DATETIME		NOT NULL	CONSTRAINT DF_UserGroup_Created DEFAULT GETDATE()
)
GO

-- Docs/56 D4: the threshold became mandatory (NOT NULL DEFAULT 0 — Docs/51 §4:
-- every group is swept; "null = sweep off" is retired). The guarded block
-- backfills pre-existing NULLs to zero (production holds none — Docs/55 §1),
-- makes the column NOT NULL, adds the named default, and swaps the CHECK that
-- allowed NULL for the plain <= 0 one. Idempotent: the guards find nothing on
-- a second run.
UPDATE UserGroup
SET    Threshold = 0
WHERE  Threshold IS NULL
GO

IF EXISTS (SELECT * FROM sys.columns
           WHERE object_id = OBJECT_ID('UserGroup') AND name = 'Threshold' AND is_nullable = 1)
	ALTER TABLE UserGroup ALTER COLUMN Threshold INT NOT NULL
GO

IF NOT EXISTS (SELECT * FROM sys.default_constraints WHERE name = 'DF_UserGroup_Threshold')
	ALTER TABLE UserGroup ADD CONSTRAINT DF_UserGroup_Threshold DEFAULT 0 FOR Threshold
GO

IF EXISTS (SELECT * FROM sys.check_constraints
           WHERE name = 'CK_UserGroup_Threshold' AND definition LIKE '%IS NULL%')
	ALTER TABLE UserGroup DROP CONSTRAINT CK_UserGroup_Threshold
GO

IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE name = 'CK_UserGroup_Threshold')
	ALTER TABLE UserGroup ADD CONSTRAINT CK_UserGroup_Threshold CHECK (Threshold <= 0)
GO

IF NOT EXISTS (SELECT 1 FROM UserGroup WHERE Code = 'website')
INSERT INTO UserGroup (Code, Title) VALUES ('website', N'وب سایت')
GO
