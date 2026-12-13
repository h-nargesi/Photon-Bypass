-- Object: post-restore schema repair (local dev/test databases only).
--
-- Backups taken from the production database carry every user object on
-- the backup owner's schema ('daryavar'), while the local app, the
-- repositories and the test fixtures address everything through 'dbo'.
-- Run this script in the restored database right after every restore,
-- before starting the Portal or any test run.
--
-- Usage (connection = LocalDatabaseOptions:ConnectionString in
-- Backend/Portal/appsettings.Development.json):
--   sqlcmd -S . -d FastBypass -U sa -i "Scripts/move-schema-to-dbo.sql"
-- or open the file in SSMS with the restored database selected. The
-- script runs in the current database context and warns when the name is
-- neither FastBypass nor FastBypass_DbScenario. Change @Source below if
-- a backup ever carries a different schema name.
--
-- ALTER SCHEMA TRANSFER is metadata-only: data, constraints, indexes,
-- triggers, sequence values and extended properties move with their
-- objects. Synonyms moved to the target are re-pointed at the target
-- schema. Name collisions with existing target objects and per-object
-- failures (e.g. schema-bound dependencies) are skipped and reported in
-- the final result set; the source schema is dropped once it is empty.
-- The script is idempotent: running it again after success is a no-op.
SET NOCOUNT ON;

DECLARE @Source sysname = N'daryavar';
DECLARE @Target sysname = N'dbo';

PRINT N'Running against database ' + DB_NAME() + N'.';

IF DB_NAME() NOT IN (N'FastBypass', N'FastBypass_DbScenario')
	PRINT N'WARNING: current database is ' + DB_NAME() + N'; expected FastBypass or FastBypass_DbScenario.';

IF @Source = @Target
BEGIN
	PRINT N'Source and target schema are the same.';
	RETURN;
END

IF NOT EXISTS (SELECT 1 FROM sys.schemas WHERE name = @Source)
BEGIN
	PRINT N'Schema ' + QUOTENAME(@Source) + N' does not exist; nothing to move.';
	RETURN;
END

IF NOT EXISTS (SELECT 1 FROM sys.schemas WHERE name = @Target)
BEGIN
	PRINT N'Target schema ' + QUOTENAME(@Target) + N' does not exist in this database.';
	RETURN;
END

IF OBJECT_ID('tempdb..#MovePlan') IS NOT NULL DROP TABLE #MovePlan;
IF OBJECT_ID('tempdb..#MoveResult') IS NOT NULL DROP TABLE #MoveResult;
IF OBJECT_ID('tempdb..#TargetNames') IS NOT NULL DROP TABLE #TargetNames;

CREATE TABLE #MovePlan (SortKey int NOT NULL, Entity nvarchar(30) NOT NULL, [Name] sysname NOT NULL);
CREATE TABLE #MoveResult ([Object] sysname NOT NULL, [Status] nvarchar(12) NOT NULL, [Detail] nvarchar(4000) NULL);
CREATE TABLE #TargetNames ([Name] sysname NOT NULL PRIMARY KEY);

-- every name already taken on the target schema (objects, types, xml collections)
INSERT #TargetNames ([Name])
SELECT o.name FROM sys.objects o JOIN sys.schemas s ON s.schema_id = o.schema_id WHERE s.name = @Target
UNION
SELECT t.name FROM sys.types t JOIN sys.schemas s ON s.schema_id = t.schema_id WHERE s.name = @Target
UNION
SELECT x.name FROM sys.xml_schema_collections x JOIN sys.schemas s ON s.schema_id = x.schema_id WHERE s.name = @Target;

-- transfer plan: tables first (their constraints and triggers ride along),
-- then modules, then sequences/synonyms/queues, rules and old-style
-- defaults, alias types and xml collections.
INSERT #MovePlan (SortKey, Entity, [Name])
SELECT 10, N'OBJECT', o.name
FROM sys.objects o JOIN sys.schemas s ON s.schema_id = o.schema_id
WHERE s.name = @Source AND o.is_ms_shipped = 0 AND o.parent_object_id = 0 AND o.type = N'U';

