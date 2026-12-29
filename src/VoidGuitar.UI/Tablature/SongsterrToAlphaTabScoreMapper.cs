using AlphaTab;
using AlphaTab.Exporter;
using AlphaTab.Model;
using VoidGuitar.Core.Tablature;

namespace VoidGuitar.UI.Tablature;

/// <summary>
/// Maps Songsterr metadata and per-track JSON structures into an AlphaTab <see cref="Score"/>
/// and exports it to Guitar Pro 7 (.gp) bytes for full offline playback and analysis.
/// </summary>
public sealed class SongsterrToAlphaTabScoreMapper
{
    private const int MIX_MAX = 16;
    private const int MIX_CENTER = MIX_MAX / 2;
    private const int DEFAULT_VOLUME = 15;
    private static readonly int[] DefaultGuitarTuning = [64, 59, 55, 50, 45, 40];
    private static readonly int[] DefaultBassTuning = [43, 38, 33, 28];

    public Score MapToScore(
        SongsterrSongMeta meta,
        IReadOnlyList<(SongsterrTrackMeta Meta, SongsterrTrackData Data)> tracks)
    {
        ArgumentNullException.ThrowIfNull(meta);
        ArgumentNullException.ThrowIfNull(tracks);

        if (tracks.Count == 0)
        {
            throw new SongsterrApiException("В композиции нет доступных дорожек для импорта.");
        }

        var maxMeasures = tracks.Max(t => t.Data.Measures.Count);
        if (maxMeasures == 0)
        {
            throw new SongsterrApiException("Выбранные дорожки не содержат тактов табулатуры.");
        }

        var tempoAutomationsByMeasure = CollectTempoAutomations(tracks);
        var initialTempo = ResolveInitialTempo(tempoAutomationsByMeasure);

        var score = new Score
        {
            Title = string.IsNullOrWhiteSpace(meta.Title) ? $"Songsterr #{meta.SongId}" : meta.Title.Trim(),
            Artist = meta.Artist?.Trim() ?? string.Empty
        };

        BuildMasterBars(score, maxMeasures, tracks, tempoAutomationsByMeasure, initialTempo);

        var nextMidiChannel = 0;
        foreach (var (trackMeta, trackData) in tracks)
        {
            var isPercussion = trackMeta.IsPercussion
                || trackData.InstrumentId == 1024
                || trackData.Instrument.Contains("drum", StringComparison.OrdinalIgnoreCase)
                || trackData.Instrument.Contains("percussion", StringComparison.OrdinalIgnoreCase);

            var channel = isPercussion ? 9 : AllocateMidiChannel(ref nextMidiChannel);
            var track = BuildTrack(trackMeta, trackData, isPercussion, channel, maxMeasures);
            score.AddTrack(track);
        }

        return score;
    }

    public byte[] ExportToGpBytes(Score score)
    {
        ArgumentNullException.ThrowIfNull(score);

        var settings = new Settings();
        score.Finish(settings);

        var exporter = new Gp7Exporter();
        var uint8 = exporter.Export(score, settings);
        var result = new byte[(int)uint8.Length];
        for (var i = 0; i < result.Length; i++)
        {
            result[i] = (byte)uint8[i];
        }

        return result;
    }

    private static Dictionary<int, List<SongsterrTempoAutomation>> CollectTempoAutomations(
        IReadOnlyList<(SongsterrTrackMeta Meta, SongsterrTrackData Data)> tracks)
    {
        var byMeasure = new Dictionary<int, List<SongsterrTempoAutomation>>();

        foreach (var (_, data) in tracks)
        {
            foreach (var tempo in data.TempoAutomations)
            {
                if (tempo.Bpm <= 0 || tempo.Measure < 0)
                {
                    continue;
                }

                if (!byMeasure.TryGetValue(tempo.Measure, out var list))
                {
                    list = [];
                    byMeasure[tempo.Measure] = list;
                }

                // Avoid duplicate tempo automations at the same measure & position across tracks
                if (!list.Any(existing =>
                    Math.Abs(existing.Position - tempo.Position) < 0.001
                    && Math.Abs(existing.Bpm - tempo.Bpm) < 0.1))
                {
                    list.Add(tempo);
                }
            }
        }

        foreach (var list in byMeasure.Values)
        {
            list.Sort((a, b) => a.Position.CompareTo(b.Position));
        }

        return byMeasure;
    }

    private static int ResolveInitialTempo(Dictionary<int, List<SongsterrTempoAutomation>> tempoAutomationsByMeasure)
    {
        if (tempoAutomationsByMeasure.TryGetValue(0, out var firstBarTempos) && firstBarTempos.Count > 0)
        {
            return (int)Math.Round(firstBarTempos[0].Bpm);
        }

        var earliest = tempoAutomationsByMeasure
            .OrderBy(kvp => kvp.Key)
            .SelectMany(kvp => kvp.Value)
            .FirstOrDefault();

        return earliest is not null ? (int)Math.Round(earliest.Bpm) : 120;
    }

