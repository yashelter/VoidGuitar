using Bunit;
using Microsoft.Extensions.DependencyInjection;
using VoidGuitar.Audio;
using VoidGuitar.Audio.Abstractions;
using VoidGuitar.UI.Audio;
using VoidGuitar.UI.Pages;

namespace VoidGuitar.UI.Tests;

public sealed class PocketTunerTests
{
    private const int SAMPLE_RATE = 48000;
    private const int FRAME_SIZE = 1024;

    [Fact]
    public async Task ChromaticMode_RespectsCustomReferencePitchA4Async()
    {
        SimulatedAudioInputService input = CreateInput();
        ManualClock clock = new();
        await using ServiceProvider services = new ServiceCollection()
            .AddSingleton<IAudioInputService>(input)
            .BuildServiceProvider();
        await using TunerUiController controller = new(services, timeProvider: clock);

        controller.SetReferencePitch(432.0);
        controller.SetChromaticMode(true);
        await controller.StartListeningAsync();

        // Feed exact 432.0 Hz (A4 in 432 Hz calibration; would be -31.8 cents if measured against 440 Hz!)
        Feed(input, clock, Synthesize(432.0));

        Assert.True(controller.CurrentSnapshot.HasSignal);
        Assert.Equal("A4", controller.CurrentSnapshot.DisplayNoteName);
        Assert.True(controller.CurrentSnapshot.IsInTune,
            $"Expected InTune, got {controller.CurrentSnapshot.DetectedFrequencyHz:F2} Hz ({controller.CurrentSnapshot.CentsOffset:F2} c, conf={controller.CurrentSnapshot.Confidence:F2}).");
        Assert.InRange(controller.CurrentSnapshot.CentsOffset, -1.5f, 1.5f);
    }

    [Fact]
    public async Task SilentPermissionDenied_SetsErrorStateAndRendersInlineMicBannerAsync()
    {
        var deniedInput = new DeniedMicrophoneInputService();
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddVoidGuitarUi();
        ctx.Services.AddSingleton<IAudioInputService>(deniedInput);

        var cut = ctx.Render<PocketTunerPage>();
        cut.WaitForAssertion(() =>
        {
            var banner = cut.Find(".gt-mic-banner");
            Assert.Contains("доступ", banner.TextContent, StringComparison.OrdinalIgnoreCase);
        });

        var controller = ctx.Services.GetRequiredService<TunerUiController>();
        Assert.False(controller.IsListening);
        Assert.True(controller.IsPermissionDeniedOrError);
    }

    [Fact]
    public async Task SpeakerBleedGuard_PreventsReferenceToneFromFalselyMarkingStringTunedAsync()
    {
        SimulatedAudioInputService input = CreateInput();
        FakeOutputService output = new();
        ManualClock clock = new();
        await using ServiceProvider services = new ServiceCollection()
            .AddSingleton<IAudioInputService>(input)
            .AddSingleton<IAudioOutputService>(output)
            .BuildServiceProvider();
        await using TunerUiController controller = new(services, timeProvider: clock);

        await controller.StartListeningAsync();
        controller.SelectStringLock(5); // Lock on A2 (110 Hz)
        await controller.PlayReferenceToneAsync(5); // Triggers 1.8s + 0.2s bleed suppression

        // Simulate phone microphone immediately picking up its own 110 Hz reference speaker output
        Feed(input, clock, Synthesize(110.0));
        Assert.DoesNotContain(5, controller.TunedStrings);

        // Advance past the reference tone bleed window (2.5s), then pluck real guitar string
        clock.Advance(TimeSpan.FromSeconds(2.5));
        Feed(input, clock, Synthesize(110.0));
        Assert.Contains(5, controller.TunedStrings);
    }

