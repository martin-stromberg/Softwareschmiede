using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Softwareschmiede.StatusServer.Migrations;

/// <inheritdoc />
public partial class _20261205120735_ScmWorkOrders : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ScmWorkOrders",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                ScmType = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                ProviderInstallationKey = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                Host = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                RepositoryId = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                NumericRepositoryId = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                RepositoryOwner = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                RepositoryName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                EventType = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                ReferenceKind = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                ReferenceNumber = table.Column<int>(type: "INTEGER", nullable: false),
                ReferenceNodeId = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                ReferenceUrl = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                EventTimestampUtc = table.Column<long>(type: "INTEGER", nullable: false),
                Status = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                EventJson = table.Column<string>(type: "TEXT", nullable: false),
                EventKey = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                DeduplicationKey = table.Column<string>(type: "TEXT", maxLength: 800, nullable: false),
                SourceDeliveryKey = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                AttemptCount = table.Column<int>(type: "INTEGER", nullable: false),
                NextAttemptUtc = table.Column<long>(type: "INTEGER", nullable: true),
                LeaseOwner = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                LeaseUntilUtc = table.Column<long>(type: "INTEGER", nullable: true),
                LastError = table.Column<string>(type: "TEXT", nullable: true),
                CreatedUtc = table.Column<long>(type: "INTEGER", nullable: false),
                UpdatedUtc = table.Column<long>(type: "INTEGER", nullable: false),
                CompletedUtc = table.Column<long>(type: "INTEGER", nullable: true),
                FailedUtc = table.Column<long>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ScmWorkOrders", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ScmWorkOrders_CompletedUtc",
            table: "ScmWorkOrders",
            column: "CompletedUtc");

        migrationBuilder.CreateIndex(
            name: "IX_ScmWorkOrders_DeduplicationKey",
            table: "ScmWorkOrders",
            column: "DeduplicationKey",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ScmWorkOrders_FailedUtc",
            table: "ScmWorkOrders",
            column: "FailedUtc");

        migrationBuilder.CreateIndex(
            name: "IX_ScmWorkOrders_LeaseUntilUtc",
            table: "ScmWorkOrders",
            column: "LeaseUntilUtc");

        migrationBuilder.CreateIndex(
            name: "IX_ScmWorkOrders_ProviderInstallationKey",
            table: "ScmWorkOrders",
            column: "ProviderInstallationKey");

        migrationBuilder.CreateIndex(
            name: "IX_ScmWorkOrders_Status_NextAttemptUtc",
            table: "ScmWorkOrders",
            columns: new[] { "Status", "NextAttemptUtc" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ScmWorkOrders");
    }
}
