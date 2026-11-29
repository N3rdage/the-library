using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookTracker.Data.Migrations
{
    /// <inheritdoc />
    public partial class TidyRunExaminedBooks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TidyRunExaminedBooks",
                columns: table => new
                {
                    TidyRunId = table.Column<int>(type: "int", nullable: false),
                    BookId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TidyRunExaminedBooks", x => new { x.TidyRunId, x.BookId });
                    table.ForeignKey(
                        name: "FK_TidyRunExaminedBooks_TidyRuns_TidyRunId",
                        column: x => x.TidyRunId,
                        principalTable: "TidyRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TidyRunExaminedBooks");
        }
    }
}
