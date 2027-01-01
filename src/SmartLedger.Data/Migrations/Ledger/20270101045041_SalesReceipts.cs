using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartLedger.Data.Migrations.Ledger
{
    /// <inheritdoc />
    public partial class SalesReceipts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ReceiptPaymentId",
                table: "Sales",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Sales_ReceiptPaymentId",
                table: "Sales",
                column: "ReceiptPaymentId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Sales_Payments_ReceiptPaymentId",
                table: "Sales",
                column: "ReceiptPaymentId",
                principalTable: "Payments",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Sales_Payments_ReceiptPaymentId",
                table: "Sales");

            migrationBuilder.DropIndex(
                name: "IX_Sales_ReceiptPaymentId",
                table: "Sales");

            migrationBuilder.DropColumn(
                name: "ReceiptPaymentId",
                table: "Sales");
        }
    }
}
