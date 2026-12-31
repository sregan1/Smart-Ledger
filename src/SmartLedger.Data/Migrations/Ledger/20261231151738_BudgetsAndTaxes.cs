using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartLedger.Data.Migrations.Ledger
{
    /// <inheritdoc />
    public partial class BudgetsAndTaxes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Emails_OneSubject",
                table: "Emails");

            migrationBuilder.AddColumn<bool>(
                name: "IsAdjusting",
                table: "Transactions",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateOnly>(
                name: "YearEnd",
                table: "Emails",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AccountantEmail",
                table: "Company",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateOnly>(
                name: "YearSentThrough",
                table: "Company",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TaxLine",
                table: "Accounts",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Budgets",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    AccountId = table.Column<int>(type: "INTEGER", nullable: false),
                    Month = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Cents = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Budgets", x => x.Id);
                    table.CheckConstraint("CK_Budgets_AboveZero", "Cents > 0");
                    table.ForeignKey(
                        name: "FK_Budgets_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Emails_OneSubject",
                table: "Emails",
                sql: "(TransactionId IS NOT NULL) + (EstimateId IS NOT NULL) + (CustomerId IS NOT NULL) + (YearEnd IS NOT NULL) = 1");

            migrationBuilder.CreateIndex(
                name: "IX_Budgets_AccountId_Month",
                table: "Budgets",
                columns: new[] { "AccountId", "Month" },
                unique: true);

            // The standard accounts get their usual tax line, unless they've been renamed or changed to another type.
            foreach (var (name, type, line) in Standard) migrationBuilder.Sql($"UPDATE Accounts SET TaxLine = '{line}' WHERE Name = '{name}' AND Type = '{type}';");
        }

        private static readonly (string Name, string Type, string Line)[] Standard =
        [
            ("Shareholder Distributions", "Equity", "Distributions"),
            ("Loan from Shareholder", "LongTermLiability", "OwnerLoans"),
            ("Consulting Income", "Income", "GrossReceipts"),
            ("Reimbursed Expense Income", "Income", "GrossReceipts"),
            ("Subcontractors", "CostOfServices", "OtherDeductions"),
            ("Billable Travel", "CostOfServices", "OtherDeductions"),
            ("Officer Compensation", "Expense", "OfficerPay"),
            ("Salaries and Wages", "Expense", "Wages"),
            ("Payroll Taxes", "Expense", "Taxes"),
            ("Employee Benefits", "Expense", "Benefits"),
            ("Advertising and Marketing", "Expense", "Advertising"),
            ("Bank and Processing Fees", "Expense", "OtherDeductions"),
            ("Computer and Software", "Expense", "OtherDeductions"),
            ("Dues and Subscriptions", "Expense", "OtherDeductions"),
            ("Insurance", "Expense", "OtherDeductions"),
            ("Legal and Professional Fees", "Expense", "OtherDeductions"),
            ("Meals", "Expense", "Meals"),
            ("Office Supplies", "Expense", "OtherDeductions"),
            ("Rent", "Expense", "Rents"),
            ("Telephone and Internet", "Expense", "OtherDeductions"),
            ("Travel", "Expense", "OtherDeductions"),
            ("Taxes and Licenses", "Expense", "Taxes"),
            ("Interest Income", "OtherIncome", "InterestIncome"),
            ("Interest Expense", "OtherExpense", "Interest"),
            ("Depreciation", "OtherExpense", "Depreciation"),
        ];

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Budgets");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Emails_OneSubject",
                table: "Emails");

            migrationBuilder.DropColumn(
                name: "IsAdjusting",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "YearEnd",
                table: "Emails");

            migrationBuilder.DropColumn(
                name: "AccountantEmail",
                table: "Company");

            migrationBuilder.DropColumn(
                name: "YearSentThrough",
                table: "Company");

            migrationBuilder.DropColumn(
                name: "TaxLine",
                table: "Accounts");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Emails_OneSubject",
                table: "Emails",
                sql: "(TransactionId IS NOT NULL) + (EstimateId IS NOT NULL) + (CustomerId IS NOT NULL) = 1");
        }
    }
}
