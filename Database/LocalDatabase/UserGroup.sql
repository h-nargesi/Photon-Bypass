USE FastBypass;
GO

IF OBJECT_ID('UserGroup') IS NULL
CREATE TABLE UserGroup (
	Id			INT IDENTITY	NOT NULL	CONSTRAINT PK_UserGroup_Id PRIMARY KEY,
	-- Stable identifier. "website" is the system group and cannot be deleted.
	Code		VARCHAR(32)		NOT NULL	CONSTRAINT UK_UserGroup_Code UNIQUE,
	Title		NVARCHAR(50)	NOT NULL,
	-- null = hourly sweep off for members; the purchase floor then uses 0.
	-- A set value is the floor and must be <= 0 (Docs/28).
	Threshold	INT				NULL		CONSTRAINT CK_UserGroup_Threshold CHECK (Threshold IS NULL OR Threshold <= 0),
	Created		DATETIME		NOT NULL	CONSTRAINT DF_UserGroup_Created DEFAULT GETDATE()
)
GO

IF NOT EXISTS (SELECT 1 FROM UserGroup WHERE Code = 'website')
INSERT INTO UserGroup (Code, Title) VALUES ('website', N'وب سایت')
GO
