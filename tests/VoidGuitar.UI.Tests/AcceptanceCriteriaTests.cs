using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VoidGuitar.Audio;
using VoidGuitar.Core.Catalogs;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;
using VoidGuitar.Core.Music;
using VoidGuitar.Core.Training;
using VoidGuitar.Storage;
using VoidGuitar.Storage.Repositories;
using VoidGuitar.UI.Tablature;
using AudioChordVerificationMode = VoidGuitar.Audio.ChordVerificationMode;

namespace VoidGuitar.UI.Tests;

public sealed class AcceptanceCriteriaTests : IAsyncLifetime
{
    private const int SampleRate = 48000;
    private readonly string _dbPath = Path.Combine(
        Path.GetTempPath(),
        $"voidguitar-e2e-{Guid.NewGuid():N}.db");

    private ServiceProvider _provider = default!;
    private Guid _userId;

    public async Task InitializeAsync()
    {
        var services = new ServiceCollection();
        services.AddVoidGuitarStorage(_dbPath);
        services.AddVoidGuitarUi();
        _provider = services.BuildServiceProvider();

        await using var scope = _provider.CreateAsyncScope();
        var initializer = scope.ServiceProvider.GetRequiredService<DatabaseInitializer>();
        await initializer.EnsureInitializedAsync();

        var settingsRepo = scope.ServiceProvider.GetRequiredService<ISettingsRepository>();
        var user = await settingsRepo.GetDefaultUserAsync();
        _userId = user.Id;
    }

    public async Task DisposeAsync()
    {
        await _provider.DisposeAsync();
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
        {
            try
            {
                File.Delete(_dbPath);
            }
            catch (IOException)
            {
                // Ignore transient file lock on Windows temp cleanup.
            }
        }
    }

    [Fact]
    public async Task Scenario1_ChordMemorization_ReturnsMissedChordsForReviewAndPersists()
    {
        var am = DefaultChordCatalog.FindBySymbol("Am")!;
        var dm = DefaultChordCatalog.FindBySymbol("Dm")!;
        var srs = new SpacedRepetitionScheduler();
        var now = DateTimeOffset.UtcNow;

        var engine = new ChordTrainerSessionEngine(new ChordTrainerSessionOptions
        {
            UserId = _userId,
            Mode = ChordTrainerMode.SymbolToRussian,
            ChordPool = [am, dm],
            RandomSeed = 7
        });

        engine.PresentChord(am);
        var resAm = engine.SubmitAnswer("Ля минор", VerificationMethod.InteractiveUi, responseTimeMs: 1100, nowUtc: now);
        Assert.Equal(AttemptOutcome.Correct, resAm.Attempt.Outcome);

        var qDm = engine.PresentChord(dm);
        var wrongChoice = qDm.Choices.First(c => c.ChordId != "Dm").DisplayLabel;
        var resDm = engine.SubmitAnswer(wrongChoice, VerificationMethod.InteractiveUi, responseTimeMs: 2400, nowUtc: now.AddSeconds(5));
        Assert.Equal(AttemptOutcome.Incorrect, resDm.Attempt.Outcome);

        // Verify SRS schedules missed chord Dm for immediate/short review while Am moves forward.
        var amSchedule = srs.UpdateChordSkill(resAm.UpdatedSkill, AttemptOutcome.Correct, responseTimeMs: 1100, hintsUsed: 0, nowUtc: now);
        var dmSchedule = srs.UpdateChordSkill(resDm.UpdatedSkill, AttemptOutcome.Incorrect, responseTimeMs: 2400, hintsUsed: 0, nowUtc: now.AddSeconds(5));
        Assert.True(dmSchedule.NextReviewAtUtc <= amSchedule.NextReviewAtUtc);
        Assert.Equal(0, resDm.UpdatedSkill.ConsecutiveSuccesses);

        await using var scope = _provider.CreateAsyncScope();
        var practiceRepo = scope.ServiceProvider.GetRequiredService<IPracticeRepository>();
        var db = scope.ServiceProvider.GetRequiredService<VoidGuitarDbContext>();

        await practiceRepo.RecordAttemptsBatchAsync([resAm.Attempt, resDm.Attempt]);
        await practiceRepo.RecalculateAggregatesAsync(_userId);

        var persistedDm = await db.ChordSkills.FirstAsync(s => s.UserId == _userId && s.ChordId == "Dm");
        Assert.Equal(1, persistedDm.TotalAttempts);
        Assert.Equal(0, persistedDm.CorrectAttempts);
    }

