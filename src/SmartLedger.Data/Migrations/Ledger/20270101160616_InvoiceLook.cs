using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartLedger.Data.Migrations.Ledger
{
    /// <inheritdoc />
    public partial class InvoiceLook : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "LookColor",
                table: "Company",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "LookLayout",
                table: "Company",
                type: "TEXT",
                nullable: false,
                defaultValue: "Classic");

            migrationBuilder.AddColumn<string>(
                name: "QuantityName",
                table: "Company",
                type: "TEXT",
                nullable: false,
                defaultValue: "Quantity");

            migrationBuilder.AddColumn<bool>(
                name: "ShowQuantity",
                table: "Company",
                type: "INTEGER",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "ShowRate",
                table: "Company",
                type: "INTEGER",
                nullable: false,
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LookColor",
                table: "Company");

            migrationBuilder.DropColumn(
                name: "LookLayout",
                table: "Company");

            migrationBuilder.DropColumn(
                name: "QuantityName",
                table: "Company");

            migrationBuilder.DropColumn(
                name: "ShowQuantity",
                table: "Company");

            migrationBuilder.DropColumn(
                name: "ShowRate",
                table: "Company");
        }
    }
}
