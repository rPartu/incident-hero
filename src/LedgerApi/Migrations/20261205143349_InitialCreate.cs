using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerApi.Migrations;

/// <inheritdoc />
public partial class _20261205143349_InitialCreate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "entries",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                IdempotencyKey = table.Column<string>(type: "text", nullable: false),
                AccountId = table.Column<string>(type: "text", nullable: false),
                AmountMinor = table.Column<long>(type: "bigint", nullable: false),
                Currency = table.Column<string>(type: "text", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_entries", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_entries_AccountId",
            table: "entries",
            column: "AccountId");

        migrationBuilder.CreateIndex(
            name: "IX_entries_CreatedAtUtc",
            table: "entries",
            column: "CreatedAtUtc");

        migrationBuilder.CreateIndex(
            name: "IX_entries_IdempotencyKey",
            table: "entries",
            column: "IdempotencyKey",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "entries");
    }
}
