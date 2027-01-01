using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Softwareschmiede.Migrations;

/// <inheritdoc />
public partial class _20261213072145_AddOrchestrationMcpServer : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(
            name: "OrchestrationPausedUntilUtc",
            table: "Projekte",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "AlertNumber",
            table: "AlertReferenzen",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "OrchestrationMcpConfirmations",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                ProjectId = table.Column<Guid>(type: "TEXT", nullable: false),
                SessionId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                WorkItemId = table.Column<Guid>(type: "TEXT", nullable: false),
                ToolName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                ActionPayloadHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                CreatedUtc = table.Column<long>(type: "INTEGER", nullable: false),
                ExpiresUtc = table.Column<long>(type: "INTEGER", nullable: false),
                ConsumedUtc = table.Column<long>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OrchestrationMcpConfirmations", x => x.Id);
                table.ForeignKey(
                    name: "FK_OrchestrationMcpConfirmations_Projekte_ProjectId",
                    column: x => x.ProjectId,
                    principalTable: "Projekte",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "OrchestrationMcpIdempotentRequests",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                ProjectId = table.Column<Guid>(type: "TEXT", nullable: false),
                SessionId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                ToolName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                RequestId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                CanonicalPayload = table.Column<string>(type: "TEXT", nullable: false),
                ResponseJson = table.Column<string>(type: "TEXT", nullable: false),
                CreatedUtc = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OrchestrationMcpIdempotentRequests", x => x.Id);
                table.ForeignKey(
                    name: "FK_OrchestrationMcpIdempotentRequests_Projekte_ProjectId",
                    column: x => x.ProjectId,
                    principalTable: "Projekte",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "OrchestrationMcpTokens",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                ProjectId = table.Column<Guid>(type: "TEXT", nullable: false),
                SessionId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                TokenHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                CreatedUtc = table.Column<long>(type: "INTEGER", nullable: false),
                RevokedUtc = table.Column<long>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OrchestrationMcpTokens", x => x.Id);
                table.ForeignKey(
                    name: "FK_OrchestrationMcpTokens_Projekte_ProjectId",
                    column: x => x.ProjectId,
                    principalTable: "Projekte",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_OrchestrationMcpConfirmations_ProjectId_SessionId_WorkItemId_ExpiresUtc",
            table: "OrchestrationMcpConfirmations",
            columns: new[] { "ProjectId", "SessionId", "WorkItemId", "ExpiresUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_OrchestrationMcpIdempotentRequests_ProjectId_SessionId_ToolName_RequestId",
            table: "OrchestrationMcpIdempotentRequests",
            columns: new[] { "ProjectId", "SessionId", "ToolName", "RequestId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_OrchestrationMcpTokens_ProjectId_SessionId_RevokedUtc",
            table: "OrchestrationMcpTokens",
            columns: new[] { "ProjectId", "SessionId", "RevokedUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_OrchestrationMcpTokens_TokenHash",
            table: "OrchestrationMcpTokens",
            column: "TokenHash",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "OrchestrationMcpConfirmations");

        migrationBuilder.DropTable(
            name: "OrchestrationMcpIdempotentRequests");

        migrationBuilder.DropTable(
            name: "OrchestrationMcpTokens");

        migrationBuilder.DropColumn(
            name: "OrchestrationPausedUntilUtc",
            table: "Projekte");

        migrationBuilder.DropColumn(
            name: "AlertNumber",
            table: "AlertReferenzen");
    }
}