    [Fact]
    public async Task PocketTunerPage_SwitchesHeadstockLayoutsAndSelectsDropCTuningAsync()
    {
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddVoidGuitarUi();

        var cut = ctx.Render<PocketTunerPage>();

        // Default is 6-in-line
        Assert.NotEmpty(cut.FindAll(".gt-six-wrap"));
        Assert.Empty(cut.FindAll(".gt-three-wrap"));

        // Toggle to 3+3 headstock
        cut.Find(".gt-headstock-switch").Click();
        Assert.Empty(cut.FindAll(".gt-six-wrap"));
        Assert.NotEmpty(cut.FindAll(".gt-three-wrap"));

        // Open custom opaque dropdown and select Drop C
        cut.Find(".gt-dropdown-trigger").Click();
        var dropCOption = cut.FindAll(".gt-dropdown-option")
            .First(el => string.Equals(el.QuerySelector(".gt-opt-name")?.TextContent.Trim(), "Drop C", StringComparison.Ordinal));
        dropCOption.Click();

        Assert.Contains("Drop C", cut.Find(".gt-dropdown-title").TextContent);
        Assert.Contains("C2", cut.Find(".gt-dropdown-sub").TextContent);

        // Opening settings sheet exposes current version and manual update check button
        cut.Find(".gt-icon-btn").Click();
        var sheet = cut.Find(".gt-settings-sheet");
        Assert.Contains("Текущая версия:", sheet.TextContent);
        Assert.Contains("Проверить обновления", sheet.TextContent);
    }

    [Fact]
    public async Task StringTuned_PlaysPleasantBellChimeAndIgnoresChimeSpeakerBleedAsync()
    {
        SimulatedAudioInputService input = CreateInput();
        FakeOutputService output = new();
        ManualClock clock = new();
        await using ServiceProvider services = new ServiceCollection()
            .AddSingleton<IAudioInputService>(input)
            .AddSingleton<IAudioOutputService>(output)
            .BuildServiceProvider();
        await using TunerUiController controller = new(services, timeProvider: clock);

        await controller.StartListeningAsync();

        // Tune 6th string E2 (82.4069 Hz)
        Feed(input, clock, Synthesize(82.4069));
        Assert.Contains(6, controller.TunedStrings);
        Assert.True(controller.CurrentSnapshot.IsInTune,
            $"Expected InTune, got {controller.CurrentSnapshot.DetectedFrequencyHz:F2} Hz ({controller.CurrentSnapshot.CentsOffset:F2} c, conf={controller.CurrentSnapshot.Confidence:F2}).");
        var activeSynth = Assert.IsType<ChordPreviewSynthesizer>(output.CurrentSource);
        Assert.True(activeSynth.IsActive);

        // Render output stream and verify it plays the warm D5 (~587 Hz) chime rather than an 82 Hz buzz
        float[] chimeOut = new float[4096];
        int written = activeSynth.RenderSamples(chimeOut, 0, SAMPLE_RATE);
        Assert.True(written > 2048);
        var chimePitch = new YinPitchDetector().Detect(chimeOut.AsSpan(256, 2048), SAMPLE_RATE);
        Assert.True(chimePitch.HasPitch);
        Assert.InRange(chimePitch.FrequencyHz, 580f, 595f);

        // Simulate microphone picking up the 587.33 Hz chime from the speaker immediately afterward
        Feed(input, clock, Synthesize(587.33));
        Assert.Equal(6, controller.CurrentSnapshot.TargetStringNumber);
        Assert.True(controller.CurrentSnapshot.IsInTune,
            $"Expected InTune, got {controller.CurrentSnapshot.DetectedFrequencyHz:F2} Hz ({controller.CurrentSnapshot.CentsOffset:F2} c, conf={controller.CurrentSnapshot.Confidence:F2}).");
    }

