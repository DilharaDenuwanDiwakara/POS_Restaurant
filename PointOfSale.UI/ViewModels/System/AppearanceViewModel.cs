using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using PointOfSale.UI.Commands;
using PointOfSale.UI.Services;

namespace PointOfSale.UI.ViewModels.Settings
{
    /// <summary>One theme card in the Appearance tab.</summary>
    public class ThemeOptionViewModel : BaseViewModel
    {
        public ThemeOptionViewModel(ThemeInfo info) { Info = info; }

        public ThemeInfo Info { get; }
        public string Key => Info.Key;
        public string DisplayName => Info.DisplayName;
        public string Description => Info.Description;

        private bool _isSelected;
        public bool IsSelected
        {
            get => _isSelected;
            set => SetProperty(ref _isSelected, value);
        }

        private bool _isActive;
        public bool IsActive
        {
            get => _isActive;
            set => SetProperty(ref _isActive, value);
        }
    }

    /// <summary>Appearance tab: pick a colour theme for this PC and apply it.</summary>
    public class AppearanceViewModel : BaseViewModel
    {
        private readonly IThemeService _themeService;

        public AppearanceViewModel(IThemeService themeService)
        {
            _themeService = themeService;

            foreach (var info in _themeService.Themes)
                Themes.Add(new ThemeOptionViewModel(info));

            Refresh();
            ApplyCommand = new RelayCommand(_ => Apply(), _ => SelectedTheme != null && SelectedTheme.Key != _themeService.CurrentThemeKey);
        }

        public ObservableCollection<ThemeOptionViewModel> Themes { get; } = new ObservableCollection<ThemeOptionViewModel>();
        public ICommand ApplyCommand { get; }

        private ThemeOptionViewModel _selectedTheme;
        public ThemeOptionViewModel SelectedTheme
        {
            get => _selectedTheme;
            set
            {
                if (!SetProperty(ref _selectedTheme, value))
                    return;

                foreach (var theme in Themes)
                    theme.IsSelected = ReferenceEquals(theme, value);
            }
        }

        private string _statusText;
        public string StatusText
        {
            get => _statusText;
            private set => SetProperty(ref _statusText, value);
        }

        private void Apply()
        {
            if (SelectedTheme == null)
                return;

            _themeService.Apply(SelectedTheme.Key);
            Refresh();
        }

        private void Refresh()
        {
            foreach (var theme in Themes)
                theme.IsActive = theme.Key == _themeService.CurrentThemeKey;

            SelectedTheme = Themes.FirstOrDefault(t => t.IsActive);
            var active = SelectedTheme;
            StatusText = active == null
                ? string.Empty
                : $"Current theme: {active.DisplayName}. The choice is saved on this computer only.";
        }
    }
}
