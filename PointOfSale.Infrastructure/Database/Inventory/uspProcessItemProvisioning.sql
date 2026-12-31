/*
    uspProcessItemProvisioning - multi-batch FIFO input consumption.

    Change vs previous version:
      * When @InputBatchId is NULL/0 the input quantity is now consumed FIFO (BatchId ASC) across as many
        LocationStock batches as needed, instead of requiring ONE batch that holds the whole quantity.
      * Input cost = weighted average of the consumed batches (Sum(qty * batch cost)).
      * One PROVISION_OUT StockTransaction per consumed batch.
      * ItemProvisioning.InputBatchId (single column) stores the FIRST (oldest) consumed batch.
        Output batches inherit Supplier / GRN line from that first batch; wastage lines reference it too.
      * If @InputBatchId is supplied explicitly, only that batch is used (must hold enough stock).
      * Rejects quantities that convert to NULL/zero, and usable output greater than the input
        unless @AllowWeightGain = 1 (some items gain weight when cooked).
      * Header InputQty / InputUnitId are stored in the input product's base unit, so that
        TotalInputCost (InputQty * InputUnitCost) is correct whatever unit was typed.
      * Records normal weight loss as a zero-cost wastage line when no explicit wastage line is given.
        No StockTransaction / stock change for it: PROVISION_OUT already deducted the full input.
*/
ALTER PROCEDURE [Inventory].[uspProcessItemProvisioning]
    @BranchId INT,
    @LocationId INT,
    @InputProductId INT,
    @InputUnitId INT,
    @InputBatchId BIGINT,
    @InputQty DECIMAL(18,3),
    @InputUnitCost DECIMAL(18,2),
    @CreatedBy INT,
    @OutputLines [Inventory].[tvpItemProvisioningLine] READONLY,
    @AllowWeightGain BIT = 0    -- set only after the user confirms output heavier than input
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRY
        BEGIN TRANSACTION;

        -- 1. Check if Cost Allocation equals 100%
        IF (SELECT ISNULL(SUM(CostAllocationPercentage), 0) FROM @OutputLines WHERE IsWastage = 0) <> 100.00
            THROW 50001, 'Cost Allocation Percentages for usable items must equal 100.', 1;

        IF EXISTS (SELECT 1 FROM @OutputLines WHERE CostAllocationPercentage < 0 OR CostAllocationPercentage > 100)
            THROW 50006, 'Each cost share must be between 0 and 100.', 1;

        IF EXISTS (SELECT 1 FROM @OutputLines GROUP BY OutputProductId HAVING COUNT(*) > 1)
            THROW 50007, 'The same output product is listed more than once.', 1;

        IF EXISTS (SELECT 1 FROM @OutputLines WHERE IsWastage = 0 AND OutputProductId = @InputProductId)
            THROW 50008, 'The input product cannot also be a usable output.', 1;

        -- fnConvertQuantity silently returns the quantity unchanged when no conversion exists.
        IF EXISTS (SELECT 1
                   FROM (SELECT @InputProductId AS ProductId, @InputUnitId AS UnitId
                         UNION ALL
                         SELECT OutputProductId, OutputUnitId FROM @OutputLines) u
                   INNER JOIN [Inventory].[Product] p ON p.Id = u.ProductId
                   WHERE u.UnitId <> p.UnitMeasureId
                     AND [Inventory].[fnConvertQuantity](u.ProductId, u.UnitId, p.UnitMeasureId, 1000) = 1000
                     AND NOT EXISTS (SELECT 1 FROM [Inventory].[ProductUnitConversion] c
                                     WHERE c.ProductId = u.ProductId AND c.IsActive = 1
                                       AND c.TargetUnitMeasureId IN (u.UnitId, p.UnitMeasureId)))
            THROW 50009, 'No unit conversion exists for one of the selected units.', 1;

        -- 2. Resolve Base Units for Input Product
        DECLARE @InputBaseUnitId INT;
        SELECT @InputBaseUnitId = UnitMeasureId FROM [Inventory].[Product] WHERE Id = @InputProductId;

        DECLARE @InputBaseQty DECIMAL(18,3) = [Inventory].[fnConvertQuantity](@InputProductId, @InputUnitId, @InputBaseUnitId, @InputQty);

        IF ISNULL(@InputBaseQty, 0) <= 0
            THROW 50003, 'Input quantity could not be converted to a valid base quantity.', 1;

        IF EXISTS (SELECT 1
                   FROM @OutputLines o
                   LEFT JOIN [Inventory].[Product] p ON p.Id = o.OutputProductId
                   WHERE ISNULL(CAST([Inventory].[fnConvertQuantity](o.OutputProductId, o.OutputUnitId, p.UnitMeasureId, o.OutputQty) AS DECIMAL(18,3)), 0) <= 0)
            THROW 50004, 'An output quantity could not be converted to a valid base quantity.', 1;

        -- Total usable output, expressed in the INPUT product's base unit (e.g. GRAM output of a Kg input).
        -- fnConvertQuantity returns the quantity unchanged when two units have no conversion, so probe for that:
        -- such outputs (e.g. pieces from Kg) cannot be weighed against the input.
        DECLARE @TotalUsableBaseQty DECIMAL(18,3), @IncomparableOutputs INT;

        SELECT
            @TotalUsableBaseQty = ISNULL(SUM([Inventory].[fnConvertQuantity](o.OutputProductId, p.UnitMeasureId, @InputBaseUnitId,
                CAST([Inventory].[fnConvertQuantity](o.OutputProductId, o.OutputUnitId, p.UnitMeasureId, o.OutputQty) AS DECIMAL(18,3)))), 0),
            @IncomparableOutputs = ISNULL(SUM(CASE WHEN p.UnitMeasureId <> @InputBaseUnitId
                AND [Inventory].[fnConvertQuantity](o.OutputProductId, p.UnitMeasureId, @InputBaseUnitId, 1000) = 1000 THEN 1 ELSE 0 END), 0)
        FROM @OutputLines o
        INNER JOIN [Inventory].[Product] p ON p.Id = o.OutputProductId
        WHERE o.IsWastage = 0;

        IF @IncomparableOutputs = 0 AND @TotalUsableBaseQty > @InputBaseQty AND @AllowWeightGain = 0
            THROW 50005, 'Total usable output quantity cannot exceed input quantity.', 1;

        -- 3. ALLOCATE INPUT QUANTITY ACROSS BATCHES (FIFO) - rows are locked to avoid concurrent over-consumption
        DECLARE @Consumed TABLE
        (
            BatchId BIGINT PRIMARY KEY,
            TakeQty DECIMAL(18,3) NOT NULL,
            UnitCost DECIMAL(18,2) NOT NULL,
            SupplierId INT NULL,
            GRNLineId BIGINT NULL
        );

        ;WITH Stock AS
        (
            SELECT ls.BatchId,
                   ls.AvailableQuantity,
                   SUM(ls.AvailableQuantity) OVER (ORDER BY ls.BatchId ROWS UNBOUNDED PRECEDING) - ls.AvailableQuantity AS PriorQty
            FROM [Inventory].[LocationStock] ls WITH (UPDLOCK, HOLDLOCK)
            WHERE ls.LocationId = @LocationId
              AND ls.ProductId = @InputProductId
              AND ls.AvailableQuantity > 0
              AND (ISNULL(@InputBatchId, 0) = 0 OR ls.BatchId = @InputBatchId)
        ),
        Alloc AS
        (
            SELECT BatchId,
                   CAST(CASE WHEN PriorQty >= @InputBaseQty THEN 0
                             WHEN PriorQty + AvailableQuantity > @InputBaseQty THEN @InputBaseQty - PriorQty
                             ELSE AvailableQuantity END AS DECIMAL(18,3)) AS TakeQty
            FROM Stock
        )
        INSERT INTO @Consumed (BatchId, TakeQty, UnitCost, SupplierId, GRNLineId)
        SELECT a.BatchId, a.TakeQty, pb.CostPrice, pb.SupplierId, pb.GoodsReceiveNoteLineId
        FROM Alloc a
        INNER JOIN [Inventory].[ProductBatch] pb ON pb.Id = a.BatchId
        WHERE a.TakeQty > 0;

        IF ISNULL((SELECT SUM(TakeQty) FROM @Consumed), 0) < @InputBaseQty
            THROW 50002, 'Insufficient stock in the selected location to process this quantity.', 1;

        -- First (oldest) consumed batch is the representative batch for header / inherited data
        DECLARE @InputSupplierId INT, @InputGRNLineId BIGINT;
        SELECT TOP 1 @InputBatchId = BatchId, @InputSupplierId = SupplierId, @InputGRNLineId = GRNLineId
        FROM @Consumed ORDER BY BatchId ASC;

        -- 4. Weighted input cost
        DECLARE @TotalInputCost DECIMAL(18,2) = (SELECT SUM(TakeQty * UnitCost) FROM @Consumed);
        SET @InputUnitCost = CAST(@TotalInputCost / NULLIF(@InputBaseQty, 0) AS DECIMAL(18,2));

        -- 5. Generate Document Number
        DECLARE @DocNumber NVARCHAR(50);
        EXEC [System].[uspGetNextCode] @BranchId = @BranchId, @Prefix = 'PROV', @FormattedCode = @DocNumber OUTPUT;

        -- 6. Insert Header
        DECLARE @ProvisioningId BIGINT;
        INSERT INTO [Inventory].[ItemProvisioning]
        ([BranchId], [ProvisionNumber], [LocationId], [InputProductId], [InputUnitId], [InputBatchId], [InputQty], [InputUnitCost], [CreatedBy], [CreatedDate])
        VALUES (@BranchId, @DocNumber, @LocationId, @InputProductId, @InputBaseUnitId, @InputBatchId, @InputBaseQty, @InputUnitCost, @CreatedBy, GETDATE());

        SET @ProvisioningId = SCOPE_IDENTITY();

        -- 7. DEDUCT INPUT ITEM (per consumed batch)
        UPDATE ls
        SET ls.[AvailableQuantity] = ls.[AvailableQuantity] - c.TakeQty
        FROM [Inventory].[LocationStock] ls
        INNER JOIN @Consumed c ON c.BatchId = ls.BatchId
        WHERE ls.[LocationId] = @LocationId AND ls.[ProductId] = @InputProductId;

        INSERT INTO [Inventory].[StockTransaction]
        ([BranchId], [LocationId], [ProductId], [BatchId], [TransactionType], [ReferenceId], [DocumentNumber], [Quantity], [UnitCost], [TransactionDate], [CreatedBy])
        SELECT @BranchId, @LocationId, @InputProductId, c.BatchId, 'PROVISION_OUT', @ProvisioningId, @DocNumber, c.TakeQty * -1, c.UnitCost, GETDATE(), @CreatedBy
        FROM @Consumed c;

        DECLARE @InsertedBatches TABLE (BatchId BIGINT, ProductId INT, Quantity DECIMAL(18,3), UnitCost DECIMAL(18,2));

        -- 8. PROCESS OUTPUT LINES USING CURSOR
        DECLARE @OutProductId INT, @OutUnitId INT, @OutQty DECIMAL(18,3), @CostAlloc DECIMAL(5,2), @IsWastage BIT;
        DECLARE @OutBaseUnitId INT, @OutBaseQty DECIMAL(18,3), @CalculatedBaseUnitCost DECIMAL(18,2), @NewBatchId BIGINT;
        DECLARE @WastageId BIGINT = NULL, @WastageNumber NVARCHAR(50) = NULL;

        DECLARE LineCursor CURSOR LOCAL FAST_FORWARD FOR
            SELECT OutputProductId, OutputUnitId, OutputQty, CostAllocationPercentage, IsWastage FROM @OutputLines;

        OPEN LineCursor;
        FETCH NEXT FROM LineCursor INTO @OutProductId, @OutUnitId, @OutQty, @CostAlloc, @IsWastage;

        WHILE @@FETCH_STATUS = 0
        BEGIN
            SELECT @OutBaseUnitId = UnitMeasureId FROM [Inventory].[Product] WHERE Id = @OutProductId;
            SET @OutBaseQty = [Inventory].[fnConvertQuantity](@OutProductId, @OutUnitId, @OutBaseUnitId, @OutQty);

            IF @IsWastage = 0
            BEGIN
                SET @CalculatedBaseUnitCost = ROUND((@TotalInputCost * (@CostAlloc / 100.0)) / NULLIF(@OutBaseQty, 0), 2);

                INSERT INTO [Inventory].[ProductBatch] (GoodsReceiveNoteLineId, ProductId, SupplierId, ReceivedQuantity, CostPrice, SellingPrice, ReceivedDate, CreatedBy)
                VALUES (@InputGRNLineId, @OutProductId, @InputSupplierId, @OutBaseQty, @CalculatedBaseUnitCost, 0, GETDATE(), @CreatedBy);

                SET @NewBatchId = SCOPE_IDENTITY();
                INSERT INTO @InsertedBatches (BatchId, ProductId, Quantity, UnitCost) VALUES (@NewBatchId, @OutProductId, @OutBaseQty, @CalculatedBaseUnitCost);

                MERGE [Inventory].[LocationStock] AS target
                USING (SELECT @LocationId AS LocId, @OutProductId AS ProdId, @NewBatchId AS BatId) AS source
                ON (target.LocationId = source.LocId AND target.ProductId = source.ProdId AND target.BatchId = source.BatId)
                WHEN MATCHED THEN
                    UPDATE SET target.AvailableQuantity = target.AvailableQuantity + @OutBaseQty
                WHEN NOT MATCHED THEN
                    INSERT (LocationId, ProductId, BatchId, AvailableQuantity) VALUES (@LocationId, @OutProductId, @NewBatchId, @OutBaseQty);

                INSERT INTO [Inventory].[StockTransaction]
                ([BranchId], [LocationId], [ProductId], [BatchId], [TransactionType], [ReferenceId], [DocumentNumber], [Quantity], [UnitCost], [TransactionDate], [CreatedBy])
                VALUES (@BranchId, @LocationId, @OutProductId, @NewBatchId, 'PROVISION_IN', @ProvisioningId, @DocNumber, @OutBaseQty, @CalculatedBaseUnitCost, GETDATE(), @CreatedBy);
            END
            ELSE
            BEGIN
                SET @CalculatedBaseUnitCost = 0;

                IF @WastageId IS NULL
                BEGIN
                    EXEC [System].[uspGetNextCode] @BranchId = @BranchId, @Prefix = 'WST', @FormattedCode = @WastageNumber OUTPUT;
                    INSERT INTO [Inventory].[Wastage] ([BranchId], [LocationId], [WastageNumber], [WastageDate], [Note], [Status], [CreatedBy], [CreatedDate])
                    VALUES (@BranchId, @LocationId, @WastageNumber, GETDATE(), 'Auto-generated from Provisioning: ' + @DocNumber, 'COMPLETED', @CreatedBy, GETDATE());
                    SET @WastageId = SCOPE_IDENTITY();
                END

                INSERT INTO [Inventory].[WastageLine] ([WastageId], [ProductId], [UnitMeasureId], [BatchId], [WastageReasonId], [Quantity], [UnitCost])
                VALUES (@WastageId, @OutProductId, @OutBaseUnitId, @InputBatchId, 1, @OutBaseQty, 0);
            END

            INSERT INTO [Inventory].[ItemProvisioningLine]
            ([ProvisioningId], [OutputProductId], [OutputUnitId], [OutputQty], [CostAllocationPercentage], [CalculatedUnitCost], [IsWastage])
            VALUES (@ProvisioningId, @OutProductId, @OutUnitId, @OutQty, @CostAlloc, @CalculatedBaseUnitCost, @IsWastage);

            FETCH NEXT FROM LineCursor INTO @OutProductId, @OutUnitId, @OutQty, @CostAlloc, @IsWastage;
        END

        CLOSE LineCursor;
        DEALLOCATE LineCursor;

        -- 8b. AUTOMATIC NORMAL YIELD LOSS (record only: stock was already deducted by PROVISION_OUT)
        DECLARE @LossBaseQty DECIMAL(18,3) = @InputBaseQty - @TotalUsableBaseQty;

        IF @IncomparableOutputs = 0 AND @LossBaseQty > 0
           AND NOT EXISTS (SELECT 1 FROM @OutputLines WHERE IsWastage = 1)
        BEGIN
            DECLARE @LossReasonId INT = ISNULL((SELECT TOP 1 Id FROM [Inventory].[WastageReason]
                                                WHERE [Name] = 'PROVISIONING WEIGHT LOSS' AND IsActive = 1), 1);

            EXEC [System].[uspGetNextCode] @BranchId = @BranchId, @Prefix = 'WST', @FormattedCode = @WastageNumber OUTPUT;

            INSERT INTO [Inventory].[Wastage] ([BranchId], [LocationId], [WastageNumber], [WastageDate], [Note], [Status], [CreatedBy], [CreatedDate])
            VALUES (@BranchId, @LocationId, @WastageNumber, GETDATE(), 'Normal weight loss from Provisioning: ' + @DocNumber, 'COMPLETED', @CreatedBy, GETDATE());
            SET @WastageId = SCOPE_IDENTITY();

            INSERT INTO [Inventory].[WastageLine] ([WastageId], [ProductId], [UnitMeasureId], [BatchId], [WastageReasonId], [Quantity], [UnitCost])
            VALUES (@WastageId, @InputProductId, @InputBaseUnitId, @InputBatchId, @LossReasonId, @LossBaseQty, 0);
        END

        -- 9. ENTERPRISE WAC CALCULATION FOR NEW ITEMS
        IF EXISTS (SELECT 1 FROM @InsertedBatches)
        BEGIN
            ;WITH AggregatedNewBatches AS (
                SELECT ProductId, SUM(Quantity) AS TotalNewQty, SUM(Quantity * UnitCost) AS TotalNewValue
                FROM @InsertedBatches GROUP BY ProductId
            ),
            ProductWAC AS (
                SELECT A.ProductId, A.TotalNewQty, A.TotalNewValue, P.StandardCost AS OldCost,
                    ISNULL((SELECT SUM(LS.AvailableQuantity) FROM [Inventory].[LocationStock] LS WHERE LS.ProductId = A.ProductId AND LS.LocationId = @LocationId AND LS.BatchId NOT IN (SELECT BatchId FROM @InsertedBatches)), 0) AS OldQty
                FROM AggregatedNewBatches A INNER JOIN [Inventory].[Product] P ON P.Id = A.ProductId
            )
            UPDATE P
            SET P.StandardCost = CAST(ROUND(
                CASE
                    WHEN W.TotalNewQty = 0 THEN P.StandardCost
                    WHEN W.OldQty <= 0 THEN W.TotalNewValue / W.TotalNewQty
                    ELSE ((W.OldQty * W.OldCost) + W.TotalNewValue) / NULLIF((W.OldQty + W.TotalNewQty), 0)
                END, 2) AS DECIMAL(18,2)),
                P.UpdatedBy = @CreatedBy, P.UpdatedDate = DATEADD(MINUTE, 330, GETUTCDATE())
            FROM [Inventory].[Product] P INNER JOIN ProductWAC W ON P.Id = W.ProductId;
        END

        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        DECLARE @ErrorNumber INT = ERROR_NUMBER(), @ErrorProcedure NVARCHAR(128) = ERROR_PROCEDURE(), @ErrorLine INT = ERROR_LINE(), @ErrorMessage NVARCHAR(MAX) = ERROR_MESSAGE();
        EXEC [Logging].[uspLogError] @ErrorNumber, @ErrorProcedure, @ErrorLine, @ErrorMessage;
        THROW;
    END CATCH
END
