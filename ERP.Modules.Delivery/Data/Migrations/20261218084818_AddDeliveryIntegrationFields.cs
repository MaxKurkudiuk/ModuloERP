using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ERP.Modules.Delivery.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddDeliveryIntegrationFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "City",
                schema: "delivery",
                table: "ShipmentTrackings",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StatusDescription",
                schema: "delivery",
                table: "ShipmentTrackings",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Warehouse",
                schema: "delivery",
                table: "ShipmentTrackings",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Currency",
                schema: "delivery",
                table: "Shipments",
                type: "character varying(3)",
                maxLength: 3,
                nullable: false,
                defaultValue: "UAH");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastSyncedAt",
                schema: "delivery",
                table: "Shipments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProviderShipmentId",
                schema: "delivery",
                table: "Shipments",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ApiKey",
                schema: "delivery",
                table: "DeliveryProviders",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ApiUrl",
                schema: "delivery",
                table: "DeliveryProviders",
                type: "character varying(300)",
                maxLength: 300,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateIndex(
                name: "IX_Shipments_Status_LastSyncedAt",
                schema: "delivery",
                table: "Shipments",
                columns: new[] { "Status", "LastSyncedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_DeliveryProviders_Code",
                schema: "delivery",
                table: "DeliveryProviders",
                column: "Code",
                unique: true);

            // Stage 28 step 2: the two carriers the module ships with. ApiKey
            // stays NULL so the key comes from configuration (Delivery:<Code>:ApiKey);
            // ApiUrl is only a fallback - the configured BaseUrl wins. The
            // Ukrposhta endpoint/payload contract is still unconfirmed (no key
            // yet), so its URL is a placeholder that configuration can override.
            var seededAt = new DateTime(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc);
            migrationBuilder.InsertData(
                schema: "delivery",
                table: "DeliveryProviders",
                columns: new[] { "Code", "Name", "ApiUrl", "IsActive", "CreatedAt", "UpdatedAt" },
                values: new object[,]
                {
                    { "NovaPoshta", "Нова Пошта", "https://api.novaposhta.ua/v2.0/json/", true, seededAt, seededAt },
                    { "UkrPoshta", "Укрпошта", "https://api.ukrposhta.ua/", true, seededAt, seededAt },
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                schema: "delivery",
                table: "DeliveryProviders",
                keyColumns: new[] { "Code" },
                keyValues: new object[] { "NovaPoshta" });

            migrationBuilder.DeleteData(
                schema: "delivery",
                table: "DeliveryProviders",
                keyColumns: new[] { "Code" },
                keyValues: new object[] { "UkrPoshta" });

            migrationBuilder.DropIndex(
                name: "IX_Shipments_Status_LastSyncedAt",
                schema: "delivery",
                table: "Shipments");

            migrationBuilder.DropIndex(
                name: "IX_DeliveryProviders_Code",
                schema: "delivery",
                table: "DeliveryProviders");

            migrationBuilder.DropColumn(
                name: "City",
                schema: "delivery",
                table: "ShipmentTrackings");

            migrationBuilder.DropColumn(
                name: "StatusDescription",
                schema: "delivery",
                table: "ShipmentTrackings");

            migrationBuilder.DropColumn(
                name: "Warehouse",
                schema: "delivery",
                table: "ShipmentTrackings");

            migrationBuilder.DropColumn(
                name: "Currency",
                schema: "delivery",
                table: "Shipments");

            migrationBuilder.DropColumn(
                name: "LastSyncedAt",
                schema: "delivery",
                table: "Shipments");

            migrationBuilder.DropColumn(
                name: "ProviderShipmentId",
                schema: "delivery",
                table: "Shipments");

            migrationBuilder.DropColumn(
                name: "ApiKey",
                schema: "delivery",
                table: "DeliveryProviders");

            migrationBuilder.DropColumn(
                name: "ApiUrl",
                schema: "delivery",
                table: "DeliveryProviders");
        }
    }
}
