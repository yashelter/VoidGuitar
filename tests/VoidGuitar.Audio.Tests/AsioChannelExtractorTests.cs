using System.Buffers.Binary;
using VoidGuitar.Audio.Abstractions;

namespace VoidGuitar.Audio.Tests;

public class AsioChannelExtractorTests
{
    private const int SampleRate = 48000;

    [Theory]
    [InlineData(AsioSampleFormat.Float32LSB, 1e-6f)]
    [InlineData(AsioSampleFormat.Int32LSB, 1e-6f)]
    [InlineData(AsioSampleFormat.Int24LSB, 1e-5f)]
    [InlineData(AsioSampleFormat.Int16LSB, 1e-4f)]
    public void ExtractPlanarChannel_ShouldConvertAllSupportedFormatsAccurately(
        AsioSampleFormat format,
        float tolerance)
    {
        float[] source = [0f, 0.5f, -0.5f, 0.25f, -0.75f, 0.9f, -0.9f];
        byte[] raw = EncodePlanar(source, format);
        float[] dest = new float[source.Length];

        AsioChannelExtractor.ExtractPlanarChannel(raw, source.Length, format, dest);

        for (int i = 0; i < source.Length; i++)
        {
            Assert.InRange(dest[i], source[i] - tolerance, source[i] + tolerance);
        }
    }

    [Theory]
    [InlineData(AsioSampleFormat.Int32LSB)]
    [InlineData(AsioSampleFormat.Float32LSB)]
    [InlineData(AsioSampleFormat.Int24LSB)]
    [InlineData(AsioSampleFormat.Int16LSB)]
    public void ExtractInterleaved_ShouldIsolateSingleChannelOrComputeMonoMix(AsioSampleFormat format)
    {
        const int frames = 64;
        float[] ch0 = new float[frames];
        float[] ch1 = new float[frames];
        for (int i = 0; i < frames; i++)
        {
            ch0[i] = 0.6f * MathF.Sin(2f * MathF.PI * 440f * i / SampleRate);
            ch1[i] = 0f;
        }

        byte[] interleaved = EncodeInterleaved([ch0, ch1], format);
        float[] dest = new float[frames];

        // Channel 0 isolated -> full signal
        AsioChannelExtractor.ExtractInterleaved(interleaved, 2, frames, format, channelIndex: 0, dest);
        for (int i = 0; i < frames; i++)
        {
            Assert.InRange(dest[i], ch0[i] - 1e-3f, ch0[i] + 1e-3f);
        }

        // Channel 1 isolated -> silence
        AsioChannelExtractor.ExtractInterleaved(interleaved, 2, frames, format, channelIndex: 1, dest);
        Assert.All(dest, s => Assert.InRange(s, -1e-4f, 1e-4f));

        // Mono mix -> 0.5 * ch0
        AsioChannelExtractor.ExtractInterleaved(interleaved, 2, frames, format, channelIndex: null, dest);
        for (int i = 0; i < frames; i++)
        {
            float expected = ch0[i] * 0.5f;
            Assert.InRange(dest[i], expected - 1e-3f, expected + 1e-3f);
        }
    }

    [Theory]
    [InlineData(AsioSampleFormat.Int32LSB)]
    [InlineData(AsioSampleFormat.Float32LSB)]
    [InlineData(AsioSampleFormat.Int24LSB)]
    [InlineData(AsioSampleFormat.Int16LSB)]
    public void AccumulatePlanarChannel_AndScaleInPlace_ShouldComputeMonoMix(AsioSampleFormat format)
    {
        float[] ch0 = [0.4f, -0.2f, 0.8f, -0.6f];
        float[] ch1 = [0.2f, 0.6f, -0.4f, 0.2f];
        byte[] raw0 = EncodePlanar(ch0, format);
        byte[] raw1 = EncodePlanar(ch1, format);

        float[] dest = new float[ch0.Length];
        AsioChannelExtractor.AccumulatePlanarChannel(raw0, ch0.Length, format, dest);
        AsioChannelExtractor.AccumulatePlanarChannel(raw1, ch1.Length, format, dest);
        AsioChannelExtractor.ScaleInPlace(dest, 0.5f);

        for (int i = 0; i < ch0.Length; i++)
        {
            float expected = (ch0[i] + ch1[i]) * 0.5f;
            Assert.InRange(dest[i], expected - 1e-3f, expected + 1e-3f);
        }
    }

