namespace VoidGuitar.Audio;

/// <summary>
/// Polyphonic chord verification template specifying required pitch classes, bass/root,
/// quality-defining notes (3rd/7th), and forbidden pitch classes or muted open string frequencies.
/// </summary>
public sealed record ChordRecognitionTarget
{
    public required string Name { get; init; }

    /// <summary>
    /// 12-bit pitch-class mask (bit 0 = C .. bit 11 = B) of chord tones.
    /// </summary>
    public required int RequiredPitchClassMask { get; init; }

    /// <summary>
    /// Expected lowest/bass pitch class (0..11, or -1 if unspecified).
    /// </summary>
    public int BassPitchClass { get; init; } = -1;

    /// <summary>
    /// Root pitch class (0..11, defaults to <see cref="BassPitchClass"/> if unset).
    /// </summary>
    public int RootPitchClass { get; init; } = -1;

    /// <summary>
    /// Pitch classes defining chord quality (e.g., major/minor 3rd, dominant/minor 7th).
    /// </summary>
    public int QualityPitchClassMask { get; init; }

    /// <summary>
    /// Pitch classes that contradict the chord quality (e.g., C# when verifying Am, or C when verifying A).
    /// </summary>
    public int ForbiddenPitchClassMask { get; init; }

    /// <summary>
    /// Specific open-string frequencies (Hz) of muted strings that must remain quiet in Strict mode.
    /// </summary>
    public IReadOnlyList<double> MutedStringFrequenciesHz { get; init; } = [];

    public int EffectiveRootPitchClass => RootPitchClass >= 0 ? RootPitchClass : BassPitchClass;

    public static int BuildMask(ReadOnlySpan<int> pitchClasses)
    {
        int mask = 0;
        for (int i = 0; i < pitchClasses.Length; i++)
        {
            int pc = ((pitchClasses[i] % 12) + 12) % 12;
            mask |= 1 << pc;
        }

        return mask;
    }

    public static ChordRecognitionTarget FromPitchClasses(
        string name,
        int rootPitchClass,
        int bassPitchClass,
        ReadOnlySpan<int> requiredPitchClasses,
        ReadOnlySpan<int> qualityPitchClasses = default,
        ReadOnlySpan<int> forbiddenPitchClasses = default,
        IReadOnlyList<double>? mutedStringFrequenciesHz = null)
    {
        return new ChordRecognitionTarget
        {
            Name = name,
            RootPitchClass = ((rootPitchClass % 12) + 12) % 12,
            BassPitchClass = bassPitchClass >= 0 ? ((bassPitchClass % 12) + 12) % 12 : -1,
            RequiredPitchClassMask = BuildMask(requiredPitchClasses),
            QualityPitchClassMask = BuildMask(qualityPitchClasses),
            ForbiddenPitchClassMask = BuildMask(forbiddenPitchClasses),
            MutedStringFrequenciesHz = mutedStringFrequenciesHz ?? []
        };
    }
}
