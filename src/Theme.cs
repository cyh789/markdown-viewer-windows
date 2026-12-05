using System.Windows;
using System.Windows.Media;

namespace MarkdownViewer;

internal static class Theme
{
    public static void Apply(bool dark)
    {
        var colors = new Dictionary<string, string>
        {
            ["Page"] = dark ? "#171D26" : "#FFFFFF",
            ["Surface"] = dark ? "#202834" : "#F6F8FB",
            ["Ink"] = dark ? "#E4EAF2" : "#202C3D",
            ["Muted"] = dark ? "#A4B1C3" : "#65758B",
            ["Line"] = dark ? "#354253" : "#DFE6EF",
            ["Accent"] = dark ? "#8CAFFF" : "#315CCA",
            ["Hover"] = dark ? "#2C3B52" : "#E9EFFB",
            ["Code"] = dark ? "#242E3C" : "#F0F3F8",
            ["Error"] = dark ? "#FFB5AB" : "#A42E22"
        };
        foreach (var (key, value) in colors)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
            brush.Freeze();
            Application.Current.Resources[key] = brush;
        }
    }
}
