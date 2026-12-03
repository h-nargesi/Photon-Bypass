USE FastBypass;
GO

IF OBJECT_ID('Price') IS NULL
CREATE TABLE Price (
	Id					INT IDENTITY	NOT NULL	CONSTRAINT PK_Price_Id PRIMARY KEY,
	-- Docs/29: 0 = Inactive, 1 = Active (the home page lists Active rows).
	State				TINYINT			NOT NULL	CONSTRAINT DF_Price_State DEFAULT 1,
	Title				NVARCHAR(15)	NOT NULL,
	Caption				NVARCHAR(255)	NOT NULL,
	Description			NVARCHAR(255)	NOT NULL,
	Created				DATETIME		NOT NULL	CONSTRAINT DF_Price_Created DEFAULT GETDATE()
)
GO

-- Re-run on a database created before Docs/29 (Docs/19 "data migrations").
-- The old catalog had 0 = Inactive, 1 = Active-but-hidden, 2 = Visible, and
-- only 2 was shown; the new one has 0 = Inactive, 1 = Active. One-time: both
-- guards must hold, and nothing writes 2 anymore, so a second run is a no-op.
-- The legacy-column guard matters: a hand-written 2 in the new model must
-- never flip every Active row to Inactive.
IF COL_LENGTH('Price', 'IsDefault') IS NOT NULL AND EXISTS (SELECT 1 FROM Price WHERE State = 2)
BEGIN
	UPDATE Price SET State = 0 WHERE State = 1	-- old Active-but-hidden: Inactive (the home page does not change)
	UPDATE Price SET State = 1 WHERE State = 2	-- old Visible: Active
END
GO

-- The default of a table created before Docs/29 is still 2.
IF EXISTS (SELECT 1 FROM sys.default_constraints
           WHERE name = 'DF_Price_State' AND parent_object_id = OBJECT_ID('Price') AND [definition] LIKE '%(2)%')
BEGIN
	ALTER TABLE Price DROP CONSTRAINT DF_Price_State
	ALTER TABLE Price ADD CONSTRAINT DF_Price_State DEFAULT 1 FOR State
END
GO

IF COL_LENGTH('Price', 'IsDefault') IS NOT NULL BEGIN
	ALTER TABLE Price DROP CONSTRAINT DF_Price_IsDefault
	ALTER TABLE Price DROP COLUMN IsDefault
END
GO

IF COL_LENGTH('Price', 'CalculatorCode') IS NOT NULL
ALTER TABLE Price DROP COLUMN CalculatorCode
GO
