using System;

namespace PointOfSale.Core.DTOs
{
    public class GuideDto
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public string Phone { get; set; }
        public string VehicleNumber { get; set; }
        public string BankDetails { get; set; }
        public bool IsActive { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class GuideCommissionDto
    {
        public long Id { get; set; }
        public long SalesId { get; set; }
        public int? GuideId { get; set; }
        public string GuideReferenceNote { get; set; }
        public int BranchId { get; set; }
        public decimal CommissionPercent { get; set; }
        public decimal CommissionAmount { get; set; }
        public decimal SettledAmount { get; set; }
        public string Status { get; set; }
        public int CreatedBy { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class GuideCommissionSettlementDto
    {
        public long Id { get; set; }
        public long GuideCommissionId { get; set; }
        public string VoucherNumber { get; set; }
        public string SettlementType { get; set; }
        public decimal Amount { get; set; }
        public long? OffsetSalesId { get; set; }
        public string BankReference { get; set; }
        public int? ShiftId { get; set; }
        public int PaidBy { get; set; }
        /// <summary>Stored as UTC by the database.</summary>
        public DateTime PaidAt { get; set; }
        public DateTime PaidAtLocal => DateTime.SpecifyKind(PaidAt, DateTimeKind.Utc).ToLocalTime();
        public string Note { get; set; }
    }

    public class GuideCommissionAccrualRequestDto
    {
        public int? GuideId { get; set; }
        public string GuideReferenceNote { get; set; }
        public int BranchId { get; set; }
        public decimal CommissionPercent { get; set; }
        public decimal EligibleBase { get; set; }
    }

    public static class GuideCommissionStatuses
    {
        public const string All = "ALL";
        public const string Pending = "PENDING";
        public const string Partial = "PARTIAL";
        public const string Paid = "PAID";
        public const string Cancelled = "CANCELLED";
    }

    public static class GuideSettlementTypes
    {
        public const string Cash = "CASH";
        public const string Bank = "BANK";
        public const string ItemOffset = "ITEM_OFFSET";
    }

    public class GuideCommissionFilterDto
    {
        public int BranchId { get; set; }
        public DateTime FromDate { get; set; }
        public DateTime ToDate { get; set; }
        public string Status { get; set; } = GuideCommissionStatuses.All;
        public string Search { get; set; }
    }

    /// <summary>One row of the Sales -> Guide Commissions queue.</summary>
    public class GuideCommissionQueueRowDto
    {
        public long Id { get; set; }
        public long SalesId { get; set; }
        public string InvoiceNumber { get; set; }
        public DateTime SalesDate { get; set; }
        public int? GuideId { get; set; }
        public string GuideName { get; set; }
        public string GuideVehicleNumber { get; set; }
        public string GuideReferenceNote { get; set; }
        public decimal CommissionPercent { get; set; }
        public decimal CommissionAmount { get; set; }
        public decimal SettledAmount { get; set; }
        public decimal RemainingAmount => Math.Max(0m, CommissionAmount - SettledAmount);
        public string Status { get; set; }
        public int SettlementCount { get; set; }
        public long? LastSettlementId { get; set; }

        public bool NeedsGuide => !GuideId.HasValue;
        // A guide is NOT required to settle: the guide note/reference identifies the payee until a guide is linked.
        public bool IsSettleable => RemainingAmount > 0m
            && !string.Equals(Status, GuideCommissionStatuses.Paid, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(Status, GuideCommissionStatuses.Cancelled, StringComparison.OrdinalIgnoreCase);
        public bool HasSettlement => LastSettlementId.HasValue;
        public string GuideDisplay => GuideId.HasValue
            ? (string.IsNullOrWhiteSpace(GuideVehicleNumber) ? GuideName : GuideName + " - " + GuideVehicleNumber)
            : (string.IsNullOrWhiteSpace(GuideReferenceNote) ? "(not linked)" : GuideReferenceNote + " (not linked)");
    }

    public class GuideCommissionSettleRequestDto
    {
        public long GuideCommissionId { get; set; }
        /// <summary>CASH, BANK or ITEM_OFFSET (see <see cref="GuideSettlementTypes"/>).</summary>
        public string SettlementType { get; set; }
        public decimal Amount { get; set; }
        public int PaidBy { get; set; }
        public int BranchId { get; set; }
        public int? ShiftId { get; set; }
        public long? OffsetSalesId { get; set; }
        public string BankReference { get; set; }
        /// <summary>BANK only: the money was taken out of the cash drawer float.</summary>
        public bool FromCashDrawer { get; set; }
        public string Note { get; set; }
    }

    public class GuideCommissionSettleResultDto
    {
        public long SettlementId { get; set; }
        public string VoucherNumber { get; set; }
        public decimal RemainingAmount { get; set; }
        public string NewStatus { get; set; }
    }

    /// <summary>A completed sale that can be used as the "tea / item" side of an ITEM_OFFSET.</summary>
    public class GuideOffsetSaleDto
    {
        public long SalesId { get; set; }
        public string InvoiceNumber { get; set; }
        public DateTime SalesDate { get; set; }
        public decimal NetAmount { get; set; }
        public decimal AlreadyOffsetAmount { get; set; }
        public decimal AvailableAmount => Math.Max(0m, NetAmount - AlreadyOffsetAmount);
    }
}
