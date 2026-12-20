using VoidGuitar.Core.Entities;

namespace VoidGuitar.Core.Training;

public static class Repertoire
{
    private const int PHRASE_LENGTH = 4;

    public static void BindArrangement(Song song, RepertoireGoal goal, int bars, DateTimeOffset now)
    {
        song.Repertoire = Select(song, goal.Title, now) with { Instrument = goal.Instrument };
        for (int start = 1; start <= bars; start += PHRASE_LENGTH)
        {
            song.Sections.Add(new SongSection
            {
                Id = Guid.NewGuid(),
                SongId = song.Id,
                Name = $"Фраза {song.Sections.Count + 1}",
                StartBar = start,
                EndBar = Math.Min(start + PHRASE_LENGTH - 1, bars),
                CurrentBpm = song.CurrentPracticeBpm,
                TargetBpm = song.OriginalBpm
            });
        }
    }

    public static IReadOnlyList<Song> Active(IEnumerable<Song> songs) =>
        songs.Where(song => song.Repertoire is not null)
            .GroupBy(song => song.Repertoire!.Goal, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderByDescending(song => song.Repertoire!.SelectedAt)
                .ThenBy(song => song.Id).First()).ToList();

    public static Song? Selected(IEnumerable<Song> songs, string goal) =>
        Active(songs).FirstOrDefault(song => song.Repertoire!.Goal == goal);

    public static RepertoireSummary Summarize(IEnumerable<Song> songs)
    {
        IReadOnlyList<Song> active = Active(songs);
        List<Song> ready = active.Where(song => song.Repertoire!.Progress.Ready).ToList();
        return new RepertoireSummary(ready.Count,
            TimeSpan.FromSeconds(ready.Sum(song => (long)Math.Max(0, song.Repertoire!.PerformanceSeconds))),
            active.Where(song => song.Repertoire!.Progress.ReviewAt.HasValue)
                .OrderBy(song => song.Repertoire!.Progress.ReviewAt).ToList());
    }

    public static RepertoireEntry Select(Song song, string goal, DateTimeOffset now) =>
        song.Repertoire is { } entry && entry.Goal == goal
            ? entry with { SelectedAt = now }
            : new RepertoireEntry(goal, now, new RepertoireProgress());

    public static SongSection? Focus(Song song) =>
        song.Sections.FirstOrDefault(section => section.Id == song.Repertoire?.SectionId)
        ?? song.Sections.OrderBy(section => section.MasteryScore).ThenBy(section => section.StartBar).FirstOrDefault();
}

public sealed record RepertoireSummary(int Ready, TimeSpan Duration, IReadOnlyList<Song> Reviews);
