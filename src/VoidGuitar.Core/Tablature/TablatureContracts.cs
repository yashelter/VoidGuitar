namespace VoidGuitar.Core.Tablature;

/// <summary>
/// Metadata for a single track extracted from a Guitar Pro / MusicXML tablature score.
/// </summary>
public sealed class TablatureTrackInfo
{
    public int Index { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? ShortName { get; set; }
    public int StringCount { get; set; }
    public List<int> TuningMidiNotes { get; set; } = [];
    public int CapoFret { get; set; }
    public bool IsPercussion { get; set; }
    public int ProgramNumber { get; set; }
}

/// <summary>
/// Tempo marker event within a tablature score.
/// </summary>
public sealed record TablatureTempoChange(int BarIndex, int TempoBpm);

/// <summary>
/// Parsed structural and musical metadata from a Guitar Pro or MusicXML file.
/// </summary>
public sealed class TablatureMetadata
{
    public string Title { get; set; } = string.Empty;
    public string Artist { get; set; } = string.Empty;
    public string? Album { get; set; }
    public int InitialTempoBpm { get; set; } = 120;
    public int TimeSignatureNumerator { get; set; } = 4;
    public int TimeSignatureDenominator { get; set; } = 4;
    public string TimeSignature => $"{TimeSignatureNumerator}/{TimeSignatureDenominator}";
    public int TotalBars { get; set; }
    public List<TablatureTrackInfo> Tracks { get; set; } = [];
    public List<TablatureTempoChange> TempoChanges { get; set; } = [];
    public List<string> DetectedChords { get; set; } = [];
    public List<int> PrimaryTuningMidiNotes { get; set; } = [];
    public int PrimaryCapoFret { get; set; }
}

/// <summary>
/// Abstraction for parsing Guitar Pro (.gp3/.gp4/.gp5/.gpx/.gp), MusicXML, and AlphaTex scores.
/// </summary>
public interface ITablatureParserService
{
    IReadOnlyList<string> SupportedExtensions { get; }

    bool IsSupportedExtension(string fileNameOrExtension);

    Task<TablatureMetadata> ParseAsync(
        Stream stream,
        string fileName,
        CancellationToken cancellationToken = default);

    Task<TablatureMetadata> ParseAsync(
        byte[] data,
        string fileName,
        CancellationToken cancellationToken = default);
}
