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

public sealed class SyncPushRequest
{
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
    public long ServerCursorTicks { get; set; }
    public SyncAggregatesSnapshot Aggregates { get; set; } = new();
}

public sealed class SyncPullResponse
{
    public long CursorTicks { get; set; }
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
