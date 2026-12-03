using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;

namespace VoidGuitar.Storage.Repositories;

/// <summary>
/// Idempotent practice event log repository with incremental aggregate updates,
/// full aggregate recalculation, sessions, and daily practice plans (Spec 16.6).
/// </summary>
public interface IPracticeRepository
{
    /// <summary>
    /// Idempotently persists a practice attempt and updates relevant skill/progress aggregates.
    /// Returns false if an attempt with the same <see cref="PracticeAttempt.Id"/> already exists.
    /// </summary>
    Task<bool> RecordAttemptAsync(PracticeAttempt attempt, CancellationToken cancellationToken = default);

    /// <summary>
    /// Idempotently persists a batch of practice attempts in chronological order.
    /// Returns the count of newly inserted attempts.
    /// </summary>
    Task<int> RecordAttemptsBatchAsync(
        IEnumerable<PracticeAttempt> attempts,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PracticeAttempt>> GetAttemptsAsync(
        Guid userId,
        PracticeModuleType? moduleType = null,
        DateTimeOffset? fromUtc = null,
        DateTimeOffset? toUtc = null,
        int? limit = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PracticeAttempt>> GetUnsyncedAttemptsAsync(
        Guid userId,
        int batchSize = 100,
        CancellationToken cancellationToken = default);

    Task MarkAttemptsSyncedAsync(
        IEnumerable<Guid> attemptIds,
        DateTimeOffset? syncedAtUtc = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Rebuilds ChordSkill, ChordTransitionSkill, TheorySkill, ExerciseProgress, and SongProgress
    /// cleanly from the raw PracticeAttempt history for the given user.
    /// </summary>
    Task RecalculateAggregatesAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<PracticeSession> StartSessionAsync(PracticeSession session, CancellationToken cancellationToken = default);
    Task<PracticeSession> UpdateSessionAsync(PracticeSession session, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PracticeSession>> GetSessionsAsync(
        Guid userId,
        DateTimeOffset? fromUtc = null,
        int? limit = null,
        CancellationToken cancellationToken = default);

    Task<PracticePlan> SavePlanAsync(PracticePlan plan, CancellationToken cancellationToken = default);
    Task<PracticePlan?> GetPlanForDateAsync(
        Guid userId,
        DateOnly planDate,
        CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PracticePlan>> GetPlansAsync(
        Guid userId,
        int? limit = null,
        CancellationToken cancellationToken = default);
}
