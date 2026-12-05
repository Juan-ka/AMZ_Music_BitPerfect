using System.Globalization;
using AMZ_Music_BitPerfect.Core;

namespace AMZ_Music_BitPerfect.App;

/// <summary>Chooses the interface language at startup from the setting and the Windows language.</summary>
internal static class AppLanguage
{
    /// <summary>Windows' display language and regional format, as they were before the app changed its own.</summary>
    public static readonly CultureInfo WindowsLanguage = CultureInfo.CurrentUICulture;
    public static readonly CultureInfo WindowsFormat = CultureInfo.CurrentCulture;

    /// <param name="setting">"auto", "es" or "en".</param>
    public static void Apply(string? setting) => L.Use(L.Resolve(setting, WindowsLanguage), WindowsFormat);
}
