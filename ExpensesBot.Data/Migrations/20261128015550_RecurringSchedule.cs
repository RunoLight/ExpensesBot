using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ExpensesBot.Data.Migrations
{
    /// <inheritdoc />
    public partial class RecurringSchedule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "EndsAfter",
                table: "RecurringTransactions",
                newName: "EndDate");

            migrationBuilder.AddColumn<long>(
                name: "AccountId",
                table: "RecurringTransactions",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MaxOccurrences",
                table: "RecurringTransactions",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "NextRunDate",
                table: "RecurringTransactions",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1));

            migrationBuilder.AddColumn<DateOnly>(
                name: "StartDate",
                table: "RecurringTransactions",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1));

            migrationBuilder.AddColumn<int>(
                name: "Period",
                table: "Budgets",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            // The old end was a moment; the new one is a day.
            migrationBuilder.Sql("UPDATE RecurringTransactions SET EndDate = date(EndDate) WHERE EndDate IS NOT NULL;");

            // Existing rules keep their rhythm: the next payment is one period after the last run
            // (a rule that never ran records from today on), and that date anchors the day.
            migrationBuilder.Sql("""
                UPDATE RecurringTransactions SET NextRunDate =
                    CASE
                        WHEN LastExecutedAtUtc < '1900-01-01' THEN date('now')
                        WHEN Pattern = 1 THEN date(LastExecutedAtUtc, '+1 day')
                        WHEN Pattern = 2 THEN date(LastExecutedAtUtc, '+7 days')
                        WHEN Pattern = 4 THEN date(LastExecutedAtUtc, '+1 year')
                        ELSE date(LastExecutedAtUtc, '+1 month')
                    END;
                UPDATE RecurringTransactions SET StartDate = NextRunDate;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_RecurringTransactions_AccountId",
                table: "RecurringTransactions",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_RecurringTransactions_IsActive_NextRunDate",
                table: "RecurringTransactions",
                columns: new[] { "IsActive", "NextRunDate" });

            migrationBuilder.AddForeignKey(
                name: "FK_RecurringTransactions_Accounts_AccountId",
                table: "RecurringTransactions",
                column: "AccountId",
                principalTable: "Accounts",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_RecurringTransactions_Accounts_AccountId",
                table: "RecurringTransactions");

            migrationBuilder.DropIndex(
                name: "IX_RecurringTransactions_AccountId",
                table: "RecurringTransactions");

            migrationBuilder.DropIndex(
                name: "IX_RecurringTransactions_IsActive_NextRunDate",
                table: "RecurringTransactions");

            migrationBuilder.DropColumn(
                name: "AccountId",
                table: "RecurringTransactions");

            migrationBuilder.DropColumn(
                name: "MaxOccurrences",
                table: "RecurringTransactions");

            migrationBuilder.DropColumn(
                name: "NextRunDate",
                table: "RecurringTransactions");

            migrationBuilder.DropColumn(
                name: "StartDate",
                table: "RecurringTransactions");

            migrationBuilder.DropColumn(
                name: "Period",
                table: "Budgets");

            migrationBuilder.RenameColumn(
                name: "EndDate",
                table: "RecurringTransactions",
                newName: "EndsAfter");
        }
    }
}
