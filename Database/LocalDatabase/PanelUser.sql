USE FastBypass;
GO

IF OBJECT_ID('PanelUser') IS NULL BEGIN
	CREATE TABLE PanelUser (
		Id					INT IDENTITY	NOT NULL	CONSTRAINT PK_PanelUser_Id PRIMARY KEY,
		-- Panel-only status (Docs/22 D12): 0=Active, 2=Deactivated (login blocked).
		-- VPN suspension is per-account on the VPN table, never here.
		Status				TINYINT			NOT NULL	CONSTRAINT DF_PanelUser_Status DEFAULT 0,
		Username			VARCHAR(255)	NOT NULL	CONSTRAINT UK_PanelUser_Username UNIQUE,
		-- Docs/42: namespace root of this user's future VPN usernames
		-- (register/create default = Username). NULL = new-account creation
		-- frozen for this user — the admin's deliberate clear (set-prefix).
		AccountPrefix		VARCHAR(18)		NULL,
		Password			VARCHAR(200)	NOT NULL,
		Owner				INT					NULL	CONSTRAINT FK_PanelUser_Owner_PanelUser FOREIGN KEY REFERENCES PanelUser (Id),
		Created				DATETIME		NOT NULL	CONSTRAINT DF_PanelUser_Created DEFAULT GETDATE(),
		Name				NVARCHAR(15)		NULL,
		Surname				NVARCHAR(15)		NULL,
		Mobile				VARCHAR(13)			NULL,
		Email				VARCHAR(320)		NULL,
		IsMobileValid		BIT				NOT NULL	CONSTRAINT DF_PanelUser_IsMobileValid DEFAULT 0,
		IsEmailValid		BIT				NOT NULL	CONSTRAINT DF_PanelUser_IsEmailValid DEFAULT 0,
	-- Docs/28: null only for the admin. Every other user belongs to one group.
	GroupId				INT				NULL	CONSTRAINT FK_PanelUser_GroupId_UserGroup FOREIGN KEY REFERENCES UserGroup (Id),
	-- Docs/56 D5: personal threshold override (null = inherit the group floor).
	PersonalThreshold	INT				NULL	CONSTRAINT CK_PanelUser_PersonalThreshold CHECK (PersonalThreshold IS NULL OR PersonalThreshold <= 0),
		-- Docs/40: the ordered user-type ladder — 0=Dependent, 1=Customer,
		-- 2=AccountCreator, 3=Manager, 4=Admin. Owner != NULL forces
		-- Dependent (CK_PanelUser_Type_Owner below). Role/UserType stay
		-- physical this release (unread); they go the next release.
		[Type]				TINYINT			NOT NULL	CONSTRAINT DF_PanelUser_Type DEFAULT 0,
		UserType			INT				NOT NULL	CONSTRAINT DF_PanelUser_UserType DEFAULT 0,
		-- Docs/20 D2/D9: 0=User, 1=Manager, 2=Admin
		Role				TINYINT			NOT NULL	CONSTRAINT DF_PanelUser_Role DEFAULT 0,
		Description			VARCHAR(255)		NULL,
		-- Telegram deep-link binding; the connection itself is the proof of
		-- validity, so no IsXxxValid flag exists for this column
		TelegramChatId		BIGINT				NULL
	)
	-- No admin seed: the first-release admin is created at deploy time with a
	-- real password by DeployCli (Scripts/deploy.sh — see Docs/19-deploy-runbook.md).
	-- The test-only admin/admin fixture lives in Backend/Tests/Data/Sql/DbScenario/init.sql.
END
GO

-- Filtered (NULLs excluded): Email and Mobile are optional, and an unfiltered
-- unique index would allow only one NULL row. These close the registration
-- CheckUniqueData -> INSERT TOCTOU window (Docs/14 L11).
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'UK_PanelUser_Email')
CREATE UNIQUE NONCLUSTERED INDEX UK_PanelUser_Email
ON PanelUser(Email) WHERE Email IS NOT NULL;
GO

IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'UK_PanelUser_Mobile')
CREATE UNIQUE NONCLUSTERED INDEX UK_PanelUser_Mobile
ON PanelUser(Mobile) WHERE Mobile IS NOT NULL;
GO

-- Same filtered pattern for the Telegram chat: optional column, but one chat
-- can belong to only one user (the bot's "already linked elsewhere" reply
-- comes from this index).
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'UK_PanelUser_TelegramChatId')
CREATE UNIQUE NONCLUSTERED INDEX UK_PanelUser_TelegramChatId
ON PanelUser(TelegramChatId) WHERE TelegramChatId IS NOT NULL;
GO

-- Re-run on a database created before Docs/28: the CREATE above is skipped
-- once the table exists, so the column arrives here. The startup sweep then
-- puts every non-admin with an empty group into "website".
IF COL_LENGTH('PanelUser', 'GroupId') IS NULL
ALTER TABLE PanelUser ADD GroupId INT NULL
	CONSTRAINT FK_PanelUser_GroupId_UserGroup FOREIGN KEY REFERENCES UserGroup (Id);
