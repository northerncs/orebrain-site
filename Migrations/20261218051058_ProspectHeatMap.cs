using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OreBrain.Migrations
{
    /// <inheritdoc />
    public partial class ProspectHeatMap : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ProspectCells",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RunId = table.Column<int>(type: "int", nullable: false),
                    Col = table.Column<int>(type: "int", nullable: false),
                    Row = table.Column<int>(type: "int", nullable: false),
                    Lat = table.Column<double>(type: "float", nullable: false),
                    Lon = table.Column<double>(type: "float", nullable: false),
                    Score = table.Column<double>(type: "float", nullable: false),
                    Pct = table.Column<double>(type: "float", nullable: false),
                    Why = table.Column<string>(type: "nvarchar(1500)", maxLength: 1500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProspectCells", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ProspectRuns",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CreatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Area = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    West = table.Column<double>(type: "float", nullable: false),
                    South = table.Column<double>(type: "float", nullable: false),
                    East = table.Column<double>(type: "float", nullable: false),
                    North = table.Column<double>(type: "float", nullable: false),
                    CellM = table.Column<double>(type: "float", nullable: false),
                    Cols = table.Column<int>(type: "int", nullable: false),
                    Rows = table.Column<int>(type: "int", nullable: false),
                    Deposits = table.Column<int>(type: "int", nullable: false),
                    Weights = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    Check = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Current = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProspectRuns", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProspectCells_RunId_Col_Row",
                table: "ProspectCells",
                columns: new[] { "RunId", "Col", "Row" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ProspectCells");

            migrationBuilder.DropTable(
                name: "ProspectRuns");
        }
    }
}
