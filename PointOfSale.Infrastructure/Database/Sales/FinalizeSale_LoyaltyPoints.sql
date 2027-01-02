/*
    Sales.uspFinalizeSale with loyalty redeem/earn inside the sale's transaction.

    Run this BEFORE deploying the matching application build, which passes @RedeemPoints.
    Requires Sales.uspAdjustCustomerLoyaltyPoints (unchanged).
    Earn rate: 1 point per full Rs.100 of Sales.NetAmount
    (keep in step with LoyaltySpendAmountPerPoint in SalesViewModel).
*/
ALTER PROCEDURE [Sales].[uspFinalizeSale]
    @SalesId BIGINT,
    @RedeemPoints INT = 0,
    @CashGiven DECIMAL(18,2) = 0,
    @CreatedBy INT,
    @CustomerId INT = NULL,
    @Payments [Sales].[PaymentListType] READONLY
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRY
        BEGIN TRANSACTION;

        -- Fetch existing sale details
        DECLARE @BranchId INT, @ShiftId INT, @OrderId INT, @NewInvoiceNumber NVARCHAR(50);
        DECLARE @TotalAmount DECIMAL(18,2), @Discount DECIMAL(18,2), @TaxAmount DECIMAL(18,2);
        DECLARE @ServiceChargeAmount DECIMAL(18,2), @ExistingCustomerId INT;
        
        SELECT 
            @BranchId = BranchId, @ShiftId = ShiftId, @OrderId = OrderId, @NewInvoiceNumber = InvoiceNumber,
            @TotalAmount = SubTotal, @Discount = ISNULL(DiscountAmount,0), @TaxAmount = TaxAmount, 
            @ServiceChargeAmount = ServiceCharge, @ExistingCustomerId = CustomerId
        FROM [Sales].[Sales] WHERE Id = @SalesId;

        IF @BranchId IS NULL THROW 52000, 'Sale ID not found.', 1;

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
              AND s.[Status] IN ('OPEN', 'PENDING')
        )
            THROW 51022, 'The sale shift is no longer valid for this cashier and branch.', 1;

        -- Ensure SalesLine rows match the sale's BranchId (in case uspHoldSale omitted it)
        UPDATE [Sales].[SalesLine]
        SET [BranchId] = @BranchId
        WHERE [SalesId] = @SalesId
          AND ([BranchId] IS NULL OR [BranchId] <> @BranchId);

        DECLARE @FinalCustomerId INT = ISNULL(NULLIF(@CustomerId, 0), @ExistingCustomerId);

        -- Validate Credit Payments only when a non-zero credit amount is being posted
        IF EXISTS (SELECT 1 FROM @Payments WHERE PaymentMethod = 'CREDIT' AND ISNULL(Amount, 0) > 0)
           AND (@FinalCustomerId IS NULL)
        BEGIN
            RAISERROR('A CustomerId is required when paying with Store CREDIT.', 16, 1);
            RETURN;
        END

        -- =========================================================
        -- 1. UPDATE SALES HEADER (MODIFIED FOR CREDIT / AR DEBT)
        -- =========================================================
        DECLARE @ActualAmountPaid DECIMAL(18,2) = (
            SELECT ISNULL(SUM(Amount), 0)
            FROM @Payments
            WHERE PaymentMethod <> 'CREDIT'
              AND ISNULL(Amount, 0) > 0
        );

        DECLARE @NetBeforePayments DECIMAL(18,2) = @TotalAmount - @Discount;
        DECLARE @RawBalance DECIMAL(18,2) = CASE
            WHEN @NetBeforePayments <= 0 THEN 0.00
            ELSE @NetBeforePayments - @ActualAmountPaid
        END;

        DECLARE @NewBalance DECIMAL(18,2) = CASE
            WHEN @RawBalance < 0 THEN 0.00
            ELSE @RawBalance
        END;

        DECLARE @NewPaymentStatus NVARCHAR(20) = CASE
            WHEN @NetBeforePayments <= 0 OR @NewBalance <= 0 THEN 'PAID'
            WHEN @ActualAmountPaid > 0 THEN 'PARTIAL'
            ELSE 'PENDING'
        END;

        UPDATE [Sales].[Sales]
        SET PaymentStatus = @NewPaymentStatus,
            AmountPaid = @ActualAmountPaid,
            BalanceAmount = @NewBalance,
            CashGiven = @CashGiven,
            CustomerId = @FinalCustomerId
        WHERE Id = @SalesId;

        -- =========================================================
        -- 2. PROCESS MULTIPLE PAYMENTS WITH AUTO-DETECTED BANK ID FROM REFERENCE / BIN
        -- =========================================================
        INSERT INTO [Sales].[Payment] (
            SalesId, BranchId, PaymentTerminalId, PaymentMethod, Amount, ReferenceNumber, CreatedBy, BankId
        )
        SELECT
            @SalesId,
            @BranchId,
            P.PaymentTerminalId,
            P.PaymentMethod,
            P.Amount,
            P.ReferenceNumber,
            @CreatedBy,
            COALESCE(
                (
                    SELECT TOP 1 B.BankId
                    FROM [System].[BankBINMapping] B
                    WHERE P.PaymentMethod = 'CARD'
                      AND P.ReferenceNumber LIKE B.BinPrefix + '%'
                ),
                (
                    SELECT TOP 1 PromoBankId
                    FROM [Sales].[Sales]
                    WHERE Id = @SalesId AND PromoType = 'BANK'
                )
            ) AS BankId
        FROM @Payments P
        WHERE P.PaymentMethod <> 'CREDIT'
          AND ISNULL(P.Amount, 0) > 0;

        -- =========================================================
        -- 3. SETUP WASTAGE FOR YIELD LOSS
        -- =========================================================
        DECLARE @WastageReasonId INT;
        SELECT TOP 1 @WastageReasonId = Id FROM [Inventory].[WastageReason] WHERE Name = 'RECIPE YIELD LOSS';
        
        IF @WastageReasonId IS NULL
        BEGIN
            INSERT INTO [Inventory].[WastageReason] (Name, IsActive) VALUES ('RECIPE YIELD LOSS', 1);
            SET @WastageReasonId = SCOPE_IDENTITY();
        END

        DECLARE @WastageHeaders TABLE (LocationId INT, WastageId INT);

        -- =========================================================
        -- 4. PROCESS INVENTORY DEDUCTIONS (Loop from SalesLine table)
        -- =========================================================
        DECLARE @VariantId INT, @QtySold DECIMAL(18, 3), @UnitPrice DECIMAL(18, 2);

        DECLARE SalesCursor CURSOR LOCAL FAST_FORWARD FOR
        SELECT ProductId, Quantity, UnitPrice FROM [Sales].[SalesLine] WHERE SalesId = @SalesId;

        OPEN SalesCursor;
        FETCH NEXT FROM SalesCursor INTO @VariantId, @QtySold, @UnitPrice;

        WHILE @@FETCH_STATUS = 0
        BEGIN
            DECLARE @TargetLocationId INT = NULL;

            SELECT TOP 1 @TargetLocationId = L.Id
            FROM [Restaurant].[Variant] V
            INNER JOIN [Restaurant].[MenuItem] MI ON V.MenuItemId = MI.Id
            INNER JOIN [Restaurant].[Station] S ON MI.TargetStationId = S.Id
            INNER JOIN [Inventory].[Location] L ON L.Name = S.Name AND L.BranchId = @BranchId
            WHERE V.Id = @VariantId;

            IF @TargetLocationId IS NULL
                SELECT TOP 1 @TargetLocationId = Id FROM [Inventory].[Location] WHERE BranchId = @BranchId ORDER BY Id;

            DECLARE @Ingredients TABLE (ProductId INT, BaseQty DECIMAL(18,3), WastageQty DECIMAL(18,3));
            DELETE FROM @Ingredients;

            IF EXISTS (SELECT 1 FROM [Inventory].[Recipe] WHERE VariantId = @VariantId)
            BEGIN
                INSERT INTO @Ingredients (ProductId, BaseQty, WastageQty)
                SELECT 
                    r.ProductId,
                    (r.QuantityRequired * @QtySold * COALESCE((1.0 / NULLIF(puc.ConversionRate, 0)), guc.Multiplier, 1.0)) AS BaseQty,
                    ((r.QuantityRequired * @QtySold * COALESCE((1.0 / NULLIF(puc.ConversionRate, 0)), guc.Multiplier, 1.0)) * ISNULL(p.WastagePercentage, 0) / 100.0) AS WastageQty
                FROM [Inventory].[Recipe] r
                INNER JOIN [Inventory].[Product] p ON r.ProductId = p.Id
                LEFT JOIN [Inventory].[ProductUnitConversion] puc ON puc.ProductId = p.Id AND puc.TargetUnitMeasureId = r.UnitMeasureId
                LEFT JOIN [Inventory].[GlobalUnitConversion] guc ON guc.FromUnitMeasureId = r.UnitMeasureId AND guc.ToUnitMeasureId = p.UnitMeasureId
                WHERE r.VariantId = @VariantId;
            END
            ELSE
            BEGIN
                INSERT INTO @Ingredients (ProductId, BaseQty, WastageQty)
                SELECT @VariantId, @QtySold, (@QtySold * ISNULL(p.WastagePercentage, 0) / 100.0)
                FROM [Inventory].[Product] p WHERE p.Id = @VariantId;
            END

            DECLARE @CurrentWastageId INT = NULL;
            IF EXISTS (SELECT 1 FROM @Ingredients WHERE WastageQty > 0)
            BEGIN
                SELECT @CurrentWastageId = WastageId FROM @WastageHeaders WHERE LocationId = @TargetLocationId;
                IF @CurrentWastageId IS NULL
                BEGIN
                    DECLARE @NewWastageNo NVARCHAR(50) = 'WST-' + @NewInvoiceNumber + '-' + CAST(@TargetLocationId AS NVARCHAR);
                    INSERT INTO [Inventory].[Wastage] (BranchId, LocationId, WastageNumber, WastageDate, Note, Status, CreatedBy)
                    VALUES (@BranchId, @TargetLocationId, @NewWastageNo, GETDATE(), 'Auto-Yield loss for ' + @NewInvoiceNumber, 'POSTED', @CreatedBy);
                    
                    SET @CurrentWastageId = SCOPE_IDENTITY();
                    INSERT INTO @WastageHeaders (LocationId, WastageId) VALUES (@TargetLocationId, @CurrentWastageId);
                END
            END

            DECLARE @IngProductId INT, @RemSaleQty DECIMAL(18,3), @RemWastageQty DECIMAL(18,3);
            DECLARE @IngUnitMeasureId INT;

            DECLARE IngredientCursor CURSOR LOCAL FAST_FORWARD FOR
            SELECT ProductId, BaseQty, WastageQty FROM @Ingredients;

            OPEN IngredientCursor;
            FETCH NEXT FROM IngredientCursor INTO @IngProductId, @RemSaleQty, @RemWastageQty;

            WHILE @@FETCH_STATUS = 0
            BEGIN
                SET @IngUnitMeasureId = NULL;
                SELECT @IngUnitMeasureId = UnitMeasureId FROM [Inventory].[Product] WHERE Id = @IngProductId;

                DECLARE @BatchId BIGINT = NULL, @QtyOnHand DECIMAL(18, 3) = 0, @UnitCost DECIMAL(18, 2) = 0;
                
                DECLARE BatchCursor CURSOR LOCAL FAST_FORWARD FOR
                SELECT ls.BatchId, ls.AvailableQuantity, pb.CostPrice
                FROM [Inventory].[LocationStock] ls
                INNER JOIN [Inventory].[ProductBatch] pb ON ls.BatchId = pb.Id
                WHERE ls.LocationId = @TargetLocationId AND ls.ProductId = @IngProductId AND ls.AvailableQuantity > 0
                ORDER BY pb.ReceivedDate ASC; 

                OPEN BatchCursor;
                FETCH NEXT FROM BatchCursor INTO @BatchId, @QtyOnHand, @UnitCost;

                WHILE @@FETCH_STATUS = 0 AND (@RemSaleQty > 0 OR @RemWastageQty > 0)
                BEGIN
                    DECLARE @DeductSale DECIMAL(18,3) = 0, @DeductWastage DECIMAL(18,3) = 0;

                    IF @RemSaleQty > 0 AND @QtyOnHand > 0
                    BEGIN
                        SET @DeductSale = CASE WHEN @QtyOnHand >= @RemSaleQty THEN @RemSaleQty ELSE @QtyOnHand END;
                        SET @QtyOnHand = @QtyOnHand - @DeductSale;
                        SET @RemSaleQty = @RemSaleQty - @DeductSale;

                        UPDATE [Inventory].[LocationStock] SET AvailableQuantity = AvailableQuantity - @DeductSale WHERE LocationId = @TargetLocationId AND BatchId = @BatchId;
                        INSERT INTO [Inventory].[StockTransaction] (BranchId, LocationId, ProductId, BatchId, TransactionType, ReferenceId, DocumentNumber, Quantity, UnitCost, CreatedBy)
                        VALUES (@BranchId, @TargetLocationId, @IngProductId, @BatchId, 'SALES', @SalesId, @NewInvoiceNumber, -@DeductSale, @UnitCost, @CreatedBy);
                    END

                    IF @RemWastageQty > 0 AND @QtyOnHand > 0
                    BEGIN
                        SET @DeductWastage = CASE WHEN @QtyOnHand >= @RemWastageQty THEN @RemWastageQty ELSE @QtyOnHand END;
                        SET @QtyOnHand = @QtyOnHand - @DeductWastage;
                        SET @RemWastageQty = @RemWastageQty - @DeductWastage;

                        UPDATE [Inventory].[LocationStock] SET AvailableQuantity = AvailableQuantity - @DeductWastage WHERE LocationId = @TargetLocationId AND BatchId = @BatchId;
                        INSERT INTO [Inventory].[StockTransaction] (BranchId, LocationId, ProductId, BatchId, TransactionType, ReferenceId, DocumentNumber, Quantity, UnitCost, CreatedBy)
                        VALUES (@BranchId, @TargetLocationId, @IngProductId, @BatchId, 'WASTAGE', @CurrentWastageId, 'WST-' + @NewInvoiceNumber + '-' + CAST(@TargetLocationId AS NVARCHAR), -@DeductWastage, @UnitCost, @CreatedBy);
                        
                        INSERT INTO [Inventory].[WastageLine] (WastageId, ProductId, BatchId, WastageReasonId, Quantity, UnitCost, UnitMeasureId)
                        VALUES (@CurrentWastageId, @IngProductId, @BatchId, @WastageReasonId, @DeductWastage, @UnitCost, @IngUnitMeasureId);
                    END
                    FETCH NEXT FROM BatchCursor INTO @BatchId, @QtyOnHand, @UnitCost;
                END
                CLOSE BatchCursor; DEALLOCATE BatchCursor;

                -- FORCE NEGATIVE STOCK
                IF @RemSaleQty > 0 OR @RemWastageQty > 0
                BEGIN
                    SET @BatchId = NULL;
                    SET @UnitCost = 0;

                    SELECT TOP 1 @BatchId = pb.Id, @UnitCost = pb.CostPrice 
                    FROM [Inventory].[ProductBatch] pb 
                    WHERE pb.ProductId = @IngProductId 
                    ORDER BY pb.ReceivedDate DESC;

                    IF @BatchId IS NOT NULL
                    BEGIN
                        IF NOT EXISTS (SELECT 1 FROM [Inventory].[LocationStock] WHERE LocationId = @TargetLocationId AND BatchId = @BatchId)
                            INSERT INTO [Inventory].[LocationStock] (LocationId, BatchId, ProductId, AvailableQuantity) VALUES (@TargetLocationId, @BatchId, @IngProductId, 0);

                        IF @RemSaleQty > 0
                        BEGIN
                            UPDATE [Inventory].[LocationStock] SET AvailableQuantity = AvailableQuantity - @RemSaleQty WHERE LocationId = @TargetLocationId AND BatchId = @BatchId;
                            INSERT INTO [Inventory].[StockTransaction] (BranchId, LocationId, ProductId, BatchId, TransactionType, ReferenceId, DocumentNumber, Quantity, UnitCost, CreatedBy)
                            VALUES (@BranchId, @TargetLocationId, @IngProductId, @BatchId, 'SALES', @SalesId, @NewInvoiceNumber, -@RemSaleQty, @UnitCost, @CreatedBy);
                        END

                        IF @RemWastageQty > 0
                        BEGIN
                            UPDATE [Inventory].[LocationStock] SET AvailableQuantity = AvailableQuantity - @RemWastageQty WHERE LocationId = @TargetLocationId AND BatchId = @BatchId;
                            INSERT INTO [Inventory].[StockTransaction] (BranchId, LocationId, ProductId, BatchId, TransactionType, ReferenceId, DocumentNumber, Quantity, UnitCost, CreatedBy)
                            VALUES (@BranchId, @TargetLocationId, @IngProductId, @BatchId, 'WASTAGE', @CurrentWastageId, 'WST-' + @NewInvoiceNumber + '-' + CAST(@TargetLocationId AS NVARCHAR), -@RemWastageQty, @UnitCost, @CreatedBy);

                            INSERT INTO [Inventory].[WastageLine] (WastageId, ProductId, BatchId, WastageReasonId, Quantity, UnitCost, UnitMeasureId)
                            VALUES (@CurrentWastageId, @IngProductId, @BatchId, @WastageReasonId, @RemWastageQty, @UnitCost, @IngUnitMeasureId);
                        END
                    END
                END
                FETCH NEXT FROM IngredientCursor INTO @IngProductId, @RemSaleQty, @RemWastageQty;
            END
            CLOSE IngredientCursor; DEALLOCATE IngredientCursor;

            FETCH NEXT FROM SalesCursor INTO @VariantId, @QtySold, @UnitPrice;
        END
        CLOSE SalesCursor; DEALLOCATE SalesCursor;

        -- =========================================================
        -- 5. COMPLETE OPEN ORDER
        -- =========================================================
        IF @OrderId IS NOT NULL AND @OrderId > 0
        BEGIN
            UPDATE [Restaurant].[Order]
            SET Status = 'COMPLETED',
                IsPaid = 1
            WHERE Id = @OrderId;

            INSERT INTO [Restaurant].[OrderItemStatusLog] (OrderItemId, PreviousStatus, NewStatus, Reason, ChangedBy, ChangedAt)
            SELECT Id, Status, 'COMPLETED', 'Billed at POS', @CreatedBy, GETDATE()
            FROM [Restaurant].[OrderItem]
            WHERE OrderId = @OrderId
              AND UPPER(LTRIM(RTRIM(ISNULL(Status, '')))) NOT IN ('COMPLETED', 'CANCELLED');

            UPDATE [Restaurant].[OrderItem]
            SET Status = 'COMPLETED'
            WHERE OrderId = @OrderId
              AND UPPER(LTRIM(RTRIM(ISNULL(Status, '')))) NOT IN ('COMPLETED', 'CANCELLED');

            DECLARE @OpenAccountId INT, @TableId INT;
            SELECT @OpenAccountId = OpenAccountId, @TableId = TableId
            FROM [Restaurant].[Order]
            WHERE Id = @OrderId;

            IF @OpenAccountId IS NOT NULL
                UPDATE [Restaurant].[OpenAccount]
                SET IsOpen = 0,
                    ClosedAt = ISNULL(ClosedAt, GETDATE())
                WHERE Id = @OpenAccountId;

            IF @TableId IS NOT NULL AND @TableId > 0
               AND NOT EXISTS (
                   SELECT 1
                   FROM [Restaurant].[Order] O2
                   WHERE O2.TableId = @TableId
                     AND O2.Id <> @OrderId
                     AND UPPER(LTRIM(RTRIM(ISNULL(O2.Status, '')))) NOT IN ('COMPLETED', 'CANCELLED', 'VOIDED')
               )
                UPDATE [Restaurant].[RestaurantTable]
                SET CurrentStatus = 'AVAILABLE'
                WHERE Id = @TableId;
        END

        -- =========================================================
        -- 6. DOUBLE ENTRY ACCOUNTING (FIXED MISMATCH & REVENUE CALC)
        -- =========================================================
        DECLARE @DefaultCashAccountId INT, @DefaultCardAccountId INT, @ArAccountId INT;
        SELECT @DefaultCashAccountId = AccountId FROM [System].[AccountMapping] WHERE MappingKey = 'CASH_ACCOUNT';
        SELECT @DefaultCardAccountId = AccountId FROM [System].[AccountMapping] WHERE MappingKey = 'CARD_ACCOUNT';
        SELECT @ArAccountId = AccountId FROM [System].[AccountMapping] WHERE MappingKey = 'AR_ACCOUNT';
        
        IF @DefaultCashAccountId IS NULL OR @DefaultCardAccountId IS NULL THROW 52020, 'Configuration Error: Map Default Cash and Card accounts.', 1;

        DECLARE @JournalEntryId INT;
        DECLARE @CurrentDate DATETIME = GETDATE();
        DECLARE @PeriodId INT = ISNULL((SELECT TOP 1 Id FROM [Accounts].[FiscalPeriod] WHERE @CurrentDate BETWEEN StartDate AND EndDate AND Status = 'OPEN'), 1);
        
        INSERT INTO [Accounts].[JournalEntry] (
            [PeriodId], [BranchId], [EntryDate], [EntryNumber], [SourceType], [SourceId], [Reference], [Memo], [Status], [CreatedBy], [CreatedAt], [PostedAt], [PostedBy], [TotalDebit], [TotalCredit]
        ) VALUES (
            @PeriodId, @BranchId, @CurrentDate, @NewInvoiceNumber, 'SALES_INVOICE', @SalesId, @NewInvoiceNumber, 'POS Sale - ' + @NewInvoiceNumber, 'POSTED', @CreatedBy, @CurrentDate, @CurrentDate, @CreatedBy, 0, 0
        );
        SET @JournalEntryId = SCOPE_IDENTITY();

        INSERT INTO [Accounts].[JournalEntryLine] (JournalEntryId, AccountId, CreditAmount, DebitAmount, Memo)
        SELECT 
            @JournalEntryId, 
            ISNULL(Acc.Id, (SELECT TOP 1 Id FROM [Accounts].[Account] WHERE Code = '4101')), 
            SUM(
                ((ISNULL(SL.Quantity, 0) * ISNULL(SL.UnitPrice, 0)) - ISNULL(SL.TaxAmount, 0)) 
                - ISNULL(SL.DiscountAmount, 0) 
                - CASE 
                    WHEN @TotalAmount > 0 
                    THEN (@Discount / @TotalAmount) * ((ISNULL(SL.Quantity, 0) * ISNULL(SL.UnitPrice, 0)) - ISNULL(SL.TaxAmount, 0)) 
                    ELSE 0 
                  END
            ), 
            0, 
            'Sales Revenue - ' + ISNULL(ISNULL(MC.Name, ParentMC.Name), 'General')
        FROM [Sales].[SalesLine] SL
        LEFT JOIN [Restaurant].[Variant] V ON SL.ProductId = V.Id
        LEFT JOIN [Restaurant].[MenuItem] MI ON V.MenuItemId = MI.Id
        LEFT JOIN [Restaurant].[MenuCategory] MC ON MI.MenuCategoryId = MC.Id
        LEFT JOIN [Restaurant].[MenuCategory] ParentMC ON MC.ParentCategoryId = ParentMC.Id
        LEFT JOIN [Accounts].[Account] Acc ON Acc.Code = ISNULL(MC.IncomeAccountCode, ParentMC.IncomeAccountCode)
        WHERE SL.SalesId = @SalesId
        GROUP BY Acc.Id, ISNULL(MC.Name, ParentMC.Name)
        HAVING SUM(
            ((ISNULL(SL.Quantity, 0) * ISNULL(SL.UnitPrice, 0)) - ISNULL(SL.TaxAmount, 0)) 
            - ISNULL(SL.DiscountAmount, 0) 
            - CASE 
                WHEN @TotalAmount > 0 
                THEN (@Discount / @TotalAmount) * ((ISNULL(SL.Quantity, 0) * ISNULL(SL.UnitPrice, 0)) - ISNULL(SL.TaxAmount, 0)) 
                ELSE 0 
              END
        ) > 0;

        IF ISNULL(@TaxAmount, 0) > 0
        BEGIN
            DECLARE @OutputVatAccountId INT;
            SELECT TOP 1 @OutputVatAccountId = A.Id FROM [System].[TaxConfiguration] T INNER JOIN [Accounts].[Account] A ON A.Code = T.AccountCode WHERE T.[TaxCode] = 'VAT' AND T.[IsActive] = 1;
            INSERT INTO [Accounts].[JournalEntryLine] (JournalEntryId, AccountId, CreditAmount, DebitAmount, Memo) VALUES (@JournalEntryId, @OutputVatAccountId, @TaxAmount, 0, 'Output VAT on Sales');
        END

        IF ISNULL(@ServiceChargeAmount, 0) > 0
        BEGIN
            DECLARE @ScAccountId INT;
            SELECT TOP 1 @ScAccountId = A.Id FROM [System].[TaxConfiguration] T INNER JOIN [Accounts].[Account] A ON A.Code = T.AccountCode WHERE T.[TaxCode] = 'SC' AND T.[IsActive] = 1;
            INSERT INTO [Accounts].[JournalEntryLine] (JournalEntryId, AccountId, CreditAmount, DebitAmount, Memo) VALUES (@JournalEntryId, ISNULL(@ScAccountId, @DefaultCashAccountId), @ServiceChargeAmount, 0, 'Service Charge Collected');
        END

        IF ISNULL(@Discount, 0) > 0
        BEGIN
            DECLARE @SalesDiscountAccountId INT;
            SELECT TOP 1 @SalesDiscountAccountId = Id FROM [Accounts].[Account] WHERE Code = '4105' AND IsActive = 1;
            IF @SalesDiscountAccountId IS NULL SELECT TOP 1 @SalesDiscountAccountId = Id FROM [Accounts].[Account] WHERE Code = '4105';
            INSERT INTO [Accounts].[JournalEntryLine] (JournalEntryId, AccountId, DebitAmount, CreditAmount, Memo) VALUES (@JournalEntryId, @SalesDiscountAccountId, @Discount, 0, 'Bill Discount Given');
        END

        INSERT INTO [Accounts].[JournalEntryLine] (JournalEntryId, AccountId, EntityId, DebitAmount, CreditAmount, Memo)
        SELECT @JournalEntryId,
            CASE 
                WHEN P.PaymentMethod = 'CASH' THEN @DefaultCashAccountId
                WHEN P.PaymentMethod = 'CARD' THEN ISNULL((SELECT TOP 1 LinkedAccountId FROM [Sales].[PaymentTerminal] WHERE Id = P.PaymentTerminalId), @DefaultCardAccountId)
                WHEN P.PaymentMethod = 'CREDIT' THEN @ArAccountId ELSE @DefaultCashAccountId END,
            CASE WHEN P.PaymentMethod = 'CREDIT' THEN @FinalCustomerId ELSE NULL END, 
            CASE WHEN P.Amount > 0 THEN P.Amount ELSE 0 END,
            CASE WHEN P.Amount < 0 THEN ABS(P.Amount) ELSE 0 END,
            'Payment/Change - ' + P.PaymentMethod + ISNULL(' (' + P.ReferenceNumber + ')', '')
        FROM @Payments P WHERE P.Amount <> 0;

        INSERT INTO [Accounts].[JournalEntryLine] (JournalEntryId, AccountId, DebitAmount, CreditAmount, Memo)
        SELECT @JournalEntryId, ISNULL(Acc.Id, (SELECT TOP 1 Id FROM [Accounts].[Account] WHERE Code = '5100')), 
            SUM(ABS(ST.Quantity) * ST.UnitCost), 0, 'Cost of Goods Sold - ' + ISNULL(ISNULL(C.Name, ParentC.Name), 'General')
        FROM [Inventory].[StockTransaction] ST
        INNER JOIN [Inventory].[Product] P ON ST.ProductId = P.Id
        LEFT JOIN [Inventory].[Category] C ON P.CategoryId = C.Id LEFT JOIN [Inventory].[Category] ParentC ON C.ParentCategoryId = ParentC.Id
        LEFT JOIN [Accounts].[Account] Acc ON Acc.Code = ISNULL(C.CostOfSalesAccountCode, ParentC.CostOfSalesAccountCode)
        WHERE ST.ReferenceId = @SalesId AND ST.TransactionType = 'SALES' GROUP BY Acc.Id, ISNULL(C.Name, ParentC.Name) HAVING SUM(ABS(ST.Quantity) * ST.UnitCost) > 0;

        INSERT INTO [Accounts].[JournalEntryLine] (JournalEntryId, AccountId, CreditAmount, DebitAmount, Memo)
        SELECT @JournalEntryId, ISNULL(Acc.Id, (SELECT TOP 1 Id FROM [Accounts].[Account] WHERE Code = '1200')), 
            SUM(ABS(ST.Quantity) * ST.UnitCost), 0, 'Inventory Consumption - ' + ISNULL(ISNULL(C.Name, ParentC.Name), 'General')
        FROM [Inventory].[StockTransaction] ST
        INNER JOIN [Inventory].[Product] P ON ST.ProductId = P.Id
        LEFT JOIN [Inventory].[Category] C ON P.CategoryId = C.Id LEFT JOIN [Inventory].[Category] ParentC ON C.ParentCategoryId = ParentC.Id
        LEFT JOIN [Accounts].[Account] Acc ON Acc.Code = ISNULL(C.StockAccountCode, ParentC.StockAccountCode)
        WHERE ST.ReferenceId = @SalesId AND ST.TransactionType = 'SALES' GROUP BY Acc.Id, ISNULL(C.Name, ParentC.Name) HAVING SUM(ABS(ST.Quantity) * ST.UnitCost) > 0;

        DECLARE @SumDebit DECIMAL(18,2), @SumCredit DECIMAL(18,2);
        SELECT @SumDebit = ISNULL(SUM(DebitAmount), 0), @SumCredit = ISNULL(SUM(CreditAmount), 0) FROM [Accounts].[JournalEntryLine] WHERE JournalEntryId = @JournalEntryId;

        DECLARE @Variance DECIMAL(18,2) = @SumDebit - @SumCredit;

        IF ABS(@Variance) > 0 
        BEGIN
            INSERT INTO [Accounts].[JournalEntryLine] (JournalEntryId, AccountId, CreditAmount, DebitAmount, Memo) 
            VALUES (
                @JournalEntryId, 
                ISNULL((SELECT TOP 1 Id FROM [Accounts].[Account] WHERE Code = '4101'), @DefaultCashAccountId), 
                CASE WHEN @Variance > 0 THEN ABS(@Variance) ELSE 0 END,
                CASE WHEN @Variance < 0 THEN ABS(@Variance) ELSE 0 END,
                'System Auto-Balancing Adjustment (' + CAST(@Variance AS NVARCHAR) + ')'
            );

            SELECT @SumDebit = ISNULL(SUM(DebitAmount), 0), @SumCredit = ISNULL(SUM(CreditAmount), 0) FROM [Accounts].[JournalEntryLine] WHERE JournalEntryId = @JournalEntryId;
        END

        UPDATE [Accounts].[JournalEntry] SET TotalDebit = @SumDebit, TotalCredit = @SumCredit WHERE Id = @JournalEntryId;

        -- =========================================================
        -- LOYALTY POINTS (redeem first, then earn)
        -- =========================================================
        IF ISNULL(@RedeemPoints, 0) > 0 AND ISNULL(@FinalCustomerId, 0) = 0
            THROW 53003, 'A customer is required to redeem loyalty points.', 1;

        IF ISNULL(@FinalCustomerId, 0) > 0
        BEGIN
            DECLARE @LoyaltyDelta INT, @LoyaltyRemarks NVARCHAR(250);

            IF ISNULL(@RedeemPoints, 0) > 0
            BEGIN
                SET @LoyaltyDelta = -@RedeemPoints;
                SET @LoyaltyRemarks = N'Redeemed at sale ' + CAST(@SalesId AS NVARCHAR(20));

                EXEC [Sales].[uspAdjustCustomerLoyaltyPoints]
                    @CustomerId = @FinalCustomerId, @PointsDelta = @LoyaltyDelta,
                    @Reason = N'LOYALTY_REDEEM', @SalesId = @SalesId,
                    @CreatedBy = @CreatedBy, @Remarks = @LoyaltyRemarks;
            END

            -- A zero delta makes the procedure do nothing, so small bills earn no ledger row.
            SELECT @LoyaltyDelta = CASE WHEN NetAmount > 0 THEN FLOOR(NetAmount / 100) ELSE 0 END
            FROM [Sales].[Sales]
            WHERE Id = @SalesId;

            SET @LoyaltyRemarks = N'Earned from sale ' + CAST(@SalesId AS NVARCHAR(20));

            EXEC [Sales].[uspAdjustCustomerLoyaltyPoints]
                @CustomerId = @FinalCustomerId, @PointsDelta = @LoyaltyDelta,
                @Reason = N'LOYALTY_EARN', @SalesId = @SalesId,
                @CreatedBy = @CreatedBy, @Remarks = @LoyaltyRemarks;
        END

        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        DECLARE @ErrorNumber INT = ERROR_NUMBER(); DECLARE @ErrorProcedure NVARCHAR(128) = ERROR_PROCEDURE(); DECLARE @ErrorLine INT = ERROR_LINE(); DECLARE @ErrorMessage NVARCHAR(MAX) = ERROR_MESSAGE();
        EXEC [Logging].[uspLogError] @ErrorNumber, @ErrorProcedure, @ErrorLine, @ErrorMessage;
        THROW;
    END CATCH
END
