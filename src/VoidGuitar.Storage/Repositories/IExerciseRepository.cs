using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;

namespace VoidGuitar.Storage.Repositories;

/// <summary>
/// Repository for technical guitar exercises and user tempo/streak progress.
/// </summary>
public interface IExerciseRepository
{
    Task<IReadOnlyList<Exercise>> GetAllAsync(
        ExerciseCategory? category = null,
        CancellationToken cancellationToken = default);
    Task<Exercise?> GetByIdAsync(string exerciseId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ExerciseProgress>> GetProgressListAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<ExerciseProgress?> GetProgressAsync(Guid userId, string exerciseId, CancellationToken cancellationToken = default);
    Task UpsertProgressAsync(ExerciseProgress progress, CancellationToken cancellationToken = default);
}
