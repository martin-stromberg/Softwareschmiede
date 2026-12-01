using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Softwareschmiede.Migrations;

/// <inheritdoc />
public partial class _20261201043847_AddScmEventResponseCorrection : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "ExchangeCorrectionCount",
            table: "ScmIncomingEvents",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<string>(
            name: "ExchangeErrorJson",
            table: "ScmIncomingEvents",
            type: "TEXT",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "ExchangeCorrectionCount",
            table: "ScmIncomingEvents");

        migrationBuilder.DropColumn(
            name: "ExchangeErrorJson",
            table: "ScmIncomingEvents");
    }
}
