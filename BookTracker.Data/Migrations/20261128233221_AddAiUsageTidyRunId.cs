using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookTracker.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAiUsageTidyRunId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "TidyRunId",
                table: "AiUsages",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_AiUsages_TidyRunId",
                table: "AiUsages",
                column: "TidyRunId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AiUsages_TidyRunId",
                table: "AiUsages");

            migrationBuilder.DropColumn(
                name: "TidyRunId",
                table: "AiUsages");
        }
    }
}
