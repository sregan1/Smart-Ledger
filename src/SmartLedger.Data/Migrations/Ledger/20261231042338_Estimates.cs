using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartLedger.Data.Migrations.Ledger
{
    /// <inheritdoc />
    public partial class Estimates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "Type",
                table: "EmailTemplates",
                newName: "Kind");

            migrationBuilder.AddColumn<int>(
                name: "EstimateLine",
                table: "SalesLine",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EstimateId",
                table: "Sales",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "TransactionId",
                table: "Emails",
                type: "INTEGER",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "INTEGER");

            migrationBuilder.AddColumn<int>(
                name: "CustomerId",
                table: "Emails",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EstimateId",
                table: "Emails",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Estimates",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Version = table.Column<int>(type: "INTEGER", nullable: false),
                    Number = table.Column<string>(type: "TEXT", nullable: false),
                    CustomerId = table.Column<int>(type: "INTEGER", nullable: false),
                    Date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    ExpiresOn = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    BillTo = table.Column<string>(type: "TEXT", nullable: false),
                    Message = table.Column<string>(type: "TEXT", nullable: false),
                    TaxName = table.Column<string>(type: "TEXT", nullable: false),
                    TaxPercentE4 = table.Column<long>(type: "INTEGER", nullable: false),
                    TaxCents = table.Column<long>(type: "INTEGER", nullable: false),
                    TotalCents = table.Column<long>(type: "INTEGER", nullable: false),
                    SentAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    Answer = table.Column<string>(type: "TEXT", nullable: false),
                    AnsweredOn = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    ProjectId = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Estimates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Estimates_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Estimates_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "EstimateLine",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    EstimateId = table.Column<int>(type: "INTEGER", nullable: false),
                    LineNumber = table.Column<int>(type: "INTEGER", nullable: false),
                    ServiceId = table.Column<int>(type: "INTEGER", nullable: true),
                    Description = table.Column<string>(type: "TEXT", nullable: false),
                    QuantityE4 = table.Column<long>(type: "INTEGER", nullable: false),
                    RateE4 = table.Column<long>(type: "INTEGER", nullable: false),
                    Cents = table.Column<long>(type: "INTEGER", nullable: false),
                    AccountId = table.Column<int>(type: "INTEGER", nullable: false),
                    Taxable = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EstimateLine", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EstimateLine_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EstimateLine_Estimates_EstimateId",
                        column: x => x.EstimateId,
                        principalTable: "Estimates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_EstimateLine_Services_ServiceId",
                        column: x => x.ServiceId,
                        principalTable: "Services",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Sales_EstimateId",
                table: "Sales",
                column: "EstimateId");

            migrationBuilder.CreateIndex(
                name: "IX_Emails_CustomerId",
                table: "Emails",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_Emails_EstimateId",
                table: "Emails",
                column: "EstimateId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Emails_OneSubject",
                table: "Emails",
                sql: "(TransactionId IS NOT NULL) + (EstimateId IS NOT NULL) + (CustomerId IS NOT NULL) = 1");

            migrationBuilder.CreateIndex(
                name: "IX_EstimateLine_AccountId",
                table: "EstimateLine",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_EstimateLine_EstimateId",
                table: "EstimateLine",
                column: "EstimateId");

            migrationBuilder.CreateIndex(
                name: "IX_EstimateLine_ServiceId",
                table: "EstimateLine",
                column: "ServiceId");

            migrationBuilder.CreateIndex(
                name: "IX_Estimates_CustomerId",
                table: "Estimates",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_Estimates_Number",
                table: "Estimates",
                column: "Number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Estimates_ProjectId",
                table: "Estimates",
                column: "ProjectId");

            migrationBuilder.AddForeignKey(
                name: "FK_Emails_Customers_CustomerId",
                table: "Emails",
                column: "CustomerId",
                principalTable: "Customers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Emails_Estimates_EstimateId",
                table: "Emails",
                column: "EstimateId",
                principalTable: "Estimates",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Sales_Estimates_EstimateId",
                table: "Sales",
                column: "EstimateId",
                principalTable: "Estimates",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Emails_Customers_CustomerId",
                table: "Emails");

            migrationBuilder.DropForeignKey(
                name: "FK_Emails_Estimates_EstimateId",
                table: "Emails");

            migrationBuilder.DropForeignKey(
                name: "FK_Sales_Estimates_EstimateId",
                table: "Sales");

            migrationBuilder.DropTable(
                name: "EstimateLine");

            migrationBuilder.DropTable(
                name: "Estimates");

            migrationBuilder.DropIndex(
                name: "IX_Sales_EstimateId",
                table: "Sales");

            migrationBuilder.DropIndex(
                name: "IX_Emails_CustomerId",
                table: "Emails");

            migrationBuilder.DropIndex(
                name: "IX_Emails_EstimateId",
                table: "Emails");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Emails_OneSubject",
                table: "Emails");

            migrationBuilder.DropColumn(
                name: "EstimateLine",
                table: "SalesLine");

            migrationBuilder.DropColumn(
                name: "EstimateId",
                table: "Sales");

            migrationBuilder.DropColumn(
                name: "CustomerId",
                table: "Emails");

            migrationBuilder.DropColumn(
                name: "EstimateId",
                table: "Emails");

            migrationBuilder.RenameColumn(
                name: "Kind",
                table: "EmailTemplates",
                newName: "Type");

            migrationBuilder.AlterColumn<int>(
                name: "TransactionId",
                table: "Emails",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "INTEGER",
                oldNullable: true);
        }
    }
}
