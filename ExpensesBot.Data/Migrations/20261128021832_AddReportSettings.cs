using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ExpensesBot.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddReportSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Everyone keeps the weekly report they had, and gets the new monthly one.
            migrationBuilder.AddColumn<bool>(
                name: "MonthlyReport",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "WeeklyReport",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "ButtonScreen",
                table: "OutboxMessages",
                type: "TEXT",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ButtonText",
                table: "OutboxMessages",
                type: "TEXT",
                maxLength: 64,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MonthlyReport",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "WeeklyReport",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ButtonScreen",
                table: "OutboxMessages");

            migrationBuilder.DropColumn(
                name: "ButtonText",
                table: "OutboxMessages");
        }
    }
}