    private static void BuildMasterBars(
        Score score,
        int maxMeasures,
        IReadOnlyList<(SongsterrTrackMeta Meta, SongsterrTrackData Data)> tracks,
        Dictionary<int, List<SongsterrTempoAutomation>> tempoAutomationsByMeasure,
        int initialTempo)
    {
        var currentNum = 4;
        var currentDen = 4;

        for (var m = 0; m < maxMeasures; m++)
        {
            var mb = new MasterBar();

            int? sigNum = null;
            int? sigDen = null;
            string? markerText = null;
            var repeatStart = false;
            var repeatCount = 0;
            var doubleBarline = false;

            foreach (var (_, data) in tracks)
            {
                if (m >= data.Measures.Count)
                {
                    continue;
                }

                var measure = data.Measures[m];
                if (sigNum is null && measure.SignatureNumerator is > 0 && measure.SignatureDenominator is > 0)
                {
                    sigNum = measure.SignatureNumerator;
                    sigDen = measure.SignatureDenominator;
                }

                if (markerText is null && !string.IsNullOrWhiteSpace(measure.MarkerText))
                {
                    markerText = measure.MarkerText;
                }

                foreach (int ending in measure.AlternateEndings)
                {
                    if (ending is >= 1 and <= 8)
                    {
                        mb.AlternateEndings = (int)mb.AlternateEndings | 1 << (ending - 1);
                    }
                }

                repeatStart |= measure.RepeatStart;
                if (measure.RepeatCount > repeatCount)
                {
                    repeatCount = measure.RepeatCount;
                }

                doubleBarline |= measure.DoubleBarline;
            }

            if (sigNum is > 0 && sigDen is > 0)
            {
                currentNum = sigNum.Value;
                currentDen = sigDen.Value;
                mb.TimeSignatureNumerator = currentNum;
                mb.TimeSignatureDenominator = currentDen;
            }
            else if (m == 0)
            {
                mb.TimeSignatureNumerator = currentNum;
                mb.TimeSignatureDenominator = currentDen;
            }

            if (!string.IsNullOrWhiteSpace(markerText))
            {
                mb.Section = new Section { Text = markerText };
            }

            if (repeatStart)
            {
                mb.IsRepeatStart = true;
            }

            if (repeatCount > 0)
            {
                mb.RepeatCount = repeatCount;
            }

            if (tempoAutomationsByMeasure.TryGetValue(m, out var tempos))
            {
                foreach (var t in tempos)
                {
                    mb.TempoAutomations.Add(new Automation
                    {
                        Type = AutomationType.Tempo,
                        Value = t.Bpm,
                        RatioPosition = Math.Clamp(t.Position, 0.0, 1.0),
                        IsVisible = true
                    });
                }
            }
            else if (m == 0)
            {
                mb.TempoAutomations.Add(new Automation
                {
                    Type = AutomationType.Tempo,
                    Value = initialTempo,
                    RatioPosition = 0.0,
                    IsVisible = true
                });
            }

            score.AddMasterBar(mb);
        }
    }

    private static Track BuildTrack(
        SongsterrTrackMeta trackMeta,
        SongsterrTrackData trackData,
        bool isPercussion,
        int midiChannel,
        int maxMeasures)
    {
        var trackName = !string.IsNullOrWhiteSpace(trackData.Name)
            ? trackData.Name.Trim()
            : (!string.IsNullOrWhiteSpace(trackMeta.Name) ? trackMeta.Name.Trim() : $"Track {trackMeta.Index + 1}");

        var program = isPercussion
            ? 0
            : Math.Clamp(trackData.InstrumentId > 0 ? trackData.InstrumentId : trackMeta.InstrumentId, 0, 127);

        var track = new Track
        {
            Name = trackName,
            ShortName = trackName.Length > 10 ? trackName[..10] : trackName
        };

        track.PlaybackInfo.Program = program;
        track.PlaybackInfo.PrimaryChannel = midiChannel;
        track.PlaybackInfo.SecondaryChannel = midiChannel;
        // Normalized mixer values use unity gain and a zero-centered pan.
        track.PlaybackInfo.Volume = trackData.Volume switch
        {
            > 0 and <= 1 => trackData.Volume.Value * DEFAULT_VOLUME,
            > 1 => Math.Min(trackData.Volume.Value, MIX_MAX),
            _ => DEFAULT_VOLUME
        };
        track.PlaybackInfo.Balance = trackData.Balance switch
        {
            >= -1 and <= 1 => (trackData.Balance.Value + 1) * MIX_CENTER,
            > 1 => Math.Min(trackData.Balance.Value, MIX_MAX),
            _ => MIX_CENTER
        };

        var staff = new Staff
        {
            Capo = Math.Clamp(trackData.Capo, 0, 24),
            IsPercussion = isPercussion,
            ShowTablature = !isPercussion,
            ShowStandardNotation = true
        };

        var tuning = ResolveNormalizedTuning(trackMeta, trackData, isPercussion);
        if (!isPercussion && tuning.Count > 0)
        {
            foreach (var note in tuning)
            {
                staff.StringTuning.Tunings.Add(note);
            }
        }

        var stringCount = tuning.Count > 0
            ? tuning.Count
            : (trackData.Strings > 0 ? trackData.Strings : 6);

        for (var m = 0; m < maxMeasures; m++)
        {
            var bar = m < trackData.Measures.Count
                ? BuildBar(trackData.Measures[m], staff, stringCount, isPercussion)
                : BuildEmptyRestBar();

            staff.AddBar(bar);
        }

        track.AddStaff(staff);
        return track;
    }

