using System;

namespace PointOfSale.Core.Models.Sales
{
    public class GuideCommissionSettlement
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
        public DateTime PaidAt { get; set; }
        public string Note { get; set; }
    }
}
