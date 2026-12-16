using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BookTracker.Data.Migrations;

/// <inheritdoc />
public partial class _20261216025513_DeleteWaitingMissingWorksProposals : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Kind 3 is TidyProposalKind.MissingWorks and State 0 is
        // TidyProposalState.Waiting. The waiting Missing works suggestions were
        // made from the AI model's memory rather than from a source, so they go.
        // Decided suggestions, and waiting ones of every other kind, stay.
        migrationBuilder.Sql("DELETE FROM [TidyProposals] WHERE [Kind] = 3 AND [State] = 0;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Deleted suggestions cannot be restored.
    }
}
