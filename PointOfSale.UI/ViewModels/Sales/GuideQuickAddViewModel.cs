using System;
using System.Threading.Tasks;
using System.Windows.Input;
using PointOfSale.Core.Interfaces.Repositories.Sales;
using PointOfSale.Core.Models.Sales;
using PointOfSale.UI.Commands;

namespace PointOfSale.UI.ViewModels.Sales
{
    public class GuideQuickAddViewModel : BaseViewModel
    {
        private readonly IGuideRepository _guideRepository;
        private string _name;
        private string _phone;
        private string _vehicleNumber;
        private string _bankDetails;
        private string _errorMessage;
        private bool _isProcessing;

        public GuideQuickAddViewModel(IGuideRepository guideRepository)
        {
            _guideRepository = guideRepository;
            SaveCommand = new AsyncRelayCommand(async _ => await SaveAsync(), _ => !IsProcessing);
            CancelCommand = new RelayCommand(_ => RequestClose?.Invoke(false));
        }

        public string Name { get => _name; set => SetProperty(ref _name, value); }
        public string Phone { get => _phone; set => SetProperty(ref _phone, value); }
        public string VehicleNumber { get => _vehicleNumber; set => SetProperty(ref _vehicleNumber, value); }
        public string BankDetails { get => _bankDetails; set => SetProperty(ref _bankDetails, value); }
        public string ErrorMessage { get => _errorMessage; set => SetProperty(ref _errorMessage, value); }
        public bool IsProcessing { get => _isProcessing; private set => SetProperty(ref _isProcessing, value); }
        public int CreatedGuideId { get; private set; }
        public ICommand SaveCommand { get; }
        public ICommand CancelCommand { get; }
        public event Action<bool> RequestClose;

        private async Task SaveAsync()
        {
            if (string.IsNullOrWhiteSpace(Name))
            {
                ErrorMessage = "Guide name is required.";
                return;
            }

            try
            {
                IsProcessing = true;
                ErrorMessage = string.Empty;
                CreatedGuideId = await _guideRepository.CreateAsync(new Guide
                {
                    Name = Name.Trim(),
                    Phone = Phone?.Trim(),
                    VehicleNumber = VehicleNumber?.Trim(),
                    BankDetails = BankDetails?.Trim(),
                    IsActive = true
                });
                RequestClose?.Invoke(true);
            }
            catch (Exception ex)
            {
                ErrorMessage = ex.Message;
            }
            finally
            {
                IsProcessing = false;
            }
        }
    }
}
