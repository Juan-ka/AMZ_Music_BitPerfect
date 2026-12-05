using System.Buffers.Binary;
using AMZ_Music_BitPerfect.Core;

namespace AMZ_Music_BitPerfect.Tests;

public class ExternalEqualizerTests
{
    private const uint AudioEngine = 4100;
    private const long Started = 134_000_000_000_000_000;
    private const long Now = 134_100_000_000_000_000;

    private sealed record StageBytes(uint State, uint Filters, uint Instances = 1, uint Rate = 96000, uint Seq = 2,
        uint ProcessId = AudioEngine, long ProcessStart = Started);

    private sealed record InputBytes(uint NonZero, uint On16, uint On24, uint Checked = 12800, uint Rate = 96000,
        long Time = Now - TimeSpan.TicksPerSecond / 2, uint ProcessId = AudioEngine, uint Seq = 4, float Peak = 0.5f);

    /// <summary>A state file (layout version 1).</summary>
    private static byte[] StateFile(StageBytes? preMix, StageBytes? postMix, uint magic = 0x4C4A4545, uint version = 1, InputBytes? input = null)
    {
        var file = new byte[4096];
        BinaryPrimitives.WriteUInt32LittleEndian(file, magic);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), version);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(8), 4096);
        StageBytes?[] stages = [preMix, postMix];
        for (int i = 0; i < 2; i++)
        {
            if (stages[i] is not { } s) continue;
            var block = file.AsSpan(3744 + i * 96, 96);
            BinaryPrimitives.WriteUInt32LittleEndian(block, s.Seq);
            BinaryPrimitives.WriteUInt32LittleEndian(block[4..], s.State);
            BinaryPrimitives.WriteUInt32LittleEndian(block[8..], s.ProcessId);
            BinaryPrimitives.WriteInt64LittleEndian(block[16..], s.ProcessStart);
            BinaryPrimitives.WriteUInt32LittleEndian(block[40..], s.Rate);
            BinaryPrimitives.WriteUInt32LittleEndian(block[48..], s.Instances);
            BinaryPrimitives.WriteUInt32LittleEndian(block[64..], s.Filters);
        }
        if (input is not null)
        {
            var block = file.AsSpan(3936, 64);
            BinaryPrimitives.WriteUInt32LittleEndian(block, input.Seq);
            BinaryPrimitives.WriteUInt32LittleEndian(block[4..], input.Rate);
            BinaryPrimitives.WriteInt64LittleEndian(block[8..], input.Time);
            BinaryPrimitives.WriteUInt32LittleEndian(block[16..], input.ProcessId);
            BinaryPrimitives.WriteUInt32LittleEndian(block[24..], input.Checked);
            BinaryPrimitives.WriteUInt32LittleEndian(block[28..], input.NonZero);
            BinaryPrimitives.WriteUInt32LittleEndian(block[32..], input.On16);
            BinaryPrimitives.WriteUInt32LittleEndian(block[36..], input.On24);
            BinaryPrimitives.WriteSingleLittleEndian(block[40..], input.Peak);
        }
        return file;
    }

    private static bool Running(uint processId, long start) => processId == AudioEngine && start == Started;

    private static ExternalEqualizer? Applying(byte[] file, int dacRate = 96000) =>
        EasyEqualizerjkState.Applying(EasyEqualizerjkState.Parse(file), dacRate, Running, Now);

    private static readonly StageBytes Equalizing = new(1, 18);

    [Fact]
    public void TheFileIsNamedAfterTheGuidOfTheEndpoint()
    {
        Assert.Equal("{1f2e3d4c-5b6a-4978-8a9b-0c1d2e3f4a5b}.bin",
            EasyEqualizerjkState.FileNameFor("{0.0.0.00000000}.{1F2E3D4C-5B6A-4978-8A9B-0C1D2E3F4A5B}"));
        Assert.Null(EasyEqualizerjkState.FileNameFor("no es un dispositivo"));
    }

    [Fact]
    public void TheDacInUseNoticeIsNamedAfterTheGuidOfTheEndpoint()
    {
        // The expected name
        Assert.Equal(@"Local\EasyEqualizerjk.DacEnUso.{1f2e3d4c-5b6a-4978-8a9b-0c1d2e3f4a5b}",
            EasyEqualizerjkState.DacInUseMutexName("{0.0.0.00000000}.{1F2E3D4C-5B6A-4978-8A9B-0C1D2E3F4A5B}"));
        Assert.Null(EasyEqualizerjkState.DacInUseMutexName("no es un dispositivo"));
        Assert.Null(EasyEqualizerjkState.DacInUseMutexName(""));
    }

    [Fact]
    public void FilesThisAppDoesNotKnowAreIgnored()
    {
        var stage = new StageBytes(1, 18);
        Assert.Null(EasyEqualizerjkState.Parse(StateFile(null, stage, magic: 0x12345678)));
        Assert.Null(EasyEqualizerjkState.Parse(StateFile(null, stage, version: 2)));
        Assert.Null(EasyEqualizerjkState.Parse(new byte[100]));
        Assert.Null(EasyEqualizerjkState.Parse([]));
    }

    [Fact]
    public void AnOlderEasyEqualizerjkWithoutStagesMeansNoEqualizer() =>
        Assert.Null(Applying(StateFile(null, null)));

    [Fact]
    public void ThePostMixStageWithTheFiltersIsTheEqualizer()
    {
        // The first block runs but leaves the work to the second one.
        var equalizer = Applying(StateFile(new StageBytes(1, 0), new StageBytes(1, 18)));
        Assert.NotNull(equalizer);
        Assert.Equal("EasyEqualizerjk", equalizer.Name);
        Assert.Equal(18, equalizer.Filters);
        Assert.Equal(96000, equalizer.SampleRate);
    }

    [Fact]
    public void AfterTheWindowsAudioRestartsTheOldStateNoLongerCounts()
    {
        Assert.Null(Applying(StateFile(null, new StageBytes(1, 18, ProcessId: 4242))));
        Assert.Null(Applying(StateFile(null, new StageBytes(1, 18, ProcessStart: Started + 1))));
    }

    [Theory]
    [InlineData(0u)]   // no data
    [InlineData(2u)]   // the audio is not 32-bit float: passes through
    [InlineData(3u)]   // its engine did not start: passes through
    [InlineData(4u)]   // passes through
    public void AStageThatLetsTheAudioThroughIsNotAnEqualizer(uint state) =>
        Assert.Null(Applying(StateFile(null, new StageBytes(state, 18))));

    [Fact]
    public void WithoutFiltersOrWithoutAudioThereIsNoEqualizer()
    {
        Assert.Null(Applying(StateFile(new StageBytes(1, 0), new StageBytes(1, 0))));
        Assert.Null(Applying(StateFile(null, new StageBytes(1, 18, Instances: 0))));   // Windows stopped it: nothing plays
    }

    [Fact]
    public void AStageAtAnotherRateIsNotTheAudioPlayingNow()
    {
        Assert.Null(Applying(StateFile(null, new StageBytes(1, 18, Rate: 44100)), dacRate: 96000));
        Assert.NotNull(Applying(StateFile(null, new StageBytes(1, 18, Rate: 44100)), dacRate: 0));   // rate unknown
    }

    [Fact]
    public void AStageBeingWrittenIsNotRead()
    {
        var stable = EasyEqualizerjkState.Parse(StateFile(null, new StageBytes(1, 18, Seq: 6)));
        var writing = EasyEqualizerjkState.Parse(StateFile(null, new StageBytes(1, 18, Seq: 7)));
        var rewritten = EasyEqualizerjkState.Parse(StateFile(null, new StageBytes(1, 18, Seq: 8)));
        Assert.NotNull(EasyEqualizerjkState.Applying(EasyEqualizerjkState.Consistent(stable, stable), 96000, Running, Now));
        Assert.Null(EasyEqualizerjkState.Applying(EasyEqualizerjkState.Consistent(writing, writing), 96000, Running, Now));
        Assert.Null(EasyEqualizerjkState.Applying(EasyEqualizerjkState.Consistent(stable, rewritten), 96000, Running, Now));
        Assert.Null(EasyEqualizerjkState.Consistent(stable, null));
    }

    [Fact]
    public void WhatReachesTheEqualizerComesAlong()
    {
        var equalizer = Applying(StateFile(new StageBytes(1, 0), Equalizing, input: new InputBytes(NonZero: 12000, On16: 40, On24: 12000)));
        Assert.NotNull(equalizer?.Input);
        Assert.Equal(12000, equalizer.Input.NonZero);
        Assert.Equal(12000, equalizer.Input.On24Grid);
        Assert.Equal(40, equalizer.Input.On16Grid);
        Assert.Equal(96000, equalizer.Input.MixRate);
    }

    [Fact]
    public void WhatReachesTheEqualizerCountsOnlyIfItIsRecentAndFromTheSameAudio()
    {
        InputBytes fine = new(12000, 12000, 12000);
        Assert.Null(Applying(StateFile(null, Equalizing))!.Input);   // a version that does not write it
        Assert.Null(Applying(StateFile(null, Equalizing, input: fine with { Time = Now - 10 * TimeSpan.TicksPerSecond }))!.Input);
        Assert.Null(Applying(StateFile(null, Equalizing, input: fine with { ProcessId = 4242 }))!.Input);
        Assert.Null(Applying(StateFile(null, Equalizing, input: fine with { Rate = 44100 }))!.Input);
        Assert.Null(Applying(StateFile(null, Equalizing, input: fine with { On24 = 12001 }))!.Input);   // does not add up
        Assert.NotNull(Applying(StateFile(null, Equalizing, input: fine))!.Input);
    }

    [Fact]
    public void AnInputWindowBeingWrittenIsNotRead()
    {
        var stable = EasyEqualizerjkState.Parse(StateFile(null, Equalizing, input: new InputBytes(12000, 0, 12000, Seq: 10)));
        var writing = EasyEqualizerjkState.Parse(StateFile(null, Equalizing, input: new InputBytes(12000, 0, 12000, Seq: 11)));
        Assert.NotNull(EasyEqualizerjkState.Consistent(stable, stable)!.Input);
        Assert.Null(EasyEqualizerjkState.Consistent(writing, writing)!.Input);
        Assert.Null(EasyEqualizerjkState.Consistent(stable, writing)!.Input);
    }
}
