using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using VoidGuitar.Server.Data;

namespace VoidGuitar.Server.Migrations;

[DbContext(typeof(VoidGuitarServerDbContext))]
[Migration("20261211000000_Baseline")]
public sealed class Baseline : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // v1.0 created the same tables without a migration history.
        migrationBuilder.Sql(ActiveProvider == "Npgsql.EntityFrameworkCore.PostgreSQL" ? POSTGRES : SQLITE);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Restoring a pre-migration database requires a backup.");

    private const string SQLITE = """
CREATE TABLE IF NOT EXISTS "Accounts" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_Accounts" PRIMARY KEY,
    "Email" TEXT NOT NULL,
    "NormalizedEmail" TEXT NOT NULL,
    "DisplayName" TEXT NOT NULL,
    "PasswordHash" TEXT NOT NULL,
    "CreatedAtUtc" TEXT NOT NULL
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
    "NextReviewAtUtc" TEXT NULL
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
    "NextReviewAtUtc" TEXT NULL
);


CREATE TABLE IF NOT EXISTS "CustomChords" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_CustomChords" PRIMARY KEY,
    "UserId" TEXT NOT NULL,
    "ChordId" TEXT NOT NULL,
    "ChordJson" TEXT NOT NULL,
    "ServerSyncTicks" INTEGER NOT NULL
);


CREATE TABLE IF NOT EXISTS "DeletedSongs" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_DeletedSongs" PRIMARY KEY,
    "UserId" TEXT NOT NULL,
    "SongId" TEXT NOT NULL,
    "ServerSyncTicks" INTEGER NOT NULL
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
    "LastPracticedAtUtc" TEXT NULL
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
    "ServerSyncTicks" INTEGER NOT NULL DEFAULT 0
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
    "LastPracticedAtUtc" TEXT NULL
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
    "ServerSyncTicks" INTEGER NOT NULL DEFAULT 0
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
    "NextReviewAtUtc" TEXT NULL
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
    "ServerSyncTicks" INTEGER NOT NULL DEFAULT 0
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
    CONSTRAINT "FK_SongSections_Songs_SongId" FOREIGN KEY ("SongId") REFERENCES "Songs" ("Id") ON DELETE CASCADE
);


CREATE UNIQUE INDEX IF NOT EXISTS "IX_Accounts_NormalizedEmail" ON "Accounts" ("NormalizedEmail");


CREATE UNIQUE INDEX IF NOT EXISTS "IX_ChordSkills_UserId_ChordId" ON "ChordSkills" ("UserId", "ChordId");


CREATE INDEX IF NOT EXISTS "IX_ChordTransitionSkills_FromChordId_ToChordId" ON "ChordTransitionSkills" ("FromChordId", "ToChordId");


CREATE UNIQUE INDEX IF NOT EXISTS "IX_ChordTransitionSkills_UserId_FromChordId_ToChordId" ON "ChordTransitionSkills" ("UserId", "FromChordId", "ToChordId");


CREATE UNIQUE INDEX IF NOT EXISTS "IX_CustomChords_UserId_ChordId" ON "CustomChords" ("UserId", "ChordId");


CREATE INDEX IF NOT EXISTS "IX_CustomChords_UserId_ServerSyncTicks" ON "CustomChords" ("UserId", "ServerSyncTicks");


CREATE INDEX IF NOT EXISTS "IX_DeletedSongs_UserId_ServerSyncTicks" ON "DeletedSongs" ("UserId", "ServerSyncTicks");


CREATE UNIQUE INDEX IF NOT EXISTS "IX_ExerciseProgresses_UserId_ExerciseId" ON "ExerciseProgresses" ("UserId", "ExerciseId");


CREATE UNIQUE INDEX IF NOT EXISTS "IX_PracticeAttempts_Id" ON "PracticeAttempts" ("Id");


CREATE INDEX IF NOT EXISTS "IX_PracticeAttempts_UserId_CreatedAtUtc" ON "PracticeAttempts" ("UserId", "CreatedAtUtc");


CREATE INDEX IF NOT EXISTS "IX_PracticeAttempts_UserId_ServerSyncTicks" ON "PracticeAttempts" ("UserId", "ServerSyncTicks");


CREATE INDEX IF NOT EXISTS "IX_SongFiles_SongId" ON "SongFiles" ("SongId");


CREATE UNIQUE INDEX IF NOT EXISTS "IX_SongProgresses_UserId_SongId" ON "SongProgresses" ("UserId", "SongId");


CREATE INDEX IF NOT EXISTS "IX_Songs_UserId_ServerSyncTicks" ON "Songs" ("UserId", "ServerSyncTicks");


CREATE INDEX IF NOT EXISTS "IX_SongSections_SongId" ON "SongSections" ("SongId");


CREATE UNIQUE INDEX IF NOT EXISTS "IX_TheorySkills_UserId_TheoryTopicId" ON "TheorySkills" ("UserId", "TheoryTopicId");


CREATE UNIQUE INDEX IF NOT EXISTS "IX_UserSettings_UserId" ON "UserSettings" ("UserId");


CREATE INDEX IF NOT EXISTS "IX_UserSettings_UserId_ServerSyncTicks" ON "UserSettings" ("UserId", "ServerSyncTicks");
""";

    private const string POSTGRES = """
CREATE TABLE IF NOT EXISTS "Accounts" (
    "Id" uuid NOT NULL,
    "Email" character varying(320) NOT NULL,
    "NormalizedEmail" character varying(320) NOT NULL,
    "DisplayName" character varying(200) NOT NULL,
    "PasswordHash" text NOT NULL,
    "CreatedAtUtc" text NOT NULL,
    CONSTRAINT "PK_Accounts" PRIMARY KEY ("Id")
);


CREATE TABLE IF NOT EXISTS "ChordSkills" (
    "Id" uuid NOT NULL,
    "UserId" uuid NOT NULL,
    "ChordId" character varying(64) NOT NULL,
    "SymbolKnowledge" double precision NOT NULL,
    "RussianNameKnowledge" double precision NOT NULL,
    "ShapeRecognition" double precision NOT NULL,
    "ShapeRecall" double precision NOT NULL,
    "AudioExecution" double precision NOT NULL,
    "AverageResponseTimeMs" double precision NOT NULL,
    "TotalAttempts" integer NOT NULL,
    "CorrectAttempts" integer NOT NULL,
    "ConsecutiveSuccesses" integer NOT NULL,
    "RepetitionStage" integer NOT NULL,
    "EaseFactor" double precision NOT NULL,
    "IntervalDays" integer NOT NULL,
    "IsExcluded" boolean NOT NULL,
    "ManualPriority" integer NOT NULL,
    "LastPracticedAtUtc" text,
    "NextReviewAtUtc" text,
    CONSTRAINT "PK_ChordSkills" PRIMARY KEY ("Id")
);


CREATE TABLE IF NOT EXISTS "ChordTransitionSkills" (
    "Id" uuid NOT NULL,
    "UserId" uuid NOT NULL,
    "FromChordId" character varying(64) NOT NULL,
    "ToChordId" character varying(64) NOT NULL,
    "TotalAttempts" integer NOT NULL,
    "SuccessfulAttempts" integer NOT NULL,
    "AudioVerifiedAttempts" integer NOT NULL,
    "MedianTransitionTimeMs" double precision NOT NULL,
    "BestTransitionTimeMs" double precision NOT NULL,
    "LastTransitionTimeMs" double precision NOT NULL,
    "MaxCleanBpm" integer NOT NULL,
    "CurrentWorkingBpm" integer NOT NULL,
    "RepetitionStage" integer NOT NULL,
    "EaseFactor" double precision NOT NULL,
    "IntervalDays" integer NOT NULL,
    "LastPracticedAtUtc" text,
    "NextReviewAtUtc" text,
    CONSTRAINT "PK_ChordTransitionSkills" PRIMARY KEY ("Id")
);


CREATE TABLE IF NOT EXISTS "CustomChords" (
    "Id" uuid NOT NULL,
    "UserId" uuid NOT NULL,
    "ChordId" character varying(64) NOT NULL,
    "ChordJson" text NOT NULL,
    "ServerSyncTicks" bigint NOT NULL,
    CONSTRAINT "PK_CustomChords" PRIMARY KEY ("Id")
);


CREATE TABLE IF NOT EXISTS "DeletedSongs" (
    "Id" uuid NOT NULL,
    "UserId" uuid NOT NULL,
    "SongId" uuid NOT NULL,
    "ServerSyncTicks" bigint NOT NULL,
    CONSTRAINT "PK_DeletedSongs" PRIMARY KEY ("Id")
);


CREATE TABLE IF NOT EXISTS "ExerciseProgresses" (
    "Id" uuid NOT NULL,
    "UserId" uuid NOT NULL,
    "ExerciseId" character varying(64) NOT NULL,
    "CurrentWorkingBpm" integer NOT NULL,
    "BestCleanBpm" integer NOT NULL,
    "ConsecutiveCleanRuns" integer NOT NULL,
    "TotalCompletions" integer NOT NULL,
    "TotalPracticeSeconds" integer NOT NULL,
    "LastAssessment" integer,
    "LastPracticedAtUtc" text,
    CONSTRAINT "PK_ExerciseProgresses" PRIMARY KEY ("Id")
);


CREATE TABLE IF NOT EXISTS "PracticeAttempts" (
    "Id" uuid NOT NULL,
    "UserId" uuid NOT NULL,
    "PracticeSessionId" uuid,
    "ModuleType" integer NOT NULL,
    "SubMode" text,
    "TargetChordId" text,
    "FromChordId" text,
    "ToChordId" text,
    "TheoryTopicId" text,
    "ExerciseId" text,
    "SongId" uuid,
    "SongSectionId" uuid,
    "Outcome" integer NOT NULL,
    "VerificationMethod" integer NOT NULL,
    "HintsUsed" integer NOT NULL,
    "ResponseTimeMs" integer NOT NULL,
    "TransitionTimeMs" integer,
    "Bpm" integer,
    "RhythmOffsetMs" integer,
    "AudioConfidence" double precision,
    "DetailsJson" text,
    "CreatedAtUtc" text NOT NULL,
    "IsSynced" boolean NOT NULL,
    "SyncedAtUtc" text,
    "ServerSyncTicks" bigint NOT NULL DEFAULT 0,
    CONSTRAINT "PK_PracticeAttempts" PRIMARY KEY ("Id")
);


CREATE TABLE IF NOT EXISTS "SongProgresses" (
    "Id" uuid NOT NULL,
    "UserId" uuid NOT NULL,
    "SongId" uuid NOT NULL,
    "Status" integer NOT NULL,
    "CurrentTempoPercent" integer NOT NULL,
    "BestTempoPercent" integer NOT NULL,
    "TotalPracticeSeconds" integer NOT NULL,
    "PlaythroughCount" integer NOT NULL,
    "LastPracticedAtUtc" text,
    CONSTRAINT "PK_SongProgresses" PRIMARY KEY ("Id")
);


CREATE TABLE IF NOT EXISTS "Songs" (
    "Id" uuid NOT NULL,
    "UserId" uuid NOT NULL,
    "Title" character varying(256) NOT NULL,
    "Artist" character varying(256) NOT NULL,
    "Genre" text,
    "CoverImagePath" text,
    "OriginalBpm" integer NOT NULL,
    "CurrentPracticeBpm" integer NOT NULL,
    "TuningId" character varying(64) NOT NULL,
    "CapoFret" integer NOT NULL,
    "Difficulty" integer NOT NULL,
    "Status" integer NOT NULL,
    "ChordSymbols" text NOT NULL,
    "Notes" text,
    "ExternalUrl" text,
    "IsBuiltInDemo" boolean NOT NULL,
    "CreatedAtUtc" text NOT NULL,
    "UpdatedAtUtc" text NOT NULL,
    "ServerSyncTicks" bigint NOT NULL DEFAULT 0,
    CONSTRAINT "PK_Songs" PRIMARY KEY ("Id")
);


CREATE TABLE IF NOT EXISTS "TheorySkills" (
    "Id" uuid NOT NULL,
    "UserId" uuid NOT NULL,
    "TheoryTopicId" character varying(64) NOT NULL,
    "Status" integer NOT NULL,
    "MasteryScore" double precision NOT NULL,
    "TotalAttempts" integer NOT NULL,
    "CorrectAttempts" integer NOT NULL,
    "AverageResponseTimeMs" double precision NOT NULL,
    "RepetitionStage" integer NOT NULL,
    "LastPracticedAtUtc" text,
    "NextReviewAtUtc" text,
    CONSTRAINT "PK_TheorySkills" PRIMARY KEY ("Id")
);


CREATE TABLE IF NOT EXISTS "UserSettings" (
    "Id" uuid NOT NULL,
    "UserId" uuid NOT NULL,
    "Theme" integer NOT NULL,
    "GuitarType" integer NOT NULL,
    "ActiveTuningId" character varying(64) NOT NULL,
    "CapoFret" integer NOT NULL,
    "DiagramOrientation" integer NOT NULL,
    "ShowNoteNamesInDiagrams" boolean NOT NULL,
    "DailyGoalMinutes" integer NOT NULL,
    "AdaptiveModeEnabled" boolean NOT NULL,
    "AutoAdjustBpmInTransitions" boolean NOT NULL,
    "DefaultVerificationMode" integer NOT NULL,
    "DefaultTargetBpm" integer NOT NULL,
    "ExcludedChordIds" text NOT NULL,
    "PrioritizedChordIds" text NOT NULL,
    "UpdatedAtUtc" text NOT NULL,
    "CustomTuningsJson" text,
    "ServerSyncTicks" bigint NOT NULL DEFAULT 0,
    CONSTRAINT "PK_UserSettings" PRIMARY KEY ("Id")
);


CREATE TABLE IF NOT EXISTS "SongFiles" (
    "Id" uuid NOT NULL,
    "SongId" uuid NOT NULL,
    "FileName" text NOT NULL,
    "FileExtension" text NOT NULL,
    "StoragePath" text NOT NULL,
    "FileSizeBytes" bigint NOT NULL,
    "ContentHashSha256" text,
    "DetectedTempoBpm" integer,
    "DetectedTimeSignature" text,
    "TotalBars" integer NOT NULL,
    "TrackCount" integer NOT NULL,
    "ImportedAtUtc" text NOT NULL,
    CONSTRAINT "PK_SongFiles" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_SongFiles_Songs_SongId" FOREIGN KEY ("SongId") REFERENCES "Songs" ("Id") ON DELETE CASCADE
);


CREATE TABLE IF NOT EXISTS "SongSections" (
    "Id" uuid NOT NULL,
    "SongId" uuid NOT NULL,
    "Name" text NOT NULL,
    "Kind" integer NOT NULL,
    "StartBar" integer NOT NULL,
    "EndBar" integer NOT NULL,
    "CurrentBpm" integer NOT NULL,
    "TargetBpm" integer NOT NULL,
    "MasteryScore" double precision NOT NULL,
    "ChordSymbols" text NOT NULL,
    "LastPracticedAtUtc" text,
    CONSTRAINT "PK_SongSections" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_SongSections_Songs_SongId" FOREIGN KEY ("SongId") REFERENCES "Songs" ("Id") ON DELETE CASCADE
);


CREATE UNIQUE INDEX IF NOT EXISTS "IX_Accounts_NormalizedEmail" ON "Accounts" ("NormalizedEmail");


CREATE UNIQUE INDEX IF NOT EXISTS "IX_ChordSkills_UserId_ChordId" ON "ChordSkills" ("UserId", "ChordId");


CREATE INDEX IF NOT EXISTS "IX_ChordTransitionSkills_FromChordId_ToChordId" ON "ChordTransitionSkills" ("FromChordId", "ToChordId");


CREATE UNIQUE INDEX IF NOT EXISTS "IX_ChordTransitionSkills_UserId_FromChordId_ToChordId" ON "ChordTransitionSkills" ("UserId", "FromChordId", "ToChordId");


CREATE UNIQUE INDEX IF NOT EXISTS "IX_CustomChords_UserId_ChordId" ON "CustomChords" ("UserId", "ChordId");


CREATE INDEX IF NOT EXISTS "IX_CustomChords_UserId_ServerSyncTicks" ON "CustomChords" ("UserId", "ServerSyncTicks");


CREATE INDEX IF NOT EXISTS "IX_DeletedSongs_UserId_ServerSyncTicks" ON "DeletedSongs" ("UserId", "ServerSyncTicks");


CREATE UNIQUE INDEX IF NOT EXISTS "IX_ExerciseProgresses_UserId_ExerciseId" ON "ExerciseProgresses" ("UserId", "ExerciseId");


CREATE UNIQUE INDEX IF NOT EXISTS "IX_PracticeAttempts_Id" ON "PracticeAttempts" ("Id");


CREATE INDEX IF NOT EXISTS "IX_PracticeAttempts_UserId_CreatedAtUtc" ON "PracticeAttempts" ("UserId", "CreatedAtUtc");


CREATE INDEX IF NOT EXISTS "IX_PracticeAttempts_UserId_ServerSyncTicks" ON "PracticeAttempts" ("UserId", "ServerSyncTicks");


CREATE INDEX IF NOT EXISTS "IX_SongFiles_SongId" ON "SongFiles" ("SongId");


CREATE UNIQUE INDEX IF NOT EXISTS "IX_SongProgresses_UserId_SongId" ON "SongProgresses" ("UserId", "SongId");


CREATE INDEX IF NOT EXISTS "IX_Songs_UserId_ServerSyncTicks" ON "Songs" ("UserId", "ServerSyncTicks");


CREATE INDEX IF NOT EXISTS "IX_SongSections_SongId" ON "SongSections" ("SongId");


CREATE UNIQUE INDEX IF NOT EXISTS "IX_TheorySkills_UserId_TheoryTopicId" ON "TheorySkills" ("UserId", "TheoryTopicId");


CREATE UNIQUE INDEX IF NOT EXISTS "IX_UserSettings_UserId" ON "UserSettings" ("UserId");


CREATE INDEX IF NOT EXISTS "IX_UserSettings_UserId_ServerSyncTicks" ON "UserSettings" ("UserId", "ServerSyncTicks");
""";
}
