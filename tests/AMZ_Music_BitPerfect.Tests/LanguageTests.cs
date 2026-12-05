using System.Globalization;
using AMZ_Music_BitPerfect.Core;

namespace AMZ_Music_BitPerfect.Tests;

/// <summary>The language is global: these tests change it, so they never run alongside the others.</summary>
[CollectionDefinition(nameof(LanguageCollection), DisableParallelization = true)]
public sealed class LanguageCollection;

[Collection(nameof(LanguageCollection))]
public class LanguageTests
{
    private static CultureInfo C(string name) => CultureInfo.GetCultureInfo(name);

    [Theory]
    [InlineData("es-ES")]
    [InlineData("es-MX")]
    [InlineData("es-AR")]
    [InlineData("es-CO")]
    [InlineData("es-US")]
    [InlineData("es-419")]
    [InlineData("es")]
    public void SpanishSpeakingWindowsGetsSpanish(string windows) =>
        Assert.Equal(UiLanguage.Spanish, L.ForWindows(C(windows)));

    [Theory]
    [InlineData("en-US")]
    [InlineData("en-GB")]
    [InlineData("en-AU")]
    [InlineData("en-IN")]
    [InlineData("fr-FR")]
    [InlineData("de-DE")]
    [InlineData("pt-BR")]
    [InlineData("it-IT")]
    [InlineData("ca-ES")]   // Catalan: not Spanish, so English
    [InlineData("ja-JP")]
    public void EveryOtherWindowsGetsEnglish(string windows) =>
        Assert.Equal(UiLanguage.English, L.ForWindows(C(windows)));

    [Theory]
    [InlineData("auto", "fr-FR", UiLanguage.English)]
    [InlineData("auto", "es-MX", UiLanguage.Spanish)]
    [InlineData(null, "es-ES", UiLanguage.Spanish)]
    [InlineData("rubbish", "en-GB", UiLanguage.English)]
    [InlineData("es", "fr-FR", UiLanguage.Spanish)]
    [InlineData("en", "es-ES", UiLanguage.English)]
    public void TheSettingWinsOverWindows(string? setting, string windows, UiLanguage expected) =>
        Assert.Equal(expected, L.Resolve(setting, C(windows)));

    [Theory]
    [InlineData(UiLanguage.Spanish, "es-MX", "es-MX")]   // Windows' own format when it is in that language
    [InlineData(UiLanguage.Spanish, "fr-FR", "es-ES")]
    [InlineData(UiLanguage.English, "en-GB", "en-GB")]
    [InlineData(UiLanguage.English, "es-ES", "en-US")]
    [InlineData(UiLanguage.English, "de-DE", "en-US")]
    public void NumbersAreWrittenInTheChosenLanguage(UiLanguage language, string windowsFormat, string expected) =>
        Assert.Equal(expected, L.FormatCulture(language, C(windowsFormat)).Name);

    [Fact]
    public void TextsFollowTheLanguage()
    {
        var stats = new IntegrityStats(Frames: 44100, NonZero: 88200, On16Grid: 88200, On24Grid: 88200, Peak: 0.5, MixRate: 44100, CaptureAvailable: true);
        try
        {
            L.SetForTests(UiLanguage.English);
            Assert.Equal("16 bit intact (bit-perfect)", IntegrityCheck.Evaluate(stats, 16).Text);
            Assert.Equal("Settings", L.T("Ajustes", "Settings"));
            L.SetForTests(UiLanguage.Spanish);
            Assert.Equal("16 bit intacto (bit-perfect)", IntegrityCheck.Evaluate(stats, 16).Text);
        }
        finally
        {
            L.SetForTests(UiLanguage.Spanish);
        }
    }

    [Fact]
    public void StatesForOtherAppsDoNotDependOnTheLanguage()
    {
        try
        {
            L.SetForTests(UiLanguage.English);
            Assert.Equal("intact", PublishedState.NameOf(IntegrityState.Intact));
        }
        finally
        {
            L.SetForTests(UiLanguage.Spanish);
        }
    }
}
