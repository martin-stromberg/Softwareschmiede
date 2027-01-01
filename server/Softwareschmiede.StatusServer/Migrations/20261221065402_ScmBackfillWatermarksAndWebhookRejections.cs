using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Softwareschmiede.StatusServer.Migrations;

/// <inheritdoc />
public partial class _20261221065402_ScmBackfillWatermarksAndWebhookRejections : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(
            name: "LastRejectedWebhookUtc",
            table: "GitHubAppConnections",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "RejectedWebhookDeliveryCount",
            table: "GitHubAppConnections",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0L);

        migrationBuilder.CreateTable(
            name: "ScmConsumerKindWatermarks",
            columns: table => new
            {
                ConsumerKind = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                FirstRegisteredUtc = table.Column<long>(type: "INTEGER", nullable: false),
                UpdatedUtc = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ScmConsumerKindWatermarks", x => x.ConsumerKind);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ScmConsumerKindWatermarks");

        migrationBuilder.DropColumn(
            name: "LastRejectedWebhookUtc",
            table: "GitHubAppConnections");

        migrationBuilder.DropColumn(
            name: "RejectedWebhookDeliveryCount",
            table: "GitHubAppConnections");
    }
}
