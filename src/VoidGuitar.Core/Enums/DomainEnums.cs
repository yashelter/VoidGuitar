namespace VoidGuitar.Core.Enums;

/// <summary>
/// UI color theme preference.
/// </summary>
public enum ThemePreference
{
    System = 0,
    Light = 1,
    Dark = 2
}

/// <summary>
/// Supported guitar body types.
/// </summary>
public enum GuitarType
{
    Acoustic = 0,
    Electric = 1,
    Classical = 2
}

/// <summary>
/// Preferred orientation for chord fingerings.
/// </summary>
public enum ChordDiagramOrientation
{
    Vertical = 0,
    Horizontal = 1
}

/// <summary>
/// Audio input capture mode configured per device.
/// </summary>
public enum AudioSourceMode
{
    Microphone = 0,
    AudioInterface = 1,
    ManualOnly = 2
}

/// <summary>
/// Harmonic quality / category of a chord.
/// </summary>
public enum ChordType
{
    Major = 0,
    Minor = 1,
    Dominant7 = 2,
    Major7 = 3,
    Minor7 = 4,
    Sus2 = 5,
    Sus4 = 6,
    Power = 7,
    Diminished = 8,
    Augmented = 9,
    Add9 = 10,
    Other = 99
}

/// <summary>
/// Left-hand finger assignment on a chord diagram.
/// </summary>
public enum FingerNumber
{
    None = 0,
    Index = 1,
    Middle = 2,
    Ring = 3,
    Pinky = 4,
    Thumb = 5
}

/// <summary>
/// Chord recognition strictness mode.
/// </summary>
public enum ChordVerificationMode
{
    Fast = 0,
    Strict = 1
}

/// <summary>
/// Training mode for the chord memorization module (Modes A-E).
/// </summary>
public enum ChordTrainerMode
{
    NameToChord = 0,
    ShapeToName = 1,
    RussianToSymbol = 2,
    SymbolToRussian = 3,
    AdaptiveRandom = 4
}

/// <summary>
/// Five progressive hint levels for chord training.
/// </summary>
public enum ChordHintLevel
{
    None = 0,
    NameTypeAndNotes = 1,
    SoundingMutedAndBass = 2,
    PartialShape = 3,
    FullShape = 4,
    AudioPreview = 5
}

/// <summary>
/// Music theory curriculum domain areas.
/// </summary>
public enum TheoryCategory
{
    NotesAndNotation = 0,
    Fretboard = 1,
    StaffReading = 2,
    Rhythm = 3,
    ChordTheory = 4
}

/// <summary>
/// Nine interactive theory exercise types from specification 4.3.
/// </summary>
public enum TheoryExerciseType
{
    FindNoteOnFretboard = 0,
    IdentifyFretboardPosition = 1,
    ReadNoteOnStaff = 2,
    TranslateRussianSymbol = 3,
    IdentifyDuration = 4,
    BuildRhythmBar = 5,
    EvaluateRhythmTap = 6,
    ReadShortMelody = 7,
    PlaySingleNote = 8,
    IdentifyIntervalOrChordFormula = 9,
    BuildChordFormula = 10
}

/// <summary>
/// Progressive difficulty tiers for theory micro-drills.
/// </summary>
public enum TheoryDifficultyTier
{
    Tier1_Basics = 0,
    Tier2_Practice = 1,
    Tier3_Full = 2
}

/// <summary>
/// Three-step guided learning flow per theory stage: Understand -> Try -> Master.
/// </summary>
public enum TheoryLessonStepKind
{
    Understand = 0,
    Try = 1,
    Master = 2
}

/// <summary>
/// Completion status for a theory curriculum topic.
/// </summary>
public enum TheoryTopicStatus
{
    NotStarted = 0,
    InProgress = 1,
    Completed = 2,
    Skipped = 3
}

/// <summary>
/// Technical exercise categories from specification 8.1.
/// </summary>
public enum ExerciseCategory
{
    FingerDexterity = 0,
    RightHandTechnique = 1,
    HandSynchronization = 2,
    Rhythm = 3,
    ChordTechnique = 4
}

/// <summary>
/// User self-assessment after an exercise run.
/// </summary>
public enum ExerciseSelfAssessment
{
    CleanAndEasy = 0,
    WithMistakes = 1,
    TooFast = 2
}

/// <summary>
/// Learning status of a song in the library.
/// </summary>
public enum SongLearningStatus
{
    WantToLearn = 0,
    Learning = 1,
    CanPlaySlowly = 2,
    CanPlayOriginalTempo = 3,
    Mastered = 4,
    NeedsReview = 5
}

/// <summary>
/// Semantic category of a saved song section.
/// </summary>
public enum SongSectionKind
{
    Problematic = 0,
    Riff = 1,
    Solo = 2,
    Intro = 3,
    Verse = 4,
    Chorus = 5,
    Bridge = 6,
    Custom = 7
}

/// <summary>
/// Application training module producing sessions and attempts.
/// </summary>
public enum PracticeModuleType
{
    Chords = 0,
    Theory = 1,
    Transitions = 2,
    Songs = 3,
    Exercises = 4,
    DailyWorkout = 5
}

/// <summary>
/// How a practice attempt was verified.
/// </summary>
public enum VerificationMethod
{
    AudioVerified = 0,
    ManualConfirmation = 1,
    InteractiveUi = 2
}

/// <summary>
/// Outcome of an individual practice attempt.
/// </summary>
public enum AttemptOutcome
{
    Correct = 0,
    Incorrect = 1,
    Skipped = 2,
    LowConfidence = 3,
    NoSignal = 4
}

/// <summary>
/// Execution status of a generated daily practice plan.
/// </summary>
public enum PracticePlanStatus
{
    Planned = 0,
    InProgress = 1,
    Completed = 2,
    Abandoned = 3
}

/// <summary>
/// Modes for the chord transition speed & accuracy trainer (Spec 5.2).
/// </summary>
public enum TransitionTrainerMode
{
    Free = 0,
    SpecificPair = 1,
    Sequence = 2,
    MetronomePaced = 3,
    Adaptive = 4
}

/// <summary>
/// Direction constraint when practicing a specific chord pair A and B.
/// </summary>
public enum PairDirectionMode
{
    ForwardOnly = 0,
    ReverseOnly = 1,
    Alternating = 2
}

/// <summary>
/// Recognition result returned by audio/manual verification during transition practice (Spec 5.5, 6.2).
/// </summary>
public enum TransitionDetectionStatus
{
    Confirmed = 0,
    WrongChord = 1,
    LowConfidence = 2,
    NoSignal = 3
}

/// <summary>
/// Suggested tempo adjustment direction in metronome-paced transition mode.
/// </summary>
public enum BpmAdjustmentDirection
{
    None = 0,
    Increase = 1,
    Decrease = 2
}

/// <summary>
/// Quota bucket classification for adaptive material selection (Spec 9 / 10.4).
/// </summary>
public enum AdaptiveBucket
{
    StrugglingOrDue = 0,
    NewMaterial = 1,
    Consolidation = 2
}