INSERT #MovePlan (SortKey, Entity, [Name])
SELECT 20, N'OBJECT', o.name
FROM sys.objects o JOIN sys.schemas s ON s.schema_id = o.schema_id
WHERE s.name = @Source AND o.is_ms_shipped = 0 AND o.parent_object_id = 0
	AND o.type IN (N'V', N'P', N'FN', N'IF', N'TF', N'AF', N'PC', N'FS', N'FT');

INSERT #MovePlan (SortKey, Entity, [Name])
SELECT 30, N'OBJECT', o.name
FROM sys.objects o JOIN sys.schemas s ON s.schema_id = o.schema_id
WHERE s.name = @Source AND o.is_ms_shipped = 0 AND o.parent_object_id = 0
	AND o.type IN (N'SN', N'SO', N'SQ', N'R', N'D');

INSERT #MovePlan (SortKey, Entity, [Name])
SELECT 40, N'TYPE', t.name
FROM sys.types t JOIN sys.schemas s ON s.schema_id = t.schema_id
WHERE s.name = @Source AND t.is_table_type = 0 AND t.is_assembly_type = 0;

INSERT #MovePlan (SortKey, Entity, [Name])
SELECT 50, N'XML', x.name
FROM sys.xml_schema_collections x JOIN sys.schemas s ON s.schema_id = x.schema_id
WHERE s.name = @Source;

