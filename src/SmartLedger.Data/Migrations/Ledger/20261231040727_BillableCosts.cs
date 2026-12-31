using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartLedger.Data.Migrations.Ledger
{
    /// <inheritdoc />
    public partial class BillableCosts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BillableCosts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ExpenseId = table.Column<int>(type: "INTEGER", nullable: false),
                    LineNumber = table.Column<int>(type: "INTEGER", nullable: false),
                    CustomerId = table.Column<int>(type: "INTEGER", nullable: false),
                    ProjectId = table.Column<int>(type: "INTEGER", nullable: true),
                    CostCents = table.Column<long>(type: "INTEGER", nullable: false),
                    MarkupE4 = table.Column<long>(type: "INTEGER", nullable: false),
                    BillCents = table.Column<long>(type: "INTEGER", nullable: false),
                    InvoiceId = table.Column<int>(type: "INTEGER", nullable: true),
                    InvoiceLine = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BillableCosts", x => x.Id);
                    table.CheckConstraint("CK_BillableCosts_Amounts", "CostCents > 0 AND BillCents >= CostCents");
                    table.CheckConstraint("CK_BillableCosts_Invoice", "(InvoiceId IS NULL) = (InvoiceLine IS NULL)");
                    table.ForeignKey(
                        name: "FK_BillableCosts_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BillableCosts_Expenses_ExpenseId",
                        column: x => x.ExpenseId,
                        principalTable: "Expenses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BillableCosts_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BillableCosts_Sales_InvoiceId",
                        column: x => x.InvoiceId,
                        principalTable: "Sales",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BillableCosts_CustomerId",
                table: "BillableCosts",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_BillableCosts_ExpenseId_LineNumber",
                table: "BillableCosts",
                columns: new[] { "ExpenseId", "LineNumber" });

            migrationBuilder.CreateIndex(
                name: "IX_BillableCosts_InvoiceId",
                table: "BillableCosts",
                column: "InvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_BillableCosts_ProjectId",
                table: "BillableCosts",
                column: "ProjectId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BillableCosts");
        }
    }
}
