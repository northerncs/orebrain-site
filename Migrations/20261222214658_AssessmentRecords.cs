using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OreBrain.Migrations
{
    /// <inheritdoc />
    public partial class AssessmentRecords : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AssessmentRecords",
                columns: table => new
                {
                    TechId = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Titles = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Authors = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Holders = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    UtmE = table.Column<int>(type: "int", nullable: true),
                    UtmN = table.Column<int>(type: "int", nullable: true),
                    UtmZone = table.Column<int>(type: "int", nullable: true),
                    UtmDatum = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                    UtmFromCentre = table.Column<bool>(type: "bit", nullable: false),
                    ReadUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssessmentRecords", x => x.TechId);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AssessmentRecords");
        }
    }
}
