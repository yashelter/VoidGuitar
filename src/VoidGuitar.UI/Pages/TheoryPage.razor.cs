using System.Diagnostics;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using VoidGuitar.Audio;
using VoidGuitar.Audio.Abstractions;
using VoidGuitar.Core.Catalogs;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;
using VoidGuitar.Core.Music;
using VoidGuitar.Core.Training;
using VoidGuitar.Storage.Repositories;
using VoidGuitar.UI.Audio;
using VoidGuitar.UI.State;
using VoidGuitar.UI.Components.Svg;

namespace VoidGuitar.UI.Pages;

public partial class TheoryPage
{
    private enum TheoryTab { Lessons = 0, Topics = 1 }
    private enum LessonView { Roadmap, Player }
    private enum LessonStep { Theory, Check }

    private static readonly (TheoryExerciseType Type, string Label, string ShortLabel)[] ExerciseTypeMeta =
    [
        (TheoryExerciseType.FindNoteOnFretboard, "1. Найти ноту на грифе", "Найти на грифе"),
        (TheoryExerciseType.IdentifyFretboardPosition, "2. Назвать ноту по позиции", "Позиция грифа"),
        (TheoryExerciseType.ReadNoteOnStaff, "3. Нота на нотном стане", "Нотный стан"),
        (TheoryExerciseType.TranslateRussianSymbol, "4. Перевод До ↔ C", "Перевод"),
        (TheoryExerciseType.IdentifyDuration, "5. Определить длительность", "Длительность"),
        (TheoryExerciseType.BuildRhythmBar, "6. Собрать ритм-такт", "Ритм-такт"),
        (TheoryExerciseType.EvaluateRhythmTap, "7. Простучать ритм", "Ритм-тап"),
        (TheoryExerciseType.ReadShortMelody, "8. Прочитать мелодию", "Мелодия"),
        (TheoryExerciseType.PlaySingleNote, "9. Сыграть ноту по звуку", "Сыграть ноту"),
        (TheoryExerciseType.IdentifyIntervalOrChordFormula, "10. Интервал / формула аккорда", "Формула аккорда"),
        (TheoryExerciseType.BuildChordFormula, "11. Собрать аккорд из нот", "Сборка аккорда")
    ];

    private static readonly PitchClass[] NaturalOrCommonPitchClasses =
    [
        PitchClass.C, PitchClass.CSharp, PitchClass.D, PitchClass.DSharp,
        PitchClass.E, PitchClass.F, PitchClass.FSharp, PitchClass.G,
        PitchClass.GSharp, PitchClass.A, PitchClass.ASharp, PitchClass.B
    ];

    [Inject] private UiDataAccessService DataAccess { get; set; } = default!;
    [Inject] private TrainingAudioSessionBridge AudioBridge { get; set; } = default!;
    [Inject] private IServiceProvider Services { get; set; } = default!;

    private const int LessonBasicsQuestionCount = 5;

    private TheoryTab _tab = TheoryTab.Lessons;
    private LessonView _lessonView = LessonView.Roadmap;
    private LessonStep _lessonStep = LessonStep.Theory;
    private int _slideIndex;
    private bool _lessonCompleted;
    private string _currentLessonId = "theory-stage-1";
    private bool _topicDrillActive;
    private readonly HashSet<string> _selectedTopics = new(StringComparer.OrdinalIgnoreCase);
    private readonly Random _topicRandom = new();

    private bool _isLoading = true;
    private Guid _userId;
    private UserSettings _userSettings = new();
    private DeviceSettings _deviceSettings = new();
    private const int NOTE_COOLDOWN_MS = 350;
    private const int ATTACK_SETTLE_MS = 45;
    private long _onsetTimestamp;
    private long _lastAttemptTimestamp;
    private Tuning _activeTuning = Tuning.Standard;
    private TheoryTrainerEngine _engine = new();
    private MetronomeUiController? _metronome;

    private IReadOnlyList<TopicProgressionItem> _progression = [];
    private Dictionary<string, TheorySkill> _skillsByTopic = new(StringComparer.OrdinalIgnoreCase);

    private PracticeSession _session = new();
    private bool _sessionStarted;
    private bool _sessionCompleted;
    private bool _isPaused;
    private bool _showHint;
    private bool _awaitingNext;
    private long _questionStartStamp;