    [Fact]
    public async Task Scenario2_ProblemTransition_GToD_At60Bpm_AudioRecognizedAndSuggestsTempoIncrease()
    {
        var synth = new GuitarSignalSynthesizer();
        var recognizer = new ChordRecognitionEngine(fftSize: 8192);
        var synthOpts = new GuitarSynthOptions
        {
            SampleRate = SampleRate,
            StrumStaggerMs = 16.0,
            NoiseLevel = 0.008f,
            UseGaussianNoise = true,
            Seed = 102
        };

        var transitionEngine = new ChordTransitionTrainerEngine(new ChordTransitionTrainerOptions
        {
            UserId = _userId,
            Mode = TransitionTrainerMode.MetronomePaced,
            SequenceChordIds = ["G", "D"],
            InitialBpm = 60,
            DspWindowCompensationMs = 50.0,
            BpmStep = 5
        });

        var gTarget = ChordRecognitionCatalog.Get("G");
        var dTarget = ChordRecognitionCatalog.Get("D");
        var recordedAttempts = new List<PracticeAttempt>();
        var now = DateTimeOffset.UtcNow;
        TransitionEvaluationResult? lastEval = null;

        // Establish initial chord G
        var gInitSignal = synth.SynthesizeChord("G", 0.65, 0.85, synthOpts);
        var gInitRes = recognizer.EvaluateWindow(gInitSignal.AsSpan((int)(0.14 * SampleRate), 8192), SampleRate, gTarget, AudioChordVerificationMode.Fast);
        Assert.Equal(ChordRecognitionStatus.Confirmed, gInitRes.Status);
        transitionEngine.ProcessDetection(
            TransitionDetectionStatus.Confirmed,
            rawElapsedMs: 450,
            rhythmOffsetMs: 10,
            audioConfidence: gInitRes.Confidence,
            nowUtc: now);

        // 4 consecutive clean transitions (G->D, D->G, G->D, D->G) at 60 BPM
        for (var step = 0; step < 4; step++)
        {
            var isTargetD = step % 2 == 0;
            var chordName = isTargetD ? "D" : "G";
            var target = isTargetD ? dTarget : gTarget;
            var signal = synth.SynthesizeChord(chordName, 0.65, 0.85, synthOpts);
            var res = recognizer.EvaluateWindow(signal.AsSpan((int)(0.14 * SampleRate), 8192), SampleRate, target, AudioChordVerificationMode.Strict);
            Assert.Equal(ChordRecognitionStatus.Confirmed, res.Status);

            lastEval = transitionEngine.ProcessDetection(
                TransitionDetectionStatus.Confirmed,
                rawElapsedMs: 780,
                rhythmOffsetMs: 15,
                audioConfidence: res.Confidence,
                nowUtc: now.AddSeconds((step + 1) * 2));

            if (lastEval.Attempt is not null)
            {
                recordedAttempts.Add(lastEval.Attempt);
            }
        }

        Assert.NotNull(lastEval);
        Assert.Equal(BpmAdjustmentDirection.Increase, lastEval!.BpmSuggestionDirection);
        Assert.True(lastEval.SuggestedBpm > 60);

        await using var scope = _provider.CreateAsyncScope();
        var practiceRepo = scope.ServiceProvider.GetRequiredService<IPracticeRepository>();
        var db = scope.ServiceProvider.GetRequiredService<VoidGuitarDbContext>();

        await practiceRepo.RecordAttemptsBatchAsync(recordedAttempts);
        await practiceRepo.RecalculateAggregatesAsync(_userId);

        var gdSkill = await db.ChordTransitionSkills.FirstAsync(s =>
            s.UserId == _userId && s.FromChordId == "G" && s.ToChordId == "D");
        Assert.Equal(2, gdSkill.TotalAttempts);
        Assert.Equal(2, gdSkill.SuccessfulAttempts);
        Assert.True(gdSkill.MedianTransitionTimeMs <= 800);
    }

