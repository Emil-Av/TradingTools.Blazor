using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace DataAccess.MigrationsPostgreSQL
{
    /// <inheritdoc />
    public partial class AddFundsAndYearlyStartAmounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EquityResets");

            migrationBuilder.DropIndex(
                name: "IX_AccountSettings_AccountType",
                table: "AccountSettings");

            migrationBuilder.AddColumn<int>(
                name: "Year",
                table: "AccountSettings",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "FundsChanges",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AccountType = table.Column<int>(type: "integer", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Amount = table.Column<double>(type: "double precision", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FundsChanges", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AccountSettings_AccountType_Year",
                table: "AccountSettings",
                columns: new[] { "AccountType", "Year" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FundsChanges_AccountType_Date",
                table: "FundsChanges",
                columns: new[] { "AccountType", "Date" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "FundsChanges");

            migrationBuilder.DropIndex(
                name: "IX_AccountSettings_AccountType_Year",
                table: "AccountSettings");

            migrationBuilder.DropColumn(
                name: "Year",
                table: "AccountSettings");

            migrationBuilder.CreateTable(
                name: "EquityResets",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AccountType = table.Column<int>(type: "integer", nullable: false),
                    PreviousStartingBalance = table.Column<double>(type: "double precision", nullable: false),
                    ResetAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    StartingBalance = table.Column<double>(type: "double precision", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EquityResets", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AccountSettings_AccountType",
                table: "AccountSettings",
                column: "AccountType",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EquityResets_AccountType_ResetAt",
                table: "EquityResets",
                columns: new[] { "AccountType", "ResetAt" });
        }
    }
}