DECLARE @Planned int = (SELECT COUNT(*) FROM #MovePlan);
PRINT CAST(@Planned AS nvarchar(10)) + N' object(s) found on ' + QUOTENAME(@Source) + N'; transferring to ' + QUOTENAME(@Target) + N'.';

DECLARE @Entity nvarchar(30), @Name sysname, @Sql nvarchar(1000);
DECLARE MoveCursor CURSOR LOCAL FAST_FORWARD FOR
	SELECT Entity, [Name] FROM #MovePlan ORDER BY SortKey, [Name];
OPEN MoveCursor;
FETCH NEXT FROM MoveCursor INTO @Entity, @Name;
WHILE @@FETCH_STATUS = 0
BEGIN
	BEGIN TRY
		IF EXISTS (SELECT 1 FROM #TargetNames WHERE [Name] = @Name)
			INSERT #MoveResult ([Object], [Status], [Detail])
			VALUES (@Name, N'skipped', N'name already exists on ' + @Target + N'; resolve manually');
		ELSE
		BEGIN
			SET @Sql = N'ALTER SCHEMA ' + QUOTENAME(@Target) + N' TRANSFER '
				+ CASE @Entity
					WHEN N'TYPE' THEN N'TYPE::'
					WHEN N'XML' THEN N'XML SCHEMA COLLECTION::'
					ELSE N''
				END
				+ QUOTENAME(@Source) + N'.' + QUOTENAME(@Name) + N';';
			EXEC sys.sp_executesql @Sql;
			INSERT #MoveResult ([Object], [Status], [Detail]) VALUES (@Name, N'moved', NULL);
		END
	END TRY
	BEGIN CATCH
		INSERT #MoveResult ([Object], [Status], [Detail]) VALUES (@Name, N'FAILED', ERROR_MESSAGE());
	END CATCH;
	FETCH NEXT FROM MoveCursor INTO @Entity, @Name;
END
CLOSE MoveCursor;
DEALLOCATE MoveCursor;

-- synonyms keep their base name as text: re-point those whose base schema
-- is still the source (the one thing ALTER SCHEMA TRANSFER does not fix;
-- PARSENAME unbrackets the stored name parts)
DECLARE @Syn sysname, @Base nvarchar(1000), @NewBase nvarchar(1000), @Part1 sysname, @Part3 sysname;
DECLARE SynCursor CURSOR LOCAL FAST_FORWARD FOR
	SELECT sn.name, sn.base_object_name
	FROM sys.synonyms sn JOIN sys.schemas s ON s.schema_id = sn.schema_id
	WHERE s.name = @Target AND PARSENAME(sn.base_object_name, 2) = @Source;
OPEN SynCursor;
FETCH NEXT FROM SynCursor INTO @Syn, @Base;
WHILE @@FETCH_STATUS = 0
BEGIN
	BEGIN TRY
		SET @Part1 = PARSENAME(@Base, 1);
		SET @Part3 = PARSENAME(@Base, 3); -- database part of a 3-part base name, kept as-is
		IF @Part3 IS NULL
			SET @NewBase = QUOTENAME(@Target) + N'.' + QUOTENAME(@Part1);
		ELSE
			SET @NewBase = QUOTENAME(@Part3) + N'.' + QUOTENAME(@Target) + N'.' + QUOTENAME(@Part1);
		SET @Sql = N'DROP SYNONYM ' + QUOTENAME(@Target) + N'.' + QUOTENAME(@Syn) + N';';
		EXEC (@Sql);
		SET @Sql = N'CREATE SYNONYM ' + QUOTENAME(@Target) + N'.' + QUOTENAME(@Syn) + N' FOR ' + @NewBase + N';';
		EXEC (@Sql);
		PRINT N'Synonym ' + QUOTENAME(@Target) + N'.' + QUOTENAME(@Syn) + N' re-pointed to ' + @NewBase + N'.';
	END TRY
	BEGIN CATCH
		PRINT N'Synonym ' + QUOTENAME(@Target) + N'.' + QUOTENAME(@Syn) + N' could not be re-pointed: ' + ERROR_MESSAGE();
	END CATCH;
	FETCH NEXT FROM SynCursor INTO @Syn, @Base;
END
CLOSE SynCursor;
DEALLOCATE SynCursor;

-- leftovers: anything still on the source schema blocks its removal
DECLARE @LeftoverObjects int, @LeftoverTypes int, @LeftoverTableTypes int, @LeftoverXml int;
SELECT
	@LeftoverObjects = (SELECT COUNT(*) FROM sys.objects o JOIN sys.schemas s ON s.schema_id = o.schema_id
		WHERE s.name = @Source AND o.is_ms_shipped = 0 AND o.parent_object_id = 0),
	@LeftoverTypes = (SELECT COUNT(*) FROM sys.types t JOIN sys.schemas s ON s.schema_id = t.schema_id
		WHERE s.name = @Source AND t.is_table_type = 0 AND t.is_assembly_type = 0),
	@LeftoverTableTypes = (SELECT COUNT(*) FROM sys.table_types tt JOIN sys.schemas s ON s.schema_id = tt.schema_id
		WHERE s.name = @Source),
	@LeftoverXml = (SELECT COUNT(*) FROM sys.xml_schema_collections x JOIN sys.schemas s ON s.schema_id = x.schema_id
		WHERE s.name = @Source);

IF @LeftoverTableTypes > 0
	PRINT N'Table types on ' + QUOTENAME(@Source) + N' cannot be transferred; drop and recreate them on ' + @Target + N'.';

-- users whose default schema is the source keep creating objects there after the repair
DECLARE @User sysname;
DECLARE UserCursor CURSOR LOCAL FAST_FORWARD FOR
	SELECT dp.name FROM sys.database_principals dp
	WHERE dp.default_schema_name = @Source;
OPEN UserCursor;
FETCH NEXT FROM UserCursor INTO @User;
WHILE @@FETCH_STATUS = 0
BEGIN
	BEGIN TRY
		SET @Sql = N'ALTER USER ' + QUOTENAME(@User) + N' WITH DEFAULT_SCHEMA = ' + QUOTENAME(@Target) + N';';
		EXEC (@Sql);
		PRINT N'Default schema of user ' + QUOTENAME(@User) + N' changed to ' + @Target + N'.';
	END TRY
	BEGIN CATCH
		PRINT N'Could not change the default schema of user ' + QUOTENAME(@User) + N': ' + ERROR_MESSAGE();
	END CATCH;
	FETCH NEXT FROM UserCursor INTO @User;
END
CLOSE UserCursor;
DEALLOCATE UserCursor;

IF @LeftoverObjects + @LeftoverTypes + @LeftoverTableTypes + @LeftoverXml = 0
BEGIN
	BEGIN TRY
		SET @Sql = N'DROP SCHEMA ' + QUOTENAME(@Source) + N';';
		EXEC (@Sql);
		PRINT N'Schema ' + QUOTENAME(@Source) + N' dropped.';
	END TRY
	BEGIN CATCH
		PRINT N'Schema ' + QUOTENAME(@Source) + N' could not be dropped: ' + ERROR_MESSAGE();
	END CATCH
END
ELSE
	PRINT N'Schema ' + QUOTENAME(@Source) + N' kept: '
		+ CAST(@LeftoverObjects + @LeftoverTypes + @LeftoverTableTypes + @LeftoverXml AS nvarchar(10))
		+ N' object(s) could not be moved (see the result table).';

IF EXISTS (SELECT 1 FROM sys.database_principals WHERE name = @Source)
	PRINT N'Database user ' + QUOTENAME(@Source) + N' was left in place; drop it with DROP USER ' + QUOTENAME(@Source) + N' if it is not needed.';

IF EXISTS (SELECT 1 FROM sys.synonyms sn JOIN sys.schemas s ON s.schema_id = sn.schema_id
		WHERE s.name = @Target AND PARSENAME(sn.base_object_name, 2) = @Source)
	PRINT N'NOTE: some synonyms on ' + @Target + N' still name the source schema in their base object; review them.';

IF EXISTS (SELECT 1 FROM sys.sql_modules m WHERE m.definition LIKE N'%' + @Source + N'%')
BEGIN
	PRINT N'NOTE: module texts below still name the source schema; review them.';
	SELECT SCHEMA_NAME(o.schema_id) + N'.' + o.name AS [Module referencing the source schema]
	FROM sys.sql_modules m JOIN sys.objects o ON o.object_id = m.object_id
	WHERE m.definition LIKE N'%' + @Source + N'%';
END

DECLARE @Moved int, @Skipped int, @Failed int;
SELECT
	@Moved = ISNULL(SUM(CASE WHEN [Status] = N'moved' THEN 1 ELSE 0 END), 0),
	@Skipped = ISNULL(SUM(CASE WHEN [Status] = N'skipped' THEN 1 ELSE 0 END), 0),
	@Failed = ISNULL(SUM(CASE WHEN [Status] = N'FAILED' THEN 1 ELSE 0 END), 0)
FROM #MoveResult;

PRINT CAST(@Moved AS nvarchar(10)) + N' moved, '
	+ CAST(@Skipped AS nvarchar(10)) + N' skipped, '
	+ CAST(@Failed AS nvarchar(10)) + N' failed.';

SELECT [Object], [Status], [Detail]
FROM #MoveResult
ORDER BY CASE [Status] WHEN N'FAILED' THEN 0 WHEN N'skipped' THEN 1 ELSE 2 END, [Object];

IF @Failed + @LeftoverObjects + @LeftoverTypes + @LeftoverTableTypes + @LeftoverXml > 0
BEGIN
	DECLARE @Err nvarchar(4000) = CAST(@Failed + @LeftoverObjects + @LeftoverTypes + @LeftoverTableTypes + @LeftoverXml AS nvarchar(10))
		+ N' object(s) were not moved to ' + @Target + N'; see the result table.';
	RAISERROR(@Err, 16, 1);
END
