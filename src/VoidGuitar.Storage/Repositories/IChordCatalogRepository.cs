using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;

namespace VoidGuitar.Storage.Repositories;

/// <summary>
/// Repository for chord catalog items, fingering shapes, and per-chord / transition skill profiles.
/// </summary>
public interface IChordCatalogRepository
{
    Task<IReadOnlyList<Chord>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<Chord?> GetByIdAsync(string chordId, CancellationToken cancellationToken = default);
    Task<Chord?> GetBySymbolAsync(string symbol, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Chord>> SearchAsync(
        string? query = null,
        ChordType? type = null,
        int? maxDifficulty = null,
        CancellationToken cancellationToken = default);
    Task UpsertCustomChordAsync(Chord chord, CancellationToken cancellationToken = default);
    Task<bool> DeleteCustomChordAsync(string chordId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ChordSkill>> GetSkillsAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<ChordSkill?> GetSkillAsync(Guid userId, string chordId, CancellationToken cancellationToken = default);
    Task UpsertSkillAsync(ChordSkill skill, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TransitionSample>> GetTransitionSamplesAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ChordTransitionSkill>> GetTransitionSkillsAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<ChordTransitionSkill?> GetTransitionSkillAsync(
        Guid userId,
        string fromChordId,
        string toChordId,
        CancellationToken cancellationToken = default);
    Task UpsertTransitionSkillAsync(ChordTransitionSkill skill, CancellationToken cancellationToken = default);
}
