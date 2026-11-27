namespace AMZ_Music_BitPerfect.Core;

/// <summary>The DAC's shared-mode format, which Amazon follows in shared mode.</summary>
public interface IDacControl
{
    /// <summary>Sample rate of the DAC's current default format, or 0 if unknown.</summary>
    int CurrentRate { get; }

    /// <summary>Highest rate up to 192 kHz (Amazon's maximum) that the DAC accepts at 24 bit.</summary>
    int MaxRate { get; }

    /// <summary>Changes the default format to 24 bit at this rate. Returns an error text, or null on success.</summary>
    string? SetRate(int rate);
}

/// <summary>Playback commands sent to Amazon Music.</summary>
public interface IPlayerControl
{
    bool Previous();
    bool Next();

    /// <summary>Mutes or unmutes Amazon's audio (its Windows audio session). Returns false if it could not.</summary>
    bool SetMuted(bool muted);
}

public interface IClock
{
    DateTime Now { get; }
}

public sealed class SystemClock : IClock
{
    public DateTime Now => DateTime.Now;
}