GO

IF COL_LENGTH('PanelUser', 'GroupId') IS NOT NULL
   AND NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_PanelUser_GroupId')
CREATE INDEX IX_PanelUser_GroupId ON PanelUser(GroupId) WHERE GroupId IS NOT NULL;
GO

-- Docs/40: Role+UserType became the ordered Type ladder. The guarded block
-- runs once on a database created before Docs/40: it adds the column and
-- backfills every row — Admin from Role=2, Manager from Role=1, a dependent
-- from Owner, everyone else Customer. The UserType bits are deliberately
-- ignored (the retired bits 1/2 keep stored values; AllowSelfService is
-- superseded by Type >= Customer), so every pre-existing ownerless
-- non-manager lands on Customer. Report before deploying: managers that
-- still have an Owner (the migration claim says none) — the CHECK below
-- would reject that data on purpose.
IF COL_LENGTH('PanelUser', 'Type') IS NULL BEGIN
	ALTER TABLE PanelUser ADD [Type] TINYINT NOT NULL CONSTRAINT DF_PanelUser_Type DEFAULT 0;
END
GO
IF NOT EXISTS (SELECT * FROM PanelUser WHERE [Type] != 0) BEGIN
	UPDATE PanelUser SET [Type] = CASE
		WHEN Role = 2 THEN 4 /* Admin */
		WHEN Role = 1 THEN 3 /* Manager */
		WHEN Owner IS NOT NULL THEN 0 /* Dependent */
		ELSE 1 /* Customer */
	END;
END
GO

-- Docs/40 D2 (the ownership rule): an owned user is always a Dependent, and
-- only a Dependent may carry an Owner. The constraint lands after the
-- backfill — on a fresh database it guards every insert from the start.
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE name = 'CK_PanelUser_Type_Owner')
ALTER TABLE PanelUser ADD CONSTRAINT CK_PanelUser_Type_Owner CHECK (Owner IS NULL OR [Type] = 0);
GO


-- Docs/42: the account-prefix namespace. The guarded block adds the column
-- on a database created before Docs/42 and leaves every existing row NULL.
-- There is no backfill: an admin sets AccountPrefix per user. New
-- registrations still default the prefix to the panel username in
-- application code. NULL stays legal for any number of rows (the freeze).
IF COL_LENGTH('PanelUser', 'AccountPrefix') IS NULL BEGIN
	ALTER TABLE PanelUser ADD AccountPrefix VARCHAR(18) NULL;
END
GO

-- Docs/42: same filtered pattern as Email/Mobile — NULL (no prefix) is
-- legal for many users, a set prefix belongs to one user. The friendly
-- set-prefix 409 of the application closes first; this index closes the
-- CheckUniqueData -> INSERT TOCTOU window.
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'UK_PanelUser_AccountPrefix')
CREATE UNIQUE NONCLUSTERED INDEX UK_PanelUser_AccountPrefix
ON PanelUser(AccountPrefix) WHERE AccountPrefix IS NOT NULL;
GO

-- Docs/56 D5: the personal threshold override (nullable, always <= 0). NULL
-- inherits the group floor; a set value overrides it for this payer
-- (Docs/51 §4). The guarded block adds the column with no backfill — every
-- existing row inherits its group floor at the cutover. Phase 1 adds storage
-- only: the effective-floor reads and the admin edit surface land with the
-- phases that consume them.
IF COL_LENGTH('PanelUser', 'PersonalThreshold') IS NULL BEGIN
	ALTER TABLE PanelUser ADD PersonalThreshold INT NULL;
END
GO

IF COL_LENGTH('PanelUser', 'PersonalThreshold') IS NOT NULL
   AND NOT EXISTS (SELECT * FROM sys.check_constraints WHERE name = 'CK_PanelUser_PersonalThreshold')
ALTER TABLE PanelUser ADD CONSTRAINT CK_PanelUser_PersonalThreshold
	CHECK (PersonalThreshold IS NULL OR PersonalThreshold <= 0);
GO

-- Docs/28/29: the pricing group replaced CalculationMethod and nothing reads
-- it anymore. Re-run on a database created before Docs/29: the foreign key is
-- looked up by target instead of by name, then the column goes. Check before
-- deploying that no user still relies on the calculator it pointed to
-- (Docs/19 "data migrations").
IF COL_LENGTH('PanelUser', 'CalculationMethod') IS NOT NULL BEGIN
	DECLARE @price_fk sysname = (SELECT name FROM sys.foreign_keys
		WHERE parent_object_id = OBJECT_ID('PanelUser') AND OBJECT_NAME(referenced_object_id) = 'Price');

	IF @price_fk IS NOT NULL
	EXEC('ALTER TABLE PanelUser DROP CONSTRAINT ' + @price_fk);

	ALTER TABLE PanelUser DROP COLUMN CalculationMethod;
END
GO
