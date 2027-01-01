using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartLedger.Data.Migrations.Ledger
{
    /// <inheritdoc />
    public partial class ReportDesigns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Emails_OneSubject",
                table: "Emails");

            migrationBuilder.AddColumn<string>(
                name: "Design",
                table: "SavedReports",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "ReportSet",
                table: "Emails",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Emails_OneSubject",
                table: "Emails",
                sql: "(TransactionId IS NOT NULL) + (EstimateId IS NOT NULL) + (CustomerId IS NOT NULL) + (YearEnd IS NOT NULL) + (ReportSet IS NOT NULL) = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Emails_OneSubject",
                table: "Emails");

            migrationBuilder.DropColumn(
                name: "Design",
                table: "SavedReports");

            migrationBuilder.DropColumn(
                name: "ReportSet",
                table: "Emails");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Emails_OneSubject",
                table: "Emails",
                sql: "(TransactionId IS NOT NULL) + (EstimateId IS NOT NULL) + (CustomerId IS NOT NULL) + (YearEnd IS NOT NULL) = 1");
        }
    }
}
