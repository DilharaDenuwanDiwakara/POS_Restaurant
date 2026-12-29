using System.Windows.Media;
using SkiaSharp;

namespace PointOfSale.UI.Services
{
    /// <summary>Series colours for SkiaSharp / LiveCharts charts, read from the active theme (Chart1..Chart4).</summary>
    public static class ChartPalette
    {
        public const int SeriesCount = 4;

        public static SKColor Series(IThemeService theme, int index)
        {
            return To(theme.GetColor("Color.Chart" + ((index % SeriesCount) + 1)));
        }

        public static SKColor To(Color color)
        {
            return new SKColor(color.R, color.G, color.B, color.A);
        }
    }
}
