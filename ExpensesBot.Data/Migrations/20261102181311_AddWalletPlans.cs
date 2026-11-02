using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ExpensesBot.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddWalletPlans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "WalletId",
                table: "RecurringTransactions",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "WalletId",
                table: "Goals",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "WalletId",
                table: "Budgets",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_RecurringTransactions_WalletId",
                table: "RecurringTransactions",
                column: "WalletId");

            migrationBuilder.CreateIndex(
                name: "IX_Goals_WalletId",
                table: "Goals",
                column: "WalletId");

            migrationBuilder.CreateIndex(
                name: "IX_Budgets_WalletId",
                table: "Budgets",
                column: "WalletId");

            migrationBuilder.AddForeignKey(
                name: "FK_Budgets_Wallets_WalletId",
                table: "Budgets",
                column: "WalletId",
                principalTable: "Wallets",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Goals_Wallets_WalletId",
                table: "Goals",
                column: "WalletId",
                principalTable: "Wallets",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_RecurringTransactions_Wallets_WalletId",
                table: "RecurringTransactions",
                column: "WalletId",
                principalTable: "Wallets",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Budgets_Wallets_WalletId",
                table: "Budgets");

            migrationBuilder.DropForeignKey(
                name: "FK_Goals_Wallets_WalletId",
                table: "Goals");

            migrationBuilder.DropForeignKey(
                name: "FK_RecurringTransactions_Wallets_WalletId",
                table: "RecurringTransactions");

            migrationBuilder.DropIndex(
                name: "IX_RecurringTransactions_WalletId",
                table: "RecurringTransactions");

            migrationBuilder.DropIndex(
                name: "IX_Goals_WalletId",
                table: "Goals");

            migrationBuilder.DropIndex(
                name: "IX_Budgets_WalletId",
                table: "Budgets");

            migrationBuilder.DropColumn(
                name: "WalletId",
                table: "RecurringTransactions");

            migrationBuilder.DropColumn(
                name: "WalletId",
                table: "Goals");

            migrationBuilder.DropColumn(
                name: "WalletId",
                table: "Budgets");
        }
    }
}
