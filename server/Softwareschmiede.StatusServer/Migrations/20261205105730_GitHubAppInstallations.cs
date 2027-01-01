using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Softwareschmiede.StatusServer.Migrations;

/// <inheritdoc />
public partial class _20261205105730_GitHubAppInstallations : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "GitHubAppInstallations",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                ConnectionId = table.Column<Guid>(type: "TEXT", nullable: false),
                InstallationId = table.Column<long>(type: "INTEGER", nullable: false),
                AccountLogin = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                AccountType = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                CreatedUtc = table.Column<long>(type: "INTEGER", nullable: false),
                UpdatedUtc = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_GitHubAppInstallations", x => x.Id);
                table.ForeignKey(
                    name: "FK_GitHubAppInstallations_GitHubAppConnections_ConnectionId",
                    column: x => x.ConnectionId,
                    principalTable: "GitHubAppConnections",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "GitHubAppInstallationRepositories",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                InstallationRowId = table.Column<Guid>(type: "TEXT", nullable: false),
                RepositoryId = table.Column<long>(type: "INTEGER", nullable: false),
                FullName = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                CreatedUtc = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_GitHubAppInstallationRepositories", x => x.Id);
                table.ForeignKey(
                    name: "FK_GitHubAppInstallationRepositories_GitHubAppInstallations_InstallationRowId",
                    column: x => x.InstallationRowId,
                    principalTable: "GitHubAppInstallations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_GitHubAppInstallationRepositories_FullName",
            table: "GitHubAppInstallationRepositories",
            column: "FullName");

        migrationBuilder.CreateIndex(
            name: "IX_GitHubAppInstallationRepositories_InstallationRowId_RepositoryId",
            table: "GitHubAppInstallationRepositories",
            columns: new[] { "InstallationRowId", "RepositoryId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_GitHubAppInstallationRepositories_RepositoryId",
            table: "GitHubAppInstallationRepositories",
            column: "RepositoryId");

        migrationBuilder.CreateIndex(
            name: "IX_GitHubAppInstallations_ConnectionId_InstallationId",
            table: "GitHubAppInstallations",
            columns: new[] { "ConnectionId", "InstallationId" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "GitHubAppInstallationRepositories");

        migrationBuilder.DropTable(
            name: "GitHubAppInstallations");
    }
}
