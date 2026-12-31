using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartLedger.Data.Migrations.Ledger
{
    /// <inheritdoc />
    public partial class Equipment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Equipment",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Version = table.Column<int>(type: "INTEGER", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    BoughtOn = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    CostCents = table.Column<long>(type: "INTEGER", nullable: false),
                    SourceId = table.Column<int>(type: "INTEGER", nullable: false),
                    AssetAccountId = table.Column<int>(type: "INTEGER", nullable: false),
                    WriteOffAccountId = table.Column<int>(type: "INTEGER", nullable: false),
                    CostAccountId = table.Column<int>(type: "INTEGER", nullable: false),
                    LifeYears = table.Column<int>(type: "INTEGER", nullable: true),
                    EndValueCents = table.Column<long>(type: "INTEGER", nullable: false),
                    EarlierCents = table.Column<long>(type: "INTEGER", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", nullable: false),
                    DisposalId = table.Column<int>(type: "INTEGER", nullable: true),
                    ProceedsCents = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Equipment", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Equipment_Accounts_AssetAccountId",
                        column: x => x.AssetAccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Equipment_Accounts_CostAccountId",
                        column: x => x.CostAccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Equipment_Accounts_WriteOffAccountId",
                        column: x => x.WriteOffAccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Equipment_Transactions_DisposalId",
                        column: x => x.DisposalId,
                        principalTable: "Transactions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Equipment_Transactions_SourceId",
                        column: x => x.SourceId,
                        principalTable: "Transactions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WriteOffs",
                columns: table => new
                {
                    TransactionId = table.Column<int>(type: "INTEGER", nullable: false),
                    EquipmentId = table.Column<int>(type: "INTEGER", nullable: false),
                    Cents = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WriteOffs", x => new { x.TransactionId, x.EquipmentId });
                    table.ForeignKey(
                        name: "FK_WriteOffs_Equipment_EquipmentId",
                        column: x => x.EquipmentId,
                        principalTable: "Equipment",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WriteOffs_Transactions_TransactionId",
                        column: x => x.TransactionId,
                        principalTable: "Transactions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Equipment_AssetAccountId",
                table: "Equipment",
                column: "AssetAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_Equipment_CostAccountId",
                table: "Equipment",
                column: "CostAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_Equipment_DisposalId",
                table: "Equipment",
                column: "DisposalId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Equipment_SourceId",
                table: "Equipment",
                column: "SourceId");

            migrationBuilder.CreateIndex(
                name: "IX_Equipment_WriteOffAccountId",
                table: "Equipment",
                column: "WriteOffAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_WriteOffs_EquipmentId",
                table: "WriteOffs",
                column: "EquipmentId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "WriteOffs");

            migrationBuilder.DropTable(
                name: "Equipment");
        }
    }
}
