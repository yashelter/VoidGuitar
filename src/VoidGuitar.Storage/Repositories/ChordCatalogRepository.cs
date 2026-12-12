using VoidGuitar.Core.Catalogs;
using Microsoft.EntityFrameworkCore;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;

namespace VoidGuitar.Storage.Repositories;

public sealed class ChordCatalogRepository : IChordCatalogRepository
{
    private readonly VoidGuitarDbContext _dbContext;

    public ChordCatalogRepository(VoidGuitarDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public async Task<IReadOnlyList<Chord>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var chords = await _dbContext.Chords
            .AsNoTracking()
            .Include(c => c.Shapes)
            .OrderBy(c => c.SortOrder)
            .ThenBy(c => c.Symbol)
            .ToListAsync(cancellationToken);

        foreach (var chord in chords)
        {
            chord.Shapes = chord.Shapes.OrderBy(s => s.VariantIndex).ToList();
        }

        return chords;
    }

    public async Task<Chord?> GetByIdAsync(string chordId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(chordId))
        {
            return null;
        }

        string normalized = DefaultChordCatalog.NormalizeSymbol(chordId);
        var chord = await _dbContext.Chords
            .AsNoTracking()
            .Include(c => c.Shapes)
            .FirstOrDefaultAsync(c => c.Id == normalized, cancellationToken);

        if (chord is null)
        {
            chord = (await _dbContext.Chords
                    .AsNoTracking()
                    .Include(c => c.Shapes)
                    .ToListAsync(cancellationToken))
                .FirstOrDefault(c => string.Equals(c.Id, normalized, StringComparison.OrdinalIgnoreCase));
        }

        if (chord is not null)
        {
            chord.Shapes = chord.Shapes.OrderBy(s => s.VariantIndex).ToList();
        }

