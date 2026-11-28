using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ExpensesBot.Data.Migrations
{
    /// <inheritdoc />
    public partial class DeviceLogin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsDevice",
                table: "ApiTokens",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "DeviceLogins",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PollSecretHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    LinkCode = table.Column<string>(type: "TEXT", maxLength: 24, nullable: false),
                    CheckCode = table.Column<string>(type: "TEXT", maxLength: 4, nullable: false),
                    DeviceName = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UserId = table.Column<long>(type: "INTEGER", nullable: true),
                    Denied = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeviceLogins", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DeviceLogins_ExpiresAtUtc",
                table: "DeviceLogins",
                column: "ExpiresAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_DeviceLogins_LinkCode",
                table: "DeviceLogins",
                column: "LinkCode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DeviceLogins_PollSecretHash",
                table: "DeviceLogins",
                column: "PollSecretHash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DeviceLogins");

            migrationBuilder.DropColumn(
                name: "IsDevice",
                table: "ApiTokens");
        }
    }
}
