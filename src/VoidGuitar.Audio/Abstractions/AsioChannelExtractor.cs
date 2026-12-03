using System.Buffers.Binary;

namespace VoidGuitar.Audio.Abstractions;

/// <summary>
/// Sample encodings used by ASIO input/output buffers.
/// </summary>
public enum AsioSampleFormat
{
    Int32LSB = 0,
    Int24LSB = 1,
    Int16LSB = 2,
    Float32LSB = 3
}

/// <summary>
/// Zero-allocation helpers for converting planar or interleaved ASIO sample buffers
/// (<c>Int32LSB</c>, <c>Float32LSB</c>, <c>Int24LSB</c>, <c>Int16LSB</c>) into mono <see cref="float"/> frames.
/// </summary>
public static class AsioChannelExtractor
{
    private const float Scale16 = 1f / 32768f;
    private const float Scale24 = 1f / 8388608f;
    private const float Scale32 = 1f / 2147483648f;

    public static int GetBytesPerSample(AsioSampleFormat format) => format switch
    {
        AsioSampleFormat.Int32LSB => 4,
        AsioSampleFormat.Float32LSB => 4,
        AsioSampleFormat.Int24LSB => 3,
        AsioSampleFormat.Int16LSB => 2,
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unsupported ASIO sample format.")
    };

    /// <summary>
    /// Converts a single planar ASIO channel buffer into normalized mono float32 samples in <paramref name="destination"/>.
    /// </summary>
    public static void ExtractPlanarChannel(
        ReadOnlySpan<byte> channelData,
        int sampleCount,
        AsioSampleFormat format,
        Span<float> destination)
    {
        if (sampleCount <= 0 || destination.IsEmpty)
        {
            return;
        }

        int bytesPerSample = GetBytesPerSample(format);
        int count = Math.Min(sampleCount, Math.Min(destination.Length, channelData.Length / bytesPerSample));
        if (count <= 0)
        {
            destination[..Math.Min(sampleCount, destination.Length)].Clear();
            return;
        }

        switch (format)
        {
            case AsioSampleFormat.Float32LSB:
                for (int i = 0; i < count; i++)
                {
                    destination[i] = BinaryPrimitives.ReadSingleLittleEndian(channelData.Slice(i * 4, 4));
                }
                break;

            case AsioSampleFormat.Int32LSB:
                for (int i = 0; i < count; i++)
                {
                    destination[i] = BinaryPrimitives.ReadInt32LittleEndian(channelData.Slice(i * 4, 4)) * Scale32;
                }
                break;

            case AsioSampleFormat.Int24LSB:
                for (int i = 0; i < count; i++)
                {
                    int idx = i * 3;
                    int sample = channelData[idx] | (channelData[idx + 1] << 8) | ((sbyte)channelData[idx + 2] << 16);
                    destination[i] = sample * Scale24;
                }
                break;

            case AsioSampleFormat.Int16LSB:
                for (int i = 0; i < count; i++)
                {
                    destination[i] = BinaryPrimitives.ReadInt16LittleEndian(channelData.Slice(i * 2, 2)) * Scale16;
                }
                break;
        }

        int targetLen = Math.Min(sampleCount, destination.Length);
        if (count < targetLen)
        {
            destination.Slice(count, targetLen - count).Clear();
        }
    }

    /// <summary>
    /// Adds normalized samples from a planar ASIO channel buffer into <paramref name="destination"/>.
    /// Pair with <see cref="ScaleInPlace"/> to compute a zero-allocation mono mix across multiple planar channels.
    /// </summary>
    public static void AccumulatePlanarChannel(
        ReadOnlySpan<byte> channelData,
        int sampleCount,
        AsioSampleFormat format,
        Span<float> destination)
    {
        if (sampleCount <= 0 || destination.IsEmpty)
        {
            return;
        }

        int bytesPerSample = GetBytesPerSample(format);
        int count = Math.Min(sampleCount, Math.Min(destination.Length, channelData.Length / bytesPerSample));
        if (count <= 0)
        {
            return;
        }

        switch (format)
        {
            case AsioSampleFormat.Float32LSB:
                for (int i = 0; i < count; i++)
                {
                    destination[i] += BinaryPrimitives.ReadSingleLittleEndian(channelData.Slice(i * 4, 4));
                }
                break;

            case AsioSampleFormat.Int32LSB:
                for (int i = 0; i < count; i++)
                {
                    destination[i] += BinaryPrimitives.ReadInt32LittleEndian(channelData.Slice(i * 4, 4)) * Scale32;
                }
                break;

            case AsioSampleFormat.Int24LSB:
                for (int i = 0; i < count; i++)
                {
                    int idx = i * 3;
                    int sample = channelData[idx] | (channelData[idx + 1] << 8) | ((sbyte)channelData[idx + 2] << 16);
                    destination[i] += sample * Scale24;
                }
                break;

            case AsioSampleFormat.Int16LSB:
                for (int i = 0; i < count; i++)
                {
                    destination[i] += BinaryPrimitives.ReadInt16LittleEndian(channelData.Slice(i * 2, 2)) * Scale16;
                }
                break;
        }
    }