    [Fact]
    public async Task Scenario3_FiveMinuteFretboardNoteTraining_AudioPitchAndIsolatedTheorySkill()
    {
        var theoryEngine = new TheoryTrainerEngine(Tuning.Standard, randomSeed: 33);
        var synth = new GuitarSignalSynthesizer();
        var yin = new YinPitchDetector(yinThreshold: 0.15f);
        var now = DateTimeOffset.UtcNow;

        var question = theoryEngine.GenerateQuestion(
            TheoryExerciseType.FindNoteOnFretboard,
            maxFret: 12,
            restrictedStringNumber: 6);

        var targetPc = question.TargetPitchClass!.Value;
        var validFret = Enumerable.Range(0, 13)
            .First(f => Tuning.Standard.GetPitchClass(6, f) == targetPc);
        var freqHz = Tuning.Standard.GetFrequencyHz(6, validFret);

        var signal = synth.SynthesizeNote(freqHz, durationSeconds: 0.35, amplitude: 0.8f, new GuitarSynthOptions
        {
            SampleRate = SampleRate,
            NoiseLevel = 0.002f,
            Seed = 33
        });

        var pitch = yin.Detect(signal.AsSpan(2048, 4096), SampleRate);
        Assert.True(pitch.HasPitch);
        Assert.Equal(targetPc, (PitchClass)(((pitch.MidiNote % 12) + 12) % 12));

        var validation = theoryEngine.ValidateAnswer(
            question,
            TheoryAnswer.FretboardPosition(6, validFret));
        Assert.True(validation.IsCorrect);

        var attempt = new PracticeAttempt
        {
            UserId = _userId,
            ModuleType = PracticeModuleType.Theory,
            TheoryTopicId = "notes-fretboard",
            Outcome = AttemptOutcome.Correct,
            VerificationMethod = VerificationMethod.AudioVerified,
            ResponseTimeMs = 950,
            AudioConfidence = pitch.Confidence,
            CreatedAtUtc = now
        };

        await using var scope = _provider.CreateAsyncScope();
        var practiceRepo = scope.ServiceProvider.GetRequiredService<IPracticeRepository>();
        var db = scope.ServiceProvider.GetRequiredService<VoidGuitarDbContext>();

        await practiceRepo.RecordAttemptAsync(attempt);
        await practiceRepo.RecalculateAggregatesAsync(_userId);

        var theorySkill = await db.TheorySkills.FirstOrDefaultAsync(s => s.UserId == _userId);
        Assert.NotNull(theorySkill);
        Assert.Equal(1, theorySkill!.TotalAttempts);
        Assert.Equal(1, theorySkill.CorrectAttempts);
    }

    [Fact]
    public async Task Scenario4_SongTablatureImport_60PercentLoop_BottleneckAnalysisAndPersistence()
    {
        var samplePath = FindRepoFile(Path.Combine("src", "VoidGuitar.UI", "wwwroot", "samples", "am-c-g-em-etude.musicxml"));
        var xmlBytes = await File.ReadAllBytesAsync(samplePath);

        var parser = new AlphaTabParserService();
        var metadata = await parser.ParseAsync(xmlBytes, "am-c-g-em-etude.musicxml");
        Assert.True(metadata.TotalBars > 0);
        Assert.NotEmpty(metadata.DetectedChords);

        var originalBpm = metadata.InitialTempoBpm > 0 ? metadata.InitialTempoBpm : 90;
        var sixtyPercentBpm = Math.Max(30, (int)Math.Round(originalBpm * 0.6));

        var song = new Song
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            Title = string.IsNullOrWhiteSpace(metadata.Title) ? "Am-C-G-Em Etude" : metadata.Title,
            Artist = metadata.Artist,
            OriginalBpm = originalBpm,
            CurrentPracticeBpm = sixtyPercentBpm,
            Status = SongLearningStatus.Learning,
            ChordSymbols = metadata.DetectedChords.ToList(),
            Files =
            [
                new SongFile
                {
                    Id = Guid.NewGuid(),
                    FileName = "am-c-g-em-etude.musicxml",
                    FileExtension = ".musicxml",
                    StoragePath = samplePath,
                    FileSizeBytes = xmlBytes.LongLength,
                    DetectedTempoBpm = metadata.InitialTempoBpm,
                    DetectedTimeSignature = metadata.TimeSignature,
                    TotalBars = metadata.TotalBars,
                    TrackCount = metadata.Tracks.Count
                }
            ],
            Sections =
            [
                new SongSection
                {
                    Id = Guid.NewGuid(),
                    Name = "Chorus Loop (60%)",
                    Kind = SongSectionKind.Problematic,
                    StartBar = 1,
                    EndBar = Math.Min(4, metadata.TotalBars),
                    CurrentBpm = sixtyPercentBpm,
                    TargetBpm = originalBpm,
                    MasteryScore = 0.45
                }
            ]
        };

