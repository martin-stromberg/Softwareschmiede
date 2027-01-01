using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Softwareschmiede.StatusServer.Migrations;

/// <inheritdoc />
public partial class _20261205102027_GitHubWebhookDeliveries : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "GitHubWebhookDeliveries",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                ConnectionId = table.Column<Guid>(type: "TEXT", nullable: false),
                DeliveryId = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                EventType = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                RawPayload = table.Column<byte[]>(type: "BLOB", nullable: false),
                PayloadSha256 = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                ReceivedUtc = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_GitHubWebhookDeliveries", x => x.Id);
                table.ForeignKey(
                    name: "FK_GitHubWebhookDeliveries_GitHubAppConnections_ConnectionId",
                    column: x => x.ConnectionId,
                    principalTable: "GitHubAppConnections",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_GitHubWebhookDeliveries_ConnectionId",
            table: "GitHubWebhookDeliveries",
            column: "ConnectionId");

        migrationBuilder.CreateIndex(
            name: "IX_GitHubWebhookDeliveries_DeliveryId",
            table: "GitHubWebhookDeliveries",
            column: "DeliveryId",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "GitHubWebhookDeliveries");
    }
}
