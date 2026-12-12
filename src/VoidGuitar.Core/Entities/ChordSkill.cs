namespace VoidGuitar.Core.Entities;

/// <summary>
/// Independent per-chord skill metrics tracking recognition, recall, naming, and audio execution separately.
/// </summary>
public sealed class ChordSkill
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string ChordId { get; set; } = string.Empty;

    /// <summary>0.0..1.0 knowledge of the letter symbol (e.g. "Dm").</summary>
    public double SymbolKnowledge { get; set; }

    /// <summary>0.0..1.0 knowledge of the Russian name (e.g. "Ре минор").</summary>
    public double RussianNameKnowledge { get; set; }

    /// <summary>0.0..1.0 ability to recognize a chord from its diagram.</summary>
    public double ShapeRecognition { get; set; }

    /// <summary>0.0..1.0 ability to recall and form a chord shape from memory.</summary>
    public double ShapeRecall { get; set; }

    /// <summary>0.0..1.0 ability to play the chord cleanly verified via audio.</summary>
    public double AudioExecution { get; set; }

    public double AverageResponseTimeMs { get; set; }
    public int TotalAttempts { get; set; }
    public int CorrectAttempts { get; set; }
    public int ConsecutiveSuccesses { get; set; }

    /// <summary>Spaced-repetition stage (0 = new, 1..5 for 1 -> 3 -> 7 -> 14 -> 30 days).</summary>
    public int RepetitionStage { get; set; }

    public double EaseFactor { get; set; } = 2.5;
    public int IntervalDays { get; set; }
    public bool IsExcluded { get; set; }
    public int ManualPriority { get; set; }
    public DateTimeOffset? LastPracticedAtUtc { get; set; }
    public DateTimeOffset? NextReviewAtUtc { get; set; }

    public DateTimeOffset? MasteredAtUtc { get; set; }

    public void TrackMastery(DateTimeOffset now)
    {
        const double MASTERY_THRESHOLD = 0.70;
        const int LEARNED_STAGE = 2;
        if (OverallMastery >= MASTERY_THRESHOLD || RepetitionStage >= LEARNED_STAGE)
        {
            MasteredAtUtc ??= now;
        }
    }

    public double OverallMastery =>
        (SymbolKnowledge + RussianNameKnowledge + ShapeRecognition + ShapeRecall + AudioExecution) / 5.0;
}
