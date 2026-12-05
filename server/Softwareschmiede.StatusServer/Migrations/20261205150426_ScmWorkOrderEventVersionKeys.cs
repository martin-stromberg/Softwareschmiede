using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Softwareschmiede.StatusServer.Migrations;

/// <inheritdoc />
public partial class _20261205150426_ScmWorkOrderEventVersionKeys : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "EventVersionKey",
            table: "ScmWorkOrders",
            type: "TEXT",
            maxLength: 800,
            nullable: false,
            defaultValue: "");

        // Bestehende Aufträge tragen den vollständigen EventKey im Format
        // ContentKey/Revision/64-stelliger-SHA256-BodyHash. Der Versionsschlüssel ist
        // derselbe Wert ohne den abschließenden Hash (65 Zeichen inklusive Trenner),
        // ergänzt um dieselbe Installationsidentität wie beim DeduplicationKey.
        migrationBuilder.Sql("""
            UPDATE "ScmWorkOrders"
            SET "EventVersionKey" = "ProviderInstallationKey" || '/' || substr("EventKey", 1, length("EventKey") - 65)
            WHERE "EventVersionKey" = '' AND length("EventKey") > 65
            """);

        migrationBuilder.CreateIndex(
            name: "IX_ScmWorkOrders_EventVersionKey",
            table: "ScmWorkOrders",
            column: "EventVersionKey",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_ScmWorkOrders_EventVersionKey",
            table: "ScmWorkOrders");

        migrationBuilder.DropColumn(
            name: "EventVersionKey",
            table: "ScmWorkOrders");
    }
}
