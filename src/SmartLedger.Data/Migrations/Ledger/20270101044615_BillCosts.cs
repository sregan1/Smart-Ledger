using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartLedger.Data.Migrations.Ledger
{
    /// <inheritdoc />
    public partial class BillCosts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "ExpenseId",
                table: "BillableCosts",
                type: "INTEGER",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "INTEGER");

            migrationBuilder.AddColumn<int>(
                name: "VendorBillId",
                table: "BillableCosts",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_BillableCosts_VendorBillId_LineNumber",
                table: "BillableCosts",
                columns: new[] { "VendorBillId", "LineNumber" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_BillableCosts_Source",
                table: "BillableCosts",
                sql: "(ExpenseId IS NULL) <> (VendorBillId IS NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_BillableCosts_Bills_VendorBillId",
                table: "BillableCosts",
                column: "VendorBillId",
                principalTable: "Bills",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_BillableCosts_Bills_VendorBillId",
                table: "BillableCosts");

            migrationBuilder.DropIndex(
                name: "IX_BillableCosts_VendorBillId_LineNumber",
                table: "BillableCosts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_BillableCosts_Source",
                table: "BillableCosts");

            migrationBuilder.DropColumn(
                name: "VendorBillId",
                table: "BillableCosts");

            migrationBuilder.AlterColumn<int>(
                name: "ExpenseId",
                table: "BillableCosts",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "INTEGER",
                oldNullable: true);
        }
    }
}
