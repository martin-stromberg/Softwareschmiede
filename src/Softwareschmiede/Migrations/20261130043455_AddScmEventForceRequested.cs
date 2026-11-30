using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Softwareschmiede.Migrations;

/// <inheritdoc />
public partial class _20261130043455_AddScmEventForceRequested : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(
            name: "ForceRequestedUtc",
            table: "ScmIncomingEvents",
            type: "INTEGER",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "ForceRequestedUtc",
            table: "ScmIncomingEvents");
    }
}
