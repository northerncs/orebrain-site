using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NetTopologySuite.Geometries;

#nullable disable

namespace OreBrain.Migrations
{
    /// <inheritdoc />
    public partial class MlasTenure : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PullNote",
                table: "HighlightSets",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PulledUtc",
                table: "HighlightSets",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MatchNote",
                table: "HighlightProperties",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "MatchedUtc",
                table: "HighlightProperties",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MlasClient",
                table: "HighlightProperties",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "MlasNearKm",
                table: "HighlightProperties",
                type: "float",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MlasTownships",
                table: "HighlightProperties",
                type: "nvarchar(400)",
                maxLength: 400,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Source",
                table: "HighlightClaims",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "MlasTenures",
                columns: table => new
                {
                    TenureId = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Client = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    Holder = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    Township = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    IssueDate = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                    DueDate = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                    AreaHa = table.Column<double>(type: "float", nullable: true),
                    Outline = table.Column<Geometry>(type: "geography", nullable: true),
                    PulledUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MlasTenures", x => x.TenureId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MlasTenures_Client",
                table: "MlasTenures",
                column: "Client");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MlasTenures");

            migrationBuilder.DropColumn(
                name: "PullNote",
                table: "HighlightSets");

            migrationBuilder.DropColumn(
                name: "PulledUtc",
                table: "HighlightSets");

            migrationBuilder.DropColumn(
                name: "MatchNote",
                table: "HighlightProperties");

            migrationBuilder.DropColumn(
                name: "MatchedUtc",
                table: "HighlightProperties");

            migrationBuilder.DropColumn(
                name: "MlasClient",
                table: "HighlightProperties");

            migrationBuilder.DropColumn(
                name: "MlasNearKm",
                table: "HighlightProperties");

            migrationBuilder.DropColumn(
                name: "MlasTownships",
                table: "HighlightProperties");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "HighlightClaims");
        }
    }
}
