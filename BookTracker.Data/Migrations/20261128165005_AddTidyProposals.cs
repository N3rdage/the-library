using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookTracker.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddTidyProposals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TidyRuns",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    FinishedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DollarLimit = table.Column<decimal>(type: "decimal(10,2)", nullable: false),
                    BookLimit = table.Column<int>(type: "int", nullable: false),
                    BooksExamined = table.Column<int>(type: "int", nullable: false),
                    SpentUsd = table.Column<decimal>(type: "decimal(12,6)", nullable: false),
                    State = table.Column<int>(type: "int", nullable: false),
                    StopReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TidyRuns", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "TidyProposals",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RunId = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    SubjectKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    SubjectLabel = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    CurrentValue = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    ProposedValue = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    Payload = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Confidence = table.Column<int>(type: "int", nullable: false),
                    State = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    DecidedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Fingerprint = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TidyProposals", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TidyProposals_TidyRuns_RunId",
                        column: x => x.RunId,
                        principalTable: "TidyRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TidyProposals_Kind_Fingerprint",
                table: "TidyProposals",
                columns: new[] { "Kind", "Fingerprint" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TidyProposals_Kind_State",
                table: "TidyProposals",
                columns: new[] { "Kind", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_TidyProposals_Kind_SubjectKey_Waiting",
                table: "TidyProposals",
                columns: new[] { "Kind", "SubjectKey" },
                unique: true,
                filter: "[State] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_TidyProposals_RunId",
                table: "TidyProposals",
                column: "RunId");

            migrationBuilder.CreateIndex(
                name: "IX_TidyRuns_StartedAt",
                table: "TidyRuns",
                column: "StartedAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TidyProposals");

            migrationBuilder.DropTable(
                name: "TidyRuns");
        }
    }
}
