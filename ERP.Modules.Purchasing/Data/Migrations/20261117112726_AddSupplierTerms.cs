using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ERP.Modules.Purchasing.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSupplierTerms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Address",
                schema: "purchasing",
                table: "Suppliers",
                type: "character varying(300)",
                maxLength: 300,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "ContactPerson",
                schema: "purchasing",
                table: "Suppliers",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Currency",
                schema: "purchasing",
                table: "Suppliers",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "UAH");

            migrationBuilder.AddColumn<string>(
                name: "DeliveryTerms",
                schema: "purchasing",
                table: "Suppliers",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Email",
                schema: "purchasing",
                table: "Suppliers",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "LeadTimeDays",
                schema: "purchasing",
                table: "Suppliers",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "MinOrderAmount",
                schema: "purchasing",
                table: "Suppliers",
                type: "numeric(14,2)",
                precision: 14,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Notes",
                schema: "purchasing",
                table: "Suppliers",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "PaymentTermsDays",
                schema: "purchasing",
                table: "Suppliers",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "Phone",
                schema: "purchasing",
                table: "Suppliers",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "LeadTimeDays",
                schema: "purchasing",
                table: "SupplierItems",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MinOrderQuantity",
                schema: "purchasing",
                table: "SupplierItems",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.CreateIndex(
                name: "IX_Suppliers_Email",
                schema: "purchasing",
                table: "Suppliers",
                column: "Email");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Suppliers_Email",
                schema: "purchasing",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "Address",
                schema: "purchasing",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "ContactPerson",
                schema: "purchasing",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "Currency",
                schema: "purchasing",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "DeliveryTerms",
                schema: "purchasing",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "Email",
                schema: "purchasing",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "LeadTimeDays",
                schema: "purchasing",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "MinOrderAmount",
                schema: "purchasing",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "Notes",
                schema: "purchasing",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "PaymentTermsDays",
                schema: "purchasing",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "Phone",
                schema: "purchasing",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "LeadTimeDays",
                schema: "purchasing",
                table: "SupplierItems");

            migrationBuilder.DropColumn(
                name: "MinOrderQuantity",
                schema: "purchasing",
                table: "SupplierItems");
        }
    }
}
