using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ExpensesBot.Data.Migrations
{
    /// <inheritdoc />
    public partial class RecurringInterval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Interval",
                table: "RecurringTransactions",
                type: "INTEGER",
                nullable: false,
                defaultValue: 1);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Interval",
                table: "RecurringTransactions");
        }
    }
}
