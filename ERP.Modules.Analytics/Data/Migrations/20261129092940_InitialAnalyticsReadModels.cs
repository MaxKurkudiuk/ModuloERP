using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ERP.Modules.Analytics.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialAnalyticsReadModels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "analytics");

            migrationBuilder.CreateTable(
                name: "ItemReadModels",
                schema: "analytics",
                columns: table => new
                {
                    ItemId = table.Column<int>(type: "integer", nullable: false),
                    Code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    BasePrice = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ItemReadModels", x => x.ItemId);
                });

            migrationBuilder.CreateTable(
                name: "OrderReadModels",
                schema: "analytics",
                columns: table => new
                {
                    OrderId = table.Column<int>(type: "integer", nullable: false),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    CustomerId = table.Column<int>(type: "integer", nullable: true),
                    CustomerName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    CustomerPhone = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    WarehouseId = table.Column<int>(type: "integer", nullable: false),
                    WarehouseName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    TotalAmount = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    ItemsCount = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrderReadModels", x => x.OrderId);
                });

            migrationBuilder.CreateTable(
                name: "ProjectionCheckpoints",
                schema: "analytics",
                columns: table => new
                {
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    LastSourceId = table.Column<int>(type: "integer", nullable: true),
                    LastSourceAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastSuccessAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastError = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    IsInitialized = table.Column<bool>(type: "boolean", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectionCheckpoints", x => x.Name);
                });

            migrationBuilder.CreateTable(
                name: "StockLevelReadModels",
                schema: "analytics",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    WarehouseId = table.Column<int>(type: "integer", nullable: false),
                    ItemId = table.Column<int>(type: "integer", nullable: false),
                    WarehouseName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ItemCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ItemName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Quantity = table.Column<int>(type: "integer", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockLevelReadModels", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "StockMovementReadModels",
                schema: "analytics",
                columns: table => new
                {
                    MovementId = table.Column<int>(type: "integer", nullable: false),
                    Type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Quantity = table.Column<int>(type: "integer", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ItemId = table.Column<int>(type: "integer", nullable: false),
                    ItemCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ItemName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    SourceWarehouseId = table.Column<int>(type: "integer", nullable: false),
                    SourceWarehouseName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    TargetWarehouseId = table.Column<int>(type: "integer", nullable: true),
                    TargetWarehouseName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ProjectedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockMovementReadModels", x => x.MovementId);
                });

            migrationBuilder.CreateTable(
                name: "WarehouseReadModels",
                schema: "analytics",
                columns: table => new
                {
                    WarehouseId = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Location = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WarehouseReadModels", x => x.WarehouseId);
                });

            migrationBuilder.InsertData(
                schema: "analytics",
                table: "ProjectionCheckpoints",
                columns: new[] { "Name", "IsInitialized", "LastError", "LastSourceAt", "LastSourceId", "LastSuccessAt", "UpdatedAt" },
                values: new object[,]
                {
                    { "Items", false, null, null, null, null, new DateTime(2026, 11, 29, 0, 0, 0, 0, DateTimeKind.Utc) },
                    { "Orders", false, null, null, null, null, new DateTime(2026, 11, 29, 0, 0, 0, 0, DateTimeKind.Utc) },
                    { "StockLevels", false, null, null, null, null, new DateTime(2026, 11, 29, 0, 0, 0, 0, DateTimeKind.Utc) },
                    { "StockMovements", false, null, null, null, null, new DateTime(2026, 11, 29, 0, 0, 0, 0, DateTimeKind.Utc) },
                    { "Warehouses", false, null, null, null, null, new DateTime(2026, 11, 29, 0, 0, 0, 0, DateTimeKind.Utc) }
                });

            migrationBuilder.CreateIndex(
                name: "IX_ItemReadModels_Code",
                schema: "analytics",
                table: "ItemReadModels",
                column: "Code");

            migrationBuilder.CreateIndex(
                name: "IX_ItemReadModels_Name",
                schema: "analytics",
                table: "ItemReadModels",
                column: "Name");

            migrationBuilder.CreateIndex(
                name: "IX_OrderReadModels_CreatedAt",
                schema: "analytics",
                table: "OrderReadModels",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_OrderReadModels_CustomerId",
                schema: "analytics",
                table: "OrderReadModels",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_OrderReadModels_Status_CreatedAt",
                schema: "analytics",
                table: "OrderReadModels",
                columns: new[] { "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_StockLevelReadModels_ItemName",
                schema: "analytics",
                table: "StockLevelReadModels",
                column: "ItemName");

            migrationBuilder.CreateIndex(
                name: "IX_StockLevelReadModels_Quantity",
                schema: "analytics",
                table: "StockLevelReadModels",
                column: "Quantity");

            migrationBuilder.CreateIndex(
                name: "IX_StockLevelReadModels_WarehouseId",
                schema: "analytics",
                table: "StockLevelReadModels",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_StockLevelReadModels_WarehouseId_ItemId",
                schema: "analytics",
                table: "StockLevelReadModels",
                columns: new[] { "WarehouseId", "ItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StockMovementReadModels_CreatedAt",
                schema: "analytics",
                table: "StockMovementReadModels",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovementReadModels_SourceWarehouseId",
                schema: "analytics",
                table: "StockMovementReadModels",
                column: "SourceWarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovementReadModels_TargetWarehouseId",
                schema: "analytics",
                table: "StockMovementReadModels",
                column: "TargetWarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovementReadModels_Type",
                schema: "analytics",
                table: "StockMovementReadModels",
                column: "Type");

            migrationBuilder.CreateIndex(
                name: "IX_WarehouseReadModels_Name",
                schema: "analytics",
                table: "WarehouseReadModels",
                column: "Name");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ItemReadModels",
                schema: "analytics");

            migrationBuilder.DropTable(
                name: "OrderReadModels",
                schema: "analytics");

            migrationBuilder.DropTable(
                name: "ProjectionCheckpoints",
                schema: "analytics");

            migrationBuilder.DropTable(
                name: "StockLevelReadModels",
                schema: "analytics");

            migrationBuilder.DropTable(
                name: "StockMovementReadModels",
                schema: "analytics");

            migrationBuilder.DropTable(
                name: "WarehouseReadModels",
                schema: "analytics");
        }
    }
}
