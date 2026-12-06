using System.Windows;
using System.Windows.Media;

namespace DevDogs.SystemInfo.UI;

/// <summary>The plugin's icon in SimHub's left menu: a chip with pins, drawn as vector paths so it needs no image file.</summary>
internal static class PluginIcon
{
    /// <summary>On a 24×24 grid; even-odd fill cuts the die out of the package.</summary>
    private const string ChipPath =
        "F0 M5,5 h14 v14 h-14 z M9,9 v6 h6 v-6 z "
        + "M8,1.5 h1.6 v3.5 h-1.6 z M11.2,1.5 h1.6 v3.5 h-1.6 z M14.4,1.5 h1.6 v3.5 h-1.6 z "
        + "M8,19 h1.6 v3.5 h-1.6 z M11.2,19 h1.6 v3.5 h-1.6 z M14.4,19 h1.6 v3.5 h-1.6 z "
        + "M1.5,8 v1.6 h3.5 v-1.6 z M1.5,11.2 v1.6 h3.5 v-1.6 z M1.5,14.4 v1.6 h3.5 v-1.6 z "
        + "M19,8 v1.6 h3.5 v-1.6 z M19,11.2 v1.6 h3.5 v-1.6 z M19,14.4 v1.6 h3.5 v-1.6 z";

    /// <returns>A frozen image, safe to share across threads.</returns>
    public static ImageSource Create()
    {
        var drawing = new DrawingGroup();
        drawing.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 24, 24))));
        drawing.Children.Add(new GeometryDrawing(Brushes.White, null, Geometry.Parse(ChipPath)));
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }
}
