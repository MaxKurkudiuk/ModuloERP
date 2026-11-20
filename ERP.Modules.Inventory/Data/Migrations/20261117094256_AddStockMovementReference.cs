using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ERP.Modules.Inventory.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddStockMovementReference : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Reference",
                schema: "inventory",
                table: "StockMovements",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_Reference_ItemId",
                schema: "inventory",
                table: "StockMovements",
                columns: new[] { "Reference", "ItemId" },
                unique: true,
                filter: "\"Reference\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_StockMovements_Reference_ItemId",
                schema: "inventory",
                table: "StockMovements");

            migrationBuilder.DropColumn(
                name: "Reference",
                schema: "inventory",
                table: "StockMovements");
        }
    }
}
