using Microsoft.Win32;

namespace AmazonBitPerfect.App;

/// <summary>
/// "Start with Windows": a value in the user's Run key (no administrator rights
/// needed) that starts this .exe from wherever it is when the user signs in.
/// </summary>
public static class StartWithWindows
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "AmazonBitPerfect";

    private static string Command => $"\"{Environment.ProcessPath}\"";

    /// <summary>True only if Windows would start this same .exe (not a copy elsewhere).</summary>
    public static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string value && string.Equals(value, Command, StringComparison.OrdinalIgnoreCase);
        }
    }

    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(ValueName, Command);
        else key.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
