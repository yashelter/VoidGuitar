namespace VoidGuitar.Audio.Abstractions;

/// <summary>
/// Describes an audio input device available on the current platform.
/// </summary>
public sealed record AudioDeviceInfo(
    string Id,
    string Name,
    AudioDeviceKind Kind,
    int DefaultSampleRate = 48000,
    int MaxChannels = 1,
    bool IsDefault = false);