    [Fact]
    public void HotLoop_PlanarAndInterleaved_ShouldAllocateZeroBytesAfterWarmup()
    {
        const int frames = 256;
        float[] ch0 = new float[frames];
        float[] ch1 = new float[frames];
        for (int i = 0; i < frames; i++)
        {
            ch0[i] = 0.5f * MathF.Sin(i * 0.1f);
            ch1[i] = 0.25f * MathF.Cos(i * 0.1f);
        }

        float[] dest = new float[frames];

        foreach (AsioSampleFormat format in Enum.GetValues<AsioSampleFormat>())
        {
            byte[] planar = EncodePlanar(ch0, format);
            byte[] interleaved = EncodeInterleaved([ch0, ch1], format);

            // Warmup JIT
            AsioChannelExtractor.ExtractPlanarChannel(planar, frames, format, dest);
            AsioChannelExtractor.AccumulatePlanarChannel(planar, frames, format, dest);
            AsioChannelExtractor.ScaleInPlace(dest, 0.5f);
            AsioChannelExtractor.ExtractInterleaved(interleaved, 2, frames, format, channelIndex: 0, dest);
            AsioChannelExtractor.ExtractInterleaved(interleaved, 2, frames, format, channelIndex: null, dest);

            long b0 = GC.GetAllocatedBytesForCurrentThread();
            AsioChannelExtractor.ExtractPlanarChannel(planar, frames, format, dest);
            long allocPlanar = GC.GetAllocatedBytesForCurrentThread() - b0;

            long b1 = GC.GetAllocatedBytesForCurrentThread();
            AsioChannelExtractor.AccumulatePlanarChannel(planar, frames, format, dest);
            AsioChannelExtractor.ScaleInPlace(dest, 0.5f);
            long allocMix = GC.GetAllocatedBytesForCurrentThread() - b1;

            long b2 = GC.GetAllocatedBytesForCurrentThread();
            AsioChannelExtractor.ExtractInterleaved(interleaved, 2, frames, format, channelIndex: 1, dest);
            long allocInterleavedSingle = GC.GetAllocatedBytesForCurrentThread() - b2;

            long b3 = GC.GetAllocatedBytesForCurrentThread();
            AsioChannelExtractor.ExtractInterleaved(interleaved, 2, frames, format, channelIndex: null, dest);
            long allocInterleavedMix = GC.GetAllocatedBytesForCurrentThread() - b3;

            Assert.True(allocPlanar == 0, $"{format} ExtractPlanarChannel allocated {allocPlanar} bytes.");
            Assert.True(allocMix == 0, $"{format} Accumulate+Scale allocated {allocMix} bytes.");
            Assert.True(allocInterleavedSingle == 0, $"{format} ExtractInterleaved(ch) allocated {allocInterleavedSingle} bytes.");
            Assert.True(allocInterleavedMix == 0, $"{format} ExtractInterleaved(mix) allocated {allocInterleavedMix} bytes.");
        }
    }

    [Fact]
    public void GuitarE2_RoutedThroughAsioChannel1_ShouldBeRecognizedByYinPitchDetector()
    {
        var synth = new GuitarSignalSynthesizer();
        var yin = new YinPitchDetector();
        double e2Hz = GuitarNoteFrequencies.FretToFrequency(0, 0); // 82.407 Hz, MIDI 40

        float[] e2Signal = synth.SynthesizeNote(e2Hz, durationSeconds: 0.25, amplitude: 0.85, new GuitarSynthOptions
        {
            SampleRate = SampleRate,
            NoiseLevel = 0.001f,
            Seed = 42
        });

        float[] silence = new float[e2Signal.Length];
        byte[] interleaved = EncodeInterleaved([e2Signal, silence], AsioSampleFormat.Int32LSB);
        float[] extracted = new float[e2Signal.Length];

        AsioChannelExtractor.ExtractInterleaved(
            interleaved,
            channelCount: 2,
            frameCount: e2Signal.Length,
            AsioSampleFormat.Int32LSB,
            channelIndex: 0,
            extracted);

        PitchDetectionResult pitch = yin.Detect(extracted.AsSpan(1200, 4096), SampleRate);
        Assert.True(pitch.HasPitch);
        Assert.Equal(40, pitch.MidiNote);
        double errorCents = 1200.0 * Math.Log2(pitch.FrequencyHz / e2Hz);
        Assert.True(Math.Abs(errorCents) < 1.5, $"E2 pitch error {errorCents:F3} cents >= 1.5.");
    }

