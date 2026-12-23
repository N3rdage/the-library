using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookTracker.Data.Migrations;

/// <inheritdoc />
public partial class _20261223125426_AddBookCollectionState : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "CollectionState",
            table: "Books",
            type: "int",
            nullable: false,
            defaultValue: 0);

        // A book already holding two or more works is a collection nobody has
        // checked yet: NotVerified (2). Every other book stays NothingSaid (0).
        migrationBuilder.Sql(@"
UPDATE [Books]
SET [CollectionState] = 2
WHERE [Id] IN (
    SELECT [BooksId]
    FROM [BookWork]
    GROUP BY [BooksId]
    HAVING COUNT(*) >= 2
);");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "CollectionState",
            table: "Books");
    }
}
