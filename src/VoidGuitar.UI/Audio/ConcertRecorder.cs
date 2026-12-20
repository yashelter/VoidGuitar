using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using VoidGuitar.Audio.Abstractions;

namespace VoidGuitar.UI.Audio;

public sealed class ConcertRecorder(IAudioInputService? input) : IAsyncDisposable
{
    private const int HEADER = 44;
    private const int BITS = 16;
    private const int BUFFER = 65536;
    private readonly object _gate = new();
    private FileStream? _file;
    private int _rate;
    private bool _failed;
    private bool _started;

    public async Task<bool> StartAsync(string path, CancellationToken cancellationToken)
    {
        if (input is null || _started)
        {
            return false;
        }

        try
        {
            _started = true;
            await input.StartAsync(cancellationToken: cancellationToken);
            if (input.Status != AudioInputStatus.Running)
            {
                await StopAsync(CancellationToken.None);
                return false;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            _file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, BUFFER);
            _file.Position = HEADER;
            _failed = false;
            _rate = 0;
            input.AudioFrameReceived += Capture;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            await StopAsync(CancellationToken.None);
            return false;
        }
    }

    private void Capture(AudioFrame frame)
    {
        lock (_gate)
        {
            if (_file is null || _failed)
            {
                return;
            }

            if (_rate != 0 && _rate != frame.SampleRate)
            {
                _failed = true;
                return;
            }

            _rate = frame.SampleRate;
            ReadOnlySpan<float> samples = frame.Samples.Span;
            short[] buffer = ArrayPool<short>.Shared.Rent(samples.Length);
            try
            {
                for (int i = 0; i < samples.Length; i++)
                {
                    buffer[i] = (short)(Math.Clamp(samples[i], -1f, 1f) * short.MaxValue);
                }

                _file.Write(MemoryMarshal.AsBytes(buffer.AsSpan(0, samples.Length)));
            }
            catch (IOException)
            {
                _failed = true;
            }
            finally
            {
                ArrayPool<short>.Shared.Return(buffer);
            }
        }
    }

    public async Task<bool> StopAsync(CancellationToken cancellationToken)
    {
        if (!_started || input is null)
        {
            return false;
        }

        _started = false;
        input.AudioFrameReceived -= Capture;
        try
        {
            await input.StopAsync(cancellationToken);
        }
        finally
        {
            lock (_gate)
            {
                using FileStream? stream = _file;
                _file = null;
                if (stream is not null && !_failed && _rate > 0 && stream.Position > HEADER)
                {
                    WriteHeader(stream, _rate);
                }
                else
                {
                    _failed = true;
                }
            }
        }

        return !_failed;
    }

    private static void WriteHeader(FileStream stream, int rate)
    {
        int length = checked((int)stream.Position - HEADER);
        Span<byte> header = stackalloc byte[HEADER];
        "RIFF"u8.CopyTo(header);
        BinaryPrimitives.WriteInt32LittleEndian(header[4..], length + HEADER - 8);
        "WAVEfmt "u8.CopyTo(header[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(header[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(header[20..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(header[22..], 1);
        BinaryPrimitives.WriteInt32LittleEndian(header[24..], rate);
        BinaryPrimitives.WriteInt32LittleEndian(header[28..], rate * sizeof(short));
        BinaryPrimitives.WriteInt16LittleEndian(header[32..], sizeof(short));
        BinaryPrimitives.WriteInt16LittleEndian(header[34..], BITS);
        "data"u8.CopyTo(header[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(header[40..], length);
        stream.Position = 0;
        stream.Write(header);
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None);
    }
}
