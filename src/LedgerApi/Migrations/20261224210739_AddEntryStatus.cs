using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerApi.Migrations;

/// <inheritdoc />
public partial class _20261224210739_AddEntryStatus : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Status",
            table: "entries",
            type: "text",
            nullable: false,
            // Every entry written before statuses existed was a finished payment.
            defaultValue: "Completed");

        migrationBuilder.CreateIndex(
            name: "IX_entries_Status_CreatedAtUtc",
            table: "entries",
            columns: new[] { "Status", "CreatedAtUtc" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_entries_Status_CreatedAtUtc",
            table: "entries");

        migrationBuilder.DropColumn(
            name: "Status",
            table: "entries");
    }
}
