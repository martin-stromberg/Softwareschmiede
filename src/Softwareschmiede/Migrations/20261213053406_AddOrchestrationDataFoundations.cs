using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Softwareschmiede.Migrations;

/// <inheritdoc />
public partial class _20261213053406_AddOrchestrationDataFoundations : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "OrchestrationPaused",
            table: "Projekte",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<string>(
            name: "OrchestrationPrompt",
            table: "Projekte",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "OrchestrationSessionId",
            table: "Projekte",
            type: "TEXT",
            maxLength: 128,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "CanonicalAddress",
            table: "GitRepositories",
            type: "TEXT",
            maxLength: 1024,
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "UniquenessConflict",
            table: "GitRepositories",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "OrchestrationPrompts",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Key = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                PromptText = table.Column<string>(type: "TEXT", nullable: false),
                TextSha256 = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                UpdatedUtc = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OrchestrationPrompts", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "ProjectOrchestrationAuditEntries",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                ProjectId = table.Column<Guid>(type: "TEXT", nullable: false),
                CanonicalRepositoryAddress = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                RepositoryNodeId = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                SessionId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                CliRunId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                BatchId = table.Column<Guid>(type: "TEXT", nullable: true),
                EventId = table.Column<Guid>(type: "TEXT", nullable: true),
                ToolName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                RequestId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                RedactedParameters = table.Column<string>(type: "TEXT", nullable: true),
                ConfirmationId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                ConfirmationUsed = table.Column<bool>(type: "INTEGER", nullable: false),
                Outcome = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                ErrorCode = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                TimestampUtc = table.Column<long>(type: "INTEGER", nullable: false),
                CorrelationId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProjectOrchestrationAuditEntries", x => x.Id);
                table.ForeignKey(
                    name: "FK_ProjectOrchestrationAuditEntries_Projekte_ProjectId",
                    column: x => x.ProjectId,
                    principalTable: "Projekte",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "ProjectOrchestrationEvents",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                ProjectId = table.Column<Guid>(type: "TEXT", nullable: false),
                LocalSequence = table.Column<long>(type: "INTEGER", nullable: false),
                ServerSequence = table.Column<long>(type: "INTEGER", nullable: true),
                EventKey = table.Column<string>(type: "TEXT", maxLength: 700, nullable: false),
                EventType = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                Kind = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                DeliveryId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                NormalizedPayload = table.Column<string>(type: "TEXT", nullable: false),
                RawPayload = table.Column<string>(type: "TEXT", nullable: true),
                RawPayloadTruncated = table.Column<bool>(type: "INTEGER", nullable: false),
                RawPayloadSha256 = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                OccurredUtc = table.Column<long>(type: "INTEGER", nullable: false),
                IngestedUtc = table.Column<long>(type: "INTEGER", nullable: false),
                Status = table.Column<string>(type: "TEXT", nullable: false),
                BatchId = table.Column<Guid>(type: "TEXT", nullable: true),
                DeliveredUtc = table.Column<long>(type: "INTEGER", nullable: true),
                CompletedUtc = table.Column<long>(type: "INTEGER", nullable: true),
                ProcessingError = table.Column<string>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProjectOrchestrationEvents", x => x.Id);
                table.ForeignKey(
                    name: "FK_ProjectOrchestrationEvents_Projekte_ProjectId",
                    column: x => x.ProjectId,
                    principalTable: "Projekte",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "UX_GitRepositories_CanonicalAddress",
            table: "GitRepositories",
            column: "CanonicalAddress",
            unique: true,
            filter: "[CanonicalAddress] IS NOT NULL AND [UniquenessConflict] = 0");

        migrationBuilder.CreateIndex(
            name: "IX_OrchestrationPrompts_Key",
            table: "OrchestrationPrompts",
            column: "Key",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ProjectOrchestrationAuditEntries_BatchId",
            table: "ProjectOrchestrationAuditEntries",
            column: "BatchId");

        migrationBuilder.CreateIndex(
            name: "IX_ProjectOrchestrationAuditEntries_CanonicalRepositoryAddress",
            table: "ProjectOrchestrationAuditEntries",
            column: "CanonicalRepositoryAddress");

        migrationBuilder.CreateIndex(
            name: "IX_ProjectOrchestrationAuditEntries_ProjectId",
            table: "ProjectOrchestrationAuditEntries",
            column: "ProjectId");

        migrationBuilder.CreateIndex(
            name: "IX_ProjectOrchestrationAuditEntries_TimestampUtc",
            table: "ProjectOrchestrationAuditEntries",
            column: "TimestampUtc");

        migrationBuilder.CreateIndex(
            name: "IX_ProjectOrchestrationEvents_BatchId",
            table: "ProjectOrchestrationEvents",
            column: "BatchId");

        migrationBuilder.CreateIndex(
            name: "IX_ProjectOrchestrationEvents_ProjectId_EventKey",
            table: "ProjectOrchestrationEvents",
            columns: new[] { "ProjectId", "EventKey" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ProjectOrchestrationEvents_ProjectId_LocalSequence",
            table: "ProjectOrchestrationEvents",
            columns: new[] { "ProjectId", "LocalSequence" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ProjectOrchestrationEvents_ProjectId_Status",
            table: "ProjectOrchestrationEvents",
            columns: new[] { "ProjectId", "Status" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "OrchestrationPrompts");

        migrationBuilder.DropTable(
            name: "ProjectOrchestrationAuditEntries");

        migrationBuilder.DropTable(
            name: "ProjectOrchestrationEvents");

        migrationBuilder.DropIndex(
            name: "UX_GitRepositories_CanonicalAddress",
            table: "GitRepositories");

        migrationBuilder.DropColumn(
            name: "OrchestrationPaused",
            table: "Projekte");

        migrationBuilder.DropColumn(
            name: "OrchestrationPrompt",
            table: "Projekte");

        migrationBuilder.DropColumn(
            name: "OrchestrationSessionId",
            table: "Projekte");

        migrationBuilder.DropColumn(
            name: "CanonicalAddress",
            table: "GitRepositories");

        migrationBuilder.DropColumn(
            name: "UniquenessConflict",
            table: "GitRepositories");
    }
}
