namespace AMZ_Music_BitPerfect.Core;

public enum EqualizerChange
{
    None,
    /// <summary>It equalizes the DAC now, or with another number of filters.</summary>
    Started,
    /// <summary>It stopped equalizing while audio reaches the DAC.</summary>
    Stopped,
}

/// <summary>
/// When to tell the activity log that an equalizer started or
/// stopped equalizing the DAC, from what is read every second.
/// "Stopped" only after it is missing for <see cref="SecondsToStop"/> seconds in a row
/// with audio reaching the DAC:
/// <list type="bullet">
/// <item>right after the DAC changes rate (e.g. resuming from a pause), its state still
/// says the previous rate for about a second;</item>
/// <item>with nothing playing, Windows stops it, and that is no news.</item>
/// </list>
/// If it comes back within that time, nothing is said.
/// </summary>
public sealed class EqualizerPresence
{
    public const int SecondsToStop = 3;
    private const long MinimumSamples = 2000;

    private ExternalEqualizer? _reported;
    private int _missing;

    /// <param name="now">The equalizer read now, or null.</param>
    /// <param name="nonZero">Non-silent samples that reached the DAC in that second.</param>
    /// <returns>What to say, and about which equalizer (the one that stopped, for <see cref="EqualizerChange.Stopped"/>).</returns>
    public (EqualizerChange Change, ExternalEqualizer? Equalizer) Update(ExternalEqualizer? now, long nonZero)
    {
        if (now is not null)
        {
            _missing = 0;
            if ((now.Name, now.Filters) == (_reported?.Name, _reported?.Filters)) return (EqualizerChange.None, null);
            _reported = now;
            return (EqualizerChange.Started, now);
        }
        if (_reported is null || nonZero < MinimumSamples)
        {
            _missing = 0;   // only seconds in a row with audio count
            return (EqualizerChange.None, null);
        }
        if (++_missing < SecondsToStop) return (EqualizerChange.None, null);
        var stopped = _reported;
        _reported = null;
        _missing = 0;
        return (EqualizerChange.Stopped, stopped);
    }

    /// <summary>Another DAC: start again.</summary>
    public void Reset()
    {
        _reported = null;
        _missing = 0;
    }
}