    private string _activeTopicId = "theory-stage-1";
    private TheoryExerciseType? _forcedExerciseType;
    private TheoryQuestion? _currentQuestion;
    private TheoryValidationResult? _lastValidation;

    // Micro-lesson state
    private TheoryLessonExample? _selectedExample;
    private FretboardPosition? _lessonPlayedPos;
    private string? _audioFeedbackText;

    // Interactive mode states
    private List<FretboardMarker> _fretboardMarkers = [];
    private List<FretboardMarker> _melodyFretMarkers = [];
    private FretboardPosition? _playedNotePosition;
    private List<RhythmDurationKind> _builtRhythmTokens = [];
    private readonly List<double> _tapTimestampsMs = [];
    private long _tapOriginStamp;
    private List<string> _melodyAnswers = [];
    private int _activeMelodySlot;
    private List<string> _selectedNoteTokens = [];

    // Audio mode 9
    private bool _singleNoteMicEnabled;
    private bool _subscribedPitch;
    private LivePitchReading _livePitchReading;

    private TheoryMicroLesson CurrentMicroLesson => _engine.GetMicroLesson(_activeTopicId);
    private int ActiveStageOrder => CurrentMicroLesson.StageOrder;
    private int CoveredCount => _engine.GetCoveredItemKeys(_userId, _activeTopicId).Count;
    private int RequiredCoverage => _engine.GetRequiredCoverageCount(_activeTopicId);

    private string? NextLessonId =>
        _progression.OrderBy(p => p.Topic.StageOrder)
            .SkipWhile(p => !string.Equals(p.Topic.Id, _activeTopicId, StringComparison.OrdinalIgnoreCase))
            .Skip(1)
            .Select(p => p.Topic.Id)
            .FirstOrDefault();

    private int CoveragePercent =>
        RequiredCoverage <= 0 ? 0 : Math.Clamp((int)Math.Round(100.0 * CoveredCount / RequiredCoverage), 0, 100);

    private TheoryDifficultyTier CurrentLessonTier =>
        _session.SuccessfulAttempts < LessonBasicsQuestionCount
            ? TheoryDifficultyTier.Tier1_Basics
            : TheoryDifficultyTier.Tier3_Full;

    protected override async Task OnInitializedAsync()
    {
        _metronome = Services.GetService<MetronomeUiController>();
        _userId = await DataAccess.EnsureInitializedAsync();
        _userSettings = await DataAccess.GetUserSettingsAsync();
        _activeTuning = await DataAccess.ResolveTuningAsync(_userSettings.ActiveTuningId);
        _engine = new TheoryTrainerEngine(_activeTuning);
        var settingsRepo = Services.GetService<ISettingsRepository>();
        if (settingsRepo is not null)
        {
            _deviceSettings = await settingsRepo.GetDeviceSettingsAsync(_userId);
        }

        await RefreshProgressionAsync();
        _activeTopicId = _currentLessonId;
        _selectedExample = CurrentMicroLesson.Examples.FirstOrDefault();
        _isLoading = false;
    }

    private async Task RefreshProgressionAsync()
    {
        var skills = await DataAccess.GetTheorySkillsAsync();
        foreach (TheorySkill skill in skills)
        {
            _engine.RestoreCoverage(skill);
        }

        _skillsByTopic = skills.ToDictionary(s => s.TheoryTopicId, StringComparer.OrdinalIgnoreCase);
        _progression = _engine.GetTopicProgression(skills);
        var firstIncomplete = _progression
            .OrderBy(p => p.Topic.StageOrder)
            .FirstOrDefault(p => p.Status is TheoryTopicStatus.InProgress or TheoryTopicStatus.NotStarted);
        _currentLessonId = firstIncomplete?.Topic.Id ?? _progression.OrderBy(p => p.Topic.StageOrder).Last().Topic.Id;
    }

    private async Task SwitchTabAsync(TheoryTab tab)
    {
        if (_tab == tab)
        {
            return;
        }

        await StopSingleNoteAudioAsync();
        _tab = tab;
        _audioFeedbackText = null;
        _sessionCompleted = false;
        _currentQuestion = null;
        _sessionStarted = false;
        _topicDrillActive = false;
        _lessonCompleted = false;
        if (tab == TheoryTab.Lessons)
        {
            _lessonView = LessonView.Roadmap;
        }
    }

