namespace VoidGuitar.Core.Training;

public sealed record PhrasePracticeState(int Start, int End, int Bpm, int Target, int Streak = 0)
{
    private const int PHRASE_BARS = 4;
    private const int STEP_BPM = 5;
    private const int MIN_BPM = 20;
    private const int REPEATS = 3;

    public static PhrasePracticeState Create(int start, int end, int current, int target, int total)
    {
        int first = Math.Clamp(start, 1, total);
        return new(first, Math.Clamp(end, first, total), current, target);
    }

    public PhrasePracticeState Next(int total)
    {
        int start = End >= total ? 1 : End + 1;
        return this with { Start = start, End = Math.Min(total, start + PHRASE_BARS - 1), Streak = 0 };
    }

    public PhrasePracticeState Junction(int total)
    {
        int start = Start > 1 ? Start - 1 : End;
        return this with { Start = start, End = Math.Min(total, start + 1), Streak = 0 };
    }

    public PhrasePracticeState Report(bool clean)
    {
        if (!clean)
        {
            return this with { Bpm = Math.Max(MIN_BPM, Bpm - STEP_BPM), Streak = 0 };
        }

        return Streak + 1 < REPEATS
            ? this with { Streak = Streak + 1 }
            : this with { Bpm = Math.Min(Target, Bpm + STEP_BPM), Streak = 0 };
    }
}
