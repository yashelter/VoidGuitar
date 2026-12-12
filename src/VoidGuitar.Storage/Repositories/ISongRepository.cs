using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;

namespace VoidGuitar.Storage.Repositories;

/// <summary>
/// Repository for the learner's song library, attached tablatures, A-B loop sections, and song progress.
/// </summary>
public interface ISongRepository
{
    Task<IReadOnlyList<Song>> GetSongsAsync(
        Guid userId,
        SongLearningStatus? status = null,
        string? search = null,
        CancellationToken cancellationToken = default);
    Task<Song?> GetByIdAsync(Guid songId, CancellationToken cancellationToken = default);
    Task<Song> UpsertSongAsync(Song song, CancellationToken cancellationToken = default);
    Task<Song> MergeSongAsync(Song song, CancellationToken cancellationToken = default);
    Task<bool> UpdateStatusAsync(Guid songId, SongLearningStatus status, CancellationToken cancellationToken = default);
    Task<bool> DeleteSongAsync(Guid songId, CancellationToken cancellationToken = default);
    Task<bool> ApplyRemoteDeletionAsync(Guid userId, Guid songId, CancellationToken cancellationToken = default);

    Task<SongSection> UpsertSectionAsync(SongSection section, CancellationToken cancellationToken = default);
    Task<bool> DeleteSectionAsync(Guid sectionId, CancellationToken cancellationToken = default);
    Task<SongFile> AddSongFileAsync(SongFile file, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SongProgress>> GetProgressListAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<SongProgress?> GetProgressAsync(Guid userId, Guid songId, CancellationToken cancellationToken = default);
    Task UpsertProgressAsync(SongProgress progress, CancellationToken cancellationToken = default);
}