    private async Task OpenLessonAsync(string topicId)
    {
        await StopSingleNoteAudioAsync();
        _activeTopicId = topicId;
        _lessonView = LessonView.Player;
        _lessonStep = LessonStep.Theory;
        _slideIndex = 0;
        _lessonCompleted = false;
        _sessionCompleted = false;
        _currentQuestion = null;
        _sessionStarted = false;
        _selectedExample = CurrentMicroLesson.Examples.FirstOrDefault();
        _lessonPlayedPos = null;
        _audioFeedbackText = null;
    }

    private async Task BackToRoadmapAsync()
    {
        await StopSingleNoteAudioAsync();
        if (_sessionStarted && !_sessionCompleted)
        {
            await FinishSessionQuietlyAsync();
        }

        _lessonView = LessonView.Roadmap;
        _lessonStep = LessonStep.Theory;
        _currentQuestion = null;
        _sessionCompleted = false;
        _lessonCompleted = false;
        _sessionStarted = false;
    }

    private void PrevSlide() => _slideIndex = Math.Max(0, _slideIndex - 1);

    private void NextSlide() =>
        _slideIndex = Math.Min(Math.Max(0, CurrentMicroLesson.Slides.Count - 1), _slideIndex + 1);

    private async Task OpenTheoryStepAsync()
    {
        await StopSingleNoteAudioAsync();
        _lessonStep = LessonStep.Theory;
        _currentQuestion = null;
        _audioFeedbackText = null;
        _selectedExample ??= CurrentMicroLesson.Examples.FirstOrDefault();
    }

    private async Task StartLessonCheckAsync()
    {
        _lessonStep = LessonStep.Check;
        _lessonCompleted = false;
        _sessionCompleted = false;
        _audioFeedbackText = null;
        _forcedExerciseType = null;
        _sessionStarted = false;
        await EnsureSessionStartedAsync();
        LoadQuestion(_engine.GenerateQuestionForTopic(_activeTopicId, tier: CurrentLessonTier));
    }

    private async Task ContinueLessonPracticeAsync()
    {
        _lessonCompleted = false;
        await NextQuestionAsync();
    }

    private async Task GoToNextLessonAsync()
    {
        var next = NextLessonId;
        if (next is null)
        {
            await BackToRoadmapAsync();
            return;
        }

        if (_sessionStarted && !_sessionCompleted)
        {
            await FinishSessionQuietlyAsync();
        }

        await OpenLessonAsync(next);
    }

    private void ToggleTopic(string topicId)
    {
        if (!_selectedTopics.Add(topicId))
        {
            _selectedTopics.Remove(topicId);
        }
    }

    private void ToggleSelectAllTopics()
    {
        if (_selectedTopics.Count == _progression.Count)
        {
            _selectedTopics.Clear();
        }
        else
        {
            foreach (var p in _progression)
            {
                _selectedTopics.Add(p.Topic.Id);
            }
        }
    }

    private string NextDrillTopicId()
    {
        var ids = _selectedTopics.OrderBy(id => id, StringComparer.OrdinalIgnoreCase).ToList();
        return ids[_topicRandom.Next(ids.Count)];
    }

    private async Task StartTopicDrillAsync()
    {
        if (_selectedTopics.Count == 0)
        {
            return;
        }

        _topicDrillActive = true;
        _sessionCompleted = false;
        _sessionStarted = false;
        _forcedExerciseType = null;
        _activeTopicId = NextDrillTopicId();
        await EnsureSessionStartedAsync();
        LoadQuestion(_engine.GenerateQuestionForTopic(_activeTopicId, tier: TheoryDifficultyTier.Tier3_Full));
    }

    private async Task BackToTopicPickerAsync()
    {
        await StopSingleNoteAudioAsync();
        if (_sessionStarted && !_sessionCompleted)
        {
            await FinishSessionQuietlyAsync();
        }

        _topicDrillActive = false;
        _currentQuestion = null;
        _sessionCompleted = false;
        _sessionStarted = false;
    }

    private async Task FinishSessionQuietlyAsync()
    {
        _session.EndedAtUtc = DateTimeOffset.UtcNow;
        _session.ActiveDurationSeconds = Math.Max(0, (int)(_session.EndedAtUtc.Value - _session.StartedAtUtc).TotalSeconds);
        await DataAccess.UpdateSessionAsync(_session);
    }

