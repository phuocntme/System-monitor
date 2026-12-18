using Microsoft.Win32;

namespace TaskbarMonitor.Native;

internal static class ThemeDetector
{
    private const string PersonalizeKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    public static bool IsTaskbarLightTheme()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(PersonalizeKeyPath);
            object? value = key?.GetValue("SystemUsesLightTheme");
            return value is int intValue && intValue != 0;
        }
        catch
        {
            return false;
        }
    }
}
