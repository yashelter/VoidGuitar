using VoidGuitar.Core.Catalogs;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;
using VoidGuitar.Core.Music;
using VoidGuitar.Core.Tablature;

namespace VoidGuitar.Core.Tests;

public class CatalogAndDomainTests
{
    private static readonly string[] RequiredChordSymbols =
    [
        "C", "D", "Dm", "E", "Em", "F", "G", "A", "Am", "Bm",
        "A7", "B7", "C7", "D7", "E7", "G7", "Am7", "Dm7", "Em7", "Cmaj7", "Fmaj7"
    ];

    [Fact]
    public void GermanNoteNames_MapToBAndBMinor()
    {
        Assert.True(NoteNameHelper.TryParsePitchClass("H", out PitchClass note));
        Assert.Equal(PitchClass.B, note);
        Assert.Equal("Bm", DefaultChordCatalog.FindBySymbol("Hm")?.Id);
    }

    [Fact]
    public void DomainEntities_All18EntitiesCanBeInstantiated()
    {
        var user = new User { Id = Guid.NewGuid(), DisplayName = "Tester" };
        var userSettings = new UserSettings { Id = Guid.NewGuid(), UserId = user.Id };
        var deviceSettings = new DeviceSettings { Id = Guid.NewGuid(), UserId = user.Id, DeviceId = "dev-1" };
        var chord = new Chord { Id = "X", Symbol = "X" };
        var shape = new ChordShape { Id = "X-1", ChordId = chord.Id };
        var chordSkill = new ChordSkill { Id = Guid.NewGuid(), UserId = user.Id, ChordId = chord.Id };
        var transitionSkill = new ChordTransitionSkill { Id = Guid.NewGuid(), UserId = user.Id, FromChordId = "Am", ToChordId = "C" };
        var theoryTopic = new TheoryTopic { Id = "t-1", Title = "Topic" };
        var theorySkill = new TheorySkill { Id = Guid.NewGuid(), UserId = user.Id, TheoryTopicId = theoryTopic.Id };
        var exercise = new Exercise { Id = "ex-1", Title = "Exercise" };
        var exerciseProgress = new ExerciseProgress { Id = Guid.NewGuid(), UserId = user.Id, ExerciseId = exercise.Id };
        var song = new Song { Id = Guid.NewGuid(), UserId = user.Id, Title = "Demo Song" };
        var songFile = new SongFile { Id = Guid.NewGuid(), SongId = song.Id, FileName = "demo.gp5" };
        var songSection = new SongSection { Id = Guid.NewGuid(), SongId = song.Id, Name = "Chorus", StartBar = 5, EndBar = 12 };
        var songProgress = new SongProgress { Id = Guid.NewGuid(), UserId = user.Id, SongId = song.Id };
        var session = new PracticeSession { Id = Guid.NewGuid(), UserId = user.Id, ModuleType = PracticeModuleType.Chords };
        var attempt = new PracticeAttempt { Id = Guid.NewGuid(), UserId = user.Id, PracticeSessionId = session.Id };
        var plan = new PracticePlan { Id = Guid.NewGuid(), UserId = user.Id, PlannedDurationMinutes = 20 };

        Assert.NotNull(user);
        Assert.NotNull(userSettings);
        Assert.NotNull(deviceSettings);
        Assert.NotNull(chord);
        Assert.NotNull(shape);
        Assert.NotNull(chordSkill);
        Assert.NotNull(transitionSkill);
        Assert.NotNull(theoryTopic);
        Assert.NotNull(theorySkill);
        Assert.NotNull(exercise);
        Assert.NotNull(exerciseProgress);
        Assert.NotNull(song);
        Assert.NotNull(songFile);
        Assert.NotNull(songSection);
        Assert.NotNull(songProgress);
        Assert.NotNull(session);
        Assert.NotNull(attempt);
        Assert.NotNull(plan);
    }

    [Fact]
    public void StandardTuning_OpenStringsProduceExactMidiAndFrequencies()
    {
        var tuning = Tuning.Standard;

        Assert.Equal(6, tuning.StringCount);
        Assert.Equal(40, tuning.GetOpenMidiNote(6)); // E2
        Assert.Equal(45, tuning.GetOpenMidiNote(5)); // A2
        Assert.Equal(50, tuning.GetOpenMidiNote(4)); // D3
        Assert.Equal(55, tuning.GetOpenMidiNote(3)); // G3
        Assert.Equal(59, tuning.GetOpenMidiNote(2)); // B3
        Assert.Equal(64, tuning.GetOpenMidiNote(1)); // E4

        Assert.Equal(82.41, tuning.GetFrequencyHz(6, 0), precision: 2);
        Assert.Equal(110.00, tuning.GetFrequencyHz(5, 0), precision: 2);
        Assert.Equal(146.83, tuning.GetFrequencyHz(4, 0), precision: 2);
        Assert.Equal(196.00, tuning.GetFrequencyHz(3, 0), precision: 2);
        Assert.Equal(246.94, tuning.GetFrequencyHz(2, 0), precision: 2);
        Assert.Equal(329.63, tuning.GetFrequencyHz(1, 0), precision: 2);
    }