    private static List<int> ResolveNormalizedTuning(
        SongsterrTrackMeta trackMeta,
        SongsterrTrackData trackData,
        bool isPercussion)
    {
        if (isPercussion)
        {
            return [];
        }

        var raw = trackData.Tuning.Count > 0
            ? trackData.Tuning.ToList()
            : trackMeta.Tuning.ToList();

        if (raw.Count == 0)
        {
            var instrumentId = trackData.InstrumentId > 0 ? trackData.InstrumentId : trackMeta.InstrumentId;
            var isBass = instrumentId is >= 32 and <= 39;
            raw = isBass ? [.. DefaultBassTuning] : [.. DefaultGuitarTuning];
        }

        // AlphaTab Staff.Tuning expects high-to-low MIDI notes (e.g. [64, 59, 55, 50, 45, 40]).
        if (raw.Count >= 2 && raw[0] < raw[^1])
        {
            raw.Reverse();
        }

        return raw;
    }

    private static Bar BuildBar(
        SongsterrMeasureData measureData,
        Staff staff,
        int stringCount,
        bool isPercussion)
    {
        var bar = new Bar();

        if (measureData.Voices.Count == 0 || measureData.IsRest)
        {
            bar.AddVoice(BuildRestVoice());
            return bar;
        }

        foreach (var voiceData in measureData.Voices)
        {
            var voice = new Voice();

            if (voiceData.Beats.Count == 0)
            {
                voice.AddBeat(CreateRestBeat(Duration.Whole));
            }
            else
            {
                foreach (var beatData in voiceData.Beats)
                {
                    voice.AddBeat(BuildBeat(beatData, staff, stringCount, isPercussion));
                }
            }

            bar.AddVoice(voice);
        }

        return bar;
    }

    private static Bar BuildEmptyRestBar()
    {
        var bar = new Bar();
        bar.AddVoice(BuildRestVoice());
        return bar;
    }

    private static Voice BuildRestVoice()
    {
        var voice = new Voice();
        voice.AddBeat(CreateRestBeat(Duration.Whole));
        return voice;
    }

    private static Beat CreateRestBeat(Duration duration) => new()
    {
        Duration = duration,
        IsEmpty = false
    };

