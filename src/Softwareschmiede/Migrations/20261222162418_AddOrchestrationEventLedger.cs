using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Softwareschmiede.Migrations;

/// <inheritdoc />
public partial class _20261222162418_AddOrchestrationEventLedger : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ProjectOrchestrationEventLedgerEntries",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                ProjectId = table.Column<Guid>(type: "TEXT", nullable: false),
                EventKey = table.Column<string>(type: "TEXT", maxLength: 700, nullable: false),
                LocalSequence = table.Column<long>(type: "INTEGER", nullable: true),
                Status = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                Note = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: true),
                UpdatedBySessionId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                CreatedUtc = table.Column<long>(type: "INTEGER", nullable: false),
                UpdatedUtc = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProjectOrchestrationEventLedgerEntries", x => x.Id);
                table.ForeignKey(
                    name: "FK_ProjectOrchestrationEventLedgerEntries_Projekte_ProjectId",
                    column: x => x.ProjectId,
                    principalTable: "Projekte",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ProjectOrchestrationEventLedgerEntries_ProjectId_EventKey",
            table: "ProjectOrchestrationEventLedgerEntries",
            columns: new[] { "ProjectId", "EventKey" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ProjectOrchestrationEventLedgerEntries_ProjectId_Status",
            table: "ProjectOrchestrationEventLedgerEntries",
            columns: new[] { "ProjectId", "Status" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ProjectOrchestrationEventLedgerEntries");
    }
}
