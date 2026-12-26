using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Softwareschmiede.Migrations;

/// <inheritdoc />
public partial class _20261225223803_AddOrchestrationTranscriptConsolidation : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "CorrelationId",
            table: "ProjectOrchestrationTranscriptEntries",
            type: "TEXT",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "GroupId",
            table: "ProjectOrchestrationTranscriptEntries",
            type: "TEXT",
            maxLength: 80,
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "Sequence",
            table: "ProjectOrchestrationTranscriptEntries",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "TurnId",
            table: "ProjectOrchestrationTranscriptEntries",
            type: "TEXT",
            maxLength: 64,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_ProjectOrchestrationTranscriptEntries_ProjectId_CorrelationId",
            table: "ProjectOrchestrationTranscriptEntries",
            columns: new[] { "ProjectId", "CorrelationId" });

        migrationBuilder.CreateIndex(
            name: "IX_ProjectOrchestrationTranscriptEntries_ProjectId_Sequence",
            table: "ProjectOrchestrationTranscriptEntries",
            columns: new[] { "ProjectId", "Sequence" },
            unique: true,
            filter: "[Sequence] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_ProjectOrchestrationTranscriptEntries_ProjectId_TurnId",
            table: "ProjectOrchestrationTranscriptEntries",
            columns: new[] { "ProjectId", "TurnId" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_ProjectOrchestrationTranscriptEntries_ProjectId_CorrelationId",
            table: "ProjectOrchestrationTranscriptEntries");

        migrationBuilder.DropIndex(
            name: "IX_ProjectOrchestrationTranscriptEntries_ProjectId_Sequence",
            table: "ProjectOrchestrationTranscriptEntries");

        migrationBuilder.DropIndex(
            name: "IX_ProjectOrchestrationTranscriptEntries_ProjectId_TurnId",
            table: "ProjectOrchestrationTranscriptEntries");

        migrationBuilder.DropColumn(
            name: "CorrelationId",
            table: "ProjectOrchestrationTranscriptEntries");

        migrationBuilder.DropColumn(
            name: "GroupId",
            table: "ProjectOrchestrationTranscriptEntries");

        migrationBuilder.DropColumn(
            name: "Sequence",
            table: "ProjectOrchestrationTranscriptEntries");

        migrationBuilder.DropColumn(
            name: "TurnId",
            table: "ProjectOrchestrationTranscriptEntries");
    }
}
