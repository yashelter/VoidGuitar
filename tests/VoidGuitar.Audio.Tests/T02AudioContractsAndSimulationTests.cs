using VoidGuitar.Audio.Abstractions;

namespace VoidGuitar.Audio.Tests;

public class T02AudioContractsAndSimulationTests
{
    private const int SampleRate = 48000;

    [Theory]
    [InlineData("E2", 82.406889)]
    [InlineData("A2", 110.0)]
    [InlineData("D3", 146.832384)]
    [InlineData("G3", 195.997718)]
    [InlineData("B3", 246.941651)]
    [InlineData("E4", 329.627557)]
    public async Task SimulatedInput_ShouldDeliverSingleGuitarNoteWithExpectedFundamentalAndHarmonics(
        string _,
        double expectedHz)
    {
        var synth = new GuitarSignalSynthesizer();
        var input = new SimulatedAudioInputService(new SimulatedAudioInputOptions
        {
            DefaultSampleRate = SampleRate,
            FrameSize = 1024
        });

        var options = new GuitarSynthOptions
        {
            SampleRate = SampleRate,
            NoiseLevel = 0f
        };

        float[] noteSamples = synth.SynthesizeNote(expectedHz, durationSeconds: 0.6, amplitude: 0.8, options);

        var receivedSamples = new List<float>(noteSamples.Length);
        var positions = new List<long>();
        float peakRmsDb = float.NegativeInfinity;
        input.AudioFrameReceived += frame =>
        {
            Assert.Equal(SampleRate, frame.SampleRate);
            positions.Add(frame.SamplePosition);
            receivedSamples.AddRange(frame.Samples.ToArray());
            if (input.CurrentLevel.RmsDb > peakRmsDb)
            {
                peakRmsDb = input.CurrentLevel.RmsDb;
            }
        };

        await input.StartAsync(SampleRate);
        Assert.Equal(AudioInputStatus.Running, input.Status);

        input.EnqueueSamples(noteSamples);
        int framesPumped = input.PumpAvailableFrames(frameSize: 1024, flushPartialWithZeroPadding: true);

        Assert.True(framesPumped > 0);
        Assert.True(peakRmsDb > -30f, $"Expected active note RMS > -30 dBFS, got {peakRmsDb:F2} dBFS.");
        Assert.False(input.CurrentLevel.Clipping);
        for (int i = 0; i < positions.Count; i++)
        {
            Assert.Equal(i * 1024L, positions[i]);
        }

        // Measure energy at expected fundamental and 2nd harmonic vs detuned frequency via Goertzel
        ReadOnlySpan<float> window = receivedSamples.ToArray().AsSpan(2048, 8192);
        double fundamentalEnergy = ComputeGoertzelMagnitude(window, SampleRate, expectedHz);
        double secondHarmonicEnergy = ComputeGoertzelMagnitude(window, SampleRate, expectedHz * 2.0);
        double offNoteEnergy = ComputeGoertzelMagnitude(window, SampleRate, expectedHz * 1.15);

        Assert.True(fundamentalEnergy > offNoteEnergy * 10.0,
            $"Expected fundamental {expectedHz:F2} Hz ({fundamentalEnergy:F4}) >> off-note ({offNoteEnergy:F4}).");
        Assert.True(secondHarmonicEnergy > offNoteEnergy * 4.0,
            $"Expected 2nd harmonic ({secondHarmonicEnergy:F4}) >> off-note ({offNoteEnergy:F4}).");

        await input.StopAsync();
        Assert.Equal(AudioInputStatus.Stopped, input.Status);
    }

