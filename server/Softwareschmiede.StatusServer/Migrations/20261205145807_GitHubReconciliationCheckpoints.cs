using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Softwareschmiede.StatusServer.Migrations;

/// <inheritdoc />
public partial class _20261205145807_GitHubReconciliationCheckpoints : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "GitHubReconciliationCheckpoints",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                ConnectionId = table.Column<Guid>(type: "TEXT", nullable: false),
                InstallationId = table.Column<long>(type: "INTEGER", nullable: false),
                RepositoryId = table.Column<long>(type: "INTEGER", nullable: false),
                LastScanUtc = table.Column<long>(type: "INTEGER", nullable: false),
                CreatedUtc = table.Column<long>(type: "INTEGER", nullable: false),
                UpdatedUtc = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_GitHubReconciliationCheckpoints", x => x.Id);
                table.ForeignKey(
                    name: "FK_GitHubReconciliationCheckpoints_GitHubAppConnections_ConnectionId",
                    column: x => x.ConnectionId,
                    principalTable: "GitHubAppConnections",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_GitHubReconciliationCheckpoints_ConnectionId",
            table: "GitHubReconciliationCheckpoints",
            column: "ConnectionId");

        migrationBuilder.CreateIndex(
            name: "IX_GitHubReconciliationCheckpoints_ConnectionId_InstallationId_RepositoryId",
            table: "GitHubReconciliationCheckpoints",
            columns: new[] { "ConnectionId", "InstallationId", "RepositoryId" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "GitHubReconciliationCheckpoints");
    }
}
