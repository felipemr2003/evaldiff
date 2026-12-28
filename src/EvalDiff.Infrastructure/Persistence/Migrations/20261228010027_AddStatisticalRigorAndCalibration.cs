using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EvalDiff.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddStatisticalRigorAndCalibration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "FlakyCaseCount",
                table: "eval_runs",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<double>(
                name: "PassAllKRate",
                table: "eval_runs",
                type: "double precision",
                nullable: false,
                defaultValue: 0.0);

            migrationBuilder.AddColumn<double>(
                name: "PassAtKRate",
                table: "eval_runs",
                type: "double precision",
                nullable: false,
                defaultValue: 0.0);

            migrationBuilder.AddColumn<double>(
                name: "Temperature",
                table: "eval_runs",
                type: "double precision",
                nullable: false,
                defaultValue: 0.0);

            migrationBuilder.AddColumn<int>(
                name: "TrialsPerCase",
                table: "eval_runs",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<bool>(
                name: "IsFlaky",
                table: "eval_case_results",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "PassedTrials",
                table: "eval_case_results",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "TrialCount",
                table: "eval_case_results",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<double>(
                name: "TrialPassRate",
                table: "eval_case_results",
                type: "double precision",
                nullable: false,
                defaultValue: 0.0);

            migrationBuilder.AddColumn<string>(
                name: "TrialsJson",
                table: "eval_case_results",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'[]'::jsonb");

            migrationBuilder.CreateTable(
                name: "judge_calibration_runs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DatasetName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    JudgeModel = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    MinKappaThreshold = table.Column<double>(type: "double precision", nullable: false),
                    TotalSamples = table.Column<int>(type: "integer", nullable: false),
                    TruePositives = table.Column<int>(type: "integer", nullable: false),
                    FalsePositives = table.Column<int>(type: "integer", nullable: false),
                    TrueNegatives = table.Column<int>(type: "integer", nullable: false),
                    FalseNegatives = table.Column<int>(type: "integer", nullable: false),
                    ObservedAgreement = table.Column<double>(type: "double precision", nullable: false),
                    ExpectedAgreement = table.Column<double>(type: "double precision", nullable: false),
                    CohensKappa = table.Column<double>(type: "double precision", nullable: false),
                    Precision = table.Column<double>(type: "double precision", nullable: false),
                    Recall = table.Column<double>(type: "double precision", nullable: false),
                    F1Score = table.Column<double>(type: "double precision", nullable: false),
                    AgreementBand = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    IsDegenerateDistribution = table.Column<bool>(type: "boolean", nullable: false),
                    PassedCalibrationGate = table.Column<bool>(type: "boolean", nullable: false),
                    TotalCostUsd = table.Column<decimal>(type: "numeric(18,8)", precision: 18, scale: 8, nullable: false),
                    P95LatencyMs = table.Column<long>(type: "bigint", nullable: false),
                    SamplesJson = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'[]'::jsonb"),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_judge_calibration_runs", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_judge_calibration_runs_CreatedAt",
                table: "judge_calibration_runs",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_judge_calibration_runs_JudgeModel_CreatedAt",
                table: "judge_calibration_runs",
                columns: new[] { "JudgeModel", "CreatedAt" });

            // Backfill legacy single-trial (k=1) rows so historical runs display accurate pass@k / pass^k metrics.
            migrationBuilder.Sql("""
                UPDATE eval_runs
                SET "PassAtKRate" = "PassRate",
                    "PassAllKRate" = "PassRate"
                WHERE "Status" = 'Completed' AND "TrialsPerCase" = 1;

                UPDATE eval_case_results
                SET "PassedTrials" = CASE WHEN "Passed" THEN 1 ELSE 0 END,
                    "TrialPassRate" = CASE WHEN "Passed" THEN 1.0 ELSE 0.0 END
                WHERE "TrialCount" = 1;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "judge_calibration_runs");

            migrationBuilder.DropColumn(
                name: "FlakyCaseCount",
                table: "eval_runs");

            migrationBuilder.DropColumn(
                name: "PassAllKRate",
                table: "eval_runs");

            migrationBuilder.DropColumn(
                name: "PassAtKRate",
                table: "eval_runs");

            migrationBuilder.DropColumn(
                name: "Temperature",
                table: "eval_runs");

            migrationBuilder.DropColumn(
                name: "TrialsPerCase",
                table: "eval_runs");

            migrationBuilder.DropColumn(
                name: "IsFlaky",
                table: "eval_case_results");

            migrationBuilder.DropColumn(
                name: "PassedTrials",
                table: "eval_case_results");

            migrationBuilder.DropColumn(
                name: "TrialCount",
                table: "eval_case_results");

            migrationBuilder.DropColumn(
                name: "TrialPassRate",
                table: "eval_case_results");

            migrationBuilder.DropColumn(
                name: "TrialsJson",
                table: "eval_case_results");
        }
    }
}
