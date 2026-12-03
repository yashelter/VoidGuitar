using System.Text;
using AlphaTab.Core.EcmaScript;
using AlphaTab.Importer;
using AlphaTab.Model;
using VoidGuitar.Core.Tablature;

namespace VoidGuitar.UI.Tablature;

/// <summary>
/// Parses Guitar Pro (.gp3/.gp4/.gp5/.gpx/.gp), MusicXML, and AlphaTex files
/// using AlphaTab's managed importer/model pipeline (without Skia/GDI rendering backends).
/// </summary>
public sealed class AlphaTabParserService : ITablatureParserService
{
    private static readonly string[] Extensions =
    [
        ".gp",
        ".gp3",
        ".gp4",
        ".gp5",
        ".gpx",
        ".musicxml",
        ".xml",
        ".mxl",
        ".alphatex",
        ".atex"
    ];

    public IReadOnlyList<string> SupportedExtensions => Extensions;

    public bool IsSupportedExtension(string fileNameOrExtension)
    {
        if (string.IsNullOrWhiteSpace(fileNameOrExtension))
        {
            return false;
        }

        var ext = fileNameOrExtension.StartsWith('.')
            ? fileNameOrExtension
            : Path.GetExtension(fileNameOrExtension);

        return !string.IsNullOrWhiteSpace(ext)
            && Extensions.Contains(ext, StringComparer.OrdinalIgnoreCase);
    }

    public async Task<TablatureMetadata> ParseAsync(
        Stream stream,
        string fileName,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);

        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms, cancellationToken);
        return await ParseAsync(ms.ToArray(), fileName, cancellationToken);
    }

    public Task<TablatureMetadata> ParseAsync(
        byte[] data,
        string fileName,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        cancellationToken.ThrowIfCancellationRequested();

        if (data.Length == 0)
        {
            throw new InvalidDataException("Tablature file data cannot be empty.");
        }

        var settings = new AlphaTab.Settings();
        var ext = Path.GetExtension(fileName);
        Score score = ext.Equals(".alphatex", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".atex", StringComparison.OrdinalIgnoreCase)
            ? ScoreLoader.LoadAlphaTex(Encoding.UTF8.GetString(data), settings)
            : ScoreLoader.LoadScoreFromBytes(new Uint8Array(data), settings);

        var metadata = ExtractMetadata(score, fileName);
        return Task.FromResult(metadata);
    }

    private static TablatureMetadata ExtractMetadata(Score score, string fileName)
    {
        var fallbackTitle = Path.GetFileNameWithoutExtension(fileName);
        var title = string.IsNullOrWhiteSpace(score.Title) ? fallbackTitle : score.Title.Trim();
        var firstMasterBar = score.MasterBars.FirstOrDefault();
        var num = firstMasterBar is not null && firstMasterBar.TimeSignatureNumerator > 0
            ? (int)Math.Round(firstMasterBar.TimeSignatureNumerator)
            : 4;
        var den = firstMasterBar is not null && firstMasterBar.TimeSignatureDenominator > 0
            ? (int)Math.Round(firstMasterBar.TimeSignatureDenominator)
            : 4;

        var tempoChanges = ExtractTempoChanges(score);
        var initialTempo = score.Tempo > 0
            ? (int)Math.Round(score.Tempo)
            : (tempoChanges.Count > 0 ? tempoChanges[0].TempoBpm : 120);

        var tracks = new List<TablatureTrackInfo>(score.Tracks.Count);
        var detectedChords = new List<string>();
        var seenChords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var track in score.Tracks)
        {
            var primaryStaff = track.Staves.FirstOrDefault();
            var tuning = primaryStaff is not null
                ? primaryStaff.Tuning.Select(t => (int)Math.Round(t)).Reverse().ToList()
                : [];

            var trackInfo = new TablatureTrackInfo
            {
                Index = (int)Math.Round(track.Index),
                Name = string.IsNullOrWhiteSpace(track.Name) ? $"Track {tracks.Count + 1}" : track.Name.Trim(),
                ShortName = string.IsNullOrWhiteSpace(track.ShortName) ? null : track.ShortName.Trim(),
                StringCount = tuning.Count,
                TuningMidiNotes = tuning,
                CapoFret = primaryStaff is not null ? (int)Math.Round(primaryStaff.Capo) : 0,
                IsPercussion = track.IsPercussion,
                ProgramNumber = track.PlaybackInfo is not null ? (int)Math.Round(track.PlaybackInfo.Program) : 25
            };

            tracks.Add(trackInfo);

            foreach (var staff in track.Staves)
            {
                CollectChordsFromStaff(staff, detectedChords, seenChords);
            }
        }

        var primaryTrack = tracks.FirstOrDefault(t => !t.IsPercussion && t.TuningMidiNotes.Count > 0)
            ?? tracks.FirstOrDefault();

        return new TablatureMetadata
        {
            Title = title,
            Artist = score.Artist?.Trim() ?? string.Empty,
            Album = string.IsNullOrWhiteSpace(score.Album) ? null : score.Album.Trim(),
            InitialTempoBpm = initialTempo,
            TimeSignatureNumerator = num,
            TimeSignatureDenominator = den,
            TotalBars = score.MasterBars.Count,
            Tracks = tracks,
            TempoChanges = tempoChanges,
            DetectedChords = detectedChords,
            PrimaryTuningMidiNotes = primaryTrack?.TuningMidiNotes ?? [],
            PrimaryCapoFret = primaryTrack?.CapoFret ?? 0
        };
    }

    private static List<TablatureTempoChange> ExtractTempoChanges(Score score)
    {
        var changes = new List<TablatureTempoChange>();

        foreach (var mb in score.MasterBars)
        {
            var barIndex = (int)Math.Round(mb.Index);

            foreach (var automation in mb.TempoAutomations)
            {
                if (automation.Type == AutomationType.Tempo && automation.Value > 0)
                {
                    changes.Add(new TablatureTempoChange(barIndex, (int)Math.Round(automation.Value)));
                    break;
                }
            }
        }

        return changes;
    }

    private static void CollectChordsFromStaff(
        Staff staff,
        List<string> orderedChords,
        HashSet<string> seenChords)
    {
        foreach (var bar in staff.Bars)
        {
            foreach (var voice in bar.Voices)
            {
                foreach (var beat in voice.Beats)
                {
                    if (beat.HasChord && beat.Chord is { Name: { Length: > 0 } rawName })
                    {
                        var name = rawName.Trim();
                        if (!string.IsNullOrEmpty(name) && seenChords.Add(name))
                        {
                            orderedChords.Add(name);
                        }
                    }
                }
            }
        }

        if (staff.Chords is null)
        {
            return;
        }

        foreach (var chord in staff.Chords.Values())
        {
            if (chord?.Name is { Length: > 0 } rawChordName)
            {
                var name = rawChordName.Trim();
                if (!string.IsNullOrEmpty(name) && seenChords.Add(name))
                {
                    orderedChords.Add(name);
                }
            }
        }
    }
}
