namespace VoidGuitar.Audio;

/// <summary>
/// Sample-accurate beat/subdivision notification emitted by <see cref="MetronomeEngine"/>
/// for visual beat indicators and <see cref="MetronomeBlankingWindow"/>.
/// </summary>
public readonly record struct MetronomeBeatEvent(
    long SamplePosition,
    int SampleRate,
    int BarNumber,
    int BeatInBar,
    int SubdivisionIndex,
    bool IsAccent,
    bool IsCountIn,
    bool IsMuted,
    double CurrentBpm);
