using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartLedger.Data.Migrations.Ledger
{
    /// <inheritdoc />
    public partial class PayLinksAndCleanUp : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PayLink",
                table: "Sales",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PoNumber",
                table: "Sales",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "WritesOffId",
                table: "Sales",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PayLink",
                table: "Recurring",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PoNumber",
                table: "Recurring",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "PoNumber",
                table: "Estimates",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "PayLink",
                table: "Company",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "CleanUpFine",
                columns: table => new
                {
                    Kind = table.Column<string>(type: "TEXT", nullable: false),
                    RecordId = table.Column<int>(type: "INTEGER", nullable: false),
                    Cents = table.Column<long>(type: "INTEGER", nullable: false),
                    At = table.Column<DateTime>(type: "TEXT", nullable: false),
                    User = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CleanUpFine", x => new { x.Kind, x.RecordId });
                });

            migrationBuilder.CreateIndex(
                name: "IX_Sales_WritesOffId",
                table: "Sales",
                column: "WritesOffId");

            migrationBuilder.AddForeignKey(
                name: "FK_Sales_Sales_WritesOffId",
                table: "Sales",
                column: "WritesOffId",
                principalTable: "Sales",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Sales_Sales_WritesOffId",
                table: "Sales");

            migrationBuilder.DropTable(
                name: "CleanUpFine");

            migrationBuilder.DropIndex(
                name: "IX_Sales_WritesOffId",
                table: "Sales");

            migrationBuilder.DropColumn(
                name: "PayLink",
                table: "Sales");

            migrationBuilder.DropColumn(
                name: "PoNumber",
                table: "Sales");

            migrationBuilder.DropColumn(
                name: "WritesOffId",
                table: "Sales");

            migrationBuilder.DropColumn(
                name: "PayLink",
                table: "Recurring");

            migrationBuilder.DropColumn(
                name: "PoNumber",
                table: "Recurring");

            migrationBuilder.DropColumn(
                name: "PoNumber",
                table: "Estimates");

            migrationBuilder.DropColumn(
                name: "PayLink",
                table: "Company");
        }
    }
}
