using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Newtonsoft.Json;

namespace PointOfSale.UI.Services
{
    /// <summary>One selectable colour theme plus the brushes its preview swatch needs.</summary>
    public sealed class ThemeInfo
    {
        public string Key { get; set; }
        public string DisplayName { get; set; }
        public string Description { get; set; }
        public Brush Primary { get; set; }
        public Brush PrimarySoft { get; set; }
        public Brush Accent { get; set; }
        public Brush Sidebar { get; set; }
        public Brush AppBackground { get; set; }
        public Brush Surface { get; set; }
        public Brush Border { get; set; }
        public Brush Text { get; set; }
    }

    public interface IThemeService
    {
        IReadOnlyList<ThemeInfo> Themes { get; }
        string CurrentThemeKey { get; }

        /// <summary>Raised on the UI thread after a different theme has been merged in.</summary>
        event EventHandler ThemeChanged;

        /// <summary>Applies the theme saved on this PC (or the default when there is none).</summary>
        void LoadSavedTheme();

        /// <summary>Swaps the theme dictionary at runtime. Persists to this PC's settings file when asked.</summary>
        bool Apply(string themeKey, bool persist = true);

        /// <summary>Looks up a colour in the active theme (used by code-built charts).</summary>
        Color GetColor(string resourceKey);
    }

    public sealed class ThemeService : IThemeService
    {
        public const string DefaultThemeKey = "TeaGreen";
        private const string ThemeUriFormat = "/Resources/Themes/Theme.{0}.xaml";
        private const string ThemeFileMarker = "/Resources/Themes/Theme.";

        private static readonly (string Key, string Name, string Description)[] Catalog =
        {
            ("TeaGreen", "Tea Green", "Fresh and calm. Deep green with a gold accent."),
            ("Terracotta", "Terracotta", "Warm and earthy. The previous orange-brown look."),
            ("Navy", "Navy", "Classic blue. The original look.")
        };

        private readonly string _settingsPath;
        private readonly List<ThemeInfo> _themes = new List<ThemeInfo>();

        public ThemeService()
        {
            _settingsPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Nexora",
                "PointOfSale",
                "appearance.json");

            foreach (var entry in Catalog)
                _themes.Add(BuildInfo(entry.Key, entry.Name, entry.Description));
        }

        public IReadOnlyList<ThemeInfo> Themes => _themes;
        public string CurrentThemeKey { get; private set; } = DefaultThemeKey;
        public event EventHandler ThemeChanged;

        public void LoadSavedTheme()
        {
            Apply(ReadSavedKey() ?? DefaultThemeKey, persist: false);
        }

        public bool Apply(string themeKey, bool persist = true)
        {
            var info = _themes.FirstOrDefault(t => string.Equals(t.Key, themeKey, StringComparison.OrdinalIgnoreCase))
                       ?? _themes.First(t => t.Key == DefaultThemeKey);

            var app = Application.Current;
            if (app == null)
                return false;

            var merged = app.Resources.MergedDictionaries;
            var replacement = new ResourceDictionary { Source = BuildUri(info.Key) };

            var existing = merged.FirstOrDefault(d => d.Source != null &&
                d.Source.OriginalString.IndexOf(ThemeFileMarker, StringComparison.OrdinalIgnoreCase) >= 0);

            if (existing != null)
                merged[merged.IndexOf(existing)] = replacement;
            else
                merged.Add(replacement);

            var changed = !string.Equals(CurrentThemeKey, info.Key, StringComparison.OrdinalIgnoreCase);
            CurrentThemeKey = info.Key;

            if (persist)
                SaveKey(info.Key);

            if (changed)
                ThemeChanged?.Invoke(this, EventArgs.Empty);

            return true;
        }

        public Color GetColor(string resourceKey)
        {
            return Application.Current?.TryFindResource(resourceKey) is Color color ? color : Colors.Transparent;
        }

        private static Uri BuildUri(string key)
        {
            return new Uri(string.Format(ThemeUriFormat, key), UriKind.Relative);
        }

        /// <summary>Reads the theme's own dictionary so the preview shows its real colours without touching the live theme.</summary>
        private static ThemeInfo BuildInfo(string key, string name, string description)
        {
            var dictionary = new ResourceDictionary { Source = BuildUri(key) };

            Brush Pick(string brushKey)
            {
                var brush = dictionary[brushKey] as Brush;
                if (brush != null && brush.CanFreeze)
                    brush.Freeze();
                return brush;
            }

            return new ThemeInfo
            {
                Key = key,
                DisplayName = name,
                Description = description,
                Primary = Pick("Brush.Primary"),
                PrimarySoft = Pick("Brush.PrimarySoft"),
                Accent = Pick("Brush.Accent"),
                Sidebar = Pick("Brush.Sidebar"),
                AppBackground = Pick("Brush.AppBackground"),
                Surface = Pick("Brush.Surface"),
                Border = Pick("Brush.Border"),
                Text = Pick("Brush.Text")
            };
        }

        private string ReadSavedKey()
        {
            try
            {
                if (!File.Exists(_settingsPath))
                    return null;

                var settings = JsonConvert.DeserializeObject<AppearanceSettings>(File.ReadAllText(_settingsPath));
                return settings?.Theme;
            }
            catch
            {
                // A damaged or unreadable settings file must never stop the app from starting.
                return null;
            }
        }

        private void SaveKey(string key)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath));
                File.WriteAllText(_settingsPath, JsonConvert.SerializeObject(new AppearanceSettings { Theme = key }, Formatting.Indented));
            }
            catch
            {
                // The theme still applies for this session; it just will not be remembered.
            }
        }

        private sealed class AppearanceSettings
        {
            public string Theme { get; set; }
        }
    }
}
