using System.Collections.Generic;

namespace PointOfSale.UI.ViewModels.Inventory
{
    /// <summary>What the confirm dialog shows before a provisioning is saved.</summary>
    public class ProvisioningReview
    {
        public string InputText { get; set; }
        public string InputCostText { get; set; }
        public List<ProvisioningReviewLine> Lines { get; set; }
        public string WeightLossText { get; set; }
        public string Warnings { get; set; }
        public bool HasWarnings => !string.IsNullOrEmpty(Warnings);
    }

    public class ProvisioningReviewLine
    {
        public string Product { get; set; }
        public string Quantity { get; set; }
        public string Cost { get; set; }
    }
}
