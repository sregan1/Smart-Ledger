using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartLedger.Data.Migrations.Ledger
{
    /// <inheritdoc />
    public partial class Projects : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ProjectId",
                table: "SalesLine",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ProjectId",
                table: "ExpenseLine",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Projects",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CustomerId = table.Column<int>(type: "INTEGER", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false, collation: "NOCASE"),
                    Billing = table.Column<string>(type: "TEXT", nullable: false),
                    RateE4 = table.Column<long>(type: "INTEGER", nullable: true),
                    FeeCents = table.Column<long>(type: "INTEGER", nullable: true),
                    IncludedMinutes = table.Column<int>(type: "INTEGER", nullable: true),
                    BudgetMinutes = table.Column<int>(type: "INTEGER", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", nullable: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Projects", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Projects_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SalesLine_ProjectId",
                table: "SalesLine",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseLine_ProjectId",
                table: "ExpenseLine",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_Projects_CustomerId_Name",
                table: "Projects",
                columns: new[] { "CustomerId", "Name" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_ExpenseLine_Projects_ProjectId",
                table: "ExpenseLine",
                column: "ProjectId",
                principalTable: "Projects",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SalesLine_Projects_ProjectId",
                table: "SalesLine",
                column: "ProjectId",
                principalTable: "Projects",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ExpenseLine_Projects_ProjectId",
                table: "ExpenseLine");

            migrationBuilder.DropForeignKey(
                name: "FK_SalesLine_Projects_ProjectId",
                table: "SalesLine");

            migrationBuilder.DropTable(
                name: "Projects");

            migrationBuilder.DropIndex(
                name: "IX_SalesLine_ProjectId",
                table: "SalesLine");

            migrationBuilder.DropIndex(
                name: "IX_ExpenseLine_ProjectId",
                table: "ExpenseLine");

            migrationBuilder.DropColumn(
                name: "ProjectId",
                table: "SalesLine");

            migrationBuilder.DropColumn(
                name: "ProjectId",
                table: "ExpenseLine");
        }
    }
}
