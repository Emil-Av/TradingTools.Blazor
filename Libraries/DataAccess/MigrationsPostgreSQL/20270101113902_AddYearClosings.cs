using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace DataAccess.MigrationsPostgreSQL
{
    /// <inheritdoc />
    public partial class AddYearClosings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "YearClosings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Year = table.Column<int>(type: "integer", nullable: false),
                    LastDay = table.Column<DateOnly>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_YearClosings", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_YearClosings_Year",
                table: "YearClosings",
                column: "Year",
                unique: true);

            // A year now lasts until it is closed on the Settings page. 2026 was traded but never closed, so it is the open one:
            // the year before it counts as closed.
            migrationBuilder.Sql(
                """
                INSERT INTO "YearClosings" ("Year", "LastDay")
                SELECT 2025, DATE '2025-12-31'
                WHERE EXISTS (SELECT 1 FROM "BaseTrades" WHERE "Date" >= DATE '2026-01-01');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "YearClosings");
        }
    }
}
