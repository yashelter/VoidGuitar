using VoidGuitar.Audio;
using VoidGuitar.Audio.Abstractions;
using VoidGuitar.UI.Audio;

namespace VoidGuitar.UI.Tests;

public sealed class ConcertRecorderTests
{
    [Fact]
    public async Task DeniedMicrophoneDoesNotCreateRecordingAsync()
    {
        await using SimulatedAudioInputService input = new();
        input.SimulateStatus(AudioInputStatus.PermissionDenied);
        await using ConcertRecorder recorder = new(input);
        string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Assert.False(await recorder.StartAsync(path, CancellationToken.None));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task FinishingWritesPlayableMonoWaveAndReleasesInputAsync()
    {
        await using SimulatedAudioInputService input = new();
        await using ConcertRecorder recorder = new(input);
        string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            Assert.True(await recorder.StartAsync(path, CancellationToken.None));
            input.EnqueueSamples([0, 0.5f, -0.5f, 1]);
            Assert.True(input.PumpNextFrame(4));
            Assert.True(await recorder.StopAsync(CancellationToken.None));
            Assert.Equal(AudioInputStatus.Stopped, input.Status);
            byte[] wave = await File.ReadAllBytesAsync(path);
            Assert.True(wave.AsSpan().StartsWith("RIFF"u8));
            Assert.True(wave.AsSpan(8).StartsWith("WAVE"u8));
            Assert.Equal(48000, BitConverter.ToInt32(wave, 24));
            Assert.Equal(8, BitConverter.ToInt32(wave, 40));
            Assert.Equal(52, wave.Length);
            Assert.Equal(short.MaxValue, BitConverter.ToInt16(wave, 50));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
