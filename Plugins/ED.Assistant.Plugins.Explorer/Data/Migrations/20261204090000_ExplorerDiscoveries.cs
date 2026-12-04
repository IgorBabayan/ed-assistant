using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ED.Assistant.Plugins.Explorer.Data.Migrations
{
    /// <inheritdoc />
    public partial class ExplorerDiscoveries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ExplorerDiscovery",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    Key = table.Column<string>(type: "TEXT", nullable: false),
                    SystemAddress = table.Column<long>(type: "INTEGER", nullable: false),
                    StarSystem = table.Column<string>(type: "TEXT", nullable: false),
                    BodyId = table.Column<int>(type: "INTEGER", nullable: true),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    Detail = table.Column<string>(type: "TEXT", nullable: false),
                    Region = table.Column<string>(type: "TEXT", nullable: false),
                    Date = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Value = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExplorerDiscovery", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ExplorerMeta",
                columns: table => new
                {
                    Key = table.Column<string>(type: "TEXT", nullable: false),
                    Value = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExplorerMeta", x => x.Key);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ExplorerDiscovery_Date",
                table: "ExplorerDiscovery",
                column: "Date");

            migrationBuilder.CreateIndex(
                name: "IX_ExplorerDiscovery_Key",
                table: "ExplorerDiscovery",
                column: "Key",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "ExplorerDiscovery");
            migrationBuilder.DropTable(name: "ExplorerMeta");
        }
    }
}
