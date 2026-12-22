using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OreBrain.Migrations
{
    /// <inheritdoc />
    public partial class ClaimSearch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "LandDistrict",
                table: "AssessmentRecords",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "MlasClaims",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenureId = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Type = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    Rights = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    Issued = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Anniversary = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Due = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Holders = table.Column<string>(type: "nvarchar(600)", maxLength: 600, nullable: true),
                    Clients = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    Ha = table.Column<double>(type: "float", nullable: true),
                    Lat = table.Column<double>(type: "float", nullable: false),
                    Lon = table.Column<double>(type: "float", nullable: false),
                    Township = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    GeoDistrict = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    LandDistrict = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    Division = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MlasClaims", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MlasClaims_Due",
                table: "MlasClaims",
                column: "Due");

            migrationBuilder.CreateIndex(
                name: "IX_MlasClaims_TenureId",
                table: "MlasClaims",
                column: "TenureId");

            migrationBuilder.CreateIndex(
                name: "IX_MlasClaims_Township",
                table: "MlasClaims",
                column: "Township");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MlasClaims");

            migrationBuilder.DropColumn(
                name: "LandDistrict",
                table: "AssessmentRecords");
        }
    }
}
