using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookTracker.Data.Migrations;

/// <inheritdoc />
public partial class _20261220091747_AddEditionImages : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "EditionImages",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                EditionId = table.Column<int>(type: "int", nullable: false),
                CopyId = table.Column<int>(type: "int", nullable: true),
                Kind = table.Column<int>(type: "int", nullable: false),
                Caption = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                Url = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                SortOrder = table.Column<int>(type: "int", nullable: false),
                AddedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EditionImages", x => x.Id);
                table.ForeignKey(
                    name: "FK_EditionImages_Copies_CopyId",
                    column: x => x.CopyId,
                    principalTable: "Copies",
                    principalColumn: "Id");
                table.ForeignKey(
                    name: "FK_EditionImages_Editions_EditionId",
                    column: x => x.EditionId,
                    principalTable: "Editions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_EditionImages_CopyId",
            table: "EditionImages",
            column: "CopyId");

        migrationBuilder.CreateIndex(
            name: "IX_EditionImages_EditionId",
            table: "EditionImages",
            column: "EditionId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "EditionImages");
    }
}
