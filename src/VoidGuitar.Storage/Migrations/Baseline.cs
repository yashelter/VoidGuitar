using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace VoidGuitar.Storage.Migrations;

[DbContext(typeof(VoidGuitarDbContext))]
[Migration("20261211000000_Baseline")]
public sealed class Baseline : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // v1.0 created the same tables without a migration history.
        migrationBuilder.Sql(SQLITE);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Restoring a pre-migration database requires a backup.");

    private const string SQLITE = """
CREATE TABLE IF NOT EXISTS "Chords" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_Chords" PRIMARY KEY,
    "Symbol" TEXT NOT NULL,
    "RussianName" TEXT NOT NULL,
    "EnglishName" TEXT NOT NULL,
    "Type" INTEGER NOT NULL,
    "RootNote" INTEGER NOT NULL,
    "Notes" TEXT NOT NULL,
    "IntervalFormula" TEXT NOT NULL,
    "Difficulty" INTEGER NOT NULL,
    "IsCustom" INTEGER NOT NULL,
    "SortOrder" INTEGER NOT NULL,
    "IsSynced" INTEGER NOT NULL DEFAULT 0,
    "SyncState" INTEGER NOT NULL DEFAULT 0,
    "UpdatedAtUtc" TEXT NOT NULL
);


CREATE TABLE IF NOT EXISTS "ChordSkills" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_ChordSkills" PRIMARY KEY,
    "UserId" TEXT NOT NULL,
    "ChordId" TEXT NOT NULL,
    "SymbolKnowledge" REAL NOT NULL,
    "RussianNameKnowledge" REAL NOT NULL,
    "ShapeRecognition" REAL NOT NULL,
    "ShapeRecall" REAL NOT NULL,
    "AudioExecution" REAL NOT NULL,
    "AverageResponseTimeMs" REAL NOT NULL,
    "TotalAttempts" INTEGER NOT NULL,
    "CorrectAttempts" INTEGER NOT NULL,
    "ConsecutiveSuccesses" INTEGER NOT NULL,
    "RepetitionStage" INTEGER NOT NULL,
    "EaseFactor" REAL NOT NULL,
    "IntervalDays" INTEGER NOT NULL,
    "IsExcluded" INTEGER NOT NULL,
    "ManualPriority" INTEGER NOT NULL,
    "LastPracticedAtUtc" TEXT NULL,
    "NextReviewAtUtc" TEXT NULL,
    "IsSynced" INTEGER NOT NULL DEFAULT 0,
    "SyncState" INTEGER NOT NULL DEFAULT 0,
    "UpdatedAtUtc" TEXT NOT NULL
);


CREATE TABLE IF NOT EXISTS "ChordTransitionSkills" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_ChordTransitionSkills" PRIMARY KEY,
    "UserId" TEXT NOT NULL,
    "FromChordId" TEXT NOT NULL,
    "ToChordId" TEXT NOT NULL,
    "TotalAttempts" INTEGER NOT NULL,
    "SuccessfulAttempts" INTEGER NOT NULL,
    "AudioVerifiedAttempts" INTEGER NOT NULL,
    "MedianTransitionTimeMs" REAL NOT NULL,
    "BestTransitionTimeMs" REAL NOT NULL,
    "LastTransitionTimeMs" REAL NOT NULL,
    "MaxCleanBpm" INTEGER NOT NULL,
    "CurrentWorkingBpm" INTEGER NOT NULL,
    "RepetitionStage" INTEGER NOT NULL,
    "EaseFactor" REAL NOT NULL,
    "IntervalDays" INTEGER NOT NULL,
    "LastPracticedAtUtc" TEXT NULL,
    "NextReviewAtUtc" TEXT NULL,
    "IsSynced" INTEGER NOT NULL DEFAULT 0,
    "SyncState" INTEGER NOT NULL DEFAULT 0,
    "UpdatedAtUtc" TEXT NOT NULL
);


CREATE TABLE IF NOT EXISTS "DeviceSettings" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_DeviceSettings" PRIMARY KEY,
    "UserId" TEXT NOT NULL,
    "DeviceId" TEXT NOT NULL,
    "DeviceName" TEXT NOT NULL,
    "InputMode" INTEGER NOT NULL,
    "PreferredInputDeviceId" TEXT NULL,
    "PreferredOutputDeviceId" TEXT NULL,
    "NoiseFloorDb" REAL NOT NULL,
    "NoiseGateMarginDb" REAL NOT NULL,
    "OnsetSensitivity" REAL NOT NULL,
    "ConfidenceThreshold" REAL NOT NULL,
    "MeasuredLatencyMs" REAL NOT NULL,
    "DspWindowCompensationMs" REAL NOT NULL,
    "UseHeadphoneMode" INTEGER NOT NULL,
    "LastCalibratedAtUtc" TEXT NULL,
    "UpdatedAtUtc" TEXT NOT NULL,
    "IsSynced" INTEGER NOT NULL DEFAULT 0,
    "LastPullCursorTicks" INTEGER NOT NULL DEFAULT 0,
    "SyncState" INTEGER NOT NULL DEFAULT 3
);


CREATE TABLE IF NOT EXISTS "ExerciseProgresses" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_ExerciseProgresses" PRIMARY KEY,
    "UserId" TEXT NOT NULL,
    "ExerciseId" TEXT NOT NULL,
    "CurrentWorkingBpm" INTEGER NOT NULL,
    "BestCleanBpm" INTEGER NOT NULL,
    "ConsecutiveCleanRuns" INTEGER NOT NULL,
    "TotalCompletions" INTEGER NOT NULL,
    "TotalPracticeSeconds" INTEGER NOT NULL,
    "LastAssessment" INTEGER NULL,
    "LastPracticedAtUtc" TEXT NULL,
    "IsSynced" INTEGER NOT NULL DEFAULT 0,
    "SyncState" INTEGER NOT NULL DEFAULT 0,
    "UpdatedAtUtc" TEXT NOT NULL
);


CREATE TABLE IF NOT EXISTS "Exercises" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_Exercises" PRIMARY KEY,
    "Title" TEXT NOT NULL,
    "Description" TEXT NOT NULL,
    "Category" INTEGER NOT NULL,
    "Difficulty" INTEGER NOT NULL,
    "RecommendedStartBpm" INTEGER NOT NULL,
    "TargetBpm" INTEGER NOT NULL,
    "RecommendedDurationSeconds" INTEGER NOT NULL,
    "TimeSignature" TEXT NOT NULL,
    "PatternNotation" TEXT NOT NULL,
    "Steps" TEXT NOT NULL,
    "VerificationCriteria" TEXT NOT NULL,
    "SortOrder" INTEGER NOT NULL,
    "IsSynced" INTEGER NOT NULL DEFAULT 0,
    "SyncState" INTEGER NOT NULL DEFAULT 0,
    "UpdatedAtUtc" TEXT NOT NULL
);


CREATE TABLE IF NOT EXISTS "PracticeAttempts" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_PracticeAttempts" PRIMARY KEY,
    "UserId" TEXT NOT NULL,
    "PracticeSessionId" TEXT NULL,
    "ModuleType" INTEGER NOT NULL,
    "SubMode" TEXT NULL,
    "TargetChordId" TEXT NULL,
    "FromChordId" TEXT NULL,
    "ToChordId" TEXT NULL,
    "TheoryTopicId" TEXT NULL,
    "ExerciseId" TEXT NULL,
    "SongId" TEXT NULL,
    "SongSectionId" TEXT NULL,
    "Outcome" INTEGER NOT NULL,
    "VerificationMethod" INTEGER NOT NULL,
    "HintsUsed" INTEGER NOT NULL,
    "ResponseTimeMs" INTEGER NOT NULL,
    "TransitionTimeMs" INTEGER NULL,
    "Bpm" INTEGER NULL,
    "RhythmOffsetMs" INTEGER NULL,
    "AudioConfidence" REAL NULL,
    "DetailsJson" TEXT NULL,
    "CreatedAtUtc" TEXT NOT NULL,
    "IsSynced" INTEGER NOT NULL,
    "SyncedAtUtc" TEXT NULL,
    "SyncState" INTEGER NOT NULL DEFAULT 0,
    "UpdatedAtUtc" TEXT NOT NULL
);


CREATE TABLE IF NOT EXISTS "PracticePlans" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_PracticePlans" PRIMARY KEY,
    "UserId" TEXT NOT NULL,
    "PlanDate" TEXT NOT NULL,
    "PlannedDurationMinutes" INTEGER NOT NULL,
    "Status" INTEGER NOT NULL,
    "Blocks" TEXT NOT NULL,
    "CreatedAtUtc" TEXT NOT NULL,
    "CompletedAtUtc" TEXT NULL,
    "IsSynced" INTEGER NOT NULL DEFAULT 0,
    "SyncState" INTEGER NOT NULL DEFAULT 0,
    "UpdatedAtUtc" TEXT NOT NULL
);


CREATE TABLE IF NOT EXISTS "PracticeSessions" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_PracticeSessions" PRIMARY KEY,
    "UserId" TEXT NOT NULL,
    "ModuleType" INTEGER NOT NULL,
    "ModeName" TEXT NULL,
    "StartedAtUtc" TEXT NOT NULL,
    "EndedAtUtc" TEXT NULL,
    "ActiveDurationSeconds" INTEGER NOT NULL,
    "TotalAttempts" INTEGER NOT NULL,
    "SuccessfulAttempts" INTEGER NOT NULL,
    "PracticePlanId" TEXT NULL,
    "Notes" TEXT NULL,
    "IsSynced" INTEGER NOT NULL DEFAULT 0,
    "SyncState" INTEGER NOT NULL DEFAULT 0,
    "UpdatedAtUtc" TEXT NOT NULL
);


CREATE TABLE IF NOT EXISTS "SongProgresses" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_SongProgresses" PRIMARY KEY,
    "UserId" TEXT NOT NULL,
    "SongId" TEXT NOT NULL,
    "Status" INTEGER NOT NULL,
    "CurrentTempoPercent" INTEGER NOT NULL,
    "BestTempoPercent" INTEGER NOT NULL,
    "TotalPracticeSeconds" INTEGER NOT NULL,
    "PlaythroughCount" INTEGER NOT NULL,
    "LastPracticedAtUtc" TEXT NULL,
    "IsSynced" INTEGER NOT NULL DEFAULT 0,
    "SyncState" INTEGER NOT NULL DEFAULT 0,
    "UpdatedAtUtc" TEXT NOT NULL
);


CREATE TABLE IF NOT EXISTS "Songs" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_Songs" PRIMARY KEY,
    "UserId" TEXT NOT NULL,
    "Title" TEXT NOT NULL,
    "Artist" TEXT NOT NULL,
    "Genre" TEXT NULL,
    "CoverImagePath" TEXT NULL,
    "OriginalBpm" INTEGER NOT NULL,
    "CurrentPracticeBpm" INTEGER NOT NULL,
    "TuningId" TEXT NOT NULL,
    "CapoFret" INTEGER NOT NULL,
    "Difficulty" INTEGER NOT NULL,
    "Status" INTEGER NOT NULL,
    "ChordSymbols" TEXT NOT NULL,
    "Notes" TEXT NULL,
    "ExternalUrl" TEXT NULL,
    "IsBuiltInDemo" INTEGER NOT NULL,
    "CreatedAtUtc" TEXT NOT NULL,
    "UpdatedAtUtc" TEXT NOT NULL,
    "IsSynced" INTEGER NOT NULL DEFAULT 0,
    "SyncState" INTEGER NOT NULL DEFAULT 0
);


CREATE TABLE IF NOT EXISTS "TheorySkills" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_TheorySkills" PRIMARY KEY,
    "UserId" TEXT NOT NULL,
    "TheoryTopicId" TEXT NOT NULL,
    "Status" INTEGER NOT NULL,
    "MasteryScore" REAL NOT NULL,
    "TotalAttempts" INTEGER NOT NULL,
    "CorrectAttempts" INTEGER NOT NULL,
    "AverageResponseTimeMs" REAL NOT NULL,
    "RepetitionStage" INTEGER NOT NULL,
    "LastPracticedAtUtc" TEXT NULL,
    "NextReviewAtUtc" TEXT NULL,
    "IsSynced" INTEGER NOT NULL DEFAULT 0,
    "SyncState" INTEGER NOT NULL DEFAULT 0,
    "UpdatedAtUtc" TEXT NOT NULL
);


CREATE TABLE IF NOT EXISTS "TheoryTopics" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_TheoryTopics" PRIMARY KEY,
    "StageOrder" INTEGER NOT NULL,
    "Category" INTEGER NOT NULL,
    "Title" TEXT NOT NULL,
    "Description" TEXT NOT NULL,
    "EstimatedMinutes" INTEGER NOT NULL,
    "SupportedExerciseTypes" TEXT NOT NULL,
    "PrerequisiteTopicId" TEXT NULL,
    "IsSynced" INTEGER NOT NULL DEFAULT 0,
    "SyncState" INTEGER NOT NULL DEFAULT 0,
    "UpdatedAtUtc" TEXT NOT NULL
);


CREATE TABLE IF NOT EXISTS "Users" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_Users" PRIMARY KEY,
    "DisplayName" TEXT NOT NULL,
    "Email" TEXT NULL,
    "ExternalAuthId" TEXT NULL,
    "CreatedAtUtc" TEXT NOT NULL,
    "UpdatedAtUtc" TEXT NOT NULL,
    "LastSyncedAtUtc" TEXT NULL,
    "IsSynced" INTEGER NOT NULL DEFAULT 0,
    "SyncState" INTEGER NOT NULL DEFAULT 0
);


CREATE TABLE IF NOT EXISTS "UserSettings" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_UserSettings" PRIMARY KEY,
    "UserId" TEXT NOT NULL,
    "Theme" INTEGER NOT NULL,
    "GuitarType" INTEGER NOT NULL,
    "ActiveTuningId" TEXT NOT NULL,
    "CapoFret" INTEGER NOT NULL,
    "DiagramOrientation" INTEGER NOT NULL,
    "ShowNoteNamesInDiagrams" INTEGER NOT NULL,
    "DailyGoalMinutes" INTEGER NOT NULL,
    "AdaptiveModeEnabled" INTEGER NOT NULL,
    "AutoAdjustBpmInTransitions" INTEGER NOT NULL,
    "DefaultVerificationMode" INTEGER NOT NULL,
    "DefaultTargetBpm" INTEGER NOT NULL,
    "ExcludedChordIds" TEXT NOT NULL,
    "PrioritizedChordIds" TEXT NOT NULL,
    "UpdatedAtUtc" TEXT NOT NULL,
    "CustomTuningsJson" TEXT NULL,
    "IsSynced" INTEGER NOT NULL DEFAULT 0,
    "SyncState" INTEGER NOT NULL DEFAULT 0
);


CREATE TABLE IF NOT EXISTS "ChordShapes" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_ChordShapes" PRIMARY KEY,
    "ChordId" TEXT NOT NULL,
    "Name" TEXT NOT NULL,
    "VariantIndex" INTEGER NOT NULL,
    "StartingFret" INTEGER NOT NULL,
    "IsBarre" INTEGER NOT NULL,
    "Difficulty" INTEGER NOT NULL,
    "Positions" TEXT NOT NULL,
    "Barres" TEXT NOT NULL,
    "IsSynced" INTEGER NOT NULL DEFAULT 0,
    "SyncState" INTEGER NOT NULL DEFAULT 0,
    "UpdatedAtUtc" TEXT NOT NULL,
    CONSTRAINT "FK_ChordShapes_Chords_ChordId" FOREIGN KEY ("ChordId") REFERENCES "Chords" ("Id") ON DELETE CASCADE
);


CREATE TABLE IF NOT EXISTS "SongFiles" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_SongFiles" PRIMARY KEY,
    "SongId" TEXT NOT NULL,
    "FileName" TEXT NOT NULL,
    "FileExtension" TEXT NOT NULL,
    "StoragePath" TEXT NOT NULL,
    "FileSizeBytes" INTEGER NOT NULL,
    "ContentHashSha256" TEXT NULL,
    "DetectedTempoBpm" INTEGER NULL,
    "DetectedTimeSignature" TEXT NULL,
    "TotalBars" INTEGER NOT NULL,
    "TrackCount" INTEGER NOT NULL,
    "ImportedAtUtc" TEXT NOT NULL,
    "IsSynced" INTEGER NOT NULL DEFAULT 0,
    "SyncState" INTEGER NOT NULL DEFAULT 0,
    "UpdatedAtUtc" TEXT NOT NULL,
    CONSTRAINT "FK_SongFiles_Songs_SongId" FOREIGN KEY ("SongId") REFERENCES "Songs" ("Id") ON DELETE CASCADE
);


CREATE TABLE IF NOT EXISTS "SongSections" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_SongSections" PRIMARY KEY,
    "SongId" TEXT NOT NULL,
    "Name" TEXT NOT NULL,
    "Kind" INTEGER NOT NULL,
    "StartBar" INTEGER NOT NULL,
    "EndBar" INTEGER NOT NULL,
    "CurrentBpm" INTEGER NOT NULL,
    "TargetBpm" INTEGER NOT NULL,
    "MasteryScore" REAL NOT NULL,
    "ChordSymbols" TEXT NOT NULL,
    "LastPracticedAtUtc" TEXT NULL,
    "IsSynced" INTEGER NOT NULL DEFAULT 0,
    "SyncState" INTEGER NOT NULL DEFAULT 0,
    "UpdatedAtUtc" TEXT NOT NULL,
    CONSTRAINT "FK_SongSections_Songs_SongId" FOREIGN KEY ("SongId") REFERENCES "Songs" ("Id") ON DELETE CASCADE
);


CREATE INDEX IF NOT EXISTS "IX_Chords_SortOrder" ON "Chords" ("SortOrder");


CREATE INDEX IF NOT EXISTS "IX_Chords_Symbol" ON "Chords" ("Symbol");


CREATE INDEX IF NOT EXISTS "IX_ChordShapes_ChordId_VariantIndex" ON "ChordShapes" ("ChordId", "VariantIndex");


CREATE UNIQUE INDEX IF NOT EXISTS "IX_ChordSkills_UserId_ChordId" ON "ChordSkills" ("UserId", "ChordId");


CREATE INDEX IF NOT EXISTS "IX_ChordTransitionSkills_FromChordId_ToChordId" ON "ChordTransitionSkills" ("FromChordId", "ToChordId");


CREATE UNIQUE INDEX IF NOT EXISTS "IX_ChordTransitionSkills_UserId_FromChordId_ToChordId" ON "ChordTransitionSkills" ("UserId", "FromChordId", "ToChordId");


CREATE UNIQUE INDEX IF NOT EXISTS "IX_DeviceSettings_UserId_DeviceId" ON "DeviceSettings" ("UserId", "DeviceId");


CREATE UNIQUE INDEX IF NOT EXISTS "IX_ExerciseProgresses_UserId_ExerciseId" ON "ExerciseProgresses" ("UserId", "ExerciseId");


CREATE INDEX IF NOT EXISTS "IX_Exercises_Category_SortOrder" ON "Exercises" ("Category", "SortOrder");


CREATE UNIQUE INDEX IF NOT EXISTS "IX_PracticeAttempts_Id" ON "PracticeAttempts" ("Id");


CREATE INDEX IF NOT EXISTS "IX_PracticeAttempts_UserId_CreatedAtUtc" ON "PracticeAttempts" ("UserId", "CreatedAtUtc");


CREATE INDEX IF NOT EXISTS "IX_PracticeAttempts_UserId_FromChordId_ToChordId" ON "PracticeAttempts" ("UserId", "FromChordId", "ToChordId");


CREATE INDEX IF NOT EXISTS "IX_PracticeAttempts_UserId_IsSynced" ON "PracticeAttempts" ("UserId", "IsSynced");


CREATE INDEX IF NOT EXISTS "IX_PracticeAttempts_UserId_ModuleType" ON "PracticeAttempts" ("UserId", "ModuleType");


CREATE INDEX IF NOT EXISTS "IX_PracticePlans_UserId_PlanDate" ON "PracticePlans" ("UserId", "PlanDate");


CREATE INDEX IF NOT EXISTS "IX_PracticeSessions_UserId_StartedAtUtc" ON "PracticeSessions" ("UserId", "StartedAtUtc");


CREATE INDEX IF NOT EXISTS "IX_SongFiles_SongId" ON "SongFiles" ("SongId");


CREATE UNIQUE INDEX IF NOT EXISTS "IX_SongProgresses_UserId_SongId" ON "SongProgresses" ("UserId", "SongId");


CREATE INDEX IF NOT EXISTS "IX_Songs_UserId_Status" ON "Songs" ("UserId", "Status");


CREATE INDEX IF NOT EXISTS "IX_Songs_UserId_UpdatedAtUtc" ON "Songs" ("UserId", "UpdatedAtUtc");


CREATE INDEX IF NOT EXISTS "IX_SongSections_SongId" ON "SongSections" ("SongId");


CREATE UNIQUE INDEX IF NOT EXISTS "IX_TheorySkills_UserId_TheoryTopicId" ON "TheorySkills" ("UserId", "TheoryTopicId");


CREATE UNIQUE INDEX IF NOT EXISTS "IX_TheoryTopics_StageOrder" ON "TheoryTopics" ("StageOrder");


CREATE INDEX IF NOT EXISTS "IX_Users_Email" ON "Users" ("Email");


CREATE UNIQUE INDEX IF NOT EXISTS "IX_UserSettings_UserId" ON "UserSettings" ("UserId");
""";
}
