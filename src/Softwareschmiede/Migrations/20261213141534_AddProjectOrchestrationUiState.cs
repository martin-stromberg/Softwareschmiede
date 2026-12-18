using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Softwareschmiede.Migrations;

/// <inheritdoc />
public partial class _20261213141534_AddProjectOrchestrationUiState : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ProjectOrchestrationTranscriptEntries",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                ProjectId = table.Column<Guid>(type: "TEXT", nullable: false),
                TimestampUtc = table.Column<long>(type: "INTEGER", nullable: false),
                EntryType = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                Text = table.Column<string>(type: "TEXT", nullable: false),
                SessionId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                BatchId = table.Column<Guid>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProjectOrchestrationTranscriptEntries", x => x.Id);
                table.ForeignKey(
                    name: "FK_ProjectOrchestrationTranscriptEntries_Projekte_ProjectId",
                    column: x => x.ProjectId,
                    principalTable: "Projekte",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "ProjectOrchestrationUserPrompts",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                ProjectId = table.Column<Guid>(type: "TEXT", nullable: false),
                PromptText = table.Column<string>(type: "TEXT", nullable: false),
                CreatedUtc = table.Column<long>(type: "INTEGER", nullable: false),
                Status = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                AttemptCount = table.Column<int>(type: "INTEGER", nullable: false),
                StartedUtc = table.Column<long>(type: "INTEGER", nullable: true),
                CompletedUtc = table.Column<long>(type: "INTEGER", nullable: true),
                DeliveryError = table.Column<string>(type: "TEXT", nullable: true),
                SessionId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProjectOrchestrationUserPrompts", x => x.Id);
                table.ForeignKey(
                    name: "FK_ProjectOrchestrationUserPrompts_Projekte_ProjectId",
                    column: x => x.ProjectId,
                    principalTable: "Projekte",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ProjectOrchestrationTranscriptEntries_BatchId",
            table: "ProjectOrchestrationTranscriptEntries",
            column: "BatchId");

        migrationBuilder.CreateIndex(
            name: "IX_ProjectOrchestrationTranscriptEntries_ProjectId_TimestampUtc",
            table: "ProjectOrchestrationTranscriptEntries",
            columns: new[] { "ProjectId", "TimestampUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_ProjectOrchestrationUserPrompts_ProjectId_Status_CreatedUtc",
            table: "ProjectOrchestrationUserPrompts",
            columns: new[] { "ProjectId", "Status", "CreatedUtc" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ProjectOrchestrationTranscriptEntries");

        migrationBuilder.DropTable(
            name: "ProjectOrchestrationUserPrompts");
    }
}
