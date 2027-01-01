using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartLedger.Data.Migrations.Ledger
{
    /// <inheritdoc />
    public partial class Tags : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "TagId",
                table: "SavedReports",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TagId",
                table: "SalesLine",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TagId",
                table: "RecurringLine",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TagId",
                table: "RecurringExpenseLine",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TagId",
                table: "Projects",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TagId",
                table: "Lines",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TagId",
                table: "ExpenseLine",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TagId",
                table: "BillLines",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Tags",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", nullable: false, collation: "NOCASE"),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Tags", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SalesLine_TagId",
                table: "SalesLine",
                column: "TagId");

            migrationBuilder.CreateIndex(
                name: "IX_RecurringLine_TagId",
                table: "RecurringLine",
                column: "TagId");

            migrationBuilder.CreateIndex(
                name: "IX_RecurringExpenseLine_TagId",
                table: "RecurringExpenseLine",
                column: "TagId");

            migrationBuilder.CreateIndex(
                name: "IX_Projects_TagId",
                table: "Projects",
                column: "TagId");

            migrationBuilder.CreateIndex(
                name: "IX_Lines_TagId",
                table: "Lines",
                column: "TagId");

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseLine_TagId",
                table: "ExpenseLine",
                column: "TagId");

            migrationBuilder.CreateIndex(
                name: "IX_BillLines_TagId",
                table: "BillLines",
                column: "TagId");

            migrationBuilder.CreateIndex(
                name: "IX_Tags_Name",
                table: "Tags",
                column: "Name",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_BillLines_Tags_TagId",
                table: "BillLines",
                column: "TagId",
                principalTable: "Tags",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ExpenseLine_Tags_TagId",
                table: "ExpenseLine",
                column: "TagId",
                principalTable: "Tags",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Lines_Tags_TagId",
                table: "Lines",
                column: "TagId",
                principalTable: "Tags",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Projects_Tags_TagId",
                table: "Projects",
                column: "TagId",
                principalTable: "Tags",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_RecurringExpenseLine_Tags_TagId",
                table: "RecurringExpenseLine",
                column: "TagId",
                principalTable: "Tags",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_RecurringLine_Tags_TagId",
                table: "RecurringLine",
                column: "TagId",
                principalTable: "Tags",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SalesLine_Tags_TagId",
                table: "SalesLine",
                column: "TagId",
                principalTable: "Tags",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_BillLines_Tags_TagId",
                table: "BillLines");

            migrationBuilder.DropForeignKey(
                name: "FK_ExpenseLine_Tags_TagId",
                table: "ExpenseLine");

            migrationBuilder.DropForeignKey(
                name: "FK_Lines_Tags_TagId",
                table: "Lines");

            migrationBuilder.DropForeignKey(
                name: "FK_Projects_Tags_TagId",
                table: "Projects");

            migrationBuilder.DropForeignKey(
                name: "FK_RecurringExpenseLine_Tags_TagId",
                table: "RecurringExpenseLine");

            migrationBuilder.DropForeignKey(
                name: "FK_RecurringLine_Tags_TagId",
                table: "RecurringLine");

            migrationBuilder.DropForeignKey(
                name: "FK_SalesLine_Tags_TagId",
                table: "SalesLine");

            migrationBuilder.DropTable(
                name: "Tags");

            migrationBuilder.DropIndex(
                name: "IX_SalesLine_TagId",
                table: "SalesLine");

            migrationBuilder.DropIndex(
                name: "IX_RecurringLine_TagId",
                table: "RecurringLine");

            migrationBuilder.DropIndex(
                name: "IX_RecurringExpenseLine_TagId",
                table: "RecurringExpenseLine");

            migrationBuilder.DropIndex(
                name: "IX_Projects_TagId",
                table: "Projects");

            migrationBuilder.DropIndex(
                name: "IX_Lines_TagId",
                table: "Lines");

            migrationBuilder.DropIndex(
                name: "IX_ExpenseLine_TagId",
                table: "ExpenseLine");

            migrationBuilder.DropIndex(
                name: "IX_BillLines_TagId",
                table: "BillLines");

            migrationBuilder.DropColumn(
                name: "TagId",
                table: "SavedReports");

            migrationBuilder.DropColumn(
                name: "TagId",
                table: "SalesLine");

            migrationBuilder.DropColumn(
                name: "TagId",
                table: "RecurringLine");

            migrationBuilder.DropColumn(
                name: "TagId",
                table: "RecurringExpenseLine");

            migrationBuilder.DropColumn(
                name: "TagId",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "TagId",
                table: "Lines");

            migrationBuilder.DropColumn(
                name: "TagId",
                table: "ExpenseLine");

            migrationBuilder.DropColumn(
                name: "TagId",
                table: "BillLines");
        }
    }
}
