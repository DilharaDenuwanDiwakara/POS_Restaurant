SET ANSI_NULLS ON;
GO
SET QUOTED_IDENTIFIER ON;
GO
SET XACT_ABORT ON;
GO

CREATE OR ALTER PROCEDURE [Sales].[uspGetActiveTillShift]
    @MachineName NVARCHAR(100),
    @UserId INT,
    @BranchId INT
AS
BEGIN
    SET NOCOUNT ON;

    DECLARE @NormalizedMachineName NVARCHAR(100) =
        NULLIF(UPPER(LTRIM(RTRIM(@MachineName))), N'');
    DECLARE @TillId INT;
    DECLARE @RegisterName NVARCHAR(100);
    DECLARE @ShiftId INT;
    DECLARE @ShiftUserId INT;

    IF @NormalizedMachineName IS NULL
        THROW 51010, 'A valid machine name is required.', 1;

    IF @UserId <= 0 OR @BranchId <= 0
        THROW 51011, 'A valid user and branch are required.', 1;

    SELECT TOP (1)
        @TillId = pr.[Id],
        @RegisterName = pr.[RegisterName]
    FROM [System].[POSRegister] pr
    WHERE pr.[IsActive] = 1
      AND pr.[BranchId] = @BranchId
      AND pr.[MachineName] IS NOT NULL
      AND UPPER(LTRIM(RTRIM(pr.[MachineName]))) = @NormalizedMachineName
    ORDER BY pr.[Id];

    IF @TillId IS NULL
    BEGIN
        IF EXISTS
        (
            SELECT 1
            FROM [System].[POSRegister] pr
            WHERE pr.[IsActive] = 1
              AND pr.[MachineName] IS NOT NULL
              AND UPPER(LTRIM(RTRIM(pr.[MachineName]))) = @NormalizedMachineName
        )
            THROW 51012, 'This POS terminal is registered to another branch.', 1;

        THROW 51013, 'Unregistered Terminal', 1;
    END;

    SELECT TOP (1)
        @ShiftId = s.[Id],
        @ShiftUserId = s.[UserId]
    FROM [Sales].[Shift] s
    WHERE s.[TillId] = @TillId
      AND s.[BranchId] = @BranchId
      AND s.[Status] IN ('OPEN', 'PENDING')
    ORDER BY s.[StartTime] DESC;

    IF @ShiftId IS NOT NULL AND @ShiftUserId <> @UserId
        THROW 51014, 'This register has an open shift belonging to another cashier.', 1;

    SELECT
        @TillId AS [TillId],
        @RegisterName AS [RegisterName],
        @ShiftId AS [ShiftId],
        CAST(CASE WHEN @ShiftId IS NULL THEN 1 ELSE 0 END AS BIT) AS [RequiresFloat];
END;
GO

CREATE OR ALTER PROCEDURE [Sales].[uspOpenShift]
    @UserId INT,
    @BranchId INT,
    @TillId INT = NULL,
    @RegisterId INT = NULL,
    @StartingFloat DECIMAL(18,2)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @ResolvedRegisterId INT = ISNULL(@RegisterId, @TillId);

    IF @UserId <= 0 OR @BranchId <= 0 OR @ResolvedRegisterId IS NULL
        THROW 51015, 'A valid user, branch and POS register are required.', 1;

    IF @StartingFloat < 0
        THROW 51000, 'Starting float cannot be negative.', 1;

    BEGIN TRANSACTION;

    IF NOT EXISTS
    (
        SELECT 1
        FROM [System].[POSRegister] pr WITH (UPDLOCK, HOLDLOCK)
        WHERE pr.[Id] = @ResolvedRegisterId
          AND pr.[BranchId] = @BranchId
          AND pr.[IsActive] = 1
    )
    BEGIN
        ROLLBACK TRANSACTION;
        THROW 51016, 'The selected POS register does not belong to this branch.', 1;
    END;

    IF NOT EXISTS
    (
        SELECT 1
        FROM [Auth].[User] u
        WHERE u.[Id] = @UserId
          AND u.[DefaultBranchId] = @BranchId
          AND u.[IsActive] = 1
    )
    BEGIN
        ROLLBACK TRANSACTION;
        THROW 51017, 'The cashier does not belong to the selected branch.', 1;
    END;

    IF EXISTS
    (
        SELECT 1
        FROM [Sales].[Shift]
        WHERE [TillId] = @ResolvedRegisterId
          AND [Status] IN ('OPEN', 'PENDING')
    )
    BEGIN
        ROLLBACK TRANSACTION;
        THROW 51018, 'This register already has an open shift. The previous cashier must close it first.', 1;
    END;

    IF EXISTS
    (
        SELECT 1
        FROM [Sales].[Shift]
        WHERE [UserId] = @UserId
          AND [Status] IN ('OPEN', 'PENDING')
    )
    BEGIN
        ROLLBACK TRANSACTION;
        THROW 51001, 'An active shift already exists for this user.', 1;
    END;

    INSERT INTO [Sales].[Shift]
    (
        [UserId], [BranchId], [TillId], [StartTime], [StartingFloat], [Status]
    )
    VALUES
    (
        @UserId, @BranchId, @ResolvedRegisterId, GETDATE(), @StartingFloat, 'OPEN'
    );

    DECLARE @NewShiftId INT = SCOPE_IDENTITY();
    COMMIT TRANSACTION;

    SELECT
        s.[Id], s.[UserId], s.[BranchId], s.[TillId],
        pr.[RegisterName] AS [TillName],
        COALESCE(NULLIF(LTRIM(RTRIM(u.[FullName])), ''), u.[Username]) AS [CashierName],
        s.[StartTime], s.[EndTime], s.[StartingFloat], s.[Status]
    FROM [Sales].[Shift] s
    LEFT JOIN [System].[POSRegister] pr ON pr.[Id] = s.[TillId]
    LEFT JOIN [Auth].[User] u ON u.[Id] = s.[UserId]
    WHERE s.[Id] = @NewShiftId;
