using VoidGuitar.Core.Enums;

namespace VoidGuitar.Core.Music;

/// <summary>
/// Finger/fret specification for a single guitar string within a chord shape.
/// Fret = -1 means muted (X), Fret = 0 means open (O), Fret > 0 means fretted.
/// </summary>
public sealed record StringFretFinger(
    int StringNumber,
    int Fret,
    FingerNumber Finger = FingerNumber.None,
    bool IsRoot = false)
{
    public bool IsMuted => Fret < 0;
    public bool IsOpen => Fret == 0;
    public bool IsFretted => Fret > 0;
    public bool IsSounding => Fret >= 0;

    public string FingerDisplay => Finger switch
    {
        FingerNumber.Index => "1",
        FingerNumber.Middle => "2",
        FingerNumber.Ring => "3",
        FingerNumber.Pinky => "4",
        FingerNumber.Thumb => "T",
        _ => string.Empty
    };
}