    [Fact]
    public void GuitarAmChord_RoutedThroughAsioChannel2_ShouldBeRecognizedByChordRecognitionEngine()
    {
        var synth = new GuitarSignalSynthesizer();
        var engine = new ChordRecognitionEngine(fftSize: 8192);

        float[] amSignal = synth.SynthesizeChord("Am", durationSeconds: 0.7, amplitude: 0.85, new GuitarSynthOptions
        {
            SampleRate = SampleRate,
            StrumStaggerMs = 18.0,
            NoiseLevel = 0.008f,
            UseGaussianNoise = true,
            Seed = 77
        });

        // Put Am on ASIO Input 2 (channel index 1) and silence on Input 1 (channel index 0)
        byte[] planarCh2 = EncodePlanar(amSignal, AsioSampleFormat.Int32LSB);
        float[] extracted = new float[amSignal.Length];

        AsioChannelExtractor.ExtractPlanarChannel(planarCh2, amSignal.Length, AsioSampleFormat.Int32LSB, extracted);

        ChordRecognitionTarget target = ChordRecognitionCatalog.Get("Am");
        ReadOnlySpan<float> window = extracted.AsSpan((int)(0.14 * SampleRate), 8192);
        ChordRecognitionResult result = engine.EvaluateWindow(window, SampleRate, target, ChordVerificationMode.Strict);

        Assert.Equal(ChordRecognitionStatus.Confirmed, result.Status);
        Assert.Equal("Am", result.RecognizedChordName);
        Assert.True(result.Confidence >= 0.65f, $"Am confidence too low: {result.Confidence:F3}");
    }

    private static byte[] EncodePlanar(ReadOnlySpan<float> samples, AsioSampleFormat format)
    {
        int bps = AsioChannelExtractor.GetBytesPerSample(format);
        byte[] bytes = new byte[samples.Length * bps];
        for (int i = 0; i < samples.Length; i++)
        {
            WriteSample(bytes.AsSpan(i * bps, bps), samples[i], format);
        }
        return bytes;
    }

    private static byte[] EncodeInterleaved(float[][] channels, AsioSampleFormat format)
    {
        int chCount = channels.Length;
        int frames = channels[0].Length;
        int bps = AsioChannelExtractor.GetBytesPerSample(format);
        byte[] bytes = new byte[frames * chCount * bps];

        for (int f = 0; f < frames; f++)
        {
            for (int c = 0; c < chCount; c++)
            {
                int offset = (f * chCount + c) * bps;
                WriteSample(bytes.AsSpan(offset, bps), channels[c][f], format);
            }
        }
        return bytes;
    }

    private static void WriteSample(Span<byte> dest, float sample, AsioSampleFormat format)
    {
        float clamped = Math.Clamp(sample, -1f, 0.999999f);
        switch (format)
        {
            case AsioSampleFormat.Float32LSB:
                BinaryPrimitives.WriteSingleLittleEndian(dest, sample);
                break;

            case AsioSampleFormat.Int32LSB:
                BinaryPrimitives.WriteInt32LittleEndian(dest, (int)(clamped * 2147483647f));
                break;

            case AsioSampleFormat.Int24LSB:
                int v24 = (int)(clamped * 8388607f);
                dest[0] = (byte)(v24 & 0xFF);
                dest[1] = (byte)((v24 >> 8) & 0xFF);
                dest[2] = (byte)((v24 >> 16) & 0xFF);
                break;

            case AsioSampleFormat.Int16LSB:
                BinaryPrimitives.WriteInt16LittleEndian(dest, (short)(clamped * 32767f));
                break;
        }
    }
}