    /// <summary>
    /// Scales every element of <paramref name="buffer"/> in place.
    /// </summary>
    public static void ScaleInPlace(Span<float> buffer, float scale)
    {
        for (int i = 0; i < buffer.Length; i++)
        {
            buffer[i] *= scale;
        }
    }

    /// <summary>
    /// Extracts either a single channel (<paramref name="channelIndex"/>) or a mono mix (<c>null</c>)
    /// from an interleaved ASIO buffer into <paramref name="destination"/>.
    /// </summary>
    public static void ExtractInterleaved(
        ReadOnlySpan<byte> interleavedData,
        int channelCount,
        int frameCount,
        AsioSampleFormat format,
        int? channelIndex,
        Span<float> destination)
    {
        if (frameCount <= 0 || destination.IsEmpty)
        {
            return;
        }

        int targetFrames = Math.Min(frameCount, destination.Length);
        if (channelCount <= 0)
        {
            destination[..targetFrames].Clear();
            return;
        }

        if (channelIndex is int ch && (ch < 0 || ch >= channelCount))
        {
            destination[..targetFrames].Clear();
            return;
        }

        int bytesPerSample = GetBytesPerSample(format);
        int stride = channelCount * bytesPerSample;
        int availableFrames = Math.Min(targetFrames, interleavedData.Length / stride);
        if (availableFrames <= 0)
        {
            destination[..targetFrames].Clear();
            return;
        }

        if (channelIndex is int selectedChannel)
        {
            int channelByteOffset = selectedChannel * bytesPerSample;
            switch (format)
            {
                case AsioSampleFormat.Float32LSB:
                    for (int f = 0; f < availableFrames; f++)
                    {
                        destination[f] = BinaryPrimitives.ReadSingleLittleEndian(
                            interleavedData.Slice(f * stride + channelByteOffset, 4));
                    }
                    break;

                case AsioSampleFormat.Int32LSB:
                    for (int f = 0; f < availableFrames; f++)
                    {
                        destination[f] = BinaryPrimitives.ReadInt32LittleEndian(
                            interleavedData.Slice(f * stride + channelByteOffset, 4)) * Scale32;
                    }
                    break;

                case AsioSampleFormat.Int24LSB:
                    for (int f = 0; f < availableFrames; f++)
                    {
                        int idx = f * stride + channelByteOffset;
                        int sample = interleavedData[idx]
                            | (interleavedData[idx + 1] << 8)
                            | ((sbyte)interleavedData[idx + 2] << 16);
                        destination[f] = sample * Scale24;
                    }
                    break;

                case AsioSampleFormat.Int16LSB:
                    for (int f = 0; f < availableFrames; f++)
                    {
                        destination[f] = BinaryPrimitives.ReadInt16LittleEndian(
                            interleavedData.Slice(f * stride + channelByteOffset, 2)) * Scale16;
                    }
                    break;
            }
        }
        else
        {
            float invChannels = 1f / channelCount;
            switch (format)
            {
                case AsioSampleFormat.Float32LSB:
                    for (int f = 0; f < availableFrames; f++)
                    {
                        int frameOffset = f * stride;
                        float sum = 0f;
                        for (int c = 0; c < channelCount; c++)
                        {
                            sum += BinaryPrimitives.ReadSingleLittleEndian(
                                interleavedData.Slice(frameOffset + c * 4, 4));
                        }
                        destination[f] = sum * invChannels;
                    }
                    break;

                case AsioSampleFormat.Int32LSB:
                    for (int f = 0; f < availableFrames; f++)
                    {
                        int frameOffset = f * stride;
                        float sum = 0f;
                        for (int c = 0; c < channelCount; c++)
                        {
                            sum += BinaryPrimitives.ReadInt32LittleEndian(
                                interleavedData.Slice(frameOffset + c * 4, 4)) * Scale32;
                        }
                        destination[f] = sum * invChannels;
                    }
                    break;

                case AsioSampleFormat.Int24LSB:
                    for (int f = 0; f < availableFrames; f++)
                    {
                        int frameOffset = f * stride;
                        float sum = 0f;
                        for (int c = 0; c < channelCount; c++)
                        {
                            int idx = frameOffset + c * 3;
                            int sample = interleavedData[idx]
                                | (interleavedData[idx + 1] << 8)
                                | ((sbyte)interleavedData[idx + 2] << 16);
                            sum += sample * Scale24;
                        }
                        destination[f] = sum * invChannels;
                    }
                    break;

                case AsioSampleFormat.Int16LSB:
                    for (int f = 0; f < availableFrames; f++)
                    {
                        int frameOffset = f * stride;
                        float sum = 0f;
                        for (int c = 0; c < channelCount; c++)
                        {
                            sum += BinaryPrimitives.ReadInt16LittleEndian(
                                interleavedData.Slice(frameOffset + c * 2, 2)) * Scale16;
                        }
                        destination[f] = sum * invChannels;
                    }
                    break;
            }
        }

        if (availableFrames < targetFrames)
        {
            destination.Slice(availableFrames, targetFrames - availableFrames).Clear();
        }
    }
}
