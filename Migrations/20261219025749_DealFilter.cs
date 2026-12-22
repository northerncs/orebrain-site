using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NetTopologySuite.Geometries;

#nullable disable

namespace OreBrain.Migrations
{
    /// <inheritdoc />
    public partial class DealFilter : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DealRuns",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ProspectRunId = table.Column<int>(type: "int", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Current = table.Column<bool>(type: "bit", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DealRuns", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DealTargets",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RunId = table.Column<int>(type: "int", nullable: false),
                    Open = table.Column<bool>(type: "bit", nullable: false),
                    Clients = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Holder = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    HolderPieces = table.Column<int>(type: "int", nullable: false),
                    Cells = table.Column<int>(type: "int", nullable: false),
                    Ha = table.Column<double>(type: "float", nullable: false),
                    HeatPct = table.Column<double>(type: "float", nullable: false),
                    GeoPct = table.Column<double>(type: "float", nullable: false),
                    Pieces = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Flags = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    Township = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    Lat = table.Column<double>(type: "float", nullable: false),
                    Lon = table.Column<double>(type: "float", nullable: false),
                    Shape = table.Column<Geometry>(type: "geography", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DealTargets", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DealTargets_RunId",
                table: "DealTargets",
                column: "RunId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DealRuns");

            migrationBuilder.DropTable(
                name: "DealTargets");
        }
    }
}