    [Fact]
    public async Task QuietUnpluggedElectricGuitar_AtMinus62DbWithDcAndLowRumble_DetectsCleanlyAsync()
    {
        SimulatedAudioInputService input = CreateInput();
        ManualClock clock = new();
        await using ServiceProvider services = new ServiceCollection()
            .AddSingleton<IAudioInputService>(input)
            .BuildServiceProvider();
        await using TunerUiController controller = new(services, timeProvider: clock);

        await controller.StartListeningAsync();
        controller.SetMicSensitivity(TunerMicSensitivity.High); // -68 dB gate for quiet unplugged electric guitar

        // Warm up the open microphone with steady DC bias + 18 Hz handling rumble before plucking
        float[] idleRumble = new float[SAMPLE_RATE / 4];
        for (int i = 0; i < idleRumble.Length; i++)
        {
            idleRumble[i] = 0.015f + 0.0005f * MathF.Sin(2f * MathF.PI * 18f * i / SAMPLE_RATE);
        }

        Feed(input, clock, idleRumble);

        // Synthesize very quiet unplugged electric guitar E2 (82.4069 Hz) at ~-62 dBFS + DC bias + 18 Hz rumble
        float[] raw = new GuitarSignalSynthesizer().SynthesizeNote(
            82.4069, 0.35, amplitude: 0.0014, new GuitarSynthOptions { SampleRate = SAMPLE_RATE, NoiseLevel = 0.00003f });
        for (int i = 0; i < raw.Length; i++)
        {
            raw[i] += 0.015f + 0.0005f * MathF.Sin(2f * MathF.PI * 18f * (i + idleRumble.Length) / SAMPLE_RATE);
        }

        Feed(input, clock, raw);

        Assert.True(controller.CurrentSnapshot.HasSignal, "Expected tuner to detect quiet -62 dBFS unplugged electric guitar.");
        Assert.Equal(6, controller.CurrentSnapshot.TargetStringNumber);
        Assert.True(controller.CurrentSnapshot.IsInTune,
            $"Expected InTune, got {controller.CurrentSnapshot.DetectedFrequencyHz:F2} Hz ({controller.CurrentSnapshot.CentsOffset:F2} c, conf={controller.CurrentSnapshot.Confidence:F2}).");
        Assert.InRange(controller.CurrentSnapshot.CentsOffset, -3.0f, 3.0f);
    }

    [Fact]
    public async Task PocketTunerPage_TappingStringLocksWithoutPlayingReferenceToneAsync()
    {
        FakeOutputService output = new();
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddVoidGuitarUi();
        ctx.Services.AddSingleton<IAudioOutputService>(output);

        var cut = ctx.Render<PocketTunerPage>();
        var controller = ctx.Services.GetRequiredService<TunerUiController>();

        cut.FindAll(".gt-string-btn").First().Click();

        Assert.NotNull(controller.LockedStringNumber);
        Assert.False(output.IsRunning);
        Assert.Null(output.CurrentSource);
    }

    [Fact]
    public async Task SingleStringPluckAndPegTurn_StaysLockedWithout50CentSwingsDuringDecayAndSwitchesOnNextPluckAsync()
    {
        SimulatedAudioInputService input = CreateInput();
        ManualClock clock = new();
        await using ServiceProvider services = new ServiceCollection()
            .AddSingleton<IAudioInputService>(input)
            .BuildServiceProvider();
        await using TunerUiController controller = new(services, timeProvider: clock);

        await controller.StartListeningAsync();

        // Build a single 1.1s decaying pluck of 6th string starting flat (-18c -> 0c peg turn)
        // with dominant 2nd/3rd harmonics during decay so older tuners would jump to +50+ or switch strings.
        int totalSamples = (int)(SAMPLE_RATE * 1.1);
        float[] pluck6E = new float[totalSamples];
        double phase = 0.0;
        for (int i = 0; i < totalSamples; i++)
        {
            double progress = (double)i / totalSamples;
            double currentCents = -18.0 * Math.Max(0.0, 1.0 - progress * 1.25); // smooth peg turn to 0c
            double f0 = 82.4069 * Math.Pow(2.0, currentCents / 1200.0);
            phase += 2.0 * Math.PI * f0 / SAMPLE_RATE;

            // Fundamental decays faster than 2nd and 3rd harmonics
            double envFund = 0.38 * Math.Exp(-2.6 * progress);
            double envH2 = 0.44 * Math.Exp(-1.1 * progress);
            double envH3 = 0.28 * Math.Exp(-1.3 * progress);
            pluck6E[i] = (float)(envFund * Math.Sin(phase) + envH2 * Math.Sin(2.0 * phase) + envH3 * Math.Sin(3.0 * phase));
        }

        float maxObservedAbsCents = 0f;
        var observedStrings = new HashSet<int>();
        input.EnqueueSamples(pluck6E);
        for (int offset = 0; offset < pluck6E.Length; offset += FRAME_SIZE)
        {
            int len = Math.Min(FRAME_SIZE, pluck6E.Length - offset);
            clock.Advance(TimeSpan.FromSeconds((double)len / SAMPLE_RATE));
            Assert.True(input.PumpNextFrame(len));
            if (controller.CurrentSnapshot.HasSignal)
            {
                observedStrings.Add(controller.CurrentSnapshot.TargetStringNumber);
                maxObservedAbsCents = Math.Max(maxObservedAbsCents, Math.Abs(controller.CurrentSnapshot.CentsOffset));
            }
        }

        Assert.Single(observedStrings, 6);
        Assert.True(maxObservedAbsCents < 26f, $"Expected smooth peg turn without 50+ swings, max |cents| was {maxObservedAbsCents:F1}.");
        Assert.True(controller.CurrentSnapshot.IsInTune, $"Expected 6E to finish in tune, got {controller.CurrentSnapshot.CentsOffset:F2}c.");

        // Now pluck 5th string A2 (110 Hz) loudly (distinct RMS rise) — auto-detection must immediately unlock and switch to string 5
        Feed(input, clock, Synthesize(110.0));
        Assert.Equal(5, controller.CurrentSnapshot.TargetStringNumber);
        Assert.True(controller.CurrentSnapshot.IsInTune);
    }

