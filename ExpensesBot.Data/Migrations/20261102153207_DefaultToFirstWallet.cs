using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ExpensesBot.Data.Migrations
{
    /// <inheritdoc />
    public partial class DefaultToFirstWallet : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Members of a shared wallet already: new entries go into the first one they joined.
            // Kept apart from AddDefaultWallet, whose foreign key rebuilds the Users table.
            migrationBuilder.Sql(
                "UPDATE Users SET DefaultWalletId = " +
                "(SELECT m.WalletId FROM WalletMembers m WHERE m.UserId = Users.Id ORDER BY m.JoinedAtUtc LIMIT 1) " +
                "WHERE DefaultWalletId IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
