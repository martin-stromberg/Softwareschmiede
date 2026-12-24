using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Softwareschmiede.StatusServer.Migrations;

/// <inheritdoc />
public partial class _20261222032312_ScmWorkOrderReleaseFairness : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ScmWorkOrderReleaseBackoffs",
            columns: table => new
            {
                WorkOrderId = table.Column<Guid>(type: "TEXT", nullable: false),
                Owner = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                ReleaseCount = table.Column<int>(type: "INTEGER", nullable: false),
                BackoffUntilUtc = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ScmWorkOrderReleaseBackoffs", x => new { x.WorkOrderId, x.Owner });
                table.ForeignKey(
                    name: "FK_ScmWorkOrderReleaseBackoffs_ScmWorkOrders_WorkOrderId",
                    column: x => x.WorkOrderId,
                    principalTable: "ScmWorkOrders",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ScmWorkOrderReleaseBackoffs");
    }
}
