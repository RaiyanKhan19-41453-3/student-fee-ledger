using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ledger.Migrations
{
    /// <inheritdoc />
    public partial class OutboxPartialIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Outbox_Published",
                table: "Outbox");

            migrationBuilder.CreateIndex(
                name: "IX_Outbox_Unpublished_CreatedAt",
                table: "Outbox",
                column: "CreatedAt",
                filter: "\"Published\" = false");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Outbox_Unpublished_CreatedAt",
                table: "Outbox");

            migrationBuilder.CreateIndex(
                name: "IX_Outbox_Published",
                table: "Outbox",
                column: "Published");
        }
    }
}
