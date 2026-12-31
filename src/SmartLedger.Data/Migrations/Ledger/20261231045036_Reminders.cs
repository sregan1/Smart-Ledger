using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace SmartLedger.Data.Migrations.Ledger
{
    /// <inheritdoc />
    public partial class Reminders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "RemindedDays",
                table: "Sales",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReminderDays",
                table: "Emails",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "SendReminders",
                table: "Customers",
                type: "INTEGER",
                nullable: false,
                defaultValue: true);

            migrationBuilder.CreateTable(
                name: "ReminderStages",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Days = table.Column<int>(type: "INTEGER", nullable: false),
                    Subject = table.Column<string>(type: "TEXT", nullable: false),
                    Body = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReminderStages", x => x.Id);
                });

            migrationBuilder.InsertData(
                table: "ReminderStages",
                columns: new[] { "Id", "Body", "Days", "Subject" },
                values: new object[,]
                {
                    { 1, "Hello {ContactName},\n\nA quick reminder that invoice {Number} was due on {DueDate}.  The balance is {Balance}.  Another copy is attached.\n\nIf you've already paid, thank you, and please ignore this.\n\n{CompanyName}", 3, "Reminder: invoice {Number} was due {DueDate}" },
                    { 2, "Hello {ContactName},\n\nInvoice {Number} was due on {DueDate} and is now {DaysLate} late.  The balance is {Balance}.  A copy is attached.\n\nCould you tell me when to expect payment?  If something about the invoice needs fixing, just reply.\n\nThank you,\n\n{CompanyName}", 14, "Invoice {Number} is {DaysLate} late" },
                    { 3, "Hello {ContactName},\n\nInvoice {Number} for {Balance} is now {DaysLate} late.  It was due on {DueDate}, and a copy is attached.\n\nPlease send payment this week, or call me so we can work something out.\n\nThank you,\n\n{CompanyName}", 30, "Overdue: invoice {Number}, {Balance}" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_ReminderStages_Days",
                table: "ReminderStages",
                column: "Days",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ReminderStages");

            migrationBuilder.DropColumn(
                name: "RemindedDays",
                table: "Sales");

            migrationBuilder.DropColumn(
                name: "ReminderDays",
                table: "Emails");

            migrationBuilder.DropColumn(
                name: "SendReminders",
                table: "Customers");
        }
    }
}
