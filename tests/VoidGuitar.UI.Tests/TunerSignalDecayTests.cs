using Microsoft.Extensions.DependencyInjection;
using VoidGuitar.Audio;
using VoidGuitar.Audio.Abstractions;
using VoidGuitar.UI.Audio;

namespace VoidGuitar.UI.Tests;

public sealed class TunerSignalDecayTests
{
    private const int SAMPLE_RATE = 48000;
    private const int FRAME_SIZE = 1024;

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Tuner_HoldsThenFadesAfterPitchLossAndRecoversAsync(bool chromatic, bool manual)
    {
        SimulatedAudioInputService input = CreateInput();
        ManualTimeProvider clock = new();
        await using ServiceProvider services = new ServiceCollection()
            .AddSingleton<IAudioInputService>(input)
            .BuildServiceProvider();
        await using TunerUiController controller = new(services, timeProvider: clock);
        controller.SetChromaticMode(chromatic);
        if (manual)
        {
            controller.SelectStringLock(6);
        }

        await controller.StartListeningAsync();
        Feed(input, clock, CreateNote(82.4069));
        TunerDisplaySnapshot beforeSilence = controller.CurrentSnapshot;
        Assert.True(beforeSilence.HasSignal);

        Feed(input, clock, new float[SAMPLE_RATE / 4]);
        Assert.True(controller.CurrentSnapshot.HasSignal);
        Assert.Equal(beforeSilence.DisplayNoteName, controller.CurrentSnapshot.DisplayNoteName);
        Assert.Equal(1f, controller.CurrentSnapshot.SignalOpacity);

        float heldFrequencyHz = controller.CurrentSnapshot.DetectedFrequencyHz;
        Feed(input, clock, new float[SAMPLE_RATE / 5]);
        Assert.Equal(heldFrequencyHz, controller.CurrentSnapshot.DetectedFrequencyHz);

        Feed(input, clock, new float[SAMPLE_RATE * 2 / 3]);
        Assert.True(controller.CurrentSnapshot.HasSignal);
        Assert.InRange(controller.CurrentSnapshot.SignalOpacity, 0.1f, 0.9f);

        Feed(input, clock, CreateNote(110.0));
        Assert.True(controller.CurrentSnapshot.HasSignal);
        Assert.Equal(1f, controller.CurrentSnapshot.SignalOpacity);
        Assert.InRange(controller.CurrentSnapshot.DetectedFrequencyHz, 109.5f, 110.5f);

        Feed(input, clock, new float[SAMPLE_RATE * 2]);
        Assert.False(controller.CurrentSnapshot.HasSignal);
        controller.SetTuningPreset("drop-d");
        Assert.False(controller.CurrentSnapshot.HasSignal);
    }

    [Fact]
    public async Task StopListening_ClearsHeldPitchImmediatelyAsync()
    {
        SimulatedAudioInputService input = CreateInput();
        ManualTimeProvider clock = new();
        await using ServiceProvider services = new ServiceCollection()
            .AddSingleton<IAudioInputService>(input)
            .BuildServiceProvider();
        await using TunerUiController controller = new(services, timeProvider: clock);
        await controller.StartListeningAsync();
        Feed(input, clock, CreateNote(110.0));
        Feed(input, clock, new float[SAMPLE_RATE / 4]);
        Assert.True(controller.CurrentSnapshot.HasSignal);

        await controller.StopListeningAsync();
        Assert.False(controller.CurrentSnapshot.HasSignal);
        controller.SetChromaticMode(true);
        Assert.False(controller.CurrentSnapshot.HasSignal);
        await controller.StartListeningAsync();
        Feed(input, clock, new float[SAMPLE_RATE / 4]);
        Assert.False(controller.CurrentSnapshot.HasSignal);
    }

    private static float[] CreateNote(double frequencyHz)
    {
        GuitarSignalSynthesizer synthesizer = new();
        return synthesizer.SynthesizeNote(frequencyHz, 0.3, 0.8, new GuitarSynthOptions { SampleRate = SAMPLE_RATE });
    }

    private static SimulatedAudioInputService CreateInput() => new(new SimulatedAudioInputOptions
    {
        DefaultSampleRate = SAMPLE_RATE,
        FrameSize = FRAME_SIZE,
        RealTimePacing = false,
        IdleNoiseAmplitude = 0f
    });

    private static void Feed(SimulatedAudioInputService input, ManualTimeProvider clock, ReadOnlyMemory<float> samples)
    {
        input.EnqueueSamples(samples.Span);
        for (int offset = 0; offset < samples.Length; offset += FRAME_SIZE)
        {
            int length = Math.Min(FRAME_SIZE, samples.Length - offset);
            clock.Advance(TimeSpan.FromSeconds((double)length / SAMPLE_RATE));
            Assert.True(input.PumpNextFrame(length));
        }
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private long _timestamp;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _timestamp;

        public void Advance(TimeSpan duration) => _timestamp += duration.Ticks;
    }
}