    private async Task SkipTopicAsync(string topicId)
    {
        var skill = GetOrCreateSkill(topicId);
        _engine.MarkTopicSkipped(skill);
        await DataAccess.UpsertTheorySkillAsync(skill);
        await RefreshProgressionAsync();
    }

    private async Task PlayLessonExampleAsync(TheoryLessonExample ex)
    {
        _selectedExample = ex;
        if (ex.StringNumber.HasValue && ex.Fret.HasValue)
        {
            _lessonPlayedPos = new FretboardPosition(ex.StringNumber.Value, ex.Fret.Value, ex.MidiNote, Label: ex.Label);
        }

        var freqs = ex.EffectiveMidiNotes
            .Select(m => NoteNameHelper.MidiToFrequencyHz(m))
            .ToArray();

        await PlayFrequenciesAsync(freqs, ex.RussianLabel);
    }

    private async Task HandleLessonFretTapAsync(FretboardPosition pos)
    {
        _lessonPlayedPos = pos;
        if (pos.MidiNote.HasValue)
        {
            var hz = NoteNameHelper.MidiToFrequencyHz(pos.MidiNote.Value);
            var label = $"{pos.StringNumber} стр., {pos.Fret} лад ({pos.Label})";
            await PlayFrequenciesAsync([hz], label);
        }
    }

    private Task PlayQuestionTargetAsync(TheoryQuestion q)
    {
        if (q.TargetFrequenciesHz.Count > 0)
        {
            return PlayFrequenciesAsync(q.TargetFrequenciesHz, q.TargetChordOrIntervalName ?? q.TargetNoteSymbol ?? "Звук");
        }

        if (q.TargetFrequencyHz.HasValue)
        {
            return PlayFrequenciesAsync([q.TargetFrequencyHz.Value], q.TargetNoteSymbol ?? "Нота");
        }

        return Task.CompletedTask;
    }

    private Task PlayValidationCorrectionAsync(TheoryValidationResult validation) =>
        PlayFrequenciesAsync(validation.CorrectionFrequenciesHz, "Правильный ответ");

    private async Task PlayFrequenciesAsync(IReadOnlyList<double> freqs, string label)
    {
        if (freqs.Count == 0)
        {
            _audioFeedbackText = label;
            return;
        }

        if (!AudioBridge.HasAudioOutput)
        {
            _audioFeedbackText = $"{label} ({freqs[0]:F1} Гц · без звука)";
            return;
        }

        _audioFeedbackText = $"♪ {label}";
        if (freqs.Count == 1)
        {
            await AudioBridge.PreviewNoteHzAsync(freqs[0]);
        }
        else
        {
            await AudioBridge.PreviewFrequenciesSequenceAsync(freqs, 0.14);
        }
    }

    private static IReadOnlyList<StaffNoteItem> BuildTimeSignaturePreviewNotes(string timeSignature)
    {
        return timeSignature switch
        {
            "2/4" => [new(4, RhythmDurationKind.Quarter), new(4, RhythmDurationKind.Quarter)],
            "3/4" => [new(4, RhythmDurationKind.Quarter), new(4, RhythmDurationKind.Quarter), new(4, RhythmDurationKind.Quarter)],
            "6/8" => Enumerable.Repeat(new StaffNoteItem(4, RhythmDurationKind.Eighth), 6).ToList(),
            _ => Enumerable.Repeat(new StaffNoteItem(4, RhythmDurationKind.Quarter), 4).ToList()
        };
    }

