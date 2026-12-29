using VoidGuitar.Core.Music;
using VoidGuitar.Core.Tablature;

namespace VoidGuitar.UI.Tablature;

public sealed record DesktopLibraryFileInfo(IReadOnlyList<string> Instruments, string TuningId, bool IsSolo)
{
    public static DesktopLibraryFileInfo FromMetadata(TablatureMetadata metadata, string fallbackTuning)
    {
        string[] instruments = metadata.Tracks.Select(track => track.IsPercussion ? "Ударные" : track.ProgramNumber switch
        {
            >= 0 and <= 7 => "Клавишные",
            >= 24 and <= 31 => "Гитара",
            >= 32 and <= 39 => "Бас",
            _ => "Другие"
        }).Distinct().ToArray();
        string tuning = Tuning.AllBuiltIn.FirstOrDefault(item =>
            item.OpenStringMidiNotes.SequenceEqual(metadata.PrimaryTuningMidiNotes))?.Id
            ?? (metadata.PrimaryTuningMidiNotes.Count > 0
                ? $"midi:{string.Join("–", metadata.PrimaryTuningMidiNotes)}"
                : fallbackTuning);
        return new DesktopLibraryFileInfo(instruments, tuning, metadata.Tracks.Count(track => !track.IsPercussion) == 1);
    }
}

public sealed record DesktopPlayerPreview(int Bar, double Speed, int Start, int End, bool Loop, string? Updated, string? Phrase);
