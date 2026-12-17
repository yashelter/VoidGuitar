using Microsoft.Extensions.DependencyInjection;
using VoidGuitar.Core.Catalogs;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Music;
using VoidGuitar.Core.Enums;
using VoidGuitar.Storage;
using VoidGuitar.Storage.Repositories;

namespace VoidGuitar.UI.State;

/// <summary>
/// Scoped UI data coordinator wrapping optional <see cref="VoidGuitar.Storage"/> repositories
/// with one-time <see cref="DatabaseInitializer"/> bootstrapping and catalog fallbacks.
/// </summary>
public sealed class UiDataAccessService
{
    private readonly DatabaseInitializer? _initializer;
    private readonly IChordCatalogRepository? _chordRepo;
    private readonly ITheoryRepository? _theoryRepo;
    private readonly IExerciseRepository? _exerciseRepo;
    private readonly ISettingsRepository? _settingsRepo;
    private readonly IPracticeRepository? _practiceRepo;
    private readonly ISongRepository? _songRepo;
    private readonly SemaphoreSlim _initLock = new(1, 1);

    private bool _initialized;
    private Guid _activeUserId = StorageDefaults.DefaultLocalUserId;

    public UiDataAccessService(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _initializer = services.GetService<DatabaseInitializer>();
        _chordRepo = services.GetService<IChordCatalogRepository>();
        _theoryRepo = services.GetService<ITheoryRepository>();
        _exerciseRepo = services.GetService<IExerciseRepository>();
        _settingsRepo = services.GetService<ISettingsRepository>();
        _practiceRepo = services.GetService<IPracticeRepository>();
        _songRepo = services.GetService<ISongRepository>();
    }

    public bool HasStorage => _practiceRepo is not null;

    public async Task<Guid> EnsureInitializedAsync(CancellationToken cancellationToken = default)
    {
        if (_initialized)
        {
            return _activeUserId;
        }

        await _initLock.WaitAsync(cancellationToken);
        try
        {
            if (_initialized)
            {
                return _activeUserId;
            }

            if (_initializer is not null)
            {
                await _initializer.EnsureInitializedAsync(cancellationToken);
            }

            if (_settingsRepo is not null)
            {
                var user = await _settingsRepo.GetDefaultUserAsync(cancellationToken);
                _activeUserId = user.Id;
            }

            _initialized = true;
            return _activeUserId;
        }
        finally
        {
            _initLock.Release();
        }
    }

    public async Task<Tuning> ResolveTuningAsync(string? id, CancellationToken cancellationToken = default)
    {
        if (_settingsRepo is not null && id?.StartsWith("custom-", StringComparison.OrdinalIgnoreCase) == true)
        {
            Guid userId = await EnsureInitializedAsync(cancellationToken);
            IReadOnlyList<Tuning> tunings = await _settingsRepo.GetCustomTuningsAsync(userId, cancellationToken);
            return tunings.FirstOrDefault(tuning => tuning.Id == id) ?? Tuning.Standard;
        }

        return Tuning.FindById(id);
    }

    public async Task<UserSettings> GetUserSettingsAsync(CancellationToken cancellationToken = default)
    {
        var userId = await EnsureInitializedAsync(cancellationToken);
        if (_settingsRepo is null)
        {
            return new UserSettings { UserId = userId };
        }

        return await _settingsRepo.GetUserSettingsAsync(userId, cancellationToken);
    }

    public async Task<UserSettings> SaveUserSettingsAsync(UserSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        await EnsureInitializedAsync(cancellationToken);
        if (_settingsRepo is null)
        {
            return settings;
        }

        return await _settingsRepo.SaveUserSettingsAsync(settings, cancellationToken);
    }

    public async Task<IReadOnlyList<Chord>> GetChordsAsync(CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        if (_chordRepo is null)
        {
            return DefaultChordCatalog.All;
        }

        var fromDb = await _chordRepo.GetAllAsync(cancellationToken);
        return fromDb.Count > 0 ? fromDb : DefaultChordCatalog.All;
    }

    public async Task<IReadOnlyList<ChordSkill>> GetChordSkillsAsync(CancellationToken cancellationToken = default)
    {
        var userId = await EnsureInitializedAsync(cancellationToken);
        return _chordRepo is not null
            ? await _chordRepo.GetSkillsAsync(userId, cancellationToken)
            : [];
    }

