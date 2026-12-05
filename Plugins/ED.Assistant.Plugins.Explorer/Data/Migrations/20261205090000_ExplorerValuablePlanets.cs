using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ED.Assistant.Plugins.Explorer.Data.Migrations
{
    /// <inheritdoc />
    public partial class ExplorerValuablePlanets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Existing rows are flagged once by ExplorerSyncService (the rule needs the value formula)
            migrationBuilder.AddColumn<bool>(
                name: "IsValuable",
                table: "ExplorerBody",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_ExplorerBody_IsActive_IsValuable_DateScanned",
                table: "ExplorerBody",
                columns: new[] { "IsActive", "IsValuable", "DateScanned" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ExplorerBody_IsActive_IsValuable_DateScanned",
                table: "ExplorerBody");

            migrationBuilder.DropColumn(
                name: "IsValuable",
                table: "ExplorerBody");

            migrationBuilder.Sql("DELETE FROM \"ExplorerMeta\" WHERE \"Key\" = 'ValuableBackfilled';");
        }
    }
}
