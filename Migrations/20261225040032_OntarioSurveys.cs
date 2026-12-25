using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OreBrain.Migrations
{
    /// <inheritdoc />
    public partial class OntarioSurveys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OntarioSurveys",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TechId = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Airborne = table.Column<bool>(type: "bit", nullable: false),
                    Source = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Year = table.Column<int>(type: "int", nullable: true),
                    Instruments = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Contractors = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    LineSpacingM = table.Column<double>(type: "float", nullable: true),
                    StationSpacingM = table.Column<double>(type: "float", nullable: true),
                    LineKm = table.Column<double>(type: "float", nullable: true),
                    HasGridTie = table.Column<bool>(type: "bit", nullable: false),
                    ReadingPages = table.Column<int>(type: "int", nullable: false),
                    ReadingPagesUtm = table.Column<int>(type: "int", nullable: false),
                    MapPages = table.Column<int>(type: "int", nullable: false),
                    HasDigitalData = table.Column<bool>(type: "bit", nullable: false),
                    Detail = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Run = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OntarioSurveys", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OntarioSurveys_Kind",
                table: "OntarioSurveys",
                column: "Kind");

            migrationBuilder.CreateIndex(
                name: "IX_OntarioSurveys_TechId",
                table: "OntarioSurveys",
                column: "TechId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OntarioSurveys");
        }
    }
}
