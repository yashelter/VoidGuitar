using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using VoidGuitar.Server.Data;

namespace VoidGuitar.Server.Migrations;

[DbContext(typeof(VoidGuitarServerDbContext))]
[Migration("20261212000000_SyncAndReview")]
public sealed class SyncAndReview : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        bool postgres = ActiveProvider == "Npgsql.EntityFrameworkCore.PostgreSQL";
        if (postgres)
        {
            migrationBuilder.Sql("""
ALTER TABLE "Accounts" ALTER COLUMN "CreatedAtUtc" TYPE timestamptz USING "CreatedAtUtc"::timestamptz;
ALTER TABLE "ChordSkills" ALTER COLUMN "LastPracticedAtUtc" TYPE timestamptz USING "LastPracticedAtUtc"::timestamptz;
ALTER TABLE "ChordSkills" ALTER COLUMN "NextReviewAtUtc" TYPE timestamptz USING "NextReviewAtUtc"::timestamptz;
ALTER TABLE "ChordTransitionSkills" ALTER COLUMN "LastPracticedAtUtc" TYPE timestamptz USING "LastPracticedAtUtc"::timestamptz;
ALTER TABLE "ChordTransitionSkills" ALTER COLUMN "NextReviewAtUtc" TYPE timestamptz USING "NextReviewAtUtc"::timestamptz;
ALTER TABLE "ExerciseProgresses" ALTER COLUMN "LastPracticedAtUtc" TYPE timestamptz USING "LastPracticedAtUtc"::timestamptz;
ALTER TABLE "PracticeAttempts" ALTER COLUMN "CreatedAtUtc" TYPE timestamptz USING "CreatedAtUtc"::timestamptz;
ALTER TABLE "PracticeAttempts" ALTER COLUMN "SyncedAtUtc" TYPE timestamptz USING "SyncedAtUtc"::timestamptz;
ALTER TABLE "SongProgresses" ALTER COLUMN "LastPracticedAtUtc" TYPE timestamptz USING "LastPracticedAtUtc"::timestamptz;
ALTER TABLE "Songs" ALTER COLUMN "CreatedAtUtc" TYPE timestamptz USING "CreatedAtUtc"::timestamptz;
ALTER TABLE "Songs" ALTER COLUMN "UpdatedAtUtc" TYPE timestamptz USING "UpdatedAtUtc"::timestamptz;
ALTER TABLE "TheorySkills" ALTER COLUMN "LastPracticedAtUtc" TYPE timestamptz USING "LastPracticedAtUtc"::timestamptz;
ALTER TABLE "TheorySkills" ALTER COLUMN "NextReviewAtUtc" TYPE timestamptz USING "NextReviewAtUtc"::timestamptz;
ALTER TABLE "UserSettings" ALTER COLUMN "UpdatedAtUtc" TYPE timestamptz USING "UpdatedAtUtc"::timestamptz;
ALTER TABLE "SongFiles" ALTER COLUMN "ImportedAtUtc" TYPE timestamptz USING "ImportedAtUtc"::timestamptz;
ALTER TABLE "SongSections" ALTER COLUMN "LastPracticedAtUtc" TYPE timestamptz USING "LastPracticedAtUtc"::timestamptz;
""");
        }
        migrationBuilder.AddColumn<Guid>("TokenVersion", "Accounts", nullable: false, defaultValue: Guid.Empty);
        migrationBuilder.AddColumn<byte[]>("Content", "SongFiles", nullable: true);
        migrationBuilder.CreateTable("PracticeRecords", table => new
        {
            UserId = table.Column<Guid>(nullable: false),
            Id = table.Column<Guid>(nullable: false),
            Kind = table.Column<int>(nullable: false),
            Payload = table.Column<string>(nullable: false),
            UpdatedAtUtc = table.Column<DateTimeOffset>(nullable: false),
            ServerSyncTicks = table.Column<long>(nullable: false)
        }, constraints: table => table.PrimaryKey("PK_PracticeRecords", row => new { row.UserId, row.Id, row.Kind }));
        migrationBuilder.AddColumn<DateTimeOffset>("MasteredAtUtc", "ChordSkills", nullable: true);
        migrationBuilder.AddColumn<string>("CoveredItemsJson", "TheorySkills", nullable: false, defaultValue: "[]");
        migrationBuilder.AddColumn<int>("IntervalDays", "TheorySkills", nullable: false, defaultValue: 0);
        migrationBuilder.AddColumn<double>("EaseFactor", "TheorySkills", nullable: false, defaultValue: 2.5);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Restore a backup to downgrade without losing synchronization data.");
}