        var analyzer = new SongSkillAnalyzer();
        var analysis = analyzer.AnalyzeSong(
            song,
            chordSkills:
            [
                new ChordSkill { UserId = _userId, ChordId = "Am", TotalAttempts = 10, CorrectAttempts = 9, ShapeRecall = 0.9 }
            ],
            transitionSkills:
            [
                new ChordTransitionSkill
                {
                    UserId = _userId,
                    FromChordId = "Am",
                    ToChordId = "C",
                    TotalAttempts = 6,
                    SuccessfulAttempts = 3,
                    MedianTransitionTimeMs = 1650
                }
            ]);

        Assert.False(analysis.IsReadyToPlayAtTargetTempo);
        Assert.NotEmpty(analysis.Recommendations);

        await using var scope = _provider.CreateAsyncScope();
        var songRepo = scope.ServiceProvider.GetRequiredService<ISongRepository>();
        await songRepo.UpsertSongAsync(song);
        await songRepo.UpsertProgressAsync(new SongProgress
        {
            UserId = _userId,
            SongId = song.Id,
            CurrentTempoPercent = 60,
            BestTempoPercent = 60,
            TotalPracticeSeconds = 180,
            LastPracticedAtUtc = DateTimeOffset.UtcNow
        });

        var loaded = await songRepo.GetByIdAsync(song.Id);
        Assert.NotNull(loaded);
        Assert.Single(loaded!.Sections);
        Assert.Equal(sixtyPercentBpm, loaded.Sections[0].CurrentBpm);
        Assert.Equal(originalBpm, loaded.Sections[0].TargetBpm);
    }

    [Fact]
    public async Task Scenario5_DailyWorkout20Min_ExecutionSummaryAndAnalyticsDistinguishAudioVsManual()
    {
        var generator = new DailyWorkoutGenerator();
        var now = DateTimeOffset.UtcNow;

        var plan = generator.GeneratePlan(new DailyWorkoutRequest
        {
            UserId = _userId,
            TotalMinutes = 20,
            NowUtc = now
        });

        Assert.Equal(20, plan.PlannedDurationMinutes);
        Assert.Equal(20, plan.Blocks.Sum(b => b.DurationMinutes));
        foreach (var block in plan.Blocks)
        {
            block.IsCompleted = true;
        }

        var sessionAttempts = new List<PracticeAttempt>
        {
            new()
            {
                UserId = _userId,
                ModuleType = PracticeModuleType.Transitions,
                FromChordId = "G",
                ToChordId = "D",
                Outcome = AttemptOutcome.Correct,
                VerificationMethod = VerificationMethod.AudioVerified,
                TransitionTimeMs = 780,
                Bpm = 70,
                AudioConfidence = 0.91,
                CreatedAtUtc = now
            },
            new()
            {
                UserId = _userId,
                ModuleType = PracticeModuleType.Chords,
                TargetChordId = "Am",
                Outcome = AttemptOutcome.Correct,
                VerificationMethod = VerificationMethod.ManualConfirmation,
                ResponseTimeMs = 1200,
                CreatedAtUtc = now.AddSeconds(10)
            }
        };

        var summaryBuilder = new DailyWorkoutSummaryBuilder();
        var summary = summaryBuilder.Build(plan, sessionAttempts, historicalAttempts: [], activeDurationSeconds: 20 * 60);
        Assert.Equal(20, summary.ActualDurationMinutes);
        Assert.Equal(100.0, summary.OverallAccuracyPercent);

        await using var scope = _provider.CreateAsyncScope();
        var practiceRepo = scope.ServiceProvider.GetRequiredService<IPracticeRepository>();
        await practiceRepo.SavePlanAsync(plan);
        await practiceRepo.RecordAttemptsBatchAsync(sessionAttempts);
        await practiceRepo.RecalculateAggregatesAsync(_userId);

        var analyticsService = scope.ServiceProvider.GetRequiredService<AnalyticsService>();
        var db = scope.ServiceProvider.GetRequiredService<VoidGuitarDbContext>();
        var attempts = await db.PracticeAttempts.Where(a => a.UserId == _userId).ToListAsync();
        var report = analyticsService.BuildReport(new AnalyticsInput
        {
            UserId = _userId,
            Attempts = attempts,
            PeriodDays = 30,
            NowUtc = now
        });

        Assert.Equal(1, report.Summary.AudioVerifiedAttempts);
        Assert.Equal(1, report.Summary.ManualConfirmationAttempts);
        Assert.Equal(2, report.Summary.TotalAttempts);
    }

    private static string FindRepoFile(string relativePath)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, relativePath);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate '{relativePath}' from '{AppContext.BaseDirectory}'.");
    }
}
