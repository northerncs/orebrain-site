using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NetTopologySuite.Geometries;

#nullable disable

namespace OreBrain.Migrations
{
    /// <inheritdoc />
    public partial class PublicLayers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "GeoSources",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Key = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Url = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    Publisher = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Licence = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    RetrievedUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Rows = table.Column<int>(type: "int", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GeoSources", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MdiOccurrences",
                columns: table => new
                {
                    MdiId = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    AllNames = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    Class = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    Primary = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    Secondary = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    District = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    Township = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    Lat = table.Column<double>(type: "float", nullable: false),
                    Lon = table.Column<double>(type: "float", nullable: false),
                    InfoLink = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    Shape = table.Column<Geometry>(type: "geography", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MdiOccurrences", x => x.MdiId);
                });

            migrationBuilder.CreateTable(
                name: "OgsBedrocks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    TypeAll = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    TypeP = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    UnitName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    RockType = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    Strat = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Eon = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    Era = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    Period = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Province = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    Group = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Shape = table.Column<Geometry>(type: "geography", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OgsBedrocks", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OgsFaults",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    Feature = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    Type = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    Label = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    Shape = table.Column<Geometry>(type: "geography", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OgsFaults", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GeoSources_Key",
                table: "GeoSources",
                column: "Key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MdiOccurrences_Status",
                table: "MdiOccurrences",
                column: "Status");

            // spatial indexes (EF has no attribute for them); geography grid, auto
            migrationBuilder.Sql("CREATE SPATIAL INDEX SIX_OgsBedrocks_Shape ON OgsBedrocks(Shape) USING GEOGRAPHY_AUTO_GRID");
            migrationBuilder.Sql("CREATE SPATIAL INDEX SIX_OgsFaults_Shape ON OgsFaults(Shape) USING GEOGRAPHY_AUTO_GRID");
            migrationBuilder.Sql("CREATE SPATIAL INDEX SIX_MdiOccurrences_Shape ON MdiOccurrences(Shape) USING GEOGRAPHY_AUTO_GRID");
            migrationBuilder.Sql("IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name='SIX_MlasTenures_Outline') CREATE SPATIAL INDEX SIX_MlasTenures_Outline ON MlasTenures(Outline) USING GEOGRAPHY_AUTO_GRID");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM sys.indexes WHERE name='SIX_MlasTenures_Outline') DROP INDEX SIX_MlasTenures_Outline ON MlasTenures");
            migrationBuilder.DropTable(
                name: "GeoSources");

            migrationBuilder.DropTable(
                name: "MdiOccurrences");

            migrationBuilder.DropTable(
                name: "OgsBedrocks");

            migrationBuilder.DropTable(
                name: "OgsFaults");
        }
    }
}
