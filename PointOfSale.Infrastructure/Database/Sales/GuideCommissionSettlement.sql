/*
    Guide Commission settlement + voucher reporting.
    Database : POS_Restaurant
    Idempotent: safe to re-run.

    Close Shift: CASH settlements (and BANK settlements flagged @FromCashDrawer = 1) insert a
    'Cash-Out' row into [Sales].[CashTransaction] for the open shift. [Sales].[uspCloseShift]
    already subtracts Cash-Out rows from SystemCash, so no change to Close Shift is needed and
    the tender tie-out stays 0.00.

    Accounts: posting is optional. It happens only when these [System].[AccountMapping] keys
    resolve to an AccountId (rows are added below with NULL AccountId; configure them to enable):
        GUIDE_COMMISSION_PAYABLE  - account DEBITED (commission payable / expense)
        GUIDE_COMMISSION_OFFSET   - account CREDITED for ITEM_OFFSET (offset clearing)
        CASH_ACCOUNT (existing)   - CREDITED for CASH and cash-drawer BANK
        CARD_ACCOUNT (existing)   - CREDITED for BANK (bank account)
*/
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF NOT EXISTS (SELECT 1 FROM [System].[AccountMapping] WHERE [MappingKey] = 'GUIDE_COMMISSION_PAYABLE')
    INSERT INTO [System].[AccountMapping] ([MappingKey], [MappingDescription], [AccountId], [UpdatedBy], [UpdatedAt])
    VALUES ('GUIDE_COMMISSION_PAYABLE', 'Guide Commission Payable / Expense (debit side)', NULL, 1, SYSDATETIME());

IF NOT EXISTS (SELECT 1 FROM [System].[AccountMapping] WHERE [MappingKey] = 'GUIDE_COMMISSION_OFFSET')
    INSERT INTO [System].[AccountMapping] ([MappingKey], [MappingDescription], [AccountId], [UpdatedBy], [UpdatedAt])
    VALUES ('GUIDE_COMMISSION_OFFSET', 'Guide Commission Item Offset Clearing (credit side)', NULL, 1, SYSDATETIME());
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_GuideCommissionSettlement_VoucherNumber')
    CREATE UNIQUE INDEX [UX_GuideCommissionSettlement_VoucherNumber]
        ON [Sales].[GuideCommissionSettlement] ([VoucherNumber]) WHERE [VoucherNumber] IS NOT NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_GuideCommissionSettlement_Commission')
    CREATE INDEX [IX_GuideCommissionSettlement_Commission]
        ON [Sales].[GuideCommissionSettlement] ([GuideCommissionId]) INCLUDE ([Amount], [OffsetSalesId]);
GO

