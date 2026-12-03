using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;

namespace VoidGuitar.Storage.Repositories;

public sealed class PracticeRepository : IPracticeRepository
{
    private readonly VoidGuitarDbContext _dbContext;

    public PracticeRepository(VoidGuitarDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public async Task<bool> RecordAttemptAsync(PracticeAttempt attempt, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(attempt);

        if (attempt.Id == Guid.Empty)
        {
            attempt.Id = Guid.NewGuid();
        }

        if (attempt.CreatedAtUtc == default)
        {
            attempt.CreatedAtUtc = DateTimeOffset.UtcNow;
        }

        var exists = await _dbContext.PracticeAttempts
            .AsNoTracking()
            .AnyAsync(a => a.Id == attempt.Id, cancellationToken);

        if (exists)
        {
            return false;
        }

        IDbContextTransaction? ownedTransaction = null;
        if (_dbContext.Database.CurrentTransaction is null)
        {
            ownedTransaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        }

        try
        {
            _dbContext.PracticeAttempts.Add(attempt);
            await ApplyIncrementalAggregateUpdatesAsync(attempt, cancellationToken);
            await _dbContext.SaveChangesAsync(cancellationToken);

            if (ownedTransaction is not null)
            {
                await ownedTransaction.CommitAsync(cancellationToken);
            }

            return true;
        }
        catch (DbUpdateException ex) when (IsSqliteUniqueConstraintViolation(ex))
        {
            if (ownedTransaction is not null)
            {
                await ownedTransaction.RollbackAsync(cancellationToken);
            }

            DetachPendingAttemptGraph(attempt);
            return false;
        }
        catch
        {
            if (ownedTransaction is not null)
            {
                await ownedTransaction.RollbackAsync(cancellationToken);
            }
            throw;
        }
        finally
        {
            if (ownedTransaction is not null)
            {
                await ownedTransaction.DisposeAsync();
            }
        }
    }

    public async Task<int> RecordAttemptsBatchAsync(
        IEnumerable<PracticeAttempt> attempts,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(attempts);

        var materialized = attempts.Where(a => a is not null).ToList();
        if (materialized.Count == 0)
        {
            return 0;
        }

        var now = DateTimeOffset.UtcNow;
        foreach (var attempt in materialized)
        {
            if (attempt.Id == Guid.Empty)
            {
                attempt.Id = Guid.NewGuid();
            }

            if (attempt.CreatedAtUtc == default)
            {
                attempt.CreatedAtUtc = now;
            }
        }

        // Deduplicate within incoming batch and against persisted attempts
        var uniqueById = materialized
            .GroupBy(a => a.Id)
            .Select(g => g.First())
            .ToList();

        var incomingIds = uniqueById.Select(a => a.Id).ToList();
        var existingIds = (await _dbContext.PracticeAttempts
                .AsNoTracking()
                .Where(a => incomingIds.Contains(a.Id))
                .Select(a => a.Id)
                .ToListAsync(cancellationToken))
            .ToHashSet();

        var toInsert = uniqueById
            .Where(a => !existingIds.Contains(a.Id))
            .OrderBy(a => a.CreatedAtUtc)
            .ThenBy(a => a.Id)
            .ToList();

        if (toInsert.Count == 0)
        {
            return 0;
        }

        IDbContextTransaction? ownedTransaction = null;
        if (_dbContext.Database.CurrentTransaction is null)
        {
            ownedTransaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        }

        try
        {
            var transitionTimesCache = new Dictionary<(Guid UserId, string FromChordId, string ToChordId), List<int>>();

            foreach (var attempt in toInsert)
            {
                _dbContext.PracticeAttempts.Add(attempt);
                await ApplyIncrementalAggregateUpdatesAsync(attempt, cancellationToken, transitionTimesCache);
            }

            await _dbContext.SaveChangesAsync(cancellationToken);

            if (ownedTransaction is not null)
            {
                await ownedTransaction.CommitAsync(cancellationToken);
            }

            return toInsert.Count;
        }
        catch
        {
            if (ownedTransaction is not null)
            {
                await ownedTransaction.RollbackAsync(cancellationToken);
            }
            throw;
        }
        finally
        {
            if (ownedTransaction is not null)
            {
                await ownedTransaction.DisposeAsync();
            }
        }
    }

    public async Task<IReadOnlyList<PracticeAttempt>> GetAttemptsAsync(
        Guid userId,
        PracticeModuleType? moduleType = null,
        DateTimeOffset? fromUtc = null,
        DateTimeOffset? toUtc = null,
        int? limit = null,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.PracticeAttempts
            .AsNoTracking()
            .Where(a => a.UserId == userId);

        if (moduleType.HasValue)
        {
            query = query.Where(a => a.ModuleType == moduleType.Value);
        }

        if (fromUtc.HasValue)
        {
            var from = fromUtc.Value.ToUniversalTime();
            query = query.Where(a => a.CreatedAtUtc >= from);
        }

        if (toUtc.HasValue)
        {
            var to = toUtc.Value.ToUniversalTime();
            query = query.Where(a => a.CreatedAtUtc <= to);
        }

        query = query.OrderByDescending(a => a.CreatedAtUtc).ThenByDescending(a => a.Id);

        if (limit is > 0)
        {
            query = query.Take(limit.Value);
        }

        return await query.ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PracticeAttempt>> GetUnsyncedAttemptsAsync(
        Guid userId,
        int batchSize = 100,
        CancellationToken cancellationToken = default) =>
        await _dbContext.PracticeAttempts
            .AsNoTracking()
            .Where(a => a.UserId == userId && !a.IsSynced)
            .OrderBy(a => a.CreatedAtUtc)
            .ThenBy(a => a.Id)
            .Take(Math.Max(1, batchSize))
            .ToListAsync(cancellationToken);

    public async Task MarkAttemptsSyncedAsync(
        IEnumerable<Guid> attemptIds,
        DateTimeOffset? syncedAtUtc = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(attemptIds);
        var idSet = attemptIds.Distinct().ToList();
        if (idSet.Count == 0)
        {
            return;
        }

        var syncedAt = syncedAtUtc ?? DateTimeOffset.UtcNow;
        var rows = await _dbContext.PracticeAttempts
            .Where(a => idSet.Contains(a.Id))
            .ToListAsync(cancellationToken);

        foreach (var row in rows)
        {
            row.IsSynced = true;
            row.SyncedAtUtc = syncedAt;
            _dbContext.Entry(row).Property(StorageShadowProperties.SyncState).CurrentValue = SyncState.Synced;
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task RecalculateAggregatesAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var attempts = (await _dbContext.PracticeAttempts
                .AsNoTracking()
                .Where(a => a.UserId == userId)
                .ToListAsync(cancellationToken))
            .OrderBy(a => a.CreatedAtUtc)
            .ThenBy(a => a.Id)
            .ToList();

        var exerciseStartBpms = await _dbContext.Exercises
            .AsNoTracking()
            .ToDictionaryAsync(e => e.Id, e => e.RecommendedStartBpm, StringComparer.Ordinal, cancellationToken);

        var songOriginalBpms = await _dbContext.Songs
            .AsNoTracking()
            .Where(s => s.UserId == userId)
            .ToDictionaryAsync(s => s.Id, s => s.OriginalBpm, cancellationToken);

        IDbContextTransaction? ownedTransaction = null;
        if (_dbContext.Database.CurrentTransaction is null)
        {
            ownedTransaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        }

        try
        {
            await RebuildChordSkillsAsync(userId, attempts, cancellationToken);
            await RebuildTransitionSkillsAsync(userId, attempts, cancellationToken);
            await RebuildTheorySkillsAsync(userId, attempts, cancellationToken);
            await RebuildExerciseProgressAsync(userId, attempts, exerciseStartBpms, cancellationToken);
            await RebuildSongProgressAsync(userId, attempts, songOriginalBpms, cancellationToken);

            await _dbContext.SaveChangesAsync(cancellationToken);

            if (ownedTransaction is not null)
            {
                await ownedTransaction.CommitAsync(cancellationToken);
            }
        }
        catch
        {
            if (ownedTransaction is not null)
            {
                await ownedTransaction.RollbackAsync(cancellationToken);
            }
            throw;
        }
        finally
        {
            if (ownedTransaction is not null)
            {
                await ownedTransaction.DisposeAsync();
            }
        }
    }

    public async Task<PracticeSession> StartSessionAsync(
        PracticeSession session,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (session.Id == Guid.Empty)
        {
            session.Id = Guid.NewGuid();
        }

        if (session.StartedAtUtc == default)
        {
            session.StartedAtUtc = DateTimeOffset.UtcNow;
        }

        _dbContext.PracticeSessions.Add(session);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return session;
    }

    public async Task<PracticeSession> UpdateSessionAsync(
        PracticeSession session,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        var existing = await _dbContext.PracticeSessions
            .FirstOrDefaultAsync(s => s.Id == session.Id, cancellationToken);

        if (existing is null)
        {
            _dbContext.PracticeSessions.Add(session);
            await _dbContext.SaveChangesAsync(cancellationToken);
            return session;
        }

        existing.ModuleType = session.ModuleType;
        existing.ModeName = session.ModeName;
        existing.StartedAtUtc = session.StartedAtUtc;
        existing.EndedAtUtc = session.EndedAtUtc;
        existing.ActiveDurationSeconds = session.ActiveDurationSeconds;
        existing.TotalAttempts = session.TotalAttempts;
        existing.SuccessfulAttempts = session.SuccessfulAttempts;
        existing.PracticePlanId = session.PracticePlanId;
        existing.Notes = session.Notes;

        await _dbContext.SaveChangesAsync(cancellationToken);
        return existing;
    }

    public async Task<IReadOnlyList<PracticeSession>> GetSessionsAsync(
        Guid userId,
        DateTimeOffset? fromUtc = null,
        int? limit = null,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.PracticeSessions
            .AsNoTracking()
            .Where(s => s.UserId == userId);

        if (fromUtc.HasValue)
        {
            var from = fromUtc.Value.ToUniversalTime();
            query = query.Where(s => s.StartedAtUtc >= from);
        }

        query = query.OrderByDescending(s => s.StartedAtUtc);

        if (limit is > 0)
        {
            query = query.Take(limit.Value);
        }

        return await query.ToListAsync(cancellationToken);
    }

    public async Task<PracticePlan> SavePlanAsync(
        PracticePlan plan,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);

        if (plan.Id == Guid.Empty)
        {
            plan.Id = Guid.NewGuid();
        }

        var existing = await _dbContext.PracticePlans
            .FirstOrDefaultAsync(p => p.Id == plan.Id, cancellationToken);

        if (existing is null)
        {
            _dbContext.PracticePlans.Add(plan);
            await _dbContext.SaveChangesAsync(cancellationToken);
            return plan;
        }

        existing.PlanDate = plan.PlanDate;
        existing.PlannedDurationMinutes = plan.PlannedDurationMinutes;
        existing.Status = plan.Status;
        existing.Blocks = [.. plan.Blocks];
        existing.CompletedAtUtc = plan.CompletedAtUtc;

        await _dbContext.SaveChangesAsync(cancellationToken);
        return existing;
    }

    public async Task<PracticePlan?> GetPlanForDateAsync(
        Guid userId,
        DateOnly planDate,
        CancellationToken cancellationToken = default) =>
        await _dbContext.PracticePlans
            .AsNoTracking()
            .Where(p => p.UserId == userId && p.PlanDate == planDate)
            .OrderByDescending(p => p.CreatedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<PracticePlan>> GetPlansAsync(
        Guid userId,
        int? limit = null,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.PracticePlans
            .AsNoTracking()
            .Where(p => p.UserId == userId)
            .OrderByDescending(p => p.PlanDate)
            .ThenByDescending(p => p.CreatedAtUtc)
            .AsQueryable();

        if (limit is > 0)
        {
            query = query.Take(limit.Value);
        }

        return await query.ToListAsync(cancellationToken);
    }

    private async Task ApplyIncrementalAggregateUpdatesAsync(
        PracticeAttempt attempt,
        CancellationToken cancellationToken,
        Dictionary<(Guid UserId, string FromChordId, string ToChordId), List<int>>? transitionTimesCache = null)
    {
        if (attempt.Outcome is not (AttemptOutcome.Correct or AttemptOutcome.Incorrect))
        {
            return;
        }

        if (SkillAggregateCalculator.IsChordAttempt(attempt))
        {
            var chordId = attempt.TargetChordId!;
            var skill = _dbContext.ChordSkills.Local
                .FirstOrDefault(s => s.UserId == attempt.UserId && s.ChordId == chordId);

            if (skill is null)
            {
                skill = await _dbContext.ChordSkills
                    .FirstOrDefaultAsync(s => s.UserId == attempt.UserId && s.ChordId == chordId, cancellationToken);
            }

            if (skill is null)
            {
                skill = new ChordSkill
                {
                    Id = Guid.NewGuid(),
                    UserId = attempt.UserId,
                    ChordId = chordId
                };
                _dbContext.ChordSkills.Add(skill);
            }

            SkillAggregateCalculator.ApplyChordAttempt(skill, attempt);
        }

        if (SkillAggregateCalculator.IsTransitionAttempt(attempt))
        {
            var fromId = attempt.FromChordId!;
            var toId = attempt.ToChordId!;
            var skill = _dbContext.ChordTransitionSkills.Local
                .FirstOrDefault(t => t.UserId == attempt.UserId && t.FromChordId == fromId && t.ToChordId == toId);

            if (skill is null)
            {
                skill = await _dbContext.ChordTransitionSkills
                    .FirstOrDefaultAsync(
                        t => t.UserId == attempt.UserId && t.FromChordId == fromId && t.ToChordId == toId,
                        cancellationToken);
            }

            if (skill is null)
            {
                skill = new ChordTransitionSkill
                {
                    Id = Guid.NewGuid(),
                    UserId = attempt.UserId,
                    FromChordId = fromId,
                    ToChordId = toId
                };
                _dbContext.ChordTransitionSkills.Add(skill);
            }

            var key = (attempt.UserId, fromId, toId);
            if (transitionTimesCache is null || !transitionTimesCache.TryGetValue(key, out var validTimes))
            {
                var priorAttempts = await _dbContext.PracticeAttempts
                    .AsNoTracking()
                    .Where(a =>
                        a.UserId == attempt.UserId &&
                        a.FromChordId == fromId &&
                        a.ToChordId == toId &&
                        a.Outcome == AttemptOutcome.Correct)
                    .ToListAsync(cancellationToken);

                validTimes = priorAttempts
                    .Select(SkillAggregateCalculator.ResolveTransitionTimeMs)
                    .Where(ms => ms is > 0)
                    .Select(ms => ms!.Value)
                    .ToList();

                if (transitionTimesCache is not null)
                {
                    transitionTimesCache[key] = validTimes;
                }
            }

            SkillAggregateCalculator.ApplyTransitionAttempt(skill, attempt, validTimes);
        }

        if (SkillAggregateCalculator.IsTheoryAttempt(attempt))
        {
            var topicId = attempt.TheoryTopicId!;
            var skill = _dbContext.TheorySkills.Local
                .FirstOrDefault(s => s.UserId == attempt.UserId && s.TheoryTopicId == topicId);

            if (skill is null)
            {
                skill = await _dbContext.TheorySkills
                    .FirstOrDefaultAsync(s => s.UserId == attempt.UserId && s.TheoryTopicId == topicId, cancellationToken);
            }

            if (skill is null)
            {
                skill = new TheorySkill
                {
                    Id = Guid.NewGuid(),
                    UserId = attempt.UserId,
                    TheoryTopicId = topicId
                };
                _dbContext.TheorySkills.Add(skill);
            }

            SkillAggregateCalculator.ApplyTheoryAttempt(skill, attempt);
        }

        if (SkillAggregateCalculator.IsExerciseAttempt(attempt))
        {
            var exerciseId = attempt.ExerciseId!;
            var startBpm = await _dbContext.Exercises
                .AsNoTracking()
                .Where(e => e.Id == exerciseId)
                .Select(e => (int?)e.RecommendedStartBpm)
                .FirstOrDefaultAsync(cancellationToken) ?? 60;

            var progress = _dbContext.ExerciseProgresses.Local
                .FirstOrDefault(p => p.UserId == attempt.UserId && p.ExerciseId == exerciseId);

            if (progress is null)
            {
                progress = await _dbContext.ExerciseProgresses
                    .FirstOrDefaultAsync(p => p.UserId == attempt.UserId && p.ExerciseId == exerciseId, cancellationToken);
            }

            if (progress is null)
            {
                progress = new ExerciseProgress
                {
                    Id = Guid.NewGuid(),
                    UserId = attempt.UserId,
                    ExerciseId = exerciseId,
                    CurrentWorkingBpm = startBpm
                };
                _dbContext.ExerciseProgresses.Add(progress);
            }

            SkillAggregateCalculator.ApplyExerciseAttempt(progress, attempt, startBpm);
        }

        if (SkillAggregateCalculator.IsSongAttempt(attempt))
        {
            var songId = attempt.SongId!.Value;
            var originalBpm = await _dbContext.Songs
                .AsNoTracking()
                .Where(s => s.Id == songId)
                .Select(s => (int?)s.OriginalBpm)
                .FirstOrDefaultAsync(cancellationToken);

            var progress = _dbContext.SongProgresses.Local
                .FirstOrDefault(p => p.UserId == attempt.UserId && p.SongId == songId);

            if (progress is null)
            {
                progress = await _dbContext.SongProgresses
                    .FirstOrDefaultAsync(p => p.UserId == attempt.UserId && p.SongId == songId, cancellationToken);
            }

            if (progress is null)
            {
                progress = new SongProgress
                {
                    Id = Guid.NewGuid(),
                    UserId = attempt.UserId,
                    SongId = songId
                };
                _dbContext.SongProgresses.Add(progress);
            }

            SkillAggregateCalculator.ApplySongAttempt(progress, attempt, originalBpm);
        }
    }

    private async Task RebuildChordSkillsAsync(
        Guid userId,
        List<PracticeAttempt> attempts,
        CancellationToken cancellationToken)
    {
        var existingRows = await _dbContext.ChordSkills
            .Where(s => s.UserId == userId)
            .ToListAsync(cancellationToken);

        var byChord = existingRows.ToDictionary(s => s.ChordId, StringComparer.Ordinal);
        foreach (var row in byChord.Values)
        {
            SkillAggregateCalculator.ResetChordSkillAggregates(row);
        }

        foreach (var attempt in attempts)
        {
            if (!SkillAggregateCalculator.IsChordAttempt(attempt) ||
                attempt.Outcome is not (AttemptOutcome.Correct or AttemptOutcome.Incorrect))
            {
                continue;
            }

            var chordId = attempt.TargetChordId!;
            if (!byChord.TryGetValue(chordId, out var skill))
            {
                skill = new ChordSkill
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    ChordId = chordId
                };
                byChord[chordId] = skill;
                _dbContext.ChordSkills.Add(skill);
            }

            SkillAggregateCalculator.ApplyChordAttempt(skill, attempt);
        }

        foreach (var row in existingRows)
        {
            if (row.TotalAttempts == 0 && !row.IsExcluded && row.ManualPriority == 0)
            {
                _dbContext.ChordSkills.Remove(row);
            }
        }
    }

    private async Task RebuildTransitionSkillsAsync(
        Guid userId,
        List<PracticeAttempt> attempts,
        CancellationToken cancellationToken)
    {
        var existingRows = await _dbContext.ChordTransitionSkills
            .Where(t => t.UserId == userId)
            .ToListAsync(cancellationToken);

        var byPair = existingRows.ToDictionary(t => (t.FromChordId, t.ToChordId));
        var validTimesByPair = new Dictionary<(string FromChordId, string ToChordId), List<int>>();

        foreach (var row in byPair.Values)
        {
            SkillAggregateCalculator.ResetTransitionSkillAggregates(row);
        }

        foreach (var attempt in attempts)
        {
            if (!SkillAggregateCalculator.IsTransitionAttempt(attempt) ||
                attempt.Outcome is not (AttemptOutcome.Correct or AttemptOutcome.Incorrect))
            {
                continue;
            }

            var key = (attempt.FromChordId!, attempt.ToChordId!);
            if (!byPair.TryGetValue(key, out var skill))
            {
                skill = new ChordTransitionSkill
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    FromChordId = key.Item1,
                    ToChordId = key.Item2
                };
                byPair[key] = skill;
                _dbContext.ChordTransitionSkills.Add(skill);
            }

            if (!validTimesByPair.TryGetValue(key, out var times))
            {
                times = [];
                validTimesByPair[key] = times;
            }

            SkillAggregateCalculator.ApplyTransitionAttempt(skill, attempt, times);
        }

        foreach (var row in existingRows)
        {
            if (row.TotalAttempts == 0)
            {
                _dbContext.ChordTransitionSkills.Remove(row);
            }
        }
    }

    private async Task RebuildTheorySkillsAsync(
        Guid userId,
        List<PracticeAttempt> attempts,
        CancellationToken cancellationToken)
    {
        var existingRows = await _dbContext.TheorySkills
            .Where(s => s.UserId == userId)
            .ToListAsync(cancellationToken);

        var byTopic = existingRows.ToDictionary(s => s.TheoryTopicId, StringComparer.Ordinal);
        foreach (var row in byTopic.Values)
        {
            SkillAggregateCalculator.ResetTheorySkillAggregates(row, preserveSkipped: true);
        }

        foreach (var attempt in attempts)
        {
            if (!SkillAggregateCalculator.IsTheoryAttempt(attempt) ||
                attempt.Outcome is not (AttemptOutcome.Correct or AttemptOutcome.Incorrect))
            {
                continue;
            }

            var topicId = attempt.TheoryTopicId!;
            if (!byTopic.TryGetValue(topicId, out var skill))
            {
                skill = new TheorySkill
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    TheoryTopicId = topicId
                };
                byTopic[topicId] = skill;
                _dbContext.TheorySkills.Add(skill);
            }

            SkillAggregateCalculator.ApplyTheoryAttempt(skill, attempt);
        }

        foreach (var row in existingRows)
        {
            if (row.TotalAttempts == 0 && row.Status != TheoryTopicStatus.Skipped)
            {
                _dbContext.TheorySkills.Remove(row);
            }
        }
    }

