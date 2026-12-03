using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Music;

namespace VoidGuitar.Storage.Backup;

/// <summary>
/// Versioned portable backup archive payload (Spec 15.4).
/// Excludes hardware-local <see cref="DeviceSettings"/> so device calibration is never clobbered across devices.
/// </summary>
public sealed class VoidGuitarBackupPackage
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public DateTimeOffset ExportedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public User? User { get; set; }
    public UserSettings? UserSettings { get; set; }
    public List<Tuning> CustomTunings { get; set; } = [];
    public List<Chord> CustomChords { get; set; } = [];
    public List<ChordSkill> ChordSkills { get; set; } = [];
    public List<ChordTransitionSkill> ChordTransitionSkills { get; set; } = [];
    public List<TheorySkill> TheorySkills { get; set; } = [];
    public List<ExerciseProgress> ExerciseProgresses { get; set; } = [];
    public List<Song> Songs { get; set; } = [];
    public List<SongProgress> SongProgresses { get; set; } = [];
    public List<PracticeSession> PracticeSessions { get; set; } = [];
    public List<PracticeAttempt> PracticeAttempts { get; set; } = [];
    public List<PracticePlan> PracticePlans { get; set; } = [];
}

/// <summary>
/// Summary of entities restored and deduplicated during backup import.
/// </summary>
public sealed record BackupImportResult(
    Guid UserId,
    int ImportedAttemptsCount,
    int SkippedDuplicateAttemptsCount,
    int ImportedSongsCount,
    int ImportedSessionsCount,
    int ImportedPlansCount,
    int ImportedCustomChordsCount);
