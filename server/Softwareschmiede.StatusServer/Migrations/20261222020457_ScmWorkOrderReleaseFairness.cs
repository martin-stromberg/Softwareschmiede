using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Softwareschmiede.StatusServer.Migrations;

/// <inheritdoc />
public partial class _20261222020457_ScmWorkOrderReleaseFairness : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "LastReleaseOwner",
            table: "ScmWorkOrders",
            type: "TEXT",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "ReleaseBackoffUntilUtc",
            table: "ScmWorkOrders",
            type: "INTEGER",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "LastReleaseOwner",
            table: "ScmWorkOrders");

        migrationBuilder.DropColumn(
            name: "ReleaseBackoffUntilUtc",
            table: "ScmWorkOrders");
    }
}