    private static float[] Synthesize(double frequencyHz) =>
        new GuitarSignalSynthesizer().SynthesizeNote(frequencyHz, 0.35, 0.8, new GuitarSynthOptions { SampleRate = SAMPLE_RATE });

    private static SimulatedAudioInputService CreateInput() => new(new SimulatedAudioInputOptions
    {
        DefaultSampleRate = SAMPLE_RATE,
        FrameSize = FRAME_SIZE,
        RealTimePacing = false,
        IdleNoiseAmplitude = 0f
    });

    private static void Feed(SimulatedAudioInputService input, ManualClock clock, ReadOnlyMemory<float> samples)
    {
        input.EnqueueSamples(samples.Span);
        for (int offset = 0; offset < samples.Length; offset += FRAME_SIZE)
        {
            int length = Math.Min(FRAME_SIZE, samples.Length - offset);
            clock.Advance(TimeSpan.FromSeconds((double)length / SAMPLE_RATE));
            Assert.True(input.PumpNextFrame(length));
        }
    }

    private sealed class ManualClock : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        public void Advance(TimeSpan delta) => _ticks += delta.Ticks;
    }

    private sealed class DeniedMicrophoneInputService : IAudioInputService
    {
        public AudioDeviceInfo? SelectedDevice => null;
        public AudioInputStatus Status { get; private set; } = AudioInputStatus.Stopped;
        public SignalLevelMetrics CurrentLevel => SignalLevelMetrics.Silence;
        public int SampleRate => SAMPLE_RATE;
        public event Action<AudioFrame>? AudioFrameReceived { add { } remove { } }
        public event Action<AudioInputStatus>? StatusChanged;

        public Task<IReadOnlyList<AudioDeviceInfo>> GetInputDevicesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AudioDeviceInfo>>([]);

        public Task<bool> SelectDeviceAsync(string deviceId, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task StartAsync(int preferredSampleRate = SAMPLE_RATE, CancellationToken cancellationToken = default)
        {
            // Mirrors AndroidAudioInputService behavior when runtime permission is denied (sets status without throwing)
            Status = AudioInputStatus.PermissionDenied;
            StatusChanged?.Invoke(Status);
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken = default)
        {
            Status = AudioInputStatus.Stopped;
            StatusChanged?.Invoke(Status);
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeOutputService : IAudioOutputService
    {
        public bool IsRunning { get; private set; }
        public int SampleRate => SAMPLE_RATE;
        public long SamplePosition => 0;
        public IAudioOutputSource? CurrentSource { get; private set; }
        public void SetOutputSource(IAudioOutputSource? source) => CurrentSource = source;
        public Task StartAsync(int preferredSampleRate = SAMPLE_RATE, CancellationToken cancellationToken = default)
        {
            IsRunning = true;
            return Task.CompletedTask;
        }
        public Task StopAsync(CancellationToken cancellationToken = default)
        {
            IsRunning = false;
            return Task.CompletedTask;
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
