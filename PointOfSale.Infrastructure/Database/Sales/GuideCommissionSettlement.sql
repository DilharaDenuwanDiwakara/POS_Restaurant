/*
    Guide Commission settlement objects. Database: POS_Restaurant. Idempotent.

    [Sales].[uspSettleGuideCommission]      - settles one commission (CASH | BANK | ITEM_OFFSET).
                                              The caller passes @PayableAccountId / @CreditAccountId;
                                              NULL skips the journal.
    [Sales].[rptGetGuideCommissionVoucher]  - Crystal voucher datasource, @SettlementId.

    Application layer (GuideRepository.SettleAsync) wraps the procedure in one transaction and:
      * resolves account ids from [System].[AccountMapping]
            GUIDE_COMMISSION_PAYABLE (debit), GUIDE_COMMISSION_OFFSET (credit, item offset),
            CASH_ACCOUNT (credit, cash / cash-drawer bank), CARD_ACCOUNT (credit, bank);
      * inserts a 'Cash-Out' row in [Sales].[CashTransaction] for CASH and cash-drawer BANK settlements,
        which [Sales].[uspCloseShift] already subtracts from expected cash.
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
    @GuideCommissionId   BIGINT,
    @SettlementType      NVARCHAR(20),          -- 'CASH', 'BANK', 'ITEM_OFFSET'
    @Amount              DECIMAL(18,2),
    @ShiftId             INT           = NULL,  -- Used for CASH float deduction
    @OffsetSalesId       BIGINT        = NULL,  -- Tea invoice ID for ITEM_OFFSET
    @BankReference       NVARCHAR(100) = NULL,  -- Deposit slip / ref for BANK
    @Note                NVARCHAR(250) = NULL,
    @PaidBy              INT,
    @PeriodId            INT           = NULL,  -- Optional; auto-resolved from OPEN FiscalPeriod
    @PayableAccountId    INT           = NULL,  -- Guide Commission Payable account ID
    @CreditAccountId     INT           = NULL,  -- Cash (e.g. 4), Bank, or Clearing account ID
    @SettlementId        BIGINT        OUTPUT,
    @VoucherNumber       NVARCHAR(50)  OUTPUT,
    @RemainingAmount     DECIMAL(18,2) OUTPUT,
    @NewStatus           NVARCHAR(20)  OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Amount IS NULL OR @Amount <= 0
        THROW 50001, 'Settlement amount must be greater than zero.', 1;

    IF @SettlementType NOT IN ('CASH', 'BANK', 'ITEM_OFFSET')
        THROW 50002, 'Invalid settlement type. Use CASH, BANK, or ITEM_OFFSET.', 1;

    IF @SettlementType = 'BANK' AND NULLIF(LTRIM(RTRIM(@BankReference)), '') IS NULL
        THROW 50003, 'Bank reference is required for BANK settlements.', 1;

    IF @SettlementType = 'ITEM_OFFSET' AND @OffsetSalesId IS NULL
        THROW 50007, 'OffsetSalesId is required for ITEM_OFFSET settlements.', 1;

    DECLARE @InLocalTxn BIT = 0;

    IF @@TRANCOUNT = 0
    BEGIN
        SET @InLocalTxn = 1;
        BEGIN TRANSACTION;
    END;

    BEGIN TRY
        DECLARE
            @CommissionAmount DECIMAL(18,2),
            @SettledAmount    DECIMAL(18,2),
            @CurrentStatus    NVARCHAR(20),
            @SalesId          BIGINT,
            @BranchId         INT,
            @Now              DATETIME2(0) = SYSUTCDATETIME(),
            @TodayLocal       DATE = CAST(GETDATE() AS DATE),
            @DatePart         CHAR(8) = CONVERT(CHAR(8), GETDATE(), 112),
            @Seq              INT,
            @JournalId        BIGINT,
            @EntryMemo        NVARCHAR(250);

        SELECT
            @CommissionAmount = CommissionAmount,
            @SettledAmount    = SettledAmount,
            @CurrentStatus    = [Status],
            @SalesId          = SalesId,
            @BranchId         = BranchId
        FROM [Sales].[GuideCommission] WITH (UPDLOCK, ROWLOCK)
        WHERE Id = @GuideCommissionId;

        IF @@ROWCOUNT = 0
            THROW 50004, 'Guide commission record not found.', 1;

        IF @CurrentStatus IN ('PAID', 'CANCELLED')
            THROW 50005, 'Commission is already PAID or CANCELLED.', 1;

        IF (@SettledAmount + @Amount) > @CommissionAmount
            THROW 50006, 'Settlement amount exceeds remaining commission balance.', 1;

        -- Atomic daily voucher sequence: GCV-YYYYMMDD-0001
        SELECT @Seq = COUNT(*) + 1
        FROM [Sales].[GuideCommissionSettlement] WITH (UPDLOCK, HOLDLOCK)
        WHERE VoucherNumber LIKE 'GCV-' + @DatePart + '-%';

        SET @VoucherNumber = 'GCV-' + @DatePart + '-' + RIGHT('0000' + CAST(@Seq AS VARCHAR(4)), 4);

        INSERT INTO [Sales].[GuideCommissionSettlement]
        (
            GuideCommissionId,
            VoucherNumber,
            SettlementType,
            Amount,
            OffsetSalesId,
            BankReference,
            ShiftId,
            PaidBy,
            PaidAt,
            Note
        )
        VALUES
        (
            @GuideCommissionId,
            @VoucherNumber,
            @SettlementType,
            @Amount,
            @OffsetSalesId,
            @BankReference,
            @ShiftId,
            @PaidBy,
            @Now,
            @Note
        );

        SET @SettlementId = CAST(SCOPE_IDENTITY() AS BIGINT);

        SET @SettledAmount   = @SettledAmount + @Amount;
        SET @RemainingAmount = @CommissionAmount - @SettledAmount;
        SET @NewStatus       = CASE WHEN @RemainingAmount <= 0 THEN 'PAID' ELSE 'PARTIAL' END;

        UPDATE [Sales].[GuideCommission]
        SET
            SettledAmount = @SettledAmount,
            [Status]      = @NewStatus
        WHERE Id = @GuideCommissionId;

        -- Accounts posting matching [POS_Restaurant].[Accounts] schema
        IF @PayableAccountId IS NOT NULL
           AND @CreditAccountId IS NOT NULL
           AND OBJECT_ID('[Accounts].[JournalEntry]', 'U') IS NOT NULL
           AND OBJECT_ID('[Accounts].[JournalEntryLine]', 'U') IS NOT NULL
           AND OBJECT_ID('[Accounts].[FiscalPeriod]', 'U') IS NOT NULL
        BEGIN
            IF @PeriodId IS NULL
            BEGIN
                SELECT TOP (1) @PeriodId = [Id]
                FROM [Accounts].[FiscalPeriod]
                WHERE [Status] = 'OPEN'
                  AND @TodayLocal BETWEEN [StartDate] AND [EndDate]
                ORDER BY [Id] DESC;

                IF @PeriodId IS NULL
                BEGIN
                    SELECT TOP (1) @PeriodId = [Id]
                    FROM [Accounts].[FiscalPeriod]
                    WHERE [Status] = 'OPEN'
                    ORDER BY [Id] DESC;
                END;
            END;

            IF @PeriodId IS NULL
                THROW 50008, 'No OPEN fiscal period found for posting guide commission journal entry.', 1;

            SET @EntryMemo = CONCAT(
                'Guide Commission Settlement (', @SettlementType, ') - Sales #', @SalesId,
                CASE WHEN NULLIF(LTRIM(RTRIM(@Note)), '') IS NOT NULL THEN ' | ' + @Note ELSE '' END
            );

            INSERT INTO [Accounts].[JournalEntry]
            (
                [PeriodId],
                [EntryDate],
                [EntryNumber],
                [SourceType],
                [SourceId],
                [Reference],
                [Memo],
                [Status],
                [TotalDebit],
                [TotalCredit],
                [CreatedBy],
                [CreatedAt],
                [PostedBy],
                [PostedAt],
                [BranchId]
            )
            VALUES
            (
                @PeriodId,
                @TodayLocal,
                @VoucherNumber,
                'GUIDE_COMMISSION_SETTLEMENT',
                @SettlementId,
                @VoucherNumber,
                @EntryMemo,
                'POSTED',
                @Amount,
                @Amount,
                @PaidBy,
                @Now,
                @PaidBy,
                @Now,
                @BranchId
            );

            SET @JournalId = CAST(SCOPE_IDENTITY() AS BIGINT);

            INSERT INTO [Accounts].[JournalEntryLine]
            (
                [JournalEntryId],
                [AccountId],
                [EntityId],
                [DebitAmount],
                [CreditAmount],
                [Memo],
                [DueDate],
                [IsReconciled]
            )
            VALUES
                -- DR: Guide Commission Payable
                (@JournalId, @PayableAccountId, NULL, @Amount, 0.00, @EntryMemo, NULL, 0),
                -- CR: Cash (e.g. AccountId = 4), Bank, or Offset Clearing
                (@JournalId, @CreditAccountId,  NULL, 0.00, @Amount, CONCAT('Settlement - ', @SettlementType, ' (', @VoucherNumber, ')'), NULL, 0);
        END;

        IF @InLocalTxn = 1
            COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF @InLocalTxn = 1 AND @@TRANCOUNT > 0
            ROLLBACK TRANSACTION;

        THROW;
    END CATCH;
END;
GO

CREATE OR ALTER PROCEDURE [Sales].[rptGetGuideCommissionVoucher]
    @SettlementId BIGINT
AS
BEGIN
    SET NOCOUNT ON;

    SELECT
        -- 1. Header Information (matches rptGetCashTransactionReceipt)
        ISNULL(c.[TradingName], 'Nexora') AS CompanyName,
        ISNULL(c.[AddressLine1], '')       AS BranchAddress,

        -- 2. Voucher / Settlement Information
        S.[Id]                             AS SettlementId,
        S.[VoucherNumber]                  AS ReceiptNumber,
        S.[PaidAt]                         AS TransactionDate,
        UPPER(
            CASE S.[SettlementType]
                WHEN 'ITEM_OFFSET' THEN 'GUIDE COMM - ITEM OFFSET'
                ELSE 'GUIDE COMM - ' + S.[SettlementType]
            END
        )                                  AS TransactionType,
        S.[Amount]                         AS Amount,
        S.[SettlementType],
        S.[BankReference],
        S.[OffsetSalesId],
        S.[ShiftId],

        -- 3. Guide & Commission Details
        GC.[SalesId],
        GC.[CommissionPercent],
        GC.[CommissionAmount],
        GC.[SettledAmount],
        (GC.[CommissionAmount] - GC.[SettledAmount]) AS RemainingAmount,
        GC.[Status]                        AS CommissionStatus,
        COALESCE(G.[Name], GC.[GuideReferenceNote], 'Walk-in Guide') AS GuideDisplayName,
        G.[Phone]                          AS GuidePhone,
        G.[VehicleNumber]                  AS GuideVehicleNumber,
        COALESCE(
            NULLIF(LTRIM(RTRIM(S.[Note])), ''),
            CONCAT('Guide Commission - Sales #', GC.[SalesId])
        )                                  AS Description,

        -- 4. Audit / Cashier
        ISNULL(u.[FullName], 'System Admin') AS CashierName
    FROM [Sales].[GuideCommissionSettlement] S
    INNER JOIN [Sales].[GuideCommission] GC ON GC.[Id] = S.[GuideCommissionId]
    LEFT JOIN [Sales].[Guide] G             ON G.[Id]  = GC.[GuideId]
    LEFT JOIN [Auth].[User] u               ON u.[Id]  = S.[PaidBy]
    OUTER APPLY
    (
        SELECT TOP (1)
            co.[TradingName],
            co.[AddressLine1]
        FROM [System].[Company] co
        ORDER BY co.[Id] DESC
    ) c
    WHERE S.[Id] = @SettlementId;
END;
GO
