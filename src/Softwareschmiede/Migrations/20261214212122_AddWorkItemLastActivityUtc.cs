using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Softwareschmiede.Migrations;

/// <summary>Führt den persistenten Aktivitätszeitstempel der Aufgabe ein. Der Upgrade-Backfill
/// verwendet bewusst die Näherung <c>LastCliStartUtc ?? CreatedAt</c>: Für Bestandsdaten ist kein
/// historischer Prompt-Übergabezeitpunkt mehr exakt rekonstruierbar; der letzte CLI-Start ist der
/// beste bisher persistierte Näherungswert, kann aber auch reine Starts/Wiederherstellungen ohne
/// Prompt-Übergabe enthalten. Die Migration ist additiv und nicht datenverlustbehaftet.</summary>
public partial class _20261214212122_AddWorkItemLastActivityUtc : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(
            name: "LastActivityUtc",
            table: "Aufgaben",
            type: "INTEGER",
            nullable: true);

        // Upgrade-sicherer Initialwert für Bestandsdaten gemäß Projektentscheidung:
        // LastActivityUtc = LastCliStartUtc ?? CreatedAt. Beide Quellspalten sind nach der
        // Unix-ms-Konvention INTEGER-Werte (Legacy-Spaltennamen LetzterCliStartUtc/ErstellungsDatum).
        migrationBuilder.Sql(
            """
            UPDATE "Aufgaben"
            SET "LastActivityUtc" = COALESCE("LetzterCliStartUtc", "ErstellungsDatum");
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "LastActivityUtc",
            table: "Aufgaben");
    }
}
