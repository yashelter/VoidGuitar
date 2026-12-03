using Microsoft.EntityFrameworkCore;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;

namespace VoidGuitar.Storage.Repositories;

public sealed class ExerciseRepository : IExerciseRepository
{
    private readonly VoidGuitarDbContext _dbContext;

    public ExerciseRepository(VoidGuitarDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public async Task<IReadOnlyList<Exercise>> GetAllAsync(
        ExerciseCategory? category = null,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.Exercises.AsNoTracking().AsQueryable();

        if (category.HasValue)
        {
            query = query.Where(e => e.Category == category.Value);
        }

        return await query
            .OrderBy(e => e.SortOrder)
            .ThenBy(e => e.Title)
            .ToListAsync(cancellationToken);
    }

    public async Task<Exercise?> GetByIdAsync(string exerciseId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(exerciseId))
        {
            return null;
        }

        return await _dbContext.Exercises
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == exerciseId, cancellationToken);
    }

    public async Task<IReadOnlyList<ExerciseProgress>> GetProgressListAsync(
        Guid userId,
        CancellationToken cancellationToken = default) =>
        await _dbContext.ExerciseProgresses
            .AsNoTracking()
            .Where(p => p.UserId == userId)
            .OrderBy(p => p.ExerciseId)
            .ToListAsync(cancellationToken);

    public async Task<ExerciseProgress?> GetProgressAsync(
        Guid userId,
        string exerciseId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(exerciseId))
        {
            return null;
        }

        return await _dbContext.ExerciseProgresses
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.UserId == userId && p.ExerciseId == exerciseId, cancellationToken);
    }

    public async Task UpsertProgressAsync(ExerciseProgress progress, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(progress);

        var existing = await _dbContext.ExerciseProgresses
            .FirstOrDefaultAsync(p => p.UserId == progress.UserId && p.ExerciseId == progress.ExerciseId, cancellationToken);

        if (existing is null)
        {
            if (progress.Id == Guid.Empty)
            {
                progress.Id = Guid.NewGuid();
            }

            _dbContext.ExerciseProgresses.Add(progress);
        }
        else
        {
            existing.CurrentWorkingBpm = progress.CurrentWorkingBpm;
            existing.BestCleanBpm = progress.BestCleanBpm;
            existing.ConsecutiveCleanRuns = progress.ConsecutiveCleanRuns;
            existing.TotalCompletions = progress.TotalCompletions;
            existing.TotalPracticeSeconds = progress.TotalPracticeSeconds;
            existing.LastAssessment = progress.LastAssessment;
            existing.LastPracticedAtUtc = progress.LastPracticedAtUtc;
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
    }
}
