namespace PointOfSale.UI.ViewModels
{
    /// <summary>Implemented by screens that can hold unsaved work.</summary>
    public interface INavigationGuard
    {
        /// <summary>Returns false when the user chooses to stay on the screen.</summary>
        bool ConfirmLeave();
    }
}
