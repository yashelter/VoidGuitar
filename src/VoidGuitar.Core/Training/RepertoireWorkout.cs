using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;

namespace VoidGuitar.Core.Training;

public static class RepertoireWorkout
{
    private const int FULL = 80;
    private const int SHORT = 20;
    public static IReadOnlyList<int> Durations { get; } = [FULL, SHORT];

    public static PracticePlan Create(Guid userId, IReadOnlyList<Song> songs, int minutes)
    {
        (int warmup, int technique, int piece, int rest, int memory) = minutes switch
        {
            FULL => (5, 10, 25, 5, 10),
            SHORT => (2, 3, 6, 0, 3),
            _ => throw new ArgumentOutOfRangeException(nameof(minutes))
        };
        PracticePlan plan = new() { UserId = userId, PlannedDurationMinutes = minutes };
        IReadOnlyList<RepertoireGoal> goals = RepertoireGoal.StarterSet;
        Song? hardest = goals.Select(goal => Repertoire.Selected(songs, goal.Title))
            .OfType<Song>().OrderBy(song => Repertoire.Focus(song)?.MasteryScore ?? double.MaxValue).FirstOrDefault();
        SongSection? focus = hardest is null ? null : Repertoire.Focus(hardest);

        Add("Разминка", "Сыграй хроматическую последовательность 1–2–3–4 на каждой струне без напряжения.", warmup);
        Add("Техника перехода", focus is null ? goals[0].Join :
            $"{hardest!.Title} · {focus.Name}. Соедини такты {Math.Max(1, focus.StartBar - 1)}–{focus.StartBar} трижды без паузы.", technique, hardest);
        foreach (RepertoireGoal goal in goals)
        {
            if (goal != goals[0] && rest > 0)
            {
                Add("Перерыв", "Отложи гитару и дай рукам отдохнуть.", rest);
            }

            Song? song = Repertoire.Selected(songs, goal.Title);
            int step = song?.Repertoire?.Progress.Completed ?? 0;
            SongSection? section = song is null ? null : Repertoire.Focus(song);
            string bars = section is null ? string.Empty : $"Такты {section.StartBar}–{section.EndBar}. ";
            Add(goal.Title, bars + goal.Steps[Math.Clamp(step, 0, goal.Steps.Count - 1)], piece, song);
        }

        Add("Игра по памяти", "Убери подсказки. Сыграй обе пьесы подряд без остановок. При желании запиши исполнение в режиме «Концерт».", memory);
        return plan;

        void Add(string title, string description, int duration, Song? song = null)
        {
            plan.Blocks.Add(new PracticePlanBlock
            {
                OrderIndex = plan.Blocks.Count,
                ModuleType = song is null ? PracticeModuleType.DailyWorkout : PracticeModuleType.Songs,
                Title = title,
                Description = description,
                DurationMinutes = duration,
                TargetSongId = song?.Id,
                TargetSongSectionId = song is null ? null : Repertoire.Focus(song)?.Id
            });
        }
    }
}
