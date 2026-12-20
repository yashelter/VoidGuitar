using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using VoidGuitar.Server.Data;

namespace VoidGuitar.Server.Migrations;

[DbContext(typeof(VoidGuitarServerDbContext))]
[Migration("20261220000000_Repertoire")]
public sealed class Repertoire : Migration
{
    private const string COLUMN = "Repertoire";
    private const string TABLE = "Songs";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(COLUMN, TABLE, nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(COLUMN, TABLE);
    }
}
