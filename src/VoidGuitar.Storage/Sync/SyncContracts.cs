using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Music;

namespace VoidGuitar.Storage.Sync;

public sealed record AuthRegisterRequest(
    string Email,
    string Password,
    string DisplayName);

public sealed record AuthLoginRequest(
    string Email,
    string Password);

public sealed record AuthResponse(
    Guid UserId,
    string Email,
    string DisplayName,
    string AccessToken,
    DateTimeOffset ExpiresAtUtc);

public sealed class SyncAggregatesSnapshot
{
    public List<ChordSkill> ChordSkills { get; set; } = [];
    public List<ChordTransitionSkill> ChordTransitionSkills { get; set; } = [];
    public List<TheorySkill> TheorySkills { get; set; } = [];
    public List<ExerciseProgress> ExerciseProgresses { get; set; } = [];
    public List<SongProgress> SongProgresses { get; set; } = [];
}

public sealed record PracticeChange(DateTimeOffset UpdatedAtUtc, PracticeSession? Session, PracticePlan? Plan)
{
    public Guid Id => Session?.Id ?? Plan?.Id ?? Guid.Empty;
    public int Kind => Session is null ? 1 : 0;
}

public sealed class SyncPushRequest
{
    public const int BATCH_SIZE = 100;
    public const int SONG_LIMIT = 20;
    public const int MAX_FILE_BYTES = 20 * 1024 * 1024;
    private const int MAX_ID_LENGTH = 64;
    private const int MAX_TITLE_LENGTH = 256;

    public bool IsWithinLimits() =>
        Attempts is { Count: <= BATCH_SIZE } &&
        Songs is { Count: <= SONG_LIMIT } &&
        DeletedSongIds is { Count: <= BATCH_SIZE } &&
        CustomChords is { Count: <= BATCH_SIZE } &&
        PracticeChanges is { Count: <= BATCH_SIZE } &&
        (CustomTunings?.Count ?? 0) <= BATCH_SIZE &&
        (UserSettings is null || UserSettings.ActiveTuningId is { Length: <= MAX_ID_LENGTH } &&
            UserSettings.ExcludedChordIds is not null && UserSettings.PrioritizedChordIds is not null) &&
        PracticeChanges.All(change => change is not null && change.Id != Guid.Empty &&
            (change.Session is null) != (change.Plan is null)) &&
        Attempts.All(a => a is not null && a.CreatedAtUtc.Year < DateTime.MaxValue.Year &&
            a.RhythmOffsetMs != int.MinValue && a.TargetChordId?.Length is not > MAX_ID_LENGTH &&
            a.FromChordId?.Length is not > MAX_ID_LENGTH && a.ToChordId?.Length is not > MAX_ID_LENGTH &&
            a.TheoryTopicId?.Length is not > MAX_ID_LENGTH && a.ExerciseId?.Length is not > MAX_ID_LENGTH) &&
        CustomChords.All(c => c?.Id is { Length: > 0 and <= MAX_ID_LENGTH } && c.Shapes is not null) &&
        Songs.All(s => s?.Title is { Length: <= MAX_TITLE_LENGTH } && s.Artist is { Length: <= MAX_TITLE_LENGTH } &&
            s.TuningId is { Length: <= MAX_ID_LENGTH } && s.ChordSymbols is not null &&
            s.Files is { Count: <= BATCH_SIZE } && s.Sections is { Count: <= BATCH_SIZE } &&
            s.Files.All(f => f is not null && f.Content?.Length is not > MAX_FILE_BYTES) &&
            s.Sections.All(section => section?.ChordSymbols is not null)) &&
        Songs.Select(s => s.Id).Distinct().Count() == Songs.Count &&
        Songs.SelectMany(s => s.Files).Where(f => f.Id != Guid.Empty).GroupBy(f => f.Id).All(group => group.Count() == 1) &&
        Songs.SelectMany(s => s.Sections).Where(s => s.Id != Guid.Empty).GroupBy(s => s.Id).All(group => group.Count() == 1);

    public List<PracticeChange> PracticeChanges { get; set; } = [];
    public List<PracticeAttempt> Attempts { get; set; } = [];
    public List<Song> Songs { get; set; } = [];
    public List<Guid> DeletedSongIds { get; set; } = [];
    public UserSettings? UserSettings { get; set; }
    public List<Tuning>? CustomTunings { get; set; }
    public List<Chord> CustomChords { get; set; } = [];
}

public sealed class SyncPushResponse
{
    public int AcceptedAttemptsCount { get; set; }
    public int DuplicateAttemptsIgnoredCount { get; set; }
    public int UpsertedSongsCount { get; set; }
    public bool UserSettingsUpdated { get; set; }
    public long? PreviousCursorTicks { get; set; }
    public long ServerCursorTicks { get; set; }
    public SyncAggregatesSnapshot Aggregates { get; set; } = new();
}

public sealed class SyncPullResponse
{
    public long CursorTicks { get; set; }
    public List<PracticeChange> PracticeChanges { get; set; } = [];
    public List<PracticeAttempt> Attempts { get; set; } = [];
    public List<Song> Songs { get; set; } = [];
    public List<Guid> DeletedSongIds { get; set; } = [];
    public UserSettings? UserSettings { get; set; }
    public List<Tuning> CustomTunings { get; set; } = [];
    public List<Chord> CustomChords { get; set; } = [];
    public SyncAggregatesSnapshot Aggregates { get; set; } = new();
}

public sealed record SyncResult(
    bool Succeeded,
    bool DeferredOffline,
    int PushedAttemptsCount,
    int PulledAttemptsCount,
    int PulledSongsCount,
    long NewCursorTicks,
    string? ErrorMessage = null);
