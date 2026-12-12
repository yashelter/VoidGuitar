using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace VoidGuitar.Storage.Migrations;

[DbContext(typeof(VoidGuitarDbContext))]
[Migration("20261212000000_SyncAndReview")]
public sealed class SyncAndReview : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>("UserId", "Chords", nullable: true);
        migrationBuilder.Sql("""
UPDATE "Chords" SET "UserId" = COALESCE((SELECT "Id" FROM "Users" ORDER BY "CreatedAtUtc" LIMIT 1),
    '00000000-0000-4000-8000-000000000001') WHERE "IsCustom" = 1;
CREATE TABLE "DeletedSongs" ("Id" TEXT PRIMARY KEY, "UserId" TEXT NOT NULL,
    "UpdatedAtUtc" TEXT NOT NULL, "IsSynced" INTEGER NOT NULL DEFAULT 0, "SyncState" INTEGER NOT NULL DEFAULT 0);
""");
        migrationBuilder.AddColumn<DateTimeOffset>("MasteredAtUtc", "ChordSkills", nullable: true);
        migrationBuilder.AddColumn<string>("CoveredItemsJson", "TheorySkills", nullable: false, defaultValue: "[]");
        migrationBuilder.AddColumn<int>("IntervalDays", "TheorySkills", nullable: false, defaultValue: 0);
        migrationBuilder.AddColumn<double>("EaseFactor", "TheorySkills", nullable: false, defaultValue: 2.5);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Restore a backup to downgrade without losing synchronization data.");
}