END;
GO

/* Inject the same branch/user/register guard into the existing, larger sales procedures. */
DECLARE @Definition NVARCHAR(MAX) = OBJECT_DEFINITION(OBJECT_ID(N'[Sales].[uspInsertSales]'));
IF @Definition IS NULL
    THROW 51050, 'Sales.uspInsertSales was not found.', 1;

IF CHARINDEX(N'The selected shift is not valid for this cashier and branch.', @Definition) = 0
BEGIN
    DECLARE @ProcedureKeyword INT = CHARINDEX(N'PROCEDURE', UPPER(@Definition));
    SET @Definition = STUFF(@Definition, 1, @ProcedureKeyword - 1, N'ALTER ');

    DECLARE @TryAnchor INT = CHARINDEX(N'BEGIN TRY', UPPER(@Definition));
    IF @TryAnchor = 0
        THROW 51051, 'Unable to patch Sales.uspInsertSales safely.', 1;

    SET @Definition = STUFF(
        @Definition,
        @TryAnchor + LEN(N'BEGIN TRY'),
        0,
        N'

        IF @ShiftId IS NULL OR NOT EXISTS
        (
            SELECT 1
            FROM [Sales].[Shift] s
            INNER JOIN [System].[POSRegister] pr ON pr.[Id] = s.[TillId]
            WHERE s.[Id] = @ShiftId
              AND s.[UserId] = @CreatedBy
              AND s.[BranchId] = @BranchId
              AND pr.[BranchId] = @BranchId
              AND pr.[IsActive] = 1
              AND s.[Status] IN (''OPEN'', ''PENDING'')
        )
            THROW 51021, ''The selected shift is not valid for this cashier and branch.'', 1;
');

    EXEC sys.sp_executesql @Definition;
END;
GO

DECLARE @Definition NVARCHAR(MAX) = OBJECT_DEFINITION(OBJECT_ID(N'[Sales].[uspHoldSale]'));
IF @Definition IS NULL
    THROW 51052, 'Sales.uspHoldSale was not found.', 1;

IF CHARINDEX(N'The selected shift is not valid for this cashier and branch.', @Definition) = 0
BEGIN
    DECLARE @ProcedureKeyword INT = CHARINDEX(N'PROCEDURE', UPPER(@Definition));
    SET @Definition = STUFF(@Definition, 1, @ProcedureKeyword - 1, N'ALTER ');

    DECLARE @TryAnchor INT = CHARINDEX(N'BEGIN TRY', UPPER(@Definition));
    IF @TryAnchor = 0
        THROW 51053, 'Unable to patch Sales.uspHoldSale safely.', 1;

    SET @Definition = STUFF(
        @Definition,
        @TryAnchor + LEN(N'BEGIN TRY'),
        0,
        N'

        IF @ShiftId IS NULL OR NOT EXISTS
        (
            SELECT 1
            FROM [Sales].[Shift] s
            INNER JOIN [System].[POSRegister] pr ON pr.[Id] = s.[TillId]
            WHERE s.[Id] = @ShiftId
              AND s.[UserId] = @CreatedBy
              AND s.[BranchId] = @BranchId
              AND pr.[BranchId] = @BranchId
              AND pr.[IsActive] = 1
              AND s.[Status] IN (''OPEN'', ''PENDING'')
        )
            THROW 51021, ''The selected shift is not valid for this cashier and branch.'', 1;
');

    EXEC sys.sp_executesql @Definition;
END;
GO

/* Finalization revalidates the stored branch/shift against the cashier. */
DECLARE @Definition NVARCHAR(MAX) = OBJECT_DEFINITION(OBJECT_ID(N'[Sales].[uspFinalizeSale]'));
IF @Definition IS NULL
    THROW 51054, 'Sales.uspFinalizeSale was not found.', 1;

IF CHARINDEX(N'The sale shift is no longer valid for this cashier and branch.', @Definition) = 0
BEGIN
    DECLARE @ProcedureKeyword INT = CHARINDEX(N'PROCEDURE', UPPER(@Definition));
    SET @Definition = STUFF(@Definition, 1, @ProcedureKeyword - 1, N'ALTER ');
    SET @Definition = REPLACE(
        @Definition,
        N'DECLARE @BranchId INT, @OrderId INT',
        N'DECLARE @BranchId INT, @ShiftId INT, @OrderId INT');
    SET @Definition = REPLACE(
        @Definition,
        N'@BranchId = BranchId, @OrderId = OrderId',
        N'@BranchId = BranchId, @ShiftId = ShiftId, @OrderId = OrderId');

    DECLARE @Anchor NVARCHAR(200) = N'IF @BranchId IS NULL THROW 52000, ''Sale ID not found.'', 1;';
    DECLARE @AnchorPosition INT = CHARINDEX(@Anchor, @Definition);
    IF @AnchorPosition = 0 OR CHARINDEX(N'@ShiftId INT', @Definition) = 0
        THROW 51055, 'Unable to patch Sales.uspFinalizeSale safely.', 1;

    SET @Definition = STUFF(
        @Definition,
        @AnchorPosition + LEN(@Anchor),
        0,
        N'

        IF @ShiftId IS NULL OR NOT EXISTS
        (
            SELECT 1
            FROM [Sales].[Shift] s
            INNER JOIN [System].[POSRegister] pr ON pr.[Id] = s.[TillId]
            WHERE s.[Id] = @ShiftId
              AND s.[UserId] = @CreatedBy
              AND s.[BranchId] = @BranchId
              AND pr.[BranchId] = @BranchId
              AND pr.[IsActive] = 1
              AND s.[Status] IN (''OPEN'', ''PENDING'')
        )
            THROW 51022, ''The sale shift is no longer valid for this cashier and branch.'', 1;
');

    EXEC sys.sp_executesql @Definition;
END;
GO

/*
   CREATE/ALTER captures ANSI_NULLS and QUOTED_IDENTIFIER in procedure metadata.
   Recompile the dynamically patched procedures under the required settings even
   when their validation guard was installed by an earlier migration run.
*/
SET ANSI_NULLS ON;
GO
SET QUOTED_IDENTIFIER ON;
GO
DECLARE @Procedures TABLE
(
    [RowId] INT IDENTITY(1,1) NOT NULL,
    [ObjectName] NVARCHAR(261) NOT NULL
);

INSERT INTO @Procedures ([ObjectName])
VALUES
    (N'[Sales].[uspInsertSales]'),
    (N'[Sales].[uspHoldSale]'),
    (N'[Sales].[uspFinalizeSale]');

DECLARE @RowId INT = 1;
DECLARE @RowCount INT = (SELECT COUNT(*) FROM @Procedures);
DECLARE @ObjectName NVARCHAR(261);
DECLARE @StoredDefinition NVARCHAR(MAX);
DECLARE @StoredProcedureKeyword INT;

WHILE @RowId <= @RowCount
BEGIN
    SELECT @ObjectName = [ObjectName]
    FROM @Procedures
    WHERE [RowId] = @RowId;

    SET @StoredDefinition = OBJECT_DEFINITION(OBJECT_ID(@ObjectName));
    IF @StoredDefinition IS NULL
        THROW 51056, 'Unable to recompile a sales procedure with required SET options.', 1;

    SET @StoredProcedureKeyword = CHARINDEX(N'PROCEDURE', UPPER(@StoredDefinition));
    SET @StoredDefinition = STUFF(
        @StoredDefinition,
        1,
        @StoredProcedureKeyword - 1,
        N'ALTER ');

    EXEC sys.sp_executesql @StoredDefinition;
    SET @RowId += 1;
END;
GO

CREATE OR ALTER PROCEDURE [Sales].[uspCloseShift]
    @ShiftId INT,
    @UserId INT,
    @BranchId INT,
    @PhysicalCashDrop DECIMAL(18,2)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @PhysicalCashDrop < 0
        THROW 51002, 'Physical cash cannot be negative.', 1;

    DECLARE
        @ShiftUserId INT,
        @ShiftBranchId INT,
        @TillId INT,
        @StartTime DATETIME,
        @StartingFloat DECIMAL(18,2),
        @ShiftStatus VARCHAR(20),
        @SystemCash DECIMAL(18,2),
        @Variance DECIMAL(18,2),
        @ReconciliationId INT;

    BEGIN TRY
        BEGIN TRANSACTION;

        SELECT
            @ShiftUserId = s.[UserId],
            @ShiftBranchId = s.[BranchId],
            @TillId = s.[TillId],
            @StartTime = s.[StartTime],
            @StartingFloat = s.[StartingFloat],
            @ShiftStatus = s.[Status]
        FROM [Sales].[Shift] s WITH (UPDLOCK, ROWLOCK)
        WHERE s.[Id] = @ShiftId;

        IF @StartTime IS NULL
            THROW 51003, 'Shift not found.', 1;

        IF @ShiftUserId <> @UserId
            THROW 51004, 'Shift owner mismatch. You cannot close a shift belonging to another user.', 1;

        IF @ShiftBranchId <> @BranchId
            THROW 51006, 'Shift branch mismatch.', 1;

        IF NOT EXISTS
        (
            SELECT 1
            FROM [System].[POSRegister]
            WHERE [Id] = @TillId
              AND [BranchId] = @BranchId
              AND [IsActive] = 1
        )
            THROW 51007, 'Shift register branch mismatch.', 1;

        IF @ShiftStatus NOT IN ('Open', 'Pending', 'OPEN', 'PENDING')
            THROW 51005, 'Shift is already closed.', 1;

        DECLARE @TotalCashSales DECIMAL(18,2) = ISNULL(
        (
            SELECT SUM(p.[Amount])
            FROM [Sales].[Payment] p
            INNER JOIN [Sales].[Sales] s ON s.[Id] = p.[SalesId]
            WHERE s.[ShiftId] = @ShiftId
              AND s.[BranchId] = @BranchId
              AND s.[Status] = 'COMPLETED'
              AND LOWER(LTRIM(RTRIM(ISNULL(p.[PaymentMethod], '')))) LIKE 'cash%'
        ), 0);

        DECLARE @TotalCashIn DECIMAL(18,2) = 0;
        DECLARE @TotalCashOut DECIMAL(18,2) = 0;

        SELECT
            @TotalCashIn = ISNULL(SUM(CASE WHEN [TransactionType] = 'Cash-In' THEN [Amount] ELSE 0 END), 0),
            @TotalCashOut = ISNULL(SUM(CASE WHEN [TransactionType] = 'Cash-Out' THEN [Amount] ELSE 0 END), 0)
        FROM [Sales].[CashTransaction]
        WHERE [ShiftId] = @ShiftId
          AND [BranchId] = @BranchId;

        SET @SystemCash = ROUND(ISNULL(@StartingFloat, 0) + @TotalCashSales + @TotalCashIn - @TotalCashOut, 2);
        SET @Variance = ROUND(@PhysicalCashDrop - @SystemCash, 2);

        UPDATE [Sales].[Shift]
        SET [EndTime] = DATEADD(MINUTE, 330, GETUTCDATE()),
            [Status] = 'CLOSED',
            [ClosedBy] = @UserId
        WHERE [Id] = @ShiftId
          AND [BranchId] = @BranchId;

        INSERT INTO [Sales].[ShiftReconciliation]
        (
            [ShiftId], [BranchId], [SystemCash], [PhysicalCash], [Variance],
            [Notes], [ReconciledBy], [ReconciledAt]
        )
        VALUES
        (
            @ShiftId, @ShiftBranchId, @SystemCash, @PhysicalCashDrop, @Variance,
            NULL, @UserId, DATEADD(MINUTE, 330, GETUTCDATE())
        );

        SET @ReconciliationId = SCOPE_IDENTITY();
        COMMIT TRANSACTION;

        SELECT
            sr.[Id], sr.[ShiftId], sr.[SystemCash], sr.[PhysicalCash],
            sr.[Variance], sr.[Notes], sr.[ReconciledBy], sr.[ReconciledAt]
        FROM [Sales].[ShiftReconciliation] sr
        WHERE sr.[Id] = @ReconciliationId
          AND sr.[BranchId] = @BranchId;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;

        DECLARE @ErrorNumber INT = ERROR_NUMBER();
        DECLARE @ErrorProcedure NVARCHAR(128) = ERROR_PROCEDURE();
        DECLARE @ErrorLine INT = ERROR_LINE();
        DECLARE @ErrorMessage NVARCHAR(MAX) = ERROR_MESSAGE();
        EXEC [Logging].[uspLogError] @ErrorNumber, @ErrorProcedure, @ErrorLine, @ErrorMessage;
        THROW;
    END CATCH
END;
GO

/* Repair historical branch values before removing the unsafe Branch 1 default. */
UPDATE sr
SET sr.[BranchId] = s.[BranchId]
FROM [Sales].[ShiftReconciliation] sr
INNER JOIN [Sales].[Shift] s ON s.[Id] = sr.[ShiftId]
WHERE sr.[BranchId] <> s.[BranchId];
GO

IF EXISTS
(
    SELECT 1
    FROM sys.default_constraints dc
    WHERE dc.[name] = N'DF_Sales_ShiftReconciliation_BranchId'
      AND dc.[parent_object_id] = OBJECT_ID(N'[Sales].[ShiftReconciliation]')
)
    ALTER TABLE [Sales].[ShiftReconciliation]
        DROP CONSTRAINT [DF_Sales_ShiftReconciliation_BranchId];
GO

CREATE OR ALTER PROCEDURE [Sales].[uspInsertCashInOut]
    @TransactionType NVARCHAR(50),
    @Amount DECIMAL(18,2),
    @Reason NVARCHAR(255) = NULL,
    @CreatedBy INT,
    @LocationId INT,
    @ShiftId BIGINT,
    @TransactionId BIGINT OUTPUT
AS
BEGIN
    SET NOCOUNT ON;

    BEGIN TRY
        IF NOT EXISTS
        (
            SELECT 1
            FROM [Sales].[Shift]
            WHERE [Id] = @ShiftId
              AND [BranchId] = @LocationId
              AND [UserId] = @CreatedBy
              AND [Status] IN ('OPEN', 'PENDING')
        )
            THROW 51030, 'Cash transaction shift does not match the current cashier and branch.', 1;

        INSERT INTO [Sales].[CashTransaction]
        (
            [BranchId], [ShiftId], [TransactionType], [Amount], [Reason], [CreatedBy]
        )
        VALUES
        (
            @LocationId, @ShiftId, @TransactionType, @Amount, @Reason, @CreatedBy
        );

        SET @TransactionId = SCOPE_IDENTITY();
    END TRY
    BEGIN CATCH
        DECLARE @ErrorNumber INT = ERROR_NUMBER();
        DECLARE @ErrorProcedure NVARCHAR(128) = ERROR_PROCEDURE();
        DECLARE @ErrorLine INT = ERROR_LINE();
        DECLARE @ErrorMessage NVARCHAR(MAX) = ERROR_MESSAGE();
        EXEC [Logging].[uspLogError] @ErrorNumber, @ErrorProcedure, @ErrorLine, @ErrorMessage;
        THROW;
    END CATCH
END;
GO

CREATE OR ALTER PROCEDURE [System].[uspRegisterNewTerminal]
    @BranchId INT,
    @RegisterCode NVARCHAR(50),
    @RegisterName NVARCHAR(100),
    @MachineName NVARCHAR(100),
    @AuthorizedByUserId INT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @NormalizedMachineName NVARCHAR(100) =
        NULLIF(UPPER(LTRIM(RTRIM(@MachineName))), N'');

    IF @BranchId <= 0 OR @NormalizedMachineName IS NULL
        THROW 51040, 'A valid branch and machine name are required.', 1;

    IF EXISTS
    (
        SELECT 1
        FROM [System].[POSRegister]
        WHERE [BranchId] = @BranchId
          AND [IsActive] = 1
          AND UPPER(LTRIM(RTRIM([MachineName]))) = @NormalizedMachineName
    )
        THROW 51041, 'This machine is already registered for this branch.', 1;

    IF EXISTS
    (
        SELECT 1
        FROM [System].[POSRegister]
        WHERE [RegisterCode] = LTRIM(RTRIM(@RegisterCode))
    )
        THROW 51042, 'This register code is already in use.', 1;

    INSERT INTO [System].[POSRegister]
    (
        [BranchId], [RegisterCode], [RegisterName], [MachineName],
        [IsActive], [AuthorizedByUserId]
    )
    VALUES
    (
        @BranchId, LTRIM(RTRIM(@RegisterCode)), LTRIM(RTRIM(@RegisterName)),
        @NormalizedMachineName, 1, @AuthorizedByUserId
    );

    SELECT CAST(SCOPE_IDENTITY() AS INT) AS [NewTillId];
END;
GO
