using System.Windows;
using System.Windows.Media;
using AMZ_Music_BitPerfect.Core;
using AMZ_Music_BitPerfect.Windows;

namespace AMZ_Music_BitPerfect.App;

/// <summary>How the state is shown: colours (from the Windows 11 theme) and wording.</summary>
public static class StatusText
{
    public static Brush StateBrush(OverallState state) => Resource(state switch
    {
        OverallState.Ok => "SystemFillColorSuccessBrush",
        OverallState.Attention => "SystemFillColorCautionBrush",
        OverallState.Problem => "SystemFillColorCriticalBrush",
        OverallState.Equalized => "SystemFillColorAttentionBrush",
        _ => "SystemFillColorNeutralBrush",
    });

    public static Brush Resource(string key) =>
        System.Windows.Application.Current.TryFindResource(key) as Brush ?? Brushes.Gray;

    /// <summary>"24 bit / 96 kHz".</summary>
    public static string Describe(AudioFormat format) =>
        format.IsKnown ? $"{format.Bits} bit / {Khz(format.Rate)}" : "—";

    public static string Khz(int rate) => rate > 0 ? $"{rate / 1000.0:0.#} kHz" : "?";

    public static string Mark(TrackVerification verification) => verification switch
    {
        TrackVerification.BitPerfect => "✓",
        TrackVerification.Altered => "✗",
        TrackVerification.NotVerifiable => "?",
        TrackVerification.Equalized => "≈",
        _ => "·",
    };

    public static Brush MarkBrush(TrackVerification verification) => Resource(verification switch
    {
        TrackVerification.BitPerfect => "SystemFillColorSuccessBrush",
        TrackVerification.Altered => "SystemFillColorCriticalBrush",
        TrackVerification.NotVerifiable => "SystemFillColorCautionBrush",
        TrackVerification.Equalized => "SystemFillColorAttentionBrush",
        _ => "TextFillColorTertiaryBrush",
    });

    public static string MarkMeaning(TrackVerification verification) => verification switch
    {
        TrackVerification.BitPerfect => L.T("llegó al DAC bit-perfect", "reached the DAC bit-perfect"),
        TrackVerification.Altered => L.T("llegó al DAC alterada", "reached the DAC altered"),
        TrackVerification.NotVerifiable => L.T("no se pudo verificar", "could not be verified"),
        TrackVerification.Equalized => L.T("llegó al DAC con EQ, sin remuestreo", "reached the DAC with EQ, no resampling"),
        _ => L.T("sin verificar (sonó poco tiempo)", "not verified (played too briefly)"),
    };
}
