using Microsoft.EntityFrameworkCore;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;

namespace VoidGuitar.Storage.Repositories;

public sealed class SongRepository : ISongRepository
{
    private readonly VoidGuitarDbContext _dbContext;

    public SongRepository(VoidGuitarDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public async Task<IReadOnlyList<Song>> GetSongsAsync(
        Guid userId,
        SongLearningStatus? status = null,
        string? search = null,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.Songs
            .AsNoTracking()
            .Include(s => s.Files)
            .Include(s => s.Sections)
            .Where(s => s.UserId == userId);

        if (status.HasValue)
        {
            query = query.Where(s => s.Status == status.Value);
        }

        var songs = await query
            .OrderByDescending(s => s.UpdatedAtUtc)
            .ThenBy(s => s.Title)
            .ToListAsync(cancellationToken);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            songs = songs
                .Where(s =>
                    s.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    s.Artist.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrWhiteSpace(s.Genre) && s.Genre.Contains(term, StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }

        foreach (var song in songs)
        {
            song.Sections = song.Sections.OrderBy(sec => sec.StartBar).ToList();
        }

        return songs;
    }

    public async Task<Song?> GetByIdAsync(Guid songId, CancellationToken cancellationToken = default)
    {
        var song = await _dbContext.Songs
            .AsNoTracking()
            .Include(s => s.Files)
            .Include(s => s.Sections)
            .FirstOrDefaultAsync(s => s.Id == songId, cancellationToken);

        if (song is not null)
        {
            song.Sections = song.Sections.OrderBy(sec => sec.StartBar).ToList();
        }

        return song;
    }

    public Task<Song> UpsertSongAsync(Song song, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(song);
        song.UpdatedAtUtc = DateTimeOffset.UtcNow;
        return MergeSongAsync(song, cancellationToken);
    }

    public async Task<Song> MergeSongAsync(Song song, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(song);

        if (song.Id == Guid.Empty)
        {
            song.Id = Guid.NewGuid();
        }

        var now = DateTimeOffset.UtcNow;
        if (song.CreatedAtUtc == default)
        {
            song.CreatedAtUtc = now;
        }
        if (song.UpdatedAtUtc == default)
        {
            song.UpdatedAtUtc = now;
        }

        foreach (var file in song.Files)
        {
            if (file.Id == Guid.Empty)
            {
                file.Id = Guid.NewGuid();
            }
            file.SongId = song.Id;
        }

        foreach (var section in song.Sections)
        {
            if (section.Id == Guid.Empty)
            {
                section.Id = Guid.NewGuid();
            }
            section.SongId = song.Id;
        }

        var existing = await _dbContext.Songs
            .Include(s => s.Files)
            .Include(s => s.Sections)
            .FirstOrDefaultAsync(s => s.Id == song.Id, cancellationToken);

        if (existing is null)
        {
            _dbContext.Songs.Add(song);
            await _dbContext.SaveChangesAsync(cancellationToken);
            return song;
        }

        if (existing.UserId != song.UserId)
        {
            throw new InvalidDataException("Song belongs to another user.");
        }
        if (existing.UpdatedAtUtc > song.UpdatedAtUtc)
        {
            return existing;
        }

        existing.Title = song.Title;
        existing.Artist = song.Artist;
        existing.Genre = song.Genre;
        existing.CoverImagePath = song.CoverImagePath;
        existing.OriginalBpm = song.OriginalBpm;
        existing.CurrentPracticeBpm = song.CurrentPracticeBpm;
        existing.TuningId = song.TuningId;
        existing.CapoFret = song.CapoFret;
        existing.Difficulty = song.Difficulty;
        existing.Status = song.Status;
        existing.ChordSymbols = [.. song.ChordSymbols];
        existing.Notes = song.Notes;
        existing.Repertoire = song.Repertoire;
        existing.ExternalUrl = song.ExternalUrl;
        existing.IsBuiltInDemo = song.IsBuiltInDemo;
        existing.UpdatedAtUtc = song.UpdatedAtUtc;

        SyncChildFiles(existing, song.Files);
        SyncChildSections(existing, song.Sections);

        await _dbContext.SaveChangesAsync(cancellationToken);
        return existing;
    }

    public async Task<bool> UpdateStatusAsync(
        Guid songId,
        SongLearningStatus status,
        CancellationToken cancellationToken = default)
    {
        var song = await _dbContext.Songs.FirstOrDefaultAsync(s => s.Id == songId, cancellationToken);
        if (song is null)
        {
            return false;
        }

        song.Status = status;
        song.UpdatedAtUtc = DateTimeOffset.UtcNow;

        var progress = await _dbContext.SongProgresses
            .FirstOrDefaultAsync(p => p.UserId == song.UserId && p.SongId == songId, cancellationToken);

        if (progress is not null)
        {
            progress.Status = status;
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public Task<bool> DeleteSongAsync(Guid songId, CancellationToken cancellationToken = default) =>
        DeleteSongAsync(null, songId, cancellationToken);

    public Task<bool> ApplyRemoteDeletionAsync(Guid userId, Guid songId, CancellationToken cancellationToken = default) =>
        DeleteSongAsync(userId, songId, cancellationToken);

    private async Task<bool> DeleteSongAsync(Guid? remoteUserId, Guid songId, CancellationToken cancellationToken)
    {
        var song = await _dbContext.Songs.FirstOrDefaultAsync(s => s.Id == songId, cancellationToken);
        if (song is null)
        {
            return false;
        }

        if (remoteUserId.HasValue && song.UserId != remoteUserId)
        {
            return false;
        }
        if (!remoteUserId.HasValue)
        {
            _dbContext.DeletedSongs.Add(new DeletedSong { Id = song.Id, UserId = song.UserId });
        }
        _dbContext.Songs.Remove(song);

        var progressRows = await _dbContext.SongProgresses
            .Where(p => p.SongId == songId)
            .ToListAsync(cancellationToken);
        if (progressRows.Count > 0)
        {
            _dbContext.SongProgresses.RemoveRange(progressRows);
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<SongSection> UpsertSectionAsync(SongSection section, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(section);

        if (section.Id == Guid.Empty)
        {
            section.Id = Guid.NewGuid();
        }

        await TouchSongAsync(section.SongId, cancellationToken);
        var existing = await _dbContext.SongSections
            .FirstOrDefaultAsync(s => s.Id == section.Id, cancellationToken);

        if (existing is null)
        {
            _dbContext.SongSections.Add(section);
            await _dbContext.SaveChangesAsync(cancellationToken);
            return section;
        }

        existing.Name = section.Name;
        existing.Kind = section.Kind;
        existing.StartBar = section.StartBar;
        existing.EndBar = section.EndBar;
        existing.CurrentBpm = section.CurrentBpm;
        existing.TargetBpm = section.TargetBpm;
        existing.MasteryScore = section.MasteryScore;
        existing.ChordSymbols = [.. section.ChordSymbols];
        existing.LastPracticedAtUtc = section.LastPracticedAtUtc;

        await _dbContext.SaveChangesAsync(cancellationToken);
        return existing;
    }

    public async Task<bool> DeleteSectionAsync(Guid sectionId, CancellationToken cancellationToken = default)
    {
        var existing = await _dbContext.SongSections
            .FirstOrDefaultAsync(s => s.Id == sectionId, cancellationToken);

        if (existing is null)
        {
            return false;
        }

        await TouchSongAsync(existing.SongId, cancellationToken);
        _dbContext.SongSections.Remove(existing);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<SongFile> AddSongFileAsync(SongFile file, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(file);

        if (file.Id == Guid.Empty)
        {
            file.Id = Guid.NewGuid();
        }

        if (file.ImportedAtUtc == default)
        {
            file.ImportedAtUtc = DateTimeOffset.UtcNow;
        }

        await TouchSongAsync(file.SongId, cancellationToken);
        _dbContext.SongFiles.Add(file);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return file;
    }

    private async Task TouchSongAsync(Guid songId, CancellationToken cancellationToken)
    {
        Song song = await _dbContext.Songs.SingleAsync(row => row.Id == songId, cancellationToken);
        song.UpdatedAtUtc = DateTimeOffset.UtcNow;
    }

    public async Task<IReadOnlyList<SongProgress>> GetProgressListAsync(
        Guid userId,
        CancellationToken cancellationToken = default) =>
        await _dbContext.SongProgresses
            .AsNoTracking()
            .Where(p => p.UserId == userId)
            .OrderByDescending(p => p.LastPracticedAtUtc)
            .ToListAsync(cancellationToken);

    public async Task<SongProgress?> GetProgressAsync(
        Guid userId,
        Guid songId,
        CancellationToken cancellationToken = default) =>
        await _dbContext.SongProgresses
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.UserId == userId && p.SongId == songId, cancellationToken);

    public async Task UpsertProgressAsync(SongProgress progress, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(progress);

        var existing = await _dbContext.SongProgresses
            .FirstOrDefaultAsync(p => p.UserId == progress.UserId && p.SongId == progress.SongId, cancellationToken);

        if (existing is null)
        {
            if (progress.Id == Guid.Empty)
            {
                progress.Id = Guid.NewGuid();
            }

            _dbContext.SongProgresses.Add(progress);
        }
        else
        {
            existing.Status = progress.Status;
            existing.CurrentTempoPercent = progress.CurrentTempoPercent;
            existing.BestTempoPercent = progress.BestTempoPercent;
            existing.TotalPracticeSeconds = progress.TotalPracticeSeconds;
            existing.PlaythroughCount = progress.PlaythroughCount;
            existing.LastPracticedAtUtc = progress.LastPracticedAtUtc;
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    private void SyncChildFiles(Song existing, List<SongFile> incomingFiles)
    {
        var incomingIds = incomingFiles.Select(f => f.Id).ToHashSet();
        var toRemove = existing.Files.Where(f => !incomingIds.Contains(f.Id)).ToList();
        _dbContext.SongFiles.RemoveRange(toRemove);

        foreach (var file in incomingFiles)
        {
            var current = existing.Files.FirstOrDefault(f => f.Id == file.Id);
            if (current is null)
            {
                existing.Files.Add(file);
                _dbContext.Entry(file).State = EntityState.Added;
            }
            else
            {
                current.FileName = file.FileName;
                current.FileExtension = file.FileExtension;
                if (!string.IsNullOrEmpty(file.StoragePath))
                {
                    current.StoragePath = file.StoragePath;
                }
                current.FileSizeBytes = file.FileSizeBytes;
                current.ContentHashSha256 = file.ContentHashSha256;
                current.DetectedTempoBpm = file.DetectedTempoBpm;
                current.DetectedTimeSignature = file.DetectedTimeSignature;
                current.TotalBars = file.TotalBars;
                current.TrackCount = file.TrackCount;
                current.ImportedAtUtc = file.ImportedAtUtc;
            }
        }
    }

    private void SyncChildSections(Song existing, List<SongSection> incomingSections)
    {
        var incomingIds = incomingSections.Select(s => s.Id).ToHashSet();
        var toRemove = existing.Sections.Where(s => !incomingIds.Contains(s.Id)).ToList();
        _dbContext.SongSections.RemoveRange(toRemove);

        foreach (var section in incomingSections)
        {
            var current = existing.Sections.FirstOrDefault(s => s.Id == section.Id);
            if (current is null)
            {
                existing.Sections.Add(section);
                _dbContext.Entry(section).State = EntityState.Added;
            }
            else
            {
                current.Name = section.Name;
                current.Kind = section.Kind;
                current.StartBar = section.StartBar;
                current.EndBar = section.EndBar;
                current.CurrentBpm = section.CurrentBpm;
                current.TargetBpm = section.TargetBpm;
                current.MasteryScore = section.MasteryScore;
                current.ChordSymbols = [.. section.ChordSymbols];
                current.LastPracticedAtUtc = section.LastPracticedAtUtc;
            }
        }
    }
}
