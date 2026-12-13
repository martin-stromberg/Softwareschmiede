using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Softwareschmiede.Migrations;

/// <inheritdoc />
public partial class _20261212085726_RestoreTerminalBackmergeCheckpoints : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Frühere Versionen setzten bei „Quellen erneut prüfen" alle Beobachtungs-Checkpoints
        // auf null zurück. Dadurch verloren bereits terminal bewertete Backmerge-PRs ihre
        // Endgültigkeit und wurden beim nächsten Zyklus erneut remote abgefragt. Die Bewertung
        // selbst ist mit dem ErrorCode bereits terminal dokumentiert; der planmäßige Endzustand
        // wird deshalb ohne erneute Remote-Aufrufe wiederhergestellt.
        migrationBuilder.Sql("""
            UPDATE "ScmObservationCheckpoints"
            SET "NextAttemptUtc" = 9223372036854775807
            WHERE "ErrorCode" IN ('Decided', 'Merged')
              AND ("NextAttemptUtc" IS NULL OR "NextAttemptUtc" <> 9223372036854775807)
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Die vorherigen individuellen Prüfzeitpunkte sind nach der Korrektur nicht rekonstruierbar.
    }
}
