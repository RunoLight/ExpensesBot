using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ExpensesBot.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddDefaultAccount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "DefaultAccountId",
                table: "Users",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Users_DefaultAccountId",
                table: "Users",
                column: "DefaultAccountId");

            migrationBuilder.AddForeignKey(
                name: "FK_Users_Accounts_DefaultAccountId",
                table: "Users",
                column: "DefaultAccountId",
                principalTable: "Accounts",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Users_Accounts_DefaultAccountId",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_Users_DefaultAccountId",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "DefaultAccountId",
                table: "Users");
        }
    }
}
