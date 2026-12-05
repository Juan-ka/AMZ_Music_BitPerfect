using System.Buffers.Binary;

namespace AMZ_Music_BitPerfect.Core;

/// <summary>
/// A compatible equalizer that processes the DAC on purpose. While it applies
/// filters the samples reaching the
/// DAC cannot be bit-perfect, so the check looks at what reaches the equalizer
/// (<see cref="Input"/>) and at the rates instead.
/// </summary>
/// <param name="Filters">Filters it applies (from its last load of the configuration).</param>
/// <param name="SampleRate">Rate it processes at: the DAC's mix rate.</param>
/// <param name="Input">
/// What reached the equalizer in the last second, before it touched it, counted
/// like the loopback check; null if it does not say (older version, or stale).
/// </param>
public sealed record ExternalEqualizer(string Name, int Filters, int SampleRate, IntegrityStats? Input = null);

/// <summary>
/// Reads the state file of EasyEqualizerjk (format version 1). Anything this app
/// does not recognise means "no equalizer", and the check stays as without it.
/// </summary>
public static class EasyEqualizerjkState
{
    public const string Name = "EasyEqualizerjk";
    public const int FileSize = 4096;

    private const uint Magic = 0x4C4A4545;    // "EEJL"
    private const uint Version = 1;
    private const int StagesOffset = 3744;
    private const int StageSize = 96;
    private const int StageCount = 2;
    private const int InputOffset = 3936;
    private const int InputSize = 64;

    /// <summary>The input window is written every second: older than this, the equalizer is no longer running.</summary>
    private const long InputFreshTicks = 3 * TimeSpan.TicksPerSecond;

    /// <summary>Only <see cref="Processing"/> counts: the others pass the audio through.</summary>
    public enum StageState : uint
    {
        None = 0,
        Processing = 1,
        NotFloat = 2,
        EngineFailed = 3,
        SafeMode = 4,
    }

    /// <param name="Seq">Write counter: odd while the block is being written.</param>
    public sealed record Stage(uint Seq, StageState State, uint ProcessId, long ProcessStart, int SampleRate, int ActiveInstances, int Filters);

    /// <summary>What reached the equalizer during one window (about a second), before it touched it.</summary>
    public sealed record InputWindow(uint Seq, int SampleRate, long Time, uint ProcessId, int Checked, int NonZero, int On16, int On24, float Peak);

    /// <param name="Input">Null if it is not written (or it is being written).</param>
    public sealed record StateFile(IReadOnlyList<Stage> Stages, InputWindow? Input);

    /// <summary>"{0.0.0.00000000}.{guid}" → "{guid}.bin", or null if the id has no guid at the end.</summary>
    public static string? FileNameFor(string endpointId) => GuidOf(endpointId) is { } guid ? $"{{{guid}}}.bin" : null;

    /// <summary>
    /// Name of the mutex that exists while the equalizer is using the output, or null
    /// if the id has no guid at the end. Only its existence counts. Meanwhile the DAC's
    /// format must not change.
    /// </summary>
    public static string? DacInUseMutexName(string endpointId) =>
        GuidOf(endpointId) is { } guid ? $@"Local\EasyEqualizerjk.DacEnUso.{{{guid}}}" : null;

    private static Guid? GuidOf(string endpointId)
    {
        int dot = endpointId.LastIndexOf('.');
        string last = dot >= 0 ? endpointId[(dot + 1)..] : endpointId;
        return Guid.TryParseExact(last, "B", out var guid) ? guid : null;
    }

    /// <summary>The stages and the input window, or null if the bytes are not a state file this app understands.</summary>
    public static StateFile? Parse(ReadOnlySpan<byte> file)
    {
        if (file.Length < InputOffset + InputSize) return null;
        if (U32(file, 0) != Magic || U32(file, 4) != Version || U32(file, 8) < InputOffset + InputSize) return null;
        var stages = new Stage[StageCount];
        for (int i = 0; i < StageCount; i++)
        {
            var s = file.Slice(StagesOffset + i * StageSize, StageSize);
            stages[i] = new(U32(s, 0), (StageState)U32(s, 4), U32(s, 8), I64(s, 16), ToInt(U32(s, 40)), ToInt(U32(s, 48)), ToInt(U32(s, 64)));
        }
        var b = file.Slice(InputOffset, InputSize);
        var input = new InputWindow(U32(b, 0), ToInt(U32(b, 4)), I64(b, 8), U32(b, 16),
            ToInt(U32(b, 24)), ToInt(U32(b, 28)), ToInt(U32(b, 32)), ToInt(U32(b, 36)), BinaryPrimitives.ReadSingleLittleEndian(b[40..]));
        bool valid = input.Time != 0 && input.NonZero <= input.Checked && input.On16 <= input.NonZero && input.On24 <= input.NonZero
                     && float.IsFinite(input.Peak);
        return new(stages, valid ? input : null);
    }

    /// <summary>
    /// Two reads of the file taken one after the other: a block counts only if
    /// it was not being written during either (same even seq), so it is
    /// never half old, half new. Returns the second read's blocks, or null.
    /// </summary>
    public static StateFile? Consistent(StateFile? first, StateFile? second)
    {
        if (first is null || second is null || first.Stages.Count != second.Stages.Count) return null;
        var stages = new List<Stage>();
        for (int i = 0; i < second.Stages.Count; i++)
            if (first.Stages[i].Seq == second.Stages[i].Seq && (second.Stages[i].Seq & 1) == 0)
                stages.Add(second.Stages[i]);
        var input = first.Input is { } a && second.Input is { } b && a.Seq == b.Seq && (b.Seq & 1) == 0 ? b : null;
        return new(stages, input);
    }

    /// <summary>
    /// The equalizer processing the DAC now, or null: a block counts only if it comes
    /// from the audio engine running now, works at the DAC's rate and applies filters.
    /// The input window comes along if it is recent, from the same engine and rate.
    /// </summary>
    /// <param name="dacRate">The DAC's mix rate, or 0 if unknown.</param>
    /// <param name="isRunning">Whether a process with that id and start time (FILETIME UTC) is running.</param>
    /// <param name="now">Now, as FILETIME UTC.</param>
    public static ExternalEqualizer? Applying(StateFile? state, int dacRate, Func<uint, long, bool> isRunning, long now)
    {
        if (state is null) return null;
        var applying = state.Stages
            .Where(s => s.State == StageState.Processing && s.ActiveInstances > 0 && s.Filters > 0 && s.ProcessId != 0
                        && (dacRate <= 0 || s.SampleRate == dacRate))
            .Where(s => isRunning(s.ProcessId, s.ProcessStart))
            .MaxBy(s => s.Filters);
        if (applying is null) return null;
        IntegrityStats? input = null;
        if (state.Input is { } w && w.ProcessId == applying.ProcessId && w.SampleRate == applying.SampleRate
            && now - w.Time < InputFreshTicks && w.Time - now < InputFreshTicks)
            input = new(w.Checked, w.NonZero, w.On16, w.On24, w.Peak, w.SampleRate, CaptureAvailable: true);
        return new(Name, applying.Filters, applying.SampleRate, input);
    }

    private static uint U32(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes[offset..]);

    private static long I64(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadInt64LittleEndian(bytes[offset..]);

    private static int ToInt(uint value) => value > int.MaxValue ? int.MaxValue : (int)value;
}
