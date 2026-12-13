using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Softwareschmiede.StatusServer.Migrations;

/// <inheritdoc />
public partial class _20261213031955_ScmConsumerSequences : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "ConsumerKind",
            table: "ScmWorkOrders",
            type: "TEXT",
            maxLength: 40,
            nullable: false,
            defaultValue: "Classic");

        migrationBuilder.AddColumn<string>(
            name: "EventStreamKey",
            table: "ScmWorkOrders",
            type: "TEXT",
            maxLength: 2200,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<long>(
            name: "ServerSequence",
            table: "ScmWorkOrders",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0L);

        migrationBuilder.AddColumn<string>(
            name: "ConsumerKind",
            table: "RelayTokens",
            type: "TEXT",
            maxLength: 40,
            nullable: false,
            defaultValue: "Classic");

        migrationBuilder.CreateTable(
            name: "ScmWorkOrderEventStreams",
            columns: table => new
            {
                StreamKey = table.Column<string>(type: "TEXT", maxLength: 2200, nullable: false),
                LastSequence = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ScmWorkOrderEventStreams", x => x.StreamKey);
            });

        // Bestandsaufträge und Bestandstokens gehören definitionsgemäß dem klassischen
        // Verarbeitungsstrom an. Die Sequenz wird zerstörungsfrei in Erstellungsreihenfolge
        // je logischem Strom nachgezogen, bevor der eindeutige Ordnungsindex entsteht.
        migrationBuilder.Sql("""
            UPDATE "ScmWorkOrders"
            SET "ConsumerKind" = 'Classic'
            WHERE "ConsumerKind" = '';
            UPDATE "RelayTokens"
            SET "ConsumerKind" = 'Classic'
            WHERE "ConsumerKind" = '';
            UPDATE "ScmWorkOrders"
            SET "EventStreamKey" =
                'Classic/'
                || replace("ProviderInstallationKey", '/', '%2F')
                || '/'
                || lower(COALESCE(json_extract("EventJson", '$.reference.repository.host'), "Host"))
                || '/'
                || COALESCE(json_extract("EventJson", '$.reference.repository.repositoryId'), "RepositoryId")
            WHERE "EventStreamKey" = '';
            WITH ordered AS (
                SELECT "Id", "EventStreamKey",
                       ROW_NUMBER() OVER (
                           PARTITION BY "EventStreamKey"
                           ORDER BY "CreatedUtc", "Id"
                       ) AS sequence
                FROM "ScmWorkOrders"
                WHERE "ServerSequence" = 0
            )
            UPDATE "ScmWorkOrders"
            SET "ServerSequence" = (
                SELECT sequence FROM ordered WHERE ordered."Id" = "ScmWorkOrders"."Id"
            )
            WHERE "ServerSequence" = 0;
            INSERT INTO "ScmWorkOrderEventStreams" ("StreamKey", "LastSequence")
            SELECT "EventStreamKey", MAX("ServerSequence")
            FROM "ScmWorkOrders"
            GROUP BY "EventStreamKey";
            """);

        migrationBuilder.CreateIndex(
            name: "IX_ScmWorkOrders_ConsumerKind_Status_NextAttemptUtc",
            table: "ScmWorkOrders",
            columns: new[] { "ConsumerKind", "Status", "NextAttemptUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_ScmWorkOrders_EventStreamKey_ServerSequence",
            table: "ScmWorkOrders",
            columns: new[] { "EventStreamKey", "ServerSequence" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ScmWorkOrderEventStreams");

        migrationBuilder.DropIndex(
            name: "IX_ScmWorkOrders_ConsumerKind_Status_NextAttemptUtc",
            table: "ScmWorkOrders");

        migrationBuilder.DropIndex(
            name: "IX_ScmWorkOrders_EventStreamKey_ServerSequence",
            table: "ScmWorkOrders");

        migrationBuilder.DropColumn(
            name: "ConsumerKind",
            table: "ScmWorkOrders");

        migrationBuilder.DropColumn(
            name: "EventStreamKey",
            table: "ScmWorkOrders");

        migrationBuilder.DropColumn(
            name: "ServerSequence",
            table: "ScmWorkOrders");

        migrationBuilder.DropColumn(
            name: "ConsumerKind",
            table: "RelayTokens");
    }
}