    private static Beat BuildBeat(
        SongsterrBeatData beatData,
        Staff staff,
        int stringCount,
        bool isPercussion)
    {
        var beat = new Beat
        {
            Duration = MapDuration(beatData),
            Dots = Math.Clamp(beatData.Dots, 0, 2),
            IsLetRing = beatData.LetRing,
            IsPalmMute = beatData.PalmMute,
            Text = beatData.Text,
            BrushType = MapBrushType(beatData.BrushStroke)
        };

        if (beatData.Tuplet > 1)
        {
            beat.TupletNumerator = beatData.Tuplet;
            beat.TupletDenominator = GetTupletDenominator(beatData.Tuplet);
        }

        if (!string.IsNullOrWhiteSpace(beatData.ChordText))
        {
            var chordName = beatData.ChordText.Trim();
            if (!staff.HasChord(chordName))
            {
                staff.AddChord(chordName, new Chord
                {
                    Name = chordName,
                    Staff = staff,
                    ShowName = true,
                    ShowDiagram = false
                });
            }

            beat.ChordId = chordName;
        }

        var playableNotes = beatData.Notes.Where(n => !n.IsRest).ToList();
        if (beatData.IsRest || playableNotes.Count == 0)
        {
            beat.IsEmpty = false;
            return beat;
        }

        var usedStrings = new HashSet<int>();
        foreach (var noteData in playableNotes)
        {
            var note = new Note
            {
                Fret = Math.Max(0, noteData.Fret),
                IsTieDestination = noteData.Tie,
                IsHammerPullOrigin = noteData.Hp,
                IsGhost = noteData.Ghost,
                IsDead = noteData.Dead,
                IsPalmMute = beatData.PalmMute || noteData.PalmMute,
                IsStaccato = noteData.Staccato,
                Accentuated = noteData.Accentuated switch
                {
                    1 => AccentuationType.Normal,
                    >= 2 => AccentuationType.Heavy,
                    _ => AccentuationType.None
                }
            };

            if (isPercussion)
            {
                note.PercussionArticulation = Math.Max(0, noteData.Fret);
            }
            else
            {
                // Songsterr uses 0-based string from highest pitch (0 = high E).
                // AlphaTab uses 1-based string from lowest pitch (1 = low E, stringCount = high E).
                var alphaString = Math.Clamp(stringCount - noteData.String, 1, stringCount);
                if (!usedStrings.Add(alphaString))
                {
                    continue;
                }

                note.String = alphaString;
            }

            ApplySlide(note, noteData.Slide);
            if (noteData.Vibrato)
            {
                note.Vibrato = VibratoType.Slight;
            }

            foreach ((int offset, int value) in noteData.Bend)
            {
                note.AddBendPoint(new BendPoint(Math.Clamp(offset, 0, 60), value));
            }

            ApplyHarmonic(note, noteData.Harmonic, noteData.HarmonicFret);

            beat.AddNote(note);
        }

        if (beat.Notes.Count == 0)
        {
            beat.IsEmpty = false;
        }

        return beat;
    }

    private static Duration MapDuration(SongsterrBeatData beat)
    {
        var type = beat.Type;
        if (type is 1 or 2 or 4 or 8 or 16 or 32 or 64)
        {
            return (Duration)type;
        }

        if (beat.DurationNum > 0 && beat.DurationDen > 0)
        {
            var ratio = (double)beat.DurationDen / beat.DurationNum;
            return ratio switch
            {
                <= 1.5 => Duration.Whole,
                <= 3.0 => Duration.Half,
                <= 6.0 => Duration.Quarter,
                <= 12.0 => Duration.Eighth,
                <= 24.0 => Duration.Sixteenth,
                <= 48.0 => Duration.ThirtySecond,
                _ => Duration.SixtyFourth
            };
        }

        return Duration.Quarter;
    }

    private static int GetTupletDenominator(int numerator) => numerator switch
    {
        3 => 2,
        5 or 6 or 7 => 4,
        9 or 10 or 11 or 12 => 8,
        _ => Math.Max(2, 1 << (int)Math.Floor(Math.Log2(numerator)))
    };

    private static BrushType MapBrushType(string? brushStroke)
    {
        if (string.IsNullOrWhiteSpace(brushStroke))
        {
            return BrushType.None;
        }

        return brushStroke.Trim().ToLowerInvariant() switch
        {
            "up" => BrushType.BrushUp,
            "down" => BrushType.BrushDown,
            _ => BrushType.None
        };
    }

    private static void ApplySlide(Note note, string? slide)
    {
        if (string.IsNullOrWhiteSpace(slide))
        {
            return;
        }

        switch (slide.Trim().ToLowerInvariant())
        {
            case "below":
            case "intofrombelow":
                note.SlideInType = SlideInType.IntoFromBelow;
                break;
            case "above":
            case "intofromabove":
                note.SlideInType = SlideInType.IntoFromAbove;
                break;
            case "legato":
                note.SlideOutType = SlideOutType.Legato;
                break;
            case "up":
            case "outup":
                note.SlideOutType = SlideOutType.OutUp;
                break;
            case "down":
            case "outdown":
                note.SlideOutType = SlideOutType.OutDown;
                break;
            default:
                note.SlideOutType = SlideOutType.Shift;
                break;
        }
    }

    private static void ApplyHarmonic(Note note, string? harmonic, double harmonicFret)
    {
        if (string.IsNullOrWhiteSpace(harmonic))
        {
            return;
        }

        note.HarmonicType = harmonic.Trim().ToLowerInvariant() switch
        {
            "artificial" => HarmonicType.Artificial,
            "pinch" => HarmonicType.Pinch,
            "tap" => HarmonicType.Tap,
            "semi" => HarmonicType.Semi,
            "feedback" => HarmonicType.Feedback,
            _ => HarmonicType.Natural
        };

        if (harmonicFret > 0)
        {
            note.HarmonicValue = harmonicFret;
        }
    }

    private static int AllocateMidiChannel(ref int nextChannel)
    {
        if (nextChannel == 9)
        {
            nextChannel++;
        }

        var allocated = nextChannel;
        nextChannel = (nextChannel + 1) % 16;
        if (nextChannel == 9)
        {
            nextChannel++;
        }

        return allocated;
    }
}