CREATE OR ALTER PROCEDURE [Sales].[uspSettleGuideCommission]
    @GuideCommissionId BIGINT,
    @SettlementType    NVARCHAR(40),          -- CASH | BANK | ITEM_OFFSET
    @Amount            DECIMAL(18,2),
    @PaidBy            INT,
    @BranchId          INT,
    @ShiftId           INT            = NULL,  -- required for CASH and for BANK with @FromCashDrawer = 1
    @OffsetSalesId     BIGINT         = NULL,  -- required for ITEM_OFFSET
    @BankReference     NVARCHAR(200)  = NULL,  -- required for BANK
    @FromCashDrawer    BIT            = 0,     -- BANK only: cash was pulled from the drawer float
    @Note              NVARCHAR(500)  = NULL,
    @SettlementId      BIGINT         OUTPUT,
    @VoucherNumber     NVARCHAR(100)  OUTPUT,
    @RemainingAmount   DECIMAL(18,2)  OUTPUT,
    @NewStatus         NVARCHAR(40)   OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SET @SettlementType = UPPER(LTRIM(RTRIM(ISNULL(@SettlementType, ''))));
    SET @Amount = ROUND(ISNULL(@Amount, 0), 2);

    IF @SettlementType NOT IN ('CASH', 'BANK', 'ITEM_OFFSET')
        THROW 52001, 'Settlement type must be CASH, BANK or ITEM_OFFSET.', 1;
    IF @Amount <= 0
        THROW 52002, 'Settlement amount must be greater than zero.', 1;

    BEGIN TRY
        BEGIN TRANSACTION;

        DECLARE @GuideId INT, @CommissionAmount DECIMAL(18,2), @SettledAmount DECIMAL(18,2),
                @CommissionBranchId INT, @CommissionStatus NVARCHAR(40), @CommissionSalesId BIGINT;

        SELECT  @GuideId = gc.[GuideId],
                @CommissionAmount = gc.[CommissionAmount],
                @SettledAmount = gc.[SettledAmount],
                @CommissionBranchId = gc.[BranchId],
                @CommissionStatus = gc.[Status],
                @CommissionSalesId = gc.[SalesId]
        FROM [Sales].[GuideCommission] gc WITH (UPDLOCK, ROWLOCK)
        WHERE gc.[Id] = @GuideCommissionId;

        IF @CommissionBranchId IS NULL
            THROW 52003, 'Guide commission record was not found.', 1;
        IF @CommissionBranchId <> @BranchId
            THROW 52004, 'Guide commission belongs to a different branch.', 1;
        IF @GuideId IS NULL
            THROW 52005, 'Link a guide to this commission before settling it.', 1;
        IF @CommissionStatus = 'PAID' OR @SettledAmount >= @CommissionAmount
            THROW 52006, 'This commission is already fully settled.', 1;

        -- Over-settlement guard (row is locked, so SettledAmount cannot move underneath us).
        IF @Amount > ROUND(@CommissionAmount - @SettledAmount, 2)
        BEGIN
            DECLARE @OverMsg NVARCHAR(200) = CONCAT('Amount exceeds the remaining commission of ',
                CONVERT(NVARCHAR(30), CAST(@CommissionAmount - @SettledAmount AS DECIMAL(18,2))), '.');
            THROW 52007, @OverMsg, 1;
        END

        DECLARE @UsesCashDrawer BIT = CASE WHEN @SettlementType = 'CASH'
                                           OR (@SettlementType = 'BANK' AND @FromCashDrawer = 1) THEN 1 ELSE 0 END;

        IF @SettlementType = 'BANK' AND NULLIF(LTRIM(RTRIM(@BankReference)), '') IS NULL
            THROW 52008, 'A bank reference is required for bank deposits.', 1;

        IF @SettlementType <> 'ITEM_OFFSET'
            SET @OffsetSalesId = NULL;
        ELSE
        BEGIN
            IF @OffsetSalesId IS NULL
                THROW 52009, 'An offset sale is required for item offsets.', 1;

            DECLARE @OffsetNet DECIMAL(18,2), @OffsetStatus NVARCHAR(40), @OffsetBranch INT;
            SELECT @OffsetNet = s.[NetAmount], @OffsetStatus = s.[Status], @OffsetBranch = s.[BranchId]
            FROM [Sales].[Sales] s WHERE s.[Id] = @OffsetSalesId;

            IF @OffsetBranch IS NULL
                THROW 52010, 'Offset sale was not found.', 1;
            IF @OffsetBranch <> @BranchId OR @OffsetStatus <> 'COMPLETED'
                THROW 52011, 'Offset sale must be a completed sale in this branch.', 1;
            IF @OffsetSalesId = @CommissionSalesId
                THROW 52012, 'The offset sale cannot be the sale that earned the commission.', 1;

            -- A given offset sale can only be used up to its own net value across all vouchers.
            IF @Amount + ISNULL((SELECT SUM(st.[Amount]) FROM [Sales].[GuideCommissionSettlement] st
                                 WHERE st.[OffsetSalesId] = @OffsetSalesId), 0) > ISNULL(@OffsetNet, 0)
                THROW 52013, 'Offset amount exceeds the unused value of the offset sale.', 1;
        END

        IF @UsesCashDrawer = 1
        BEGIN
            IF @ShiftId IS NULL
                THROW 52014, 'An open shift is required for cash-drawer payments.', 1;
            IF NOT EXISTS (SELECT 1 FROM [Sales].[Shift]
                           WHERE [Id] = @ShiftId AND [BranchId] = @BranchId
                             AND [Status] IN ('Open', 'Pending', 'OPEN', 'PENDING'))
                THROW 52015, 'The selected shift is not open for this branch.', 1;
        END

        EXEC [System].[uspGetNextCode] @BranchId = @BranchId, @Prefix = 'GCV', @FormattedCode = @VoucherNumber OUTPUT;

        INSERT INTO [Sales].[GuideCommissionSettlement]
            ([GuideCommissionId], [VoucherNumber], [SettlementType], [Amount], [OffsetSalesId],
             [BankReference], [ShiftId], [PaidBy], [Note])
        VALUES
            (@GuideCommissionId, @VoucherNumber, @SettlementType, @Amount, @OffsetSalesId,
             NULLIF(LTRIM(RTRIM(@BankReference)), ''), @ShiftId, @PaidBy, NULLIF(LTRIM(RTRIM(@Note)), ''));

        SET @SettlementId = SCOPE_IDENTITY();

        SET @SettledAmount = ROUND(@SettledAmount + @Amount, 2);
        SET @RemainingAmount = ROUND(@CommissionAmount - @SettledAmount, 2);
        SET @NewStatus = CASE WHEN @RemainingAmount <= 0 THEN 'PAID' ELSE 'PARTIAL' END;

        UPDATE [Sales].[GuideCommission]
        SET [SettledAmount] = @SettledAmount, [Status] = @NewStatus
        WHERE [Id] = @GuideCommissionId;

        -- Cash leaves the drawer: Close Shift reads Cash-Out rows, keeping the tender tie-out at 0.00.
        IF @UsesCashDrawer = 1
        BEGIN
            DECLARE @GuideName NVARCHAR(300) = (SELECT [Name] FROM [Sales].[Guide] WHERE [Id] = @GuideId);
            DECLARE @CashReason NVARCHAR(255) = LEFT(CONCAT('Guide commission ', @VoucherNumber, ' - ', @GuideName), 255);

            INSERT INTO [Sales].[CashTransaction] ([BranchId], [ShiftId], [TransactionType], [Amount], [Reason], [CreatedBy])
            VALUES (@BranchId, @ShiftId, 'Cash-Out', @Amount, @CashReason, @PaidBy);
        END

        -- Optional journal: Dr commission account / Cr cash | bank | offset clearing.
        DECLARE @DebitAccountId INT = (SELECT [AccountId] FROM [System].[AccountMapping] WHERE [MappingKey] = 'GUIDE_COMMISSION_PAYABLE');
        DECLARE @CreditAccountId INT = (SELECT [AccountId] FROM [System].[AccountMapping]
            WHERE [MappingKey] = CASE WHEN @SettlementType = 'ITEM_OFFSET' THEN 'GUIDE_COMMISSION_OFFSET'
                                      WHEN @UsesCashDrawer = 1 THEN 'CASH_ACCOUNT'
                                      ELSE 'CARD_ACCOUNT' END);

        IF @DebitAccountId IS NOT NULL AND @CreditAccountId IS NOT NULL AND @DebitAccountId <> @CreditAccountId
        BEGIN
            DECLARE @EntryDate DATE = CAST(GETDATE() AS DATE), @PeriodId INT, @PeriodStatus NVARCHAR(10), @JournalId BIGINT;
            SELECT @PeriodId = [Id], @PeriodStatus = [Status] FROM [Accounts].[FiscalPeriod]
            WHERE @EntryDate BETWEEN [StartDate] AND [EndDate];

            IF @PeriodId IS NULL OR @PeriodStatus <> 'OPEN'
                THROW 52016, 'Accounts posting is configured but there is no open fiscal period for today.', 1;

            DECLARE @Memo NVARCHAR(255) = LEFT(CONCAT('Guide commission ', @VoucherNumber, ' (', @SettlementType, ')'), 255);

            INSERT INTO [Accounts].[JournalEntry]
                ([PeriodId], [EntryDate], [EntryNumber], [SourceType], [SourceId], [Reference], [Memo], [Status],
                 [TotalDebit], [TotalCredit], [CreatedBy], [CreatedAt], [PostedBy], [PostedAt], [BranchId])
            VALUES
                (@PeriodId, @EntryDate, @VoucherNumber, 'GUIDE_COMMISSION', @SettlementId, @VoucherNumber, @Memo, 'Posted',
                 @Amount, @Amount, @PaidBy, SYSDATETIME(), @PaidBy, SYSDATETIME(), @BranchId);
            SET @JournalId = SCOPE_IDENTITY();

            INSERT INTO [Accounts].[JournalEntryLine]
                ([JournalEntryId], [AccountId], [EntityId], [DebitAmount], [CreditAmount], [Memo], [DueDate], [IsReconciled])
            VALUES
                (@JournalId, @DebitAccountId,  @GuideId, @Amount, 0, @Memo, NULL, 0),
                (@JournalId, @CreditAccountId, NULL,     0, @Amount, @Memo, NULL, 0);
        END

        COMMIT TRANSACTION;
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

