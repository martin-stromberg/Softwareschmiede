using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Softwareschmiede.Migrations;

/// <inheritdoc />
public partial class _20261216202100_AddOrchestrationSessionPluginId : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "OrchestrationSessionPluginId",
            table: "Projekte",
            type: "TEXT",
            maxLength: 64,
            nullable: true);

        // Bestandssessions stammen aus der Copilot-only-Orchestrierung vor der Pluginauswahl.
        // Das Backfill ist idempotent und überschreibt keine bereits gesetzte Plugin-Zuordnung.
        migrationBuilder.Sql("""
            UPDATE Projekte
            SET OrchestrationSessionPluginId = 'github-copilot-cli'
            WHERE OrchestrationSessionId IS NOT NULL
              AND TRIM(OrchestrationSessionId) <> ''
              AND (OrchestrationSessionPluginId IS NULL OR TRIM(OrchestrationSessionPluginId) = '')
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "OrchestrationSessionPluginId",
            table: "Projekte");
    }
}
