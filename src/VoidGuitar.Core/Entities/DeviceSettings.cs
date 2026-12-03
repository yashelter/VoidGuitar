using VoidGuitar.Core.Enums;

namespace VoidGuitar.Core.Entities;

/// <summary>
/// Hardware-specific audio capture, noise floor, and latency calibration settings.
/// Strictly local to each physical device (never overwritten during cloud sync).
/// </summary>
public sealed class DeviceSettings
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string DeviceId { get; set; } = string.Empty;
    public string DeviceName { get; set; } = "Default Device";
    public AudioSourceMode InputMode { get; set; } = AudioSourceMode.Microphone;
    public string? PreferredInputDeviceId { get; set; }
    public string? PreferredOutputDeviceId { get; set; }
    public double NoiseFloorDb { get; set; } = -55.0;
    public double NoiseGateMarginDb { get; set; } = 8.0;
    public double OnsetSensitivity { get; set; } = 0.5;
    public double ConfidenceThreshold { get; set; } = 0.65;
    public double MeasuredLatencyMs { get; set; } = 45.0;
    public double DspWindowCompensationMs { get; set; } = 46.0;
    public bool UseHeadphoneMode { get; set; }
    public DateTimeOffset? LastCalibratedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