    private async Task EnsureSessionStartedAsync()
    {
        if (_sessionStarted && !_sessionCompleted)
        {
            return;
        }

        _session = new PracticeSession
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            ModuleType = PracticeModuleType.Theory,
            ModeName = _forcedExerciseType?.ToString() ?? _activeTopicId,
            StartedAtUtc = DateTimeOffset.UtcNow
        };
        _sessionStarted = true;
        _sessionCompleted = false;
        await DataAccess.StartSessionAsync(_session);
    }

    private void LoadQuestion(TheoryQuestion question)
    {
        _currentQuestion = question;
        _lastValidation = null;
        _showHint = false;
        _awaitingNext = false;
        _questionStartStamp = Stopwatch.GetTimestamp();

        _builtRhythmTokens = [];
        _tapTimestampsMs.Clear();
        _tapOriginStamp = 0;
        _playedNotePosition = null;
        _livePitchReading = default;
        _selectedNoteTokens = [];

        _fretboardMarkers = [];
        if (question.HighlightedStringNumber.HasValue && question.HighlightedFret.HasValue)
        {
            _fretboardMarkers.Add(new FretboardMarker(
                question.HighlightedStringNumber.Value,
                question.HighlightedFret.Value,
                FretboardMarkerState.Target,
                question.ExerciseType == TheoryExerciseType.IdentifyFretboardPosition ? "?" : question.TargetNoteSymbol));
        }
        else if (question.TargetFretboardPositions.Count > 0 &&
                 question.ExerciseType is TheoryExerciseType.IdentifyIntervalOrChordFormula or TheoryExerciseType.BuildChordFormula)
        {
            foreach (var pos in question.TargetFretboardPositions)
            {
                _fretboardMarkers.Add(new FretboardMarker(
                    pos.StringNumber,
                    pos.Fret,
                    FretboardMarkerState.Target,
                    NoteNameHelper.ToSymbol(pos.PitchClass, question.PreferFlats)));
            }
        }

        _melodyAnswers = Enumerable.Repeat(string.Empty, question.MelodyNotes.Count).ToList();
        _activeMelodySlot = 0;
        _melodyFretMarkers = question.MelodyNotes
            .Select(m => new FretboardMarker(
                m.SuggestedString,
                m.SuggestedFret,
                FretboardMarkerState.Target,
                (m.Index + 1).ToString()))
            .ToList();
    }

    private async Task NextQuestionAsync()
    {
        await StopSingleNoteAudioAsync();
        if (_tab == TheoryTab.Topics && _selectedTopics.Count > 0)
        {
            _activeTopicId = NextDrillTopicId();
            LoadQuestion(_engine.GenerateQuestionForTopic(_activeTopicId, tier: TheoryDifficultyTier.Tier3_Full));
        }
        else
        {
            LoadQuestion(_engine.GenerateQuestionForTopic(_activeTopicId, tier: CurrentLessonTier));
        }
    }

    private async Task SubmitFretboardClickAsync(FretboardPosition pos)
    {
        if (_currentQuestion is null || _awaitingNext)
        {
            return;
        }

        var validation = await EvaluateAndPersistAsync(TheoryAnswer.FretboardPosition(pos.StringNumber, pos.Fret), VerificationMethod.InteractiveUi);
        var markers = new List<FretboardMarker>
        {
            new(
                pos.StringNumber,
                pos.Fret,
                validation.IsCorrect ? FretboardMarkerState.Correct : FretboardMarkerState.Wrong,
                pos.Label)
        };

        if (!validation.IsCorrect && validation.CorrectionFretboardPositions.Count > 0)
        {
            foreach (var corr in validation.CorrectionFretboardPositions)
            {
                if (corr.StringNumber == pos.StringNumber && corr.Fret == pos.Fret)
                {
                    continue;
                }

                markers.Add(new FretboardMarker(
                    corr.StringNumber,
                    corr.Fret,
                    FretboardMarkerState.Correct,
                    NoteNameHelper.ToSymbol(corr.PitchClass, _currentQuestion.PreferFlats)));
            }
        }

        _fretboardMarkers = markers;
    }

    private Task SubmitTextAnswerAsync(string answerText) =>
        EvaluateAndPersistAsync(TheoryAnswer.NoteName(answerText), VerificationMethod.InteractiveUi);

    private void ToggleChordNoteToken(string token)
    {
        var idx = _selectedNoteTokens.FindIndex(t => string.Equals(t, token, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
        {
            _selectedNoteTokens.RemoveAt(idx);
        }
        else
        {
            _selectedNoteTokens.Add(token);
        }
    }

    private void ClearChordNoteTokens() => _selectedNoteTokens.Clear();

    private Task SubmitBuildChordFormulaAsync() =>
        EvaluateAndPersistAsync(TheoryAnswer.NoteTokens(_selectedNoteTokens), VerificationMethod.InteractiveUi);

    private void AddRhythmToken(RhythmDurationKind kind) => _builtRhythmTokens.Add(kind);

    private void RemoveLastRhythmToken()
    {
        if (_builtRhythmTokens.Count > 0)
        {
            _builtRhythmTokens.RemoveAt(_builtRhythmTokens.Count - 1);
        }
    }

    private void ClearRhythmTokens() => _builtRhythmTokens.Clear();

    private Task SubmitRhythmBarAsync() =>
        EvaluateAndPersistAsync(TheoryAnswer.RhythmSequence(_builtRhythmTokens), VerificationMethod.InteractiveUi);

    private async Task SyncMetronomeForTapAsync(TheoryQuestion question)
    {
        if (_metronome is null)
        {
            return;
        }

        var parts = (question.TimeSignature ?? "4/4").Split('/');
        var ts = parts.Length == 2 && int.TryParse(parts[0], out var num) && int.TryParse(parts[1], out var den)
            ? new MetronomeTimeSignature(num, den)
            : MetronomeTimeSignature.FourFour;

        _metronome.UpdateOptions(o => o with
        {
            Bpm = Math.Clamp(question.TargetBpm, 20, 260),
            TimeSignature = ts
        });
        await _metronome.TogglePlaybackAsync();
    }

    private async Task RegisterRhythmTapAsync(TheoryQuestion question)
    {
        var now = Stopwatch.GetTimestamp();
        if (_tapOriginStamp == 0)
        {
            _tapOriginStamp = now;
            _tapTimestampsMs.Add(0.0);
        }
        else
        {
            _tapTimestampsMs.Add(Stopwatch.GetElapsedTime(_tapOriginStamp, now).TotalMilliseconds);
        }

        if (_tapTimestampsMs.Count >= question.ExpectedTapTimesMs.Count && question.ExpectedTapTimesMs.Count > 0)
        {
            await SubmitRhythmTapAsync();
        }
    }

    private void ResetRhythmTaps()
    {
        _tapTimestampsMs.Clear();
        _tapOriginStamp = 0;
    }

    private Task SubmitRhythmTapAsync() =>
        EvaluateAndPersistAsync(TheoryAnswer.RhythmTaps(_tapTimestampsMs), VerificationMethod.InteractiveUi);

    private void FillMelodySlot(string noteSymbol)
    {
        if (_melodyAnswers.Count == 0)
        {
            return;
        }

        var idx = Math.Clamp(_activeMelodySlot, 0, _melodyAnswers.Count - 1);
        _melodyAnswers[idx] = noteSymbol;
        var nextEmpty = _melodyAnswers.FindIndex(idx + 1, string.IsNullOrWhiteSpace);
        if (nextEmpty >= 0)
        {
            _activeMelodySlot = nextEmpty;
        }
        else if (idx + 1 < _melodyAnswers.Count)
        {
            _activeMelodySlot = idx + 1;
        }
    }

    private Task SubmitMelodyAsync() =>
        EvaluateAndPersistAsync(TheoryAnswer.MelodyNotes(_melodyAnswers), VerificationMethod.InteractiveUi);

    private Task SubmitManualPlayAsync(bool confirmed) =>
        EvaluateAndPersistAsync(TheoryAnswer.ManualPlayConfirmation(confirmed), VerificationMethod.ManualConfirmation);

    private async Task<TheoryValidationResult> EvaluateAndPersistAsync(
        TheoryAnswer answer,
        VerificationMethod method)
    {
        var question = _currentQuestion!;
        var validation = _engine.ValidateAnswer(question, answer);
        _lastValidation = validation;
        _awaitingNext = validation.Outcome is AttemptOutcome.Correct or AttemptOutcome.Incorrect;

        if (!validation.IsCorrect
            && validation.CorrectionFretboardPositions.Count > 0
            && question.ExerciseType != TheoryExerciseType.FindNoteOnFretboard)
        {
            _fretboardMarkers = validation.CorrectionFretboardPositions
                .Select(c => new FretboardMarker(
                    c.StringNumber,
                    c.Fret,
                    FretboardMarkerState.Correct,
                    NoteNameHelper.ToSymbol(c.PitchClass, question.PreferFlats)))
                .ToList();
        }

        var elapsedMs = (int)Math.Round(Stopwatch.GetElapsedTime(_questionStartStamp).TotalMilliseconds);
        var skill = GetOrCreateSkill(question.TopicId);
        var attempt = _engine.RecordAttempt(
            _userId,
            skill,
            question,
            validation,
            method,
            elapsedMs,
            _session.Id);
        attempt.DetailsJson = System.Text.Json.JsonSerializer.Serialize(new { score = validation.Score });

        if (validation.Outcome != AttemptOutcome.Skipped)
        {
            _session.TotalAttempts++;
            if (validation.IsCorrect)
            {
                _session.SuccessfulAttempts++;
            }
        }

        await DataAccess.RecordAttemptAsync(attempt);
        await DataAccess.UpdateSessionAsync(_session);
        await RefreshProgressionAsync();
        if (_tab == TheoryTab.Lessons && RequiredCoverage > 0 && CoveredCount >= RequiredCoverage)
        {
            _lessonCompleted = true;
        }

        return validation;
    }

    private async Task ToggleSingleNoteAudioAsync()
    {
        if (_singleNoteMicEnabled)
        {
            await StopSingleNoteAudioAsync();
            return;
        }

        if (!AudioBridge.HasAudioInput || _deviceSettings.InputMode == AudioSourceMode.ManualOnly)
        {
            _singleNoteMicEnabled = false;
            return;
        }

        var session = await AudioBridge.StartSessionAsync(AudioAnalysisMode.SingleNote);
        if (session is null)
        {
            _singleNoteMicEnabled = false;
            return;
        }

        _singleNoteMicEnabled = true;
        if (!_subscribedPitch)
        {
            session.OnsetDetected += HandleOnset;
            session.PitchDetected += HandlePitchDetected;
            _subscribedPitch = true;
        }
    }

    private async Task StopSingleNoteAudioAsync()
    {
        _singleNoteMicEnabled = false;
        if (_subscribedPitch && AudioBridge.LiveSession is not null)
        {
            AudioBridge.LiveSession.OnsetDetected -= HandleOnset;
            _onsetTimestamp = 0;
            AudioBridge.LiveSession.PitchDetected -= HandlePitchDetected;
            _subscribedPitch = false;
        }

        await AudioBridge.StopSessionAsync();
    }

    private void HandleOnset(OnsetDetectionResult onset)
    {
        long timestamp = Stopwatch.GetTimestamp();
        _ = InvokeAsync(() =>
        {
            if (_singleNoteMicEnabled && !_isPaused && !_awaitingNext &&
                (_lastAttemptTimestamp == 0 || Stopwatch.GetElapsedTime(_lastAttemptTimestamp, timestamp).TotalMilliseconds >= NOTE_COOLDOWN_MS))
            {
                _onsetTimestamp = timestamp;
            }
        });
    }

    private void HandlePitchDetected(LivePitchReading reading)
    {
        InvokeAsync(async () =>
        {
            if (!_singleNoteMicEnabled || _currentQuestion?.ExerciseType != TheoryExerciseType.PlaySingleNote || _awaitingNext || _isPaused)
            {
                return;
            }

            _livePitchReading = reading;
            var minConfidence = (float)Math.Clamp(_deviceSettings.ConfidenceThreshold, 0.40, 0.95);
            if (reading.HasPitch && reading.Confidence >= minConfidence && _onsetTimestamp != 0 &&
                Stopwatch.GetElapsedTime(_onsetTimestamp).TotalMilliseconds is >= ATTACK_SETTLE_MS and < NOTE_COOLDOWN_MS)
            {
                _onsetTimestamp = 0;
                _lastAttemptTimestamp = Stopwatch.GetTimestamp();
                _playedNotePosition = Enumerable.Range(1, _activeTuning.StringCount)
                    .OrderByDescending(number => number == _currentQuestion.HighlightedStringNumber)
                    .Select(number => new FretboardPosition(number, reading.MidiNote - _activeTuning.GetMidiNote(number, 0), reading.MidiNote))
                    .FirstOrDefault(position => position.Fret is >= 0 and <= 12);
                var validation = await EvaluateAndPersistAsync(
                    TheoryAnswer.PlayedAudio(reading.FrequencyHz, reading.Confidence),
                    VerificationMethod.AudioVerified);

                if (validation.Outcome != AttemptOutcome.Correct)
                {
                    _awaitingNext = false;
                }
            }

            StateHasChanged();
        });
    }

    private void TogglePause() => _isPaused = !_isPaused;
    private void ToggleHint() => _showHint = !_showHint;

    private async Task RepeatQuestionAsync()
    {
        if (_currentQuestion is not null)
        {
            await StopSingleNoteAudioAsync();
            LoadQuestion(_currentQuestion);
        }
    }

    private Task SkipQuestionAsync() => NextQuestionAsync();

    private async Task FinishSessionAsync()
    {
        await StopSingleNoteAudioAsync();
        _session.EndedAtUtc = DateTimeOffset.UtcNow;
        _session.ActiveDurationSeconds = Math.Max(0, (int)(_session.EndedAtUtc.Value - _session.StartedAtUtc).TotalSeconds);
        await DataAccess.UpdateSessionAsync(_session);
        _sessionCompleted = true;
    }

    private async Task RestartTrainerAsync()
    {
        _sessionCompleted = false;
        if (_tab == TheoryTab.Topics)
        {
            await StartTopicDrillAsync();
        }
        else
        {
            await StartLessonCheckAsync();
        }
    }

    private TheorySkill GetOrCreateSkill(string topicId)
    {
        if (_skillsByTopic.TryGetValue(topicId, out var existing))
        {
            return existing;
        }

        var created = new TheorySkill
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            TheoryTopicId = topicId
        };
        _skillsByTopic[topicId] = created;
        return created;
    }

    private static StaffNoteItem BuildStaffNote(TheoryQuestion q)
    {
        if (q.StaffStepsFromE4.HasValue)
        {
            return new StaffNoteItem(q.StaffStepsFromE4.Value, RhythmDurationKind.Quarter, q.Accidental ?? string.Empty, q.TargetNoteSymbol);
        }

        if (q.WrittenMidiNote.HasValue)
        {
            return StaffNoteItem.FromWrittenMidi(q.WrittenMidiNote.Value, RhythmDurationKind.Quarter, q.PreferFlats, q.TargetNoteSymbol);
        }

        if (q.TargetMidiNote.HasValue)
        {
            return StaffNoteItem.FromSoundingMidi(q.TargetMidiNote.Value, RhythmDurationKind.Quarter, q.PreferFlats, q.TargetNoteSymbol);
        }

        return new StaffNoteItem(4, RhythmDurationKind.Quarter);
    }

    private static string BuildQuestionHint(TheoryQuestion q) => q.ExerciseType switch
    {
        TheoryExerciseType.FindNoteOnFretboard => $"Ищите {q.TargetNoteSymbol} ({q.TargetRussianName}) по открытым струнам E–A–D–G–B–E.",
        TheoryExerciseType.IdentifyFretboardPosition => $"Отсчитайте {q.HighlightedFret} полутонов вверх от открытой {q.HighlightedStringNumber}-й струны.",
        TheoryExerciseType.ReadNoteOnStaff => "Нижняя линейка — Ми (E4 в записи), вторая снизу — Соль (G4), выше идут B4, D5, F5.",
        TheoryExerciseType.BuildRhythmBar => "Целая = 16/16, половинная = 8/16, четвертная = 4/16, восьмая = 2/16, шестнадцатая = 1/16.",
        TheoryExerciseType.PlaySingleNote when q.HighlightedStringNumber.HasValue => $"Удобная позиция: {q.HighlightedStringNumber}-я струна, {q.HighlightedFret}-й лад.",
        TheoryExerciseType.IdentifyIntervalOrChordFormula or TheoryExerciseType.BuildChordFormula => "Мажор = 1–3–5 (4+3 пт), Минор = 1–b3–5 (3+4 пт), Септ = 1–3–5–b7.",
        _ => string.Empty
    };

    private static string GetExerciseShortTitle(TheoryExerciseType type) =>
        ExerciseTypeMeta.FirstOrDefault(e => e.Type == type).ShortLabel ?? type.ToString();

    private static string FormatTopicStatus(TheoryTopicStatus status) => status switch
    {
        TheoryTopicStatus.Completed => "Освоено",
        TheoryTopicStatus.InProgress => "В процессе",
        TheoryTopicStatus.Skipped => "Пропущено",
        _ => "Не начато"
    };

    public async ValueTask DisposeAsync()
    {
        await StopSingleNoteAudioAsync();
    }
}