/*
    Voucher datasource for the Cash In-Out print pipeline. The first block of columns has the same
    names/types as [Sales].[rptGetCashTransactionReceipt], so the existing CASH TRANSACTION layout
    renders it unchanged; the remaining columns are available to the custom .rpt.
*/
CREATE OR ALTER PROCEDURE [Sales].[uspGetGuideCommissionVoucherReport]
    @SettlementId BIGINT
AS
BEGIN
    SET NOCOUNT ON;

    SELECT
        -- Cash In-Out compatible columns
        c.[TradingName]                                        AS CompanyName,
        c.[AddressLine1]                                       AS BranchAddress,
        st.[Id]                                                AS ReceiptNumber,
        st.[PaidAt]                                            AS TransactionDate,
        CASE st.[SettlementType]
             WHEN 'CASH' THEN 'GUIDE COMMISSION - CASH'
             WHEN 'BANK' THEN 'GUIDE COMMISSION - BANK'
             ELSE 'GUIDE COMMISSION - ITEM OFFSET' END         AS TransactionType,
        st.[Amount]                                            AS Amount,
        ISNULL(st.[Note], 'Guide commission settlement')       AS Description,
        ISNULL(u.[FullName], 'System Admin')                   AS CashierName,
        -- Guide commission specific columns
        st.[VoucherNumber]                                     AS VoucherNumber,
        st.[SettlementType]                                    AS SettlementType,
        g.[Name]                                               AS GuideName,
        g.[VehicleNumber]                                      AS GuideVehicleNumber,
        g.[Phone]                                              AS GuidePhone,
        gc.[GuideReferenceNote]                                AS GuideReferenceNote,
        gc.[SalesId]                                           AS SalesId,
        sa.[InvoiceNumber]                                     AS InvoiceNumber,
        gc.[CommissionPercent]                                 AS CommissionPercent,
        gc.[CommissionAmount]                                  AS CommissionAmount,
        prior.[Total] + st.[Amount]                            AS SettledToDate,
        ROUND(gc.[CommissionAmount] - prior.[Total] - st.[Amount], 2) AS RemainingAmount,
        st.[BankReference]                                     AS BankReference,
        st.[OffsetSalesId]                                     AS OffsetSalesId,
        osa.[InvoiceNumber]                                    AS OffsetInvoiceNumber,
        st.[ShiftId]                                           AS ShiftId
    FROM [Sales].[GuideCommissionSettlement] st
    INNER JOIN [Sales].[GuideCommission] gc ON gc.[Id] = st.[GuideCommissionId]
    LEFT  JOIN [Sales].[Guide] g ON g.[Id] = gc.[GuideId]
    LEFT  JOIN [Sales].[Sales] sa ON sa.[Id] = gc.[SalesId]
    LEFT  JOIN [Sales].[Sales] osa ON osa.[Id] = st.[OffsetSalesId]
    LEFT  JOIN [Auth].[User] u ON u.[Id] = st.[PaidBy]
    CROSS APPLY (SELECT ISNULL(SUM(p.[Amount]), 0) AS [Total]
                 FROM [Sales].[GuideCommissionSettlement] p
                 WHERE p.[GuideCommissionId] = st.[GuideCommissionId] AND p.[Id] < st.[Id]) prior
    OUTER APPLY (SELECT TOP (1) co.[TradingName], co.[AddressLine1]
                 FROM [System].[Company] co ORDER BY co.[Id] DESC) c
    WHERE st.[Id] = @SettlementId;
END;
GO
