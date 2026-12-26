using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EvalDiff.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTraceInspector : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "TraceJson",
                table: "eval_case_results",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'[]'::jsonb");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "TraceJson",
                table: "eval_case_results");
        }
    }
}
