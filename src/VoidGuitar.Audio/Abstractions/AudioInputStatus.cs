namespace VoidGuitar.Audio.Abstractions;

/// <summary>
/// Represents the operational state of an <see cref="IAudioInputService"/>.
/// </summary>
public enum AudioInputStatus
{
    Stopped = 0,
    Running = 1,
    PermissionDenied = 2,
    DeviceDisconnected = 3,
    Faulted = 4
}