    private async Task RebuildExerciseProgressAsync(
        Guid userId,
        List<PracticeAttempt> attempts,
        IReadOnlyDictionary<string, int> exerciseStartBpms,
        CancellationToken cancellationToken)
    {
        var existingRows = await _dbContext.ExerciseProgresses
            .Where(p => p.UserId == userId)
            .ToListAsync(cancellationToken);

        var byExercise = existingRows.ToDictionary(p => p.ExerciseId, StringComparer.Ordinal);
        foreach (var row in byExercise.Values)
        {
            var startBpm = exerciseStartBpms.GetValueOrDefault(row.ExerciseId, 60);
            SkillAggregateCalculator.ResetExerciseProgressAggregates(row, startBpm);
        }

        foreach (var attempt in attempts)
        {
            if (!SkillAggregateCalculator.IsExerciseAttempt(attempt) ||
                attempt.Outcome is not (AttemptOutcome.Correct or AttemptOutcome.Incorrect))
            {
                continue;
            }

            var exerciseId = attempt.ExerciseId!;
            var startBpm = exerciseStartBpms.GetValueOrDefault(exerciseId, 60);

            if (!byExercise.TryGetValue(exerciseId, out var progress))
            {
                progress = new ExerciseProgress
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    ExerciseId = exerciseId,
                    CurrentWorkingBpm = startBpm
                };
                byExercise[exerciseId] = progress;
                _dbContext.ExerciseProgresses.Add(progress);
            }

            SkillAggregateCalculator.ApplyExerciseAttempt(progress, attempt, startBpm);
        }

