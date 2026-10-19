using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ERP.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemoveUserName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Preserve a readable identity for legacy accounts that never had a
            // first name: reuse the old username before dropping the column.
            migrationBuilder.Sql(
                """
                UPDATE core."Users"
                SET "FirstName" = "Username"
                WHERE "FirstName" IS NULL OR btrim("FirstName") = '';
                """);

            migrationBuilder.DropColumn(
                name: "Username",
                schema: "core",
                table: "Users");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Username",
                schema: "core",
                table: "Users",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            // Best-effort restore on rollback: full name, falling back to email.
            migrationBuilder.Sql(
                """
                UPDATE core."Users"
                SET "Username" = LEFT(
                    COALESCE(
                        NULLIF(btrim(COALESCE("FirstName", '') || ' ' || COALESCE("LastName", '')), ''),
                        "Email"),
                    100);
                """);
        }
    }
}
