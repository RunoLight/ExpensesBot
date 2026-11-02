using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ExpensesBot.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddDefaultWallet : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "DefaultWalletId",
                table: "Users",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Users_DefaultWalletId",
                table: "Users",
                column: "DefaultWalletId");

            migrationBuilder.AddForeignKey(
                name: "FK_Users_Wallets_DefaultWalletId",
                table: "Users",
                column: "DefaultWalletId",
                principalTable: "Wallets",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Users_Wallets_DefaultWalletId",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_Users_DefaultWalletId",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "DefaultWalletId",
                table: "Users");
        }
    }
}