        foreach (var row in existingRows)
        {
            if (row.TotalCompletions == 0)
            {
                _dbContext.ExerciseProgresses.Remove(row);
            }
        }
    }

    private async Task RebuildSongProgressAsync(
        Guid userId,
        List<PracticeAttempt> attempts,
        IReadOnlyDictionary<Guid, int> songOriginalBpms,
        CancellationToken cancellationToken)
    {
        var existingRows = await _dbContext.SongProgresses
            .Where(p => p.UserId == userId)
            .ToListAsync(cancellationToken);

        var bySong = existingRows.ToDictionary(p => p.SongId);
        foreach (var row in bySong.Values)
        {
            SkillAggregateCalculator.ResetSongProgressAggregates(row);
        }

        foreach (var attempt in attempts)
        {
            if (!SkillAggregateCalculator.IsSongAttempt(attempt) ||
                attempt.Outcome is not (AttemptOutcome.Correct or AttemptOutcome.Incorrect))
            {
                continue;
            }

            var songId = attempt.SongId!.Value;
            int? originalBpm = songOriginalBpms.TryGetValue(songId, out var bpm) ? bpm : null;

            if (!bySong.TryGetValue(songId, out var progress))
            {
                progress = new SongProgress
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    SongId = songId
                };
                bySong[songId] = progress;
                _dbContext.SongProgresses.Add(progress);
            }

            SkillAggregateCalculator.ApplySongAttempt(progress, attempt, originalBpm);
        }

        foreach (var row in existingRows)
        {
            if (row.PlaythroughCount == 0)
            {
                _dbContext.SongProgresses.Remove(row);
            }
        }
    }

    private void DetachPendingAttemptGraph(PracticeAttempt attempt)
    {
        foreach (var entry in _dbContext.ChangeTracker.Entries().ToList())
        {
            if (entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            {
                entry.State = EntityState.Detached;
            }
        }

        var attemptEntry = _dbContext.Entry(attempt);
        if (attemptEntry.State != EntityState.Detached)
        {
            attemptEntry.State = EntityState.Detached;
        }
    }

    private static bool IsSqliteUniqueConstraintViolation(DbUpdateException exception) =>
        exception.InnerException is SqliteException sqliteEx && sqliteEx.SqliteErrorCode == 19;
}
