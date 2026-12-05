using System.Globalization;

namespace AMZ_Music_BitPerfect.Core;

public enum UiLanguage
{
    Spanish,
    English,
}

/// <summary>
/// The interface language (Spanish or English) and the texts in it. Each text is
/// written in both languages where it is used: <c>L.T("Ajustes", "Settings")</c>.
/// The language is chosen once at startup (<see cref="Use"/>); until then it is Spanish.
/// </summary>
public static class L
{
    /// <summary>Values of the "Language" setting.</summary>
    public const string Automatic = "auto";
    public const string SpanishCode = "es";
    public const string EnglishCode = "en";

    public static UiLanguage Current { get; private set; } = UiLanguage.Spanish;

    public static bool English => Current == UiLanguage.English;

    /// <summary>The text in the current language.</summary>
    public static string T(string spanish, string english) => English ? english : spanish;

    /// <summary>
    /// Spanish for any Spanish-speaking Windows (Spain, Latin America, United States
    /// Spanish…), English for every other language, English-speaking or not.
    /// </summary>
    public static UiLanguage ForWindows(CultureInfo windowsLanguage) =>
        windowsLanguage.TwoLetterISOLanguageName.Equals("es", StringComparison.OrdinalIgnoreCase) ? UiLanguage.Spanish : UiLanguage.English;

    /// <summary>The language for a setting value ("auto", "es", "en"; anything else counts as "auto").</summary>
    public static UiLanguage Resolve(string? setting, CultureInfo windowsLanguage) => setting switch
    {
        SpanishCode => UiLanguage.Spanish,
        EnglishCode => UiLanguage.English,
        _ => ForWindows(windowsLanguage),
    };

    /// <summary>
    /// Sets the language, and the culture used to write numbers and dates to match it:
    /// Windows' own regional format if it is in that language (so "44,1 kHz" in Spain and
    /// "44.1 kHz" in Mexico), otherwise Spain's or the United States'. Call it before
    /// starting other threads.
    /// </summary>
    public static void Use(UiLanguage language, CultureInfo windowsFormat)
    {
        Current = language;
        var culture = FormatCulture(language, windowsFormat);
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.CurrentCulture = culture;
        var ui = CultureInfo.GetCultureInfo(language == UiLanguage.English ? "en-US" : "es-ES");
        CultureInfo.DefaultThreadCurrentUICulture = ui;
        CultureInfo.CurrentUICulture = ui;
    }

    public static CultureInfo FormatCulture(UiLanguage language, CultureInfo windowsFormat)
    {
        string wanted = language == UiLanguage.English ? "en" : "es";
        return windowsFormat.TwoLetterISOLanguageName.Equals(wanted, StringComparison.OrdinalIgnoreCase)
            ? windowsFormat
            : CultureInfo.GetCultureInfo(language == UiLanguage.English ? "en-US" : "es-ES");
    }

    /// <summary>For the tests: changes the language without touching the culture.</summary>
    public static void SetForTests(UiLanguage language) => Current = language;
}
