using VoidGuitar.Core.Enums;

namespace VoidGuitar.Core.Entities;

/// <summary>
/// Cross-device user preferences for learning, instrument tuning, and appearance.
/// Synced across devices (unlike device-local <see cref="DeviceSettings"/>).
/// </summary>
public sealed class UserSettings
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public ThemePreference Theme { get; set; } = ThemePreference.System;
    public GuitarType GuitarType { get; set; } = GuitarType.Acoustic;
    public string ActiveTuningId { get; set; } = "standard";
    public int CapoFret { get; set; }
    public ChordDiagramOrientation DiagramOrientation { get; set; } = ChordDiagramOrientation.Vertical;
    public bool ShowNoteNamesInDiagrams { get; set; }
    public int DailyGoalMinutes { get; set; } = 20;
    public bool AdaptiveModeEnabled { get; set; } = true;
    public bool AutoAdjustBpmInTransitions { get; set; } = true;
    public ChordVerificationMode DefaultVerificationMode { get; set; } = ChordVerificationMode.Fast;
    public int DefaultTargetBpm { get; set; } = 80;
    public List<string> ExcludedChordIds { get; set; } = [];
    public List<string> PrioritizedChordIds { get; set; } = [];
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
