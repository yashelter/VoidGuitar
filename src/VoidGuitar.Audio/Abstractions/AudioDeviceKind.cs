namespace VoidGuitar.Audio.Abstractions;

/// <summary>
/// Categorizes an audio input device.
/// </summary>
public enum AudioDeviceKind
{
    Microphone = 0,
    AudioInterface = 1,
    Virtual = 2,
    Simulated = 3,
    Asio = 4
}