        return chord;
    }

    public async Task<Chord?> GetBySymbolAsync(string symbol, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(symbol))
        {
            return null;
        }

        string normalized = DefaultChordCatalog.NormalizeSymbol(symbol);
        var chord = await _dbContext.Chords
            .AsNoTracking()
            .Include(c => c.Shapes)
            .FirstOrDefaultAsync(c => c.Symbol == normalized, cancellationToken);

        if (chord is null)
        {
            chord = (await _dbContext.Chords
                    .AsNoTracking()
                    .Include(c => c.Shapes)
                    .ToListAsync(cancellationToken))
                .FirstOrDefault(c => string.Equals(c.Symbol, normalized, StringComparison.OrdinalIgnoreCase));
        }

        if (chord is not null)
        {
            chord.Shapes = chord.Shapes.OrderBy(s => s.VariantIndex).ToList();
        }

        return chord;
    }

    public async Task<IReadOnlyList<Chord>> SearchAsync(
        string? query = null,
        ChordType? type = null,
        int? maxDifficulty = null,
        CancellationToken cancellationToken = default)
    {
        var chordsQuery = _dbContext.Chords
            .AsNoTracking()
            .Include(c => c.Shapes)
            .AsQueryable();

        if (type.HasValue)
        {
            chordsQuery = chordsQuery.Where(c => c.Type == type.Value);
        }

        if (maxDifficulty.HasValue)
        {
            chordsQuery = chordsQuery.Where(c => c.Difficulty <= maxDifficulty.Value);
        }

        var results = await chordsQuery
            .OrderBy(c => c.SortOrder)
            .ThenBy(c => c.Symbol)
            .ToListAsync(cancellationToken);

        if (!string.IsNullOrWhiteSpace(query))
        {
            var term = query.Trim();
            results = results
                .Where(c =>
                    c.Symbol.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    c.RussianName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    c.EnglishName.Contains(term, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        foreach (var chord in results)
        {
            chord.Shapes = chord.Shapes.OrderBy(s => s.VariantIndex).ToList();
        }

        return results;
    }

    public async Task UpsertCustomChordAsync(Chord chord, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chord);
        if (string.IsNullOrWhiteSpace(chord.Id))
        {
            chord.Id = string.IsNullOrWhiteSpace(chord.Symbol) ? Guid.NewGuid().ToString("N") : chord.Symbol.Trim();
        }

        chord.IsCustom = true;
        chord.UserId ??= StorageDefaults.DefaultLocalUserId;
        foreach (var shape in chord.Shapes)
        {
            shape.ChordId = chord.Id;
            if (string.IsNullOrWhiteSpace(shape.Id))
            {
                shape.Id = $"{chord.Id}-shape-{shape.VariantIndex}-{Guid.NewGuid():N}";
            }
        }

        var existing = await _dbContext.Chords
            .Include(c => c.Shapes)
            .FirstOrDefaultAsync(c => c.Id == chord.Id, cancellationToken);

        if (existing is null)
        {
            _dbContext.Chords.Add(chord);
        }
        else
        {
            if (!existing.IsCustom || existing.UserId != chord.UserId)
            {
                throw new InvalidDataException("Chord identifier belongs to another profile or the built-in catalog.");
            }
            existing.UpdatedAtUtc = DateTimeOffset.UtcNow;
            existing.Symbol = chord.Symbol;
            existing.RussianName = chord.RussianName;
            existing.EnglishName = chord.EnglishName;
            existing.Type = chord.Type;
            existing.RootNote = chord.RootNote;
            existing.Notes = [.. chord.Notes];
            existing.IntervalFormula = [.. chord.IntervalFormula];
            existing.Difficulty = chord.Difficulty;
            existing.IsCustom = true;
            existing.SortOrder = chord.SortOrder;

            var incomingIds = chord.Shapes.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
            var toRemove = existing.Shapes.Where(s => !incomingIds.Contains(s.Id)).ToList();
            _dbContext.ChordShapes.RemoveRange(toRemove);

            foreach (var shape in chord.Shapes)
            {
                var existingShape = existing.Shapes.FirstOrDefault(s => s.Id == shape.Id);
                if (existingShape is null)
                {
                    existing.Shapes.Add(shape);
                }
                else
                {
                    existingShape.Name = shape.Name;
                    existingShape.VariantIndex = shape.VariantIndex;
                    existingShape.StartingFret = shape.StartingFret;
                    existingShape.IsBarre = shape.IsBarre;
                    existingShape.Difficulty = shape.Difficulty;
                    existingShape.Positions = [.. shape.Positions];
                    existingShape.Barres = [.. shape.Barres];
                }
            }
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> DeleteCustomChordAsync(string chordId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(chordId))
        {
            return false;
        }

        var existing = await _dbContext.Chords
            .FirstOrDefaultAsync(c => c.Id == chordId && c.IsCustom, cancellationToken);

        if (existing is null)
        {
            return false;
        }

        _dbContext.Chords.Remove(existing);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<IReadOnlyList<ChordSkill>> GetSkillsAsync(Guid userId, CancellationToken cancellationToken = default) =>
        await _dbContext.ChordSkills
            .AsNoTracking()
            .Where(s => s.UserId == userId)
            .OrderBy(s => s.ChordId)
            .ToListAsync(cancellationToken);

    public async Task<ChordSkill?> GetSkillAsync(Guid userId, string chordId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(chordId))
        {
            return null;
        }

        return await _dbContext.ChordSkills
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.UserId == userId && s.ChordId == chordId, cancellationToken);
    }

    public async Task UpsertSkillAsync(ChordSkill skill, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(skill);

        var existing = await _dbContext.ChordSkills
            .FirstOrDefaultAsync(s => s.UserId == skill.UserId && s.ChordId == skill.ChordId, cancellationToken);

        if (existing is null)
        {
            if (skill.Id == Guid.Empty)
            {
                skill.Id = Guid.NewGuid();
            }

            _dbContext.ChordSkills.Add(skill);
        }
        else
        {
            existing.MasteredAtUtc = skill.MasteredAtUtc;
            existing.SymbolKnowledge = skill.SymbolKnowledge;
            existing.RussianNameKnowledge = skill.RussianNameKnowledge;
            existing.ShapeRecognition = skill.ShapeRecognition;
            existing.ShapeRecall = skill.ShapeRecall;
            existing.AudioExecution = skill.AudioExecution;
            existing.AverageResponseTimeMs = skill.AverageResponseTimeMs;
            existing.TotalAttempts = skill.TotalAttempts;
            existing.CorrectAttempts = skill.CorrectAttempts;
            existing.ConsecutiveSuccesses = skill.ConsecutiveSuccesses;
            existing.RepetitionStage = skill.RepetitionStage;
            existing.EaseFactor = skill.EaseFactor;
            existing.IntervalDays = skill.IntervalDays;
            existing.IsExcluded = skill.IsExcluded;
            existing.ManualPriority = skill.ManualPriority;
            existing.LastPracticedAtUtc = skill.LastPracticedAtUtc;
            existing.NextReviewAtUtc = skill.NextReviewAtUtc;
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<TransitionSample>> GetTransitionSamplesAsync(Guid userId, CancellationToken cancellationToken = default) =>
        await _dbContext.PracticeAttempts.AsNoTracking()
            .Where(a => a.UserId == userId && a.Outcome == AttemptOutcome.Correct &&
                        a.FromChordId != null && a.ToChordId != null && a.TransitionTimeMs != null)
            .Select(a => new TransitionSample(a.FromChordId!, a.ToChordId!, a.TransitionTimeMs!.Value))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ChordTransitionSkill>> GetTransitionSkillsAsync(
        Guid userId,
        CancellationToken cancellationToken = default) =>
        await _dbContext.ChordTransitionSkills
            .AsNoTracking()
            .Where(t => t.UserId == userId)
            .OrderBy(t => t.FromChordId)
            .ThenBy(t => t.ToChordId)
            .ToListAsync(cancellationToken);

    public async Task<ChordTransitionSkill?> GetTransitionSkillAsync(
        Guid userId,
        string fromChordId,
        string toChordId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(fromChordId) || string.IsNullOrWhiteSpace(toChordId))
        {
            return null;
        }

        return await _dbContext.ChordTransitionSkills
            .AsNoTracking()
            .FirstOrDefaultAsync(
                t => t.UserId == userId && t.FromChordId == fromChordId && t.ToChordId == toChordId,
                cancellationToken);
    }

    public async Task UpsertTransitionSkillAsync(
        ChordTransitionSkill skill,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(skill);

        var existing = await _dbContext.ChordTransitionSkills
            .FirstOrDefaultAsync(
                t => t.UserId == skill.UserId &&
                     t.FromChordId == skill.FromChordId &&
                     t.ToChordId == skill.ToChordId,
                cancellationToken);

        if (existing is null)
        {
            if (skill.Id == Guid.Empty)
            {
                skill.Id = Guid.NewGuid();
            }

            _dbContext.ChordTransitionSkills.Add(skill);
        }
        else
        {
            existing.TotalAttempts = skill.TotalAttempts;
            existing.SuccessfulAttempts = skill.SuccessfulAttempts;
            existing.AudioVerifiedAttempts = skill.AudioVerifiedAttempts;
            existing.MedianTransitionTimeMs = skill.MedianTransitionTimeMs;
            existing.BestTransitionTimeMs = skill.BestTransitionTimeMs;
            existing.LastTransitionTimeMs = skill.LastTransitionTimeMs;
            existing.MaxCleanBpm = skill.MaxCleanBpm;
            existing.CurrentWorkingBpm = skill.CurrentWorkingBpm;
            existing.RepetitionStage = skill.RepetitionStage;
            existing.EaseFactor = skill.EaseFactor;
            existing.IntervalDays = skill.IntervalDays;
            existing.LastPracticedAtUtc = skill.LastPracticedAtUtc;
            existing.NextReviewAtUtc = skill.NextReviewAtUtc;
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
    }
}
