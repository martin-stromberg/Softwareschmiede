using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Softwareschmiede.StatusServer.Migrations;

/// <inheritdoc />
public partial class _20261211080133_RepositoryIssueStatistics : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "GitHubRepositoryCatalogEntries",
            columns: table => new
            {
                RepositoryId = table.Column<long>(type: "INTEGER", nullable: false),
                Owner = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                FullName = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                FullNameNormalized = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                HtmlUrl = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                RepositoryCreatedUtc = table.Column<long>(type: "INTEGER", nullable: true),
                Sources = table.Column<int>(type: "INTEGER", nullable: false),
                FirstSeenUtc = table.Column<long>(type: "INTEGER", nullable: false),
                LastSeenUtc = table.Column<long>(type: "INTEGER", nullable: false),
                UpdatedUtc = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_GitHubRepositoryCatalogEntries", x => x.RepositoryId);
            });

        migrationBuilder.CreateTable(
            name: "GitHubRepositoryIssues",
            columns: table => new
            {
                RepositoryId = table.Column<long>(type: "INTEGER", nullable: false),
                Number = table.Column<long>(type: "INTEGER", nullable: false),
                IssueId = table.Column<long>(type: "INTEGER", nullable: false),
                State = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                CreatedUtc = table.Column<long>(type: "INTEGER", nullable: false),
                UpdatedUtc = table.Column<long>(type: "INTEGER", nullable: false),
                ClosedUtc = table.Column<long>(type: "INTEGER", nullable: true),
                FirstSeenUtc = table.Column<long>(type: "INTEGER", nullable: false),
                LastSeenUtc = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_GitHubRepositoryIssues", x => new { x.RepositoryId, x.Number });
                table.ForeignKey(
                    name: "FK_GitHubRepositoryIssues_GitHubRepositoryCatalogEntries_RepositoryId",
                    column: x => x.RepositoryId,
                    principalTable: "GitHubRepositoryCatalogEntries",
                    principalColumn: "RepositoryId",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "GitHubRepositoryStatisticsBacklogPoints",
            columns: table => new
            {
                RepositoryId = table.Column<long>(type: "INTEGER", nullable: false),
                DateKey = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                BacklogEnd = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_GitHubRepositoryStatisticsBacklogPoints", x => new { x.RepositoryId, x.DateKey });
                table.ForeignKey(
                    name: "FK_GitHubRepositoryStatisticsBacklogPoints_GitHubRepositoryCatalogEntries_RepositoryId",
                    column: x => x.RepositoryId,
                    principalTable: "GitHubRepositoryCatalogEntries",
                    principalColumn: "RepositoryId",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "GitHubRepositoryStatisticsMonthlyPoints",
            columns: table => new
            {
                RepositoryId = table.Column<long>(type: "INTEGER", nullable: false),
                MonthKey = table.Column<string>(type: "TEXT", maxLength: 7, nullable: false),
                MonthStartUtc = table.Column<long>(type: "INTEGER", nullable: false),
                MonthEndUtc = table.Column<long>(type: "INTEGER", nullable: false),
                NewIssuesCount = table.Column<int>(type: "INTEGER", nullable: false),
                ClosedIssuesCount = table.Column<int>(type: "INTEGER", nullable: false),
                BacklogEnd = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_GitHubRepositoryStatisticsMonthlyPoints", x => new { x.RepositoryId, x.MonthKey });
                table.ForeignKey(
                    name: "FK_GitHubRepositoryStatisticsMonthlyPoints_GitHubRepositoryCatalogEntries_RepositoryId",
                    column: x => x.RepositoryId,
                    principalTable: "GitHubRepositoryCatalogEntries",
                    principalColumn: "RepositoryId",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "GitHubRepositoryStatisticsSnapshots",
            columns: table => new
            {
                RepositoryId = table.Column<long>(type: "INTEGER", nullable: false),
                OpenIssuesCount = table.Column<int>(type: "INTEGER", nullable: false),
                ClosedIssuesCount = table.Column<int>(type: "INTEGER", nullable: false),
                AverageResolutionTicks = table.Column<long>(type: "INTEGER", nullable: true),
                MedianResolutionTicks = table.Column<long>(type: "INTEGER", nullable: true),
                Age0To7Count = table.Column<int>(type: "INTEGER", nullable: false),
                Age8To30Count = table.Column<int>(type: "INTEGER", nullable: false),
                Age31To90Count = table.Column<int>(type: "INTEGER", nullable: false),
                AgeOver90Count = table.Column<int>(type: "INTEGER", nullable: false),
                TrendState = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                TrendDelta = table.Column<int>(type: "INTEGER", nullable: true),
                TrendThreshold = table.Column<int>(type: "INTEGER", nullable: true),
                TrendUsesShortHistory = table.Column<bool>(type: "INTEGER", nullable: false),
                HistoryDays = table.Column<int>(type: "INTEGER", nullable: false),
                ComputedUtc = table.Column<long>(type: "INTEGER", nullable: false),
                DataThroughUtc = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_GitHubRepositoryStatisticsSnapshots", x => x.RepositoryId);
                table.ForeignKey(
                    name: "FK_GitHubRepositoryStatisticsSnapshots_GitHubRepositoryCatalogEntries_RepositoryId",
                    column: x => x.RepositoryId,
                    principalTable: "GitHubRepositoryCatalogEntries",
                    principalColumn: "RepositoryId",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "GitHubRepositoryStatisticsSyncStates",
            columns: table => new
            {
                RepositoryId = table.Column<long>(type: "INTEGER", nullable: false),
                Status = table.Column<string>(type: "TEXT", maxLength: 24, nullable: false),
                Stage = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                ScanKind = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                ScanStartedUtc = table.Column<long>(type: "INTEGER", nullable: true),
                ScanSinceUtc = table.Column<long>(type: "INTEGER", nullable: true),
                ScanThroughUtc = table.Column<long>(type: "INTEGER", nullable: true),
                NextPage = table.Column<int>(type: "INTEGER", nullable: false),
                ResumeAnchorUtc = table.Column<long>(type: "INTEGER", nullable: true),
                ProcessedPages = table.Column<int>(type: "INTEGER", nullable: false),
                ProcessedIssueCount = table.Column<int>(type: "INTEGER", nullable: false),
                SkippedPullRequestCount = table.Column<int>(type: "INTEGER", nullable: false),
                DeletionCandidateCount = table.Column<int>(type: "INTEGER", nullable: false),
                DeletionVerifiedCount = table.Column<int>(type: "INTEGER", nullable: false),
                WatermarkUtc = table.Column<long>(type: "INTEGER", nullable: true),
                LastFullScanUtc = table.Column<long>(type: "INTEGER", nullable: true),
                LastSuccessUtc = table.Column<long>(type: "INTEGER", nullable: true),
                LastAttemptUtc = table.Column<long>(type: "INTEGER", nullable: true),
                LastErrorUtc = table.Column<long>(type: "INTEGER", nullable: true),
                NextRetryUtc = table.Column<long>(type: "INTEGER", nullable: true),
                LastError = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                LeaseOwner = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                LeaseUntilUtc = table.Column<long>(type: "INTEGER", nullable: true),
                NoProgressFailureCount = table.Column<int>(type: "INTEGER", nullable: false),
                QueuedAtUtc = table.Column<long>(type: "INTEGER", nullable: false),
                CredentialKind = table.Column<string>(type: "TEXT", maxLength: 24, nullable: true),
                CredentialConnectionId = table.Column<Guid>(type: "TEXT", nullable: true),
                CredentialInstallationId = table.Column<long>(type: "INTEGER", nullable: true),
                CreatedUtc = table.Column<long>(type: "INTEGER", nullable: false),
                UpdatedUtc = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_GitHubRepositoryStatisticsSyncStates", x => x.RepositoryId);
                table.ForeignKey(
                    name: "FK_GitHubRepositoryStatisticsSyncStates_GitHubRepositoryCatalogEntries_RepositoryId",
                    column: x => x.RepositoryId,
                    principalTable: "GitHubRepositoryCatalogEntries",
                    principalColumn: "RepositoryId",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "GitHubRepositoryIssueEvents",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                RepositoryId = table.Column<long>(type: "INTEGER", nullable: false),
                IssueNumber = table.Column<long>(type: "INTEGER", nullable: false),
                EventType = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                OccurredUtc = table.Column<long>(type: "INTEGER", nullable: false),
                Source = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                IsReconstructed = table.Column<bool>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_GitHubRepositoryIssueEvents", x => x.Id);
                table.ForeignKey(
                    name: "FK_GitHubRepositoryIssueEvents_GitHubRepositoryIssues_RepositoryId_IssueNumber",
                    columns: x => new { x.RepositoryId, x.IssueNumber },
                    principalTable: "GitHubRepositoryIssues",
                    principalColumns: new[] { "RepositoryId", "Number" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ScmWorkOrders_NumericRepositoryId",
            table: "ScmWorkOrders",
            column: "NumericRepositoryId");

        migrationBuilder.CreateIndex(
            name: "IX_GitHubRepositoryCatalogEntries_FullNameNormalized",
            table: "GitHubRepositoryCatalogEntries",
            column: "FullNameNormalized");

        migrationBuilder.CreateIndex(
            name: "IX_GitHubRepositoryCatalogEntries_Sources",
            table: "GitHubRepositoryCatalogEntries",
            column: "Sources");

        migrationBuilder.CreateIndex(
            name: "IX_GitHubRepositoryIssueEvents_RepositoryId_IssueNumber_EventType_OccurredUtc",
            table: "GitHubRepositoryIssueEvents",
            columns: new[] { "RepositoryId", "IssueNumber", "EventType", "OccurredUtc" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_GitHubRepositoryIssues_RepositoryId_ClosedUtc",
            table: "GitHubRepositoryIssues",
            columns: new[] { "RepositoryId", "ClosedUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_GitHubRepositoryIssues_RepositoryId_CreatedUtc",
            table: "GitHubRepositoryIssues",
            columns: new[] { "RepositoryId", "CreatedUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_GitHubRepositoryIssues_RepositoryId_IssueId",
            table: "GitHubRepositoryIssues",
            columns: new[] { "RepositoryId", "IssueId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_GitHubRepositoryIssues_RepositoryId_LastSeenUtc",
            table: "GitHubRepositoryIssues",
            columns: new[] { "RepositoryId", "LastSeenUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_GitHubRepositoryStatisticsSyncStates_Status_NextRetryUtc_LeaseUntilUtc",
            table: "GitHubRepositoryStatisticsSyncStates",
            columns: new[] { "Status", "NextRetryUtc", "LeaseUntilUtc" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "GitHubRepositoryIssueEvents");

        migrationBuilder.DropTable(
            name: "GitHubRepositoryStatisticsBacklogPoints");

        migrationBuilder.DropTable(
            name: "GitHubRepositoryStatisticsMonthlyPoints");

        migrationBuilder.DropTable(
            name: "GitHubRepositoryStatisticsSnapshots");

        migrationBuilder.DropTable(
            name: "GitHubRepositoryStatisticsSyncStates");

        migrationBuilder.DropTable(
            name: "GitHubRepositoryIssues");

        migrationBuilder.DropTable(
            name: "GitHubRepositoryCatalogEntries");

        migrationBuilder.DropIndex(
            name: "IX_ScmWorkOrders_NumericRepositoryId",
            table: "ScmWorkOrders");
    }
}
