namespace AMZ_Music_BitPerfect.Core;

/// <summary>
/// What the loopback capture saw during one window (about a second) of the
/// audio mixed for the DAC. Samples whose magnitude is below half a 24-bit step
/// are not counted: the conversion to the DAC's integer format makes them 0.
/// </summary>
public sealed record IntegrityStats(long Frames, long NonZero, long On16Grid, long On24Grid, double Peak, int MixRate, bool CaptureAvailable);

public enum IntegrityState
{
    /// <summary>No audio reached the DAC in the window, or too little to judge.</summary>
    Silent,
    /// <summary>Every sample is the original one: bit-perfect.</summary>
    Intact,
    /// <summary>Samples were changed (resampling, volume, effects…).</summary>
    Altered,
    /// <summary>The mix cannot be captured (an app has the DAC in exclusive mode).</summary>
    NotVerifiable,
    /// <summary>
    /// Changed on purpose by an equalizer on the DAC, with no
    /// resampling: the song plays at the DAC's rate.
    /// </summary>
    Equalized,
}

public sealed record IntegrityVerdict(IntegrityState State, string Text);

public static class IntegrityCheck
{
    private const int MinimumSamples = 2000;

    /// <param name="expectedBits">Bit depth Amazon says it is decoding (16 or 24); 0 if unknown.</param>
    public static IntegrityVerdict Evaluate(IntegrityStats stats, int expectedBits)
    {
        if (!stats.CaptureAvailable) return new(IntegrityState.NotVerifiable, "no verificable (otra app usa el DAC en exclusivo)");
        if (stats.Frames == 0 || stats.NonZero < MinimumSamples) return new(IntegrityState.Silent, "sin audio");

        bool all16 = stats.On16Grid == stats.NonZero;
        bool all24 = stats.On24Grid == stats.NonZero;
        if (expectedBits == 16)
        {
            if (all16) return new(IntegrityState.Intact, "16 bit intacto (bit-perfect)");
            if (all24) return new(IntegrityState.Altered, "alterado: la pista es de 16 bit y llega con más resolución (¿volumen de Amazon por debajo del 100 %?)");
        }
        else if (expectedBits == 24)
        {
            if (all24) return new(IntegrityState.Intact, "24 bit intacto (bit-perfect)");
        }
        else if (all16 || all24)
        {
            return new(IntegrityState.Intact, all16 ? "rejilla de 16 bit intacta" : "rejilla de 24 bit intacta");
        }
        return new(IntegrityState.Altered, $"alterado: {100.0 * (stats.NonZero - stats.On24Grid) / stats.NonZero:0.#} % de las muestras cambiadas (remuestreo o efectos)");
    }

    /// <summary>
    /// Same check with an equalizer that may be processing the DAC on purpose.
    /// Untouched samples are still "intact". If they changed while the equalizer
    /// applies filters, the loopback can no longer tell resampling from equalization:
    /// <list type="number">
    /// <item>the song's rate (from Amazon's log) must be the DAC's mix rate;</item>
    /// <item>if the equalizer says what reached it before it touched it, that is
    /// checked like the loopback: intact up to the equalizer, or altered before it
    /// (Amazon's volume, resampling, another effect).</item>
    /// </list>
    /// Without an equalizer it is exactly <see cref="Evaluate(IntegrityStats, int)"/>.
    /// </summary>
    /// <param name="songRate">Rate Amazon says it is decoding; 0 if unknown.</param>
    public static IntegrityVerdict Evaluate(IntegrityStats stats, int expectedBits, ExternalEqualizer? equalizer, int songRate)
    {
        var verdict = Evaluate(stats, expectedBits);
        if (equalizer is null || verdict.State != IntegrityState.Altered) return verdict;
        if (songRate > 0 && stats.MixRate > 0 && songRate != stats.MixRate)
            return new(IntegrityState.Altered, $"alterado: remuestreo de {Khz(songRate)} a {Khz(stats.MixRate)} (además del EQ de {equalizer.Name})");
        string rate = songRate > 0 ? $", sin remuestreo ({Khz(songRate)})" : "";
        if (equalizer.Input is { } input)
        {
            var before = Evaluate(input, expectedBits);
            if (before.State == IntegrityState.Intact)
            {
                int bits = input.On16Grid == input.NonZero ? 16 : 24;
                return new(IntegrityState.Equalized, $"intacto hasta el EQ ({bits} bit); EQ de {equalizer.Name}{rate}");
            }
            if (before.State == IntegrityState.Altered)
                return new(IntegrityState.Altered, $"{before.Text}, antes del EQ de {equalizer.Name}");
        }
        return new(IntegrityState.Equalized, songRate > 0
            ? $"EQ de {equalizer.Name}{rate}"
            : $"EQ de {equalizer.Name} (cambia las muestras a propósito)");
    }

    private static string Khz(int rate) => $"{rate / 1000.0:0.#} kHz";
}
