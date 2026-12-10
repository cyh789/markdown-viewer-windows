using System.IO;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Media;

namespace MarkdownViewer;

internal enum ViewerThemeMode { System, Light, Dark }

internal static class Theme
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    public static bool ResolveDark(ViewerThemeMode mode) => mode switch
    {
        ViewerThemeMode.Light => false,
        ViewerThemeMode.Dark => true,
        _ => IsSystemDark()
    };

    public static bool IsSystemDark()
    {
        try
        {
            // Windows 10/11 app-specific theme preference. Read-only registry access.
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey, writable: false);
            // REG_DWORD: 1 = light, 0 = dark. If unavailable use dark, as requested.
            return key?.GetValue("AppsUseLightTheme") is not int light || light != 1;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return true;
        }
    }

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
