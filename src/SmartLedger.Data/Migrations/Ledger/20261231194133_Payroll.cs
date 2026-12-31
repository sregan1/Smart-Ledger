using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartLedger.Data.Migrations.Ledger
{
    /// <inheritdoc />
    public partial class Payroll : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PayRuns",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false),
                    BankAccountId = table.Column<int>(type: "INTEGER", nullable: false),
                    OfficerCents = table.Column<long>(type: "INTEGER", nullable: false),
                    WagesCents = table.Column<long>(type: "INTEGER", nullable: false),
                    WithheldCents = table.Column<long>(type: "INTEGER", nullable: false),
                    OtherHeldCents = table.Column<long>(type: "INTEGER", nullable: false),
                    EmployerTaxCents = table.Column<long>(type: "INTEGER", nullable: false),
                    ContributionCents = table.Column<long>(type: "INTEGER", nullable: false),
                    AllAtOnce = table.Column<bool>(type: "INTEGER", nullable: false),
                    OfficerAccountId = table.Column<int>(type: "INTEGER", nullable: true),
                    WagesAccountId = table.Column<int>(type: "INTEGER", nullable: true),
                    TaxAccountId = table.Column<int>(type: "INTEGER", nullable: true),
                    ContributionAccountId = table.Column<int>(type: "INTEGER", nullable: true),
                    OwedAccountId = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PayRuns", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PayRuns_Accounts_BankAccountId",
                        column: x => x.BankAccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PayRuns_Accounts_ContributionAccountId",
                        column: x => x.ContributionAccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PayRuns_Accounts_OfficerAccountId",
                        column: x => x.OfficerAccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PayRuns_Accounts_OwedAccountId",
                        column: x => x.OwedAccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PayRuns_Accounts_TaxAccountId",
                        column: x => x.TaxAccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PayRuns_Accounts_WagesAccountId",
                        column: x => x.WagesAccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PayRuns_Transactions_Id",
                        column: x => x.Id,
                        principalTable: "Transactions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PayRuns_BankAccountId",
                table: "PayRuns",
                column: "BankAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_PayRuns_ContributionAccountId",
                table: "PayRuns",
                column: "ContributionAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_PayRuns_OfficerAccountId",
                table: "PayRuns",
                column: "OfficerAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_PayRuns_OwedAccountId",
                table: "PayRuns",
                column: "OwedAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_PayRuns_TaxAccountId",
                table: "PayRuns",
                column: "TaxAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_PayRuns_WagesAccountId",
                table: "PayRuns",
                column: "WagesAccountId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PayRuns");
        }
    }
}