    [Fact]
    public void TuningsAndCapo_ShiftMidiNotesCorrectly()
    {
        Assert.Equal(38, Tuning.DropD.GetOpenMidiNote(6)); // D2
        Assert.Equal(39, Tuning.HalfStepDown.GetOpenMidiNote(6)); // Eb2
        Assert.Equal(42, Tuning.Standard.GetMidiNote(6, fret: 0, capoFret: 2)); // F#2
        Assert.Equal(69, Tuning.Standard.GetMidiNote(1, fret: 5, capoFret: 0)); // A4 = 440 Hz
        Assert.Equal(440.0, Tuning.Standard.GetFrequencyHz(1, fret: 5), precision: 4);

        var custom = Tuning.CreateCustom("drop-c", "Drop C", "Drop C", [36, 43, 48, 53, 57, 62]);
        Assert.Equal(36, custom.GetOpenMidiNote(6));
    }

    [Theory]
    [InlineData("До", PitchClass.C)]
    [InlineData("До-диез", PitchClass.CSharp)]
    [InlineData("Ре-бемоль", PitchClass.CSharp)]
    [InlineData("Фа-диез", PitchClass.FSharp)]
    [InlineData("Си-бемоль", PitchClass.ASharp)]
    [InlineData("C#", PitchClass.CSharp)]
    [InlineData("Bb", PitchClass.ASharp)]
    [InlineData("F#4", PitchClass.FSharp)]
    public void NoteNameHelper_ParsesRussianAndEnglishNames(string input, PitchClass expected)
    {
        Assert.True(NoteNameHelper.TryParsePitchClass(input, out var actual));
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void DefaultChordCatalog_ContainsAllRequired21PlusChords()
    {
        var chords = DefaultChordCatalog.GetAll();
        Assert.True(chords.Count >= 21);

        foreach (var symbol in RequiredChordSymbols)
        {
            var chord = DefaultChordCatalog.FindBySymbol(symbol);
            Assert.NotNull(chord);
            Assert.False(string.IsNullOrWhiteSpace(chord.RussianName));
            Assert.False(string.IsNullOrWhiteSpace(chord.EnglishName));
            Assert.InRange(chord.Difficulty, 1, 5);
            Assert.NotEmpty(chord.Notes);
            Assert.Equal(chord.Notes.Count, chord.IntervalFormula.Count);
            Assert.NotEmpty(chord.Shapes);
        }
    }

    [Fact]
    public void DefaultChordCatalog_AllChordShapesHaveMusicallyValidMidiNotesAndFrequencies()
    {
        var tuning = Tuning.Standard;

        foreach (var chord in DefaultChordCatalog.GetAll())
        {
            var allowedNotes = chord.Notes.ToHashSet();

            foreach (var shape in chord.Shapes)
            {
                Assert.Equal(chord.Id, shape.ChordId);
                Assert.Equal(6, shape.Positions.Count);
                Assert.Equal([1, 2, 3, 4, 5, 6], shape.Positions.Select(p => p.StringNumber).OrderBy(s => s).ToArray());

                var soundingPositions = shape.Positions.Where(p => p.IsSounding).ToList();
                Assert.True(soundingPositions.Count >= 3, $"Shape {shape.Id} must have at least 3 sounding strings.");

                var midiNotes = shape.GetMidiNotes(tuning);
                var frequencies = shape.GetFrequenciesHz(tuning);
                var pitchClasses = shape.GetPitchClasses(tuning);

                Assert.Equal(soundingPositions.Count, midiNotes.Count);
                Assert.Equal(soundingPositions.Count, frequencies.Count);

                // Verify every sounding string produces a valid guitar MIDI note & frequency belonging to chord.Notes
                foreach (var pos in soundingPositions)
                {
                    var midi = tuning.GetMidiNote(pos.StringNumber, pos.Fret);
                    var hz = tuning.GetFrequencyHz(pos.StringNumber, pos.Fret);
                    var pc = NoteNameHelper.MidiToPitchClass(midi);

                    Assert.InRange(midi, 40, 88);
                    Assert.InRange(hz, 80.0, 1350.0);
                    Assert.Contains(pc, allowedNotes);

                    if (pos.IsRoot)
                    {
                        Assert.Equal(chord.RootNote, pc);
                    }

                    if (pos.IsFretted)
                    {
                        Assert.NotEqual(FingerNumber.None, pos.Finger);
                    }
                    else
                    {
                        Assert.Equal(FingerNumber.None, pos.Finger);
                    }
                }

                // Bass note must match chord root for all standard catalog shapes
                Assert.Equal(chord.RootNote, pitchClasses[0]);

                // Root must be sounded and marked; 3rd (or suspended 2nd/4th) and 7th (for 7th chords) must be sounded
                var distinctPitchClasses = pitchClasses.ToHashSet();
                Assert.Contains(chord.RootNote, distinctPitchClasses);
                Assert.True(soundingPositions.Any(p => p.IsRoot), $"Shape {shape.Id} should mark at least one root position.");

                // For triads/power chords, every note in chord.Notes must sound; for 7th chords, root + 3rd + 7th must sound (5th is optional in voicings like open C7)
                if (chord.Notes.Count <= 3)
                {
                    foreach (var requiredNote in chord.Notes)
                    {
                        Assert.Contains(requiredNote, distinctPitchClasses);
                    }
                }
                else
                {
                    Assert.Contains(chord.Notes[0], distinctPitchClasses); // 1
                    Assert.Contains(chord.Notes[1], distinctPitchClasses); // 3 or b3
                    Assert.Contains(chord.Notes[3], distinctPitchClasses); // 7 or b7
                }

                // Verify starting fret and barre consistency
                var frettedFrets = soundingPositions.Where(p => p.IsFretted).Select(p => p.Fret).ToList();
                if (frettedFrets.Count > 0)
                {
                    Assert.True(shape.StartingFret <= frettedFrets.Min());
                }

                if (shape.IsBarre)
                {
                    Assert.NotEmpty(shape.Barres);
                    foreach (var barre in shape.Barres)
                    {
                        Assert.True(barre.Fret >= 1);
                        Assert.True(barre.ThickestString > barre.ThinnestString);
                    }
                }
            }
        }
    }

    [Fact]
    public void ChordShape_IdentifiesAnchorFingersBetweenAmAndC()
    {
        var am = DefaultChordCatalog.FindBySymbol("Am")!.PrimaryShape!;
        var c = DefaultChordCatalog.FindBySymbol("C")!.PrimaryShape!;

        var anchors = am.GetAnchorFingersTo(c);

        // Am (X02210) -> C (X32010): middle finger on 4th string fret 2 and index finger on 2nd string fret 1 stay anchored
        Assert.Equal(2, anchors.Count);
        Assert.Contains(anchors, a => a.StringNumber == 4 && a.Fret == 2 && a.Finger == FingerNumber.Middle);
        Assert.Contains(anchors, a => a.StringNumber == 2 && a.Fret == 1 && a.Finger == FingerNumber.Index);
    }

    [Fact]
    public void DefaultTheoryCatalog_ContainsAll9StagesAndCoversAll9ExerciseTypes()
    {
        var topics = DefaultTheoryCatalog.GetAll();
        Assert.Equal(9, topics.Count);
        Assert.Equal(Enumerable.Range(1, 9), topics.Select(t => t.StageOrder));

        var coveredTypes = topics.SelectMany(t => t.SupportedExerciseTypes).ToHashSet();
        foreach (var exerciseType in Enum.GetValues<TheoryExerciseType>())
        {
            Assert.Contains(exerciseType, coveredTypes);
        }
    }

    [Fact]
    public void DefaultExerciseCatalog_CoversAll5CategoriesWith15Exercises()
    {
        var exercises = DefaultExerciseCatalog.GetAll();
        Assert.InRange(exercises.Count, 12, 20);
        Assert.Equal(15, exercises.Count);

        foreach (var category in Enum.GetValues<ExerciseCategory>())
        {
            var inCategory = DefaultExerciseCatalog.GetByCategory(category);
            Assert.True(inCategory.Count >= 2);
            foreach (var ex in inCategory)
            {
                Assert.False(string.IsNullOrWhiteSpace(ex.Title));
                Assert.False(string.IsNullOrWhiteSpace(ex.PatternNotation));
                Assert.False(string.IsNullOrWhiteSpace(ex.VerificationCriteria));
                Assert.True(ex.RecommendedStartBpm > 0 && ex.TargetBpm >= ex.RecommendedStartBpm);
                Assert.True(ex.RecommendedDurationSeconds >= 30);
                Assert.NotEmpty(ex.Steps);
            }
        }
    }

    [Fact]
    public void TablatureMetadata_FormatsTimeSignatureCleanly()
    {
        var meta = new TablatureMetadata
        {
            Title = "Etude in Em",
            Artist = "Public Domain",
            InitialTempoBpm = 90,
            TimeSignatureNumerator = 3,
            TimeSignatureDenominator = 4,
            TotalBars = 16,
            Tracks =
            [
                new TablatureTrackInfo
                {
                    Index = 0,
                    Name = "Acoustic Guitar",
                    StringCount = 6,
                    TuningMidiNotes = [40, 45, 50, 55, 59, 64]
                }
            ]
        };

        Assert.Equal("3/4", meta.TimeSignature);
        Assert.Single(meta.Tracks);
    }
}
