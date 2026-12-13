using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Softwareschmiede.Migrations;

/// <inheritdoc />
public partial class _20261213114509_AddScmProcessingMode : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "OrchestrationTransitionState",
            table: "Projekte",
            type: "TEXT",
            maxLength: 32,
            nullable: false,
            defaultValue: "None");

        migrationBuilder.CreateTable(
            name: "ProjectOrchestrationStreamWatermarks",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                StreamKey = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                StreamKeySha256 = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                ProjectId = table.Column<Guid>(type: "TEXT", nullable: false),
                LastServerSequence = table.Column<long>(type: "INTEGER", nullable: false),
                LastEventKey = table.Column<string>(type: "TEXT", maxLength: 700, nullable: false),
                UpdatedUtc = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProjectOrchestrationStreamWatermarks", x => x.Id);
                table.ForeignKey(
                    name: "FK_ProjectOrchestrationStreamWatermarks_Projekte_ProjectId",
                    column: x => x.ProjectId,
                    principalTable: "Projekte",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ProjectOrchestrationStreamWatermarks_ProjectId",
            table: "ProjectOrchestrationStreamWatermarks",
            column: "ProjectId");

        migrationBuilder.CreateIndex(
            name: "IX_ProjectOrchestrationStreamWatermarks_StreamKeySha256",
            table: "ProjectOrchestrationStreamWatermarks",
            column: "StreamKeySha256",
            unique: true);

        // Bestandsinstallationen werden explizit in den klassischen Verarbeitungsmodus migriert.
        // Dadurch kann kein früher rein interner Testschalter der Schritte 1–6 nach dem Update
        // unbeabsichtigt als produktiver smart verarbeitender Modus weiterwirken.
        migrationBuilder.Sql("""
            INSERT INTO AppEinstellungen (Id, Schluessel, Wert, AktualisiertAm)
            SELECT '7F3B3F19-F9D7-4E62-A50C-CF26A5AE6F55',
                   'scm.processing.mode',
                   '0',
                   CAST((julianday('now') - 2440587.5) * 86400000 AS INTEGER)
            WHERE NOT EXISTS (
                SELECT 1 FROM AppEinstellungen WHERE Schluessel = 'scm.processing.mode');
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ProjectOrchestrationStreamWatermarks");

        migrationBuilder.DropColumn(
            name: "OrchestrationTransitionState",
            table: "Projekte");
    }
}
