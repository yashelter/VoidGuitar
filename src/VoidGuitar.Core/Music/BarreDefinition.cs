using VoidGuitar.Core.Enums;

namespace VoidGuitar.Core.Music;

/// <summary>
/// Barre finger span across consecutive strings at a specific fret.
/// </summary>
public sealed record BarreDefinition(
    int Fret,
    int StartString,
    int EndString,
    FingerNumber Finger = FingerNumber.Index)
{
    /// <summary>
    /// Highest guitar string number covered by the barre (thickest / lowest-pitched string).
    /// </summary>
    public int ThickestString => Math.Max(StartString, EndString);

    /// <summary>
    /// Lowest guitar string number covered by the barre (thinnest / highest-pitched string).
    /// </summary>
    public int ThinnestString => Math.Min(StartString, EndString);
}
