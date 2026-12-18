using Microsoft.EntityFrameworkCore.Migrations;
using NetTopologySuite.Geometries;

#nullable disable

namespace OreBrain.Migrations
{
    /// <inheritdoc />
    public partial class DrillAndAssessment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AssessmentFiles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    TechId = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    SubmissionType = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    PerformedFor = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    Property = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    Township = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    District = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    YearFrom = table.Column<int>(type: "int", nullable: true),
                    YearTo = table.Column<int>(type: "int", nullable: true),
                    Commodities = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    FileIds = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    WorkType = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    WorkGroup = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    InfoLink = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    MinLon = table.Column<double>(type: "float", nullable: false),
                    MinLat = table.Column<double>(type: "float", nullable: false),
                    MaxLon = table.Column<double>(type: "float", nullable: false),
                    MaxLat = table.Column<double>(type: "float", nullable: false),
                    Shape = table.Column<Geometry>(type: "geography", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssessmentFiles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DrillHoles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    TechId = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    HoleType = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    CompanyHoleId = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    Company = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Property = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Year = table.Column<int>(type: "int", nullable: true),
                    LengthM = table.Column<double>(type: "float", nullable: true),
                    Azimuth = table.Column<double>(type: "float", nullable: true),
                    Dip = table.Column<double>(type: "float", nullable: true),
                    Elements = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    Township = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    District = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    Lat = table.Column<double>(type: "float", nullable: false),
                    Lon = table.Column<double>(type: "float", nullable: false),
                    InfoLink = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    Shape = table.Column<Geometry>(type: "geography", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DrillHoles", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AssessmentFiles_MinLon_MaxLon_MinLat_MaxLat",
                table: "AssessmentFiles",
                columns: new[] { "MinLon", "MaxLon", "MinLat", "MaxLat" });

            migrationBuilder.CreateIndex(
                name: "IX_AssessmentFiles_TechId",
                table: "AssessmentFiles",
                column: "TechId");

            migrationBuilder.CreateIndex(
                name: "IX_DrillHoles_Lon_Lat",
                table: "DrillHoles",
                columns: new[] { "Lon", "Lat" });

            migrationBuilder.CreateIndex(
                name: "IX_DrillHoles_TechId",
                table: "DrillHoles",
                column: "TechId");

            migrationBuilder.Sql("CREATE SPATIAL INDEX SIX_DrillHoles_Shape ON DrillHoles(Shape) USING GEOGRAPHY_AUTO_GRID");
            migrationBuilder.Sql("CREATE SPATIAL INDEX SIX_AssessmentFiles_Shape ON AssessmentFiles(Shape) USING GEOGRAPHY_AUTO_GRID");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AssessmentFiles");

            migrationBuilder.DropTable(
                name: "DrillHoles");
        }
    }
}