    [Theory]
    [InlineData("Am", new[] { 110.0, 164.81, 220.0, 261.63, 329.63 }, new[] { 138.59, 185.00 })]
    [InlineData("C", new[] { 130.81, 164.81, 196.00, 261.63, 329.63 }, new[] { 116.54, 233.08 })]
    [InlineData("G", new[] { 98.00, 123.47, 146.83, 196.00, 246.94, 392.00 }, new[] { 138.59, 277.18 })]
    [InlineData("Dm", new[] { 146.83, 220.00, 293.66, 349.23 }, new[] { 185.00, 370.00 })]
    [InlineData("F", new[] { 87.31, 130.81, 174.61, 220.00, 261.63, 349.23 }, new[] { 123.47, 246.94 })]
    public async Task SimulatedInput_ShouldDeliverSynthesizedSixStringChordsWithExpectedChordTones(
        string chordName,
        double[] expectedChordFrequencies,
        double[] absentFrequencies)
    {
        var synth = new GuitarSignalSynthesizer();
        var input = new SimulatedAudioInputService();
        var options = new GuitarSynthOptions
        {
            SampleRate = SampleRate,
            StrumStaggerMs = 18.0,
            NoiseLevel = 0.002f,
            UseGaussianNoise = true,
            Seed = 7
        };

        float[] chordSignal = synth.SynthesizeChord(chordName, durationSeconds: 0.7, amplitude: 0.85, options);

        var captured = new List<float>(chordSignal.Length);
        input.AudioFrameReceived += frame => captured.AddRange(frame.Samples.ToArray());

        await input.StartAsync(SampleRate);
        input.EnqueueSamples(chordSignal);
        input.PumpAvailableFrames(1024, flushPartialWithZeroPadding: true);

        // Verify strum stagger: first 10ms (480 samples) is quieter than full chord ringing at 150ms
        float earlyPeak = captured.Take(480).Max(MathF.Abs);
        float fullChordPeak = captured.Skip((int)(0.12 * SampleRate)).Take(2048).Max(MathF.Abs);
        Assert.True(earlyPeak < fullChordPeak, $"Expected strum stagger: early={earlyPeak:F4} < full={fullChordPeak:F4}");

        // Analyze window after all strings have been strummed (start at 150ms, 8192 samples)
        ReadOnlySpan<float> window = captured.ToArray().AsSpan((int)(0.15 * SampleRate), 8192);
        double chordEnergySum = 0.0;
        foreach (double f in expectedChordFrequencies)
        {
            chordEnergySum += ComputeGoertzelMagnitude(window, SampleRate, f);
        }

        double absentEnergySum = 0.0;
        foreach (double f in absentFrequencies)
        {
            absentEnergySum += ComputeGoertzelMagnitude(window, SampleRate, f);
        }

        Assert.True(chordEnergySum > absentEnergySum * 5.0,
            $"Chord {chordName} expected frequencies energy ({chordEnergySum:F3}) should exceed absent tones ({absentEnergySum:F3}).");
    }

    [Fact]
    public async Task SimulatedAudioInputService_ShouldSupportDeviceSelectionStatusTransitionsAndLevelMetrics()
    {
        var input = new SimulatedAudioInputService();
        var statuses = new List<AudioInputStatus>();
        input.StatusChanged += statuses.Add;

        IReadOnlyList<AudioDeviceInfo> devices = await input.GetInputDevicesAsync();
        Assert.Single(devices);
        Assert.Equal(AudioDeviceKind.Simulated, devices[0].Kind);
        Assert.Equal(devices[0], input.SelectedDevice);

        Assert.True(await input.SelectDeviceAsync("sim-guitar-0"));
        Assert.False(await input.SelectDeviceAsync("non-existent-id"));

        // Verify clipping detection
        await input.StartAsync(48000);
        float[] hotFrame = Enumerable.Repeat(0.995f, 1024).ToArray();
        input.EnqueueSamples(hotFrame);
        Assert.Equal(1, input.PumpAvailableFrames(1024));
        Assert.True(input.CurrentLevel.Clipping);
        Assert.True(input.CurrentLevel.PeakDb > -0.2f);

        // Verify simulated disconnect and permission denied states
        input.SimulateStatus(AudioInputStatus.DeviceDisconnected);
        Assert.Equal(AudioInputStatus.DeviceDisconnected, input.Status);

        input.SimulateStatus(AudioInputStatus.PermissionDenied);
        Assert.Equal(AudioInputStatus.PermissionDenied, input.Status);

        Assert.Contains(AudioInputStatus.Running, statuses);
        Assert.Contains(AudioInputStatus.DeviceDisconnected, statuses);
        Assert.Contains(AudioInputStatus.PermissionDenied, statuses);
    }

    private static double ComputeGoertzelMagnitude(ReadOnlySpan<float> samples, int sampleRate, double targetHz)
    {
        double omega = 2.0 * Math.PI * targetHz / sampleRate;
        double cos = Math.Cos(omega);
        double coeff = 2.0 * cos;
        double q1 = 0.0;
        double q2 = 0.0;

        for (int i = 0; i < samples.Length; i++)
        {
            double window = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / (samples.Length - 1)));
            double q0 = coeff * q1 - q2 + samples[i] * window;
            q2 = q1;
            q1 = q0;
        }

        double power = q1 * q1 + q2 * q2 - q1 * q2 * coeff;
        return Math.Sqrt(Math.Max(0.0, power)) / samples.Length;
    }
}
