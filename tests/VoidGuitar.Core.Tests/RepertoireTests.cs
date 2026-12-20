using VoidGuitar.Core.Training;
using VoidGuitar.Core.Entities;

namespace VoidGuitar.Core.Tests;

public sealed class RepertoireTests
{
    [Theory]
    [InlineData(0, 82)]
    [InlineData(1, 33)]
    public void ArrangementCoversEveryBarAndAdaptsToPractice(int index, int bars)
    {
        Song song = new() { Id = Guid.NewGuid(), CurrentPracticeBpm = 80, OriginalBpm = 100 };
        RepertoireGoal goal = RepertoireGoal.StarterSet[index];
        Repertoire.BindArrangement(song, goal, bars, DateTimeOffset.UnixEpoch);
        Assert.Equal(Enumerable.Range(1, bars), song.Sections.SelectMany(section =>
            Enumerable.Range(section.StartBar, section.EndBar - section.StartBar + 1)));
        song.Repertoire = song.Repertoire! with { SectionId = song.Sections[1].Id };
        SongSection focus = Assert.IsType<SongSection>(Repertoire.Focus(song));
        PhrasePracticeState phrase = PhrasePracticeState.Create(focus.StartBar, focus.EndBar, focus.CurrentBpm, focus.TargetBpm, bars);
        Assert.Equal((4, 5), (phrase.Junction(bars).Start, phrase.Junction(bars).End));
        Assert.Equal(9, phrase.Next(bars).Start);
        Assert.Equal(85, phrase.Report(true).Report(true).Report(true).Bpm);
        Assert.Equal(75, phrase.Report(true).Report(false).Bpm);
        PracticePlan plan = RepertoireWorkout.Create(Guid.NewGuid(), [song], 80);
        Assert.Contains(plan.Blocks, block => block.Title == goal.Title && block.TargetSongSectionId == focus.Id);
    }

    [Fact]
    public void ProgramCountsOnlyTheSelectedVersionAndLatestConfirmedTake()
    {
        DateTimeOffset start = DateTimeOffset.UnixEpoch;
        Song first = new() { Repertoire = new RepertoireEntry("Pacific Rim", start, new(7), PerformanceSeconds: 100) };
        Song selected = new() { Repertoire = new RepertoireEntry("Pacific Rim", start.AddDays(1), new(7), PerformanceSeconds: 80) };
        Song review = new() { Repertoire = new RepertoireEntry("Never Fade Away", start, new(6, start), PerformanceSeconds: 200) };
        RepertoireSummary result = Repertoire.Summarize([first, review, selected]);
        Assert.Equal(1, result.Ready);
        Assert.Equal(TimeSpan.FromSeconds(80), result.Duration);
        Assert.Same(review, Assert.Single(result.Reviews));
    }

    [Theory]
    [InlineData(80, 5, 10, 25, 5, 25, 10)]
    [InlineData(20, 2, 3, 6, 6, 3)]
    public void WorkoutFitsSelectedDuration(int minutes, params int[] expected)
    {
        Guid user = Guid.NewGuid();
        PracticePlan plan = RepertoireWorkout.Create(user, [], minutes);
        Assert.Equal(expected, plan.Blocks.Select(block => block.DurationMinutes));
        Assert.Equal(minutes, plan.Blocks.Sum(block => block.DurationMinutes));
        Assert.All(RepertoireGoal.StarterSet, goal => Assert.Contains(plan.Blocks, block => block.Title == goal.Title));
    }

    [Fact]
    public void ReviewRequiresSevenFullDaysAfterPlayingFromMemory()
    {
        DateTimeOffset start = DateTimeOffset.UnixEpoch;
        RepertoireProgress first = new();
        RepertoireProgress second = new();
        foreach (RepertoireGoal goal in RepertoireGoal.StarterSet)
        {
            Assert.Equal(RepertoireProgress.STEP_COUNT, goal.Steps.Count);
        }

        for (int step = 1; step < RepertoireProgress.STEP_COUNT; step++)
        {
            first = first.Advance(start);
        }

        Assert.Equal(0, second.Completed);
        Assert.False(first.Advance(start.AddDays(7).AddTicks(-1)).Ready);
        RepertoireProgress ready = first.Advance(start.AddDays(7));
        Assert.True(ready.Ready);
        Assert.Equal(ready, ready.Advance(start.AddDays(8)));
        Assert.Equal(first, ready.Undo());
        Assert.Null(first.Undo().ReviewAt);
        Assert.Equal(start.AddDays(8), first.Undo().Advance(start.AddDays(1)).ReviewAt);
        Assert.Equal(second, second.Undo());
    }
}
