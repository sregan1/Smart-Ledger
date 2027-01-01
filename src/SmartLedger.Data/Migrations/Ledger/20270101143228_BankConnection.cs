using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartLedger.Data.Migrations.Ledger
{
    /// <inheritdoc />
    public partial class BankConnection : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "FeedId",
                table: "BankImports",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "BankFeeds",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Key = table.Column<string>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    Bank = table.Column<string>(type: "TEXT", nullable: false),
                    Currency = table.Column<string>(type: "TEXT", nullable: false),
                    AccountId = table.Column<int>(type: "INTEGER", nullable: true),
                    StartFrom = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    SyncedThrough = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    BalanceCents = table.Column<long>(type: "INTEGER", nullable: true),
                    BalanceDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    Problem = table.Column<string>(type: "TEXT", nullable: false),
                    ProblemSince = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    IsOffered = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BankFeeds", x => x.Id);
                    table.CheckConstraint("CK_BankFeeds_Start", "(AccountId IS NULL) = (StartFrom IS NULL)");
                    table.ForeignKey(
                        name: "FK_BankFeeds_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BankLineCopies",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    LineId = table.Column<int>(type: "INTEGER", nullable: false),
                    FeedId = table.Column<int>(type: "INTEGER", nullable: true),
                    Key = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BankLineCopies", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BankLineCopies_BankFeeds_FeedId",
                        column: x => x.FeedId,
                        principalTable: "BankFeeds",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BankLineCopies_BankLines_LineId",
                        column: x => x.LineId,
                        principalTable: "BankLines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BankImports_FeedId",
                table: "BankImports",
                column: "FeedId");

            migrationBuilder.CreateIndex(
                name: "IX_BankFeeds_AccountId",
                table: "BankFeeds",
                column: "AccountId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BankFeeds_Key",
                table: "BankFeeds",
                column: "Key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BankLineCopies_FeedId",
                table: "BankLineCopies",
                column: "FeedId");

            migrationBuilder.CreateIndex(
                name: "IX_BankLineCopies_LineId",
                table: "BankLineCopies",
                column: "LineId");

            migrationBuilder.AddForeignKey(
                name: "FK_BankImports_BankFeeds_FeedId",
                table: "BankImports",
                column: "FeedId",
                principalTable: "BankFeeds",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_BankImports_BankFeeds_FeedId",
                table: "BankImports");

            migrationBuilder.DropTable(
                name: "BankLineCopies");

            migrationBuilder.DropTable(
                name: "BankFeeds");

            migrationBuilder.DropIndex(
                name: "IX_BankImports_FeedId",
                table: "BankImports");

            migrationBuilder.DropColumn(
                name: "FeedId",
                table: "BankImports");
        }
    }
}
