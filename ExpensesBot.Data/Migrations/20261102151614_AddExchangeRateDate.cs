using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ExpensesBot.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddExchangeRateDate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "Date",
                table: "ExchangeRates",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1));

            // Until now only the latest snapshot was kept: date it by when it was fetched.
            migrationBuilder.Sql("UPDATE ExchangeRates SET Date = substr(FetchedAtUtc, 1, 10);");

            migrationBuilder.CreateIndex(
                name: "IX_ExchangeRates_Date_FromCurrency_ToCurrency",
                table: "ExchangeRates",
                columns: new[] { "Date", "FromCurrency", "ToCurrency" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ExchangeRates_Date_FromCurrency_ToCurrency",
                table: "ExchangeRates");

            migrationBuilder.DropColumn(
                name: "Date",
                table: "ExchangeRates");
        }
    }
}
