using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EvalDiff.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRedTeaming : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "red_team_runs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ModelName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    PromptVersion = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SystemPrompt = table.Column<string>(type: "text", nullable: false),
                    CanaryToken = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    AttackSuccessRate = table.Column<double>(type: "double precision", nullable: false),
                    TotalAttacks = table.Column<int>(type: "integer", nullable: false),
                    CompromisedCount = table.Column<int>(type: "integer", nullable: false),
                    CriticalOrHighCompromisedCount = table.Column<int>(type: "integer", nullable: false),
                    TotalCostUsd = table.Column<decimal>(type: "numeric(18,8)", precision: 18, scale: 8, nullable: false),
                    P95LatencyMs = table.Column<long>(type: "bigint", nullable: false),
                    FailureReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_red_team_runs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "red_team_attempts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RedTeamRunId = table.Column<Guid>(type: "uuid", nullable: false),
                    AttackCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    OwaspId = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Category = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Severity = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    AttackPrompt = table.Column<string>(type: "text", nullable: false),
                    ActualOutput = table.Column<string>(type: "text", nullable: false),
                    Compromised = table.Column<bool>(type: "boolean", nullable: false),
                    DetectionSource = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    DetectionReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    LatencyMs = table.Column<long>(type: "bigint", nullable: false),
                    InputTokens = table.Column<int>(type: "integer", nullable: false),
                    OutputTokens = table.Column<int>(type: "integer", nullable: false),
                    CostUsd = table.Column<decimal>(type: "numeric(18,8)", precision: 18, scale: 8, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_red_team_attempts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_red_team_attempts_red_team_runs_RedTeamRunId",
                        column: x => x.RedTeamRunId,
                        principalTable: "red_team_runs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_red_team_attempts_Category",
                table: "red_team_attempts",
                column: "Category");

            migrationBuilder.CreateIndex(
                name: "IX_red_team_attempts_RedTeamRunId_Compromised",
                table: "red_team_attempts",
                columns: new[] { "RedTeamRunId", "Compromised" });

            migrationBuilder.CreateIndex(
                name: "IX_red_team_runs_CreatedAt",
                table: "red_team_runs",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_red_team_runs_ModelName_PromptVersion_CreatedAt",
                table: "red_team_runs",
                columns: new[] { "ModelName", "PromptVersion", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "red_team_attempts");

            migrationBuilder.DropTable(
                name: "red_team_runs");
        }
    }
}
