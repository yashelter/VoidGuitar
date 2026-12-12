using Microsoft.EntityFrameworkCore;
using VoidGuitar.Core.Entities;

namespace VoidGuitar.Storage.Repositories;

public sealed class TheoryRepository : ITheoryRepository
{
    private readonly VoidGuitarDbContext _dbContext;

    public TheoryRepository(VoidGuitarDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public async Task<IReadOnlyList<TheoryTopic>> GetTopicsAsync(CancellationToken cancellationToken = default) =>
        await _dbContext.TheoryTopics
            .AsNoTracking()
            .OrderBy(t => t.StageOrder)
            .ToListAsync(cancellationToken);

    public async Task<TheoryTopic?> GetTopicByIdAsync(string topicId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(topicId))
        {
            return null;
        }

        return await _dbContext.TheoryTopics
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == topicId, cancellationToken);
    }

    public async Task<IReadOnlyList<TheorySkill>> GetSkillsAsync(Guid userId, CancellationToken cancellationToken = default) =>
        await _dbContext.TheorySkills
            .AsNoTracking()
            .Where(s => s.UserId == userId)
            .OrderBy(s => s.TheoryTopicId)
            .ToListAsync(cancellationToken);

    public async Task<TheorySkill?> GetSkillAsync(
        Guid userId,
        string topicId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(topicId))
        {
            return null;
        }

        return await _dbContext.TheorySkills
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.UserId == userId && s.TheoryTopicId == topicId, cancellationToken);
    }

    public async Task UpsertSkillAsync(TheorySkill skill, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(skill);

        var existing = await _dbContext.TheorySkills
            .FirstOrDefaultAsync(s => s.UserId == skill.UserId && s.TheoryTopicId == skill.TheoryTopicId, cancellationToken);

        if (existing is null)
        {
            if (skill.Id == Guid.Empty)
            {
                skill.Id = Guid.NewGuid();
            }

            _dbContext.TheorySkills.Add(skill);
        }
        else
        {
            existing.Status = skill.Status;
            existing.MasteryScore = skill.MasteryScore;
            existing.TotalAttempts = skill.TotalAttempts;
            existing.CorrectAttempts = skill.CorrectAttempts;
            existing.AverageResponseTimeMs = skill.AverageResponseTimeMs;
            existing.RepetitionStage = skill.RepetitionStage;
            existing.CoveredItemsJson = skill.CoveredItemsJson;
            existing.EaseFactor = skill.EaseFactor;
            existing.IntervalDays = skill.IntervalDays;
            existing.LastPracticedAtUtc = skill.LastPracticedAtUtc;
            existing.NextReviewAtUtc = skill.NextReviewAtUtc;
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
    }
}
