using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ExpensesBot.Data.Migrations
{
    /// <inheritdoc />
    public partial class SplitDisplayAndEntryCurrency : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "DefaultCurrency",
                table: "Users",
                newName: "EntryCurrency");

            migrationBuilder.AddColumn<string>(
                name: "DisplayCurrency",
                table: "Users",
                type: "TEXT",
                maxLength: 3,
                nullable: false,
                defaultValue: "");

            // Until now one currency did both jobs: both start from it.
            migrationBuilder.Sql("UPDATE Users SET DisplayCurrency = EntryCurrency;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DisplayCurrency",
                table: "Users");

            migrationBuilder.RenameColumn(
                name: "EntryCurrency",
                table: "Users",
                newName: "DefaultCurrency");
        }
    }
}