    public async Task<ChordTransitionSkill?> GetTransitionToReviewAsync(CancellationToken cancellationToken)
    {
        if (_chordRepo is null)
        {
            return null;
        }

        Guid userId = await EnsureInitializedAsync(cancellationToken);
        IReadOnlyList<ChordTransitionSkill> skills = await _chordRepo.GetTransitionSkillsAsync(userId, cancellationToken);
        return skills.Where(skill => skill.TotalAttempts > 0)
            .OrderBy(skill => skill.SuccessRate)
            .ThenBy(skill => skill.LastPracticedAtUtc)
            .FirstOrDefault();
    }

    public async Task UpsertChordSkillAsync(ChordSkill skill, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(skill);
        await EnsureInitializedAsync(cancellationToken);
        if (_chordRepo is not null)
        {
            await _chordRepo.UpsertSkillAsync(skill, cancellationToken);
        }
    }

    public async Task<IReadOnlyCollection<string>> GetActiveSongChordIdsAsync(CancellationToken cancellationToken = default)
    {
        var userId = await EnsureInitializedAsync(cancellationToken);
        if (_songRepo is null)
        {
            return [];
        }

        var songs = await _songRepo.GetSongsAsync(
            userId,
            SongLearningStatus.Learning,
            cancellationToken: cancellationToken);

        return songs
            .SelectMany(s => s.ChordSymbols)
            .Select(sym => DefaultChordCatalog.FindBySymbol(sym)?.Id ?? sym)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<IReadOnlyList<TheoryTopic>> GetTheoryTopicsAsync(CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        if (_theoryRepo is null)
        {
            return DefaultTheoryCatalog.All;
        }

        var topics = await _theoryRepo.GetTopicsAsync(cancellationToken);
        return topics.Count > 0 ? topics : DefaultTheoryCatalog.All;
    }

    public async Task<IReadOnlyList<TheorySkill>> GetTheorySkillsAsync(CancellationToken cancellationToken = default)
    {
        var userId = await EnsureInitializedAsync(cancellationToken);
        return _theoryRepo is not null
            ? await _theoryRepo.GetSkillsAsync(userId, cancellationToken)
            : [];
    }

    public async Task UpsertTheorySkillAsync(TheorySkill skill, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(skill);
        await EnsureInitializedAsync(cancellationToken);
        if (_theoryRepo is not null)
        {
            await _theoryRepo.UpsertSkillAsync(skill, cancellationToken);
        }
    }

    public async Task<IReadOnlyList<Exercise>> GetExercisesAsync(CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken);
        if (_exerciseRepo is null)
        {
            return DefaultExerciseCatalog.All;
        }

        var items = await _exerciseRepo.GetAllAsync(cancellationToken: cancellationToken);
        return items.Count > 0 ? items : DefaultExerciseCatalog.All;
    }

    public async Task<IReadOnlyList<ExerciseProgress>> GetExerciseProgressListAsync(CancellationToken cancellationToken = default)
    {
        var userId = await EnsureInitializedAsync(cancellationToken);
        return _exerciseRepo is not null
            ? await _exerciseRepo.GetProgressListAsync(userId, cancellationToken)
            : [];
    }

    public async Task UpsertExerciseProgressAsync(ExerciseProgress progress, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(progress);
        await EnsureInitializedAsync(cancellationToken);
        if (_exerciseRepo is not null)
        {
            await _exerciseRepo.UpsertProgressAsync(progress, cancellationToken);
        }
    }

    public async Task StartSessionAsync(PracticeSession session, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        await EnsureInitializedAsync(cancellationToken);
        if (_practiceRepo is not null)
        {
            await _practiceRepo.StartSessionAsync(session, cancellationToken);
        }
    }

    public async Task UpdateSessionAsync(PracticeSession session, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        await EnsureInitializedAsync(cancellationToken);
        if (_practiceRepo is not null)
        {
            await _practiceRepo.UpdateSessionAsync(session, cancellationToken);
        }
    }

    public async Task<bool> RecordAttemptAsync(PracticeAttempt attempt, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        await EnsureInitializedAsync(cancellationToken);
        if (_practiceRepo is null)
        {
            return false;
        }

        return await _practiceRepo.RecordAttemptAsync(attempt, cancellationToken);
    }
}
