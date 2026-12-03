using VoidGuitar.Core.Entities;

namespace VoidGuitar.Storage.Repositories;

/// <summary>
/// Repository for the 9-stage music theory curriculum and per-topic learner skill state.
/// </summary>
public interface ITheoryRepository
{
    Task<IReadOnlyList<TheoryTopic>> GetTopicsAsync(CancellationToken cancellationToken = default);
    Task<TheoryTopic?> GetTopicByIdAsync(string topicId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TheorySkill>> GetSkillsAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<TheorySkill?> GetSkillAsync(Guid userId, string topicId, CancellationToken cancellationToken = default);
    Task UpsertSkillAsync(TheorySkill skill, CancellationToken cancellationToken = default);
}
