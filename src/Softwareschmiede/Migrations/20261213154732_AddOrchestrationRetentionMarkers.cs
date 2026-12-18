using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Softwareschmiede.Migrations;

/// <inheritdoc />
public partial class _20261213154732_AddOrchestrationRetentionMarkers : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ProjectOrchestrationProcessedEventMarkers",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                ProjectId = table.Column<Guid>(type: "TEXT", nullable: false),
                EventKey = table.Column<string>(type: "TEXT", maxLength: 700, nullable: false),
                DeliveryId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                ServerSequence = table.Column<long>(type: "INTEGER", nullable: true),
                IngestedUtc = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProjectOrchestrationProcessedEventMarkers", x => x.Id);
                table.ForeignKey(
                    name: "FK_ProjectOrchestrationProcessedEventMarkers_Projekte_ProjectId",
                    column: x => x.ProjectId,
                    principalTable: "Projekte",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ProjectOrchestrationProcessedEventMarkers_DeliveryId",
            table: "ProjectOrchestrationProcessedEventMarkers",
            column: "DeliveryId");

        migrationBuilder.CreateIndex(
            name: "IX_ProjectOrchestrationProcessedEventMarkers_EventKey",
            table: "ProjectOrchestrationProcessedEventMarkers",
            column: "EventKey");

        migrationBuilder.CreateIndex(
            name: "IX_ProjectOrchestrationProcessedEventMarkers_ProjectId_EventKey",
            table: "ProjectOrchestrationProcessedEventMarkers",
            columns: new[] { "ProjectId", "EventKey" },
            unique: true);

        // Bestandsdaten dürfen durch die Migration ihren Neuverarbeitungsschutz nicht verlieren:
        // Alle bereits durable aufgenommenen Ereignisse erhalten sofort ihre inhaltsfreie Marke,
        // damit sie auch nach der späteren 30-Tage-Retention nicht erneut verarbeitet werden.
        migrationBuilder.Sql("""
            INSERT OR IGNORE INTO "ProjectOrchestrationProcessedEventMarkers"
                ("Id", "ProjectId", "EventKey", "DeliveryId", "ServerSequence", "IngestedUtc")
            SELECT lower(hex(randomblob(4))) || '-' || lower(hex(randomblob(2))) || '-' ||
                   lower(hex(randomblob(2))) || '-' || lower(hex(randomblob(2))) || '-' ||
                   lower(hex(randomblob(6))),
                   "ProjectId", "EventKey", "DeliveryId", "ServerSequence", "IngestedUtc"
            FROM "ProjectOrchestrationEvents"
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ProjectOrchestrationProcessedEventMarkers");
    }
}
