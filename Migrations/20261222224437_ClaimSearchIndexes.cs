using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OreBrain.Migrations
{
    /// <inheritdoc />
    public partial class ClaimSearchIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_MlasClaims_Division_TenureId",
                table: "MlasClaims",
                columns: new[] { "Division", "TenureId" });

            migrationBuilder.CreateIndex(
                name: "IX_MlasClaims_GeoDistrict_TenureId",
                table: "MlasClaims",
                columns: new[] { "GeoDistrict", "TenureId" });

            migrationBuilder.CreateIndex(
                name: "IX_MlasClaims_Kind_Due",
                table: "MlasClaims",
                columns: new[] { "Kind", "Due" });

            migrationBuilder.CreateIndex(
                name: "IX_MlasClaims_LandDistrict_TenureId",
                table: "MlasClaims",
                columns: new[] { "LandDistrict", "TenureId" });

            migrationBuilder.CreateIndex(
                name: "IX_MlasClaims_Status_TenureId",
                table: "MlasClaims",
                columns: new[] { "Status", "TenureId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MlasClaims_Division_TenureId",
                table: "MlasClaims");

            migrationBuilder.DropIndex(
                name: "IX_MlasClaims_GeoDistrict_TenureId",
                table: "MlasClaims");

            migrationBuilder.DropIndex(
                name: "IX_MlasClaims_Kind_Due",
                table: "MlasClaims");

            migrationBuilder.DropIndex(
                name: "IX_MlasClaims_LandDistrict_TenureId",
                table: "MlasClaims");

            migrationBuilder.DropIndex(
                name: "IX_MlasClaims_Status_TenureId",
                table: "MlasClaims");
        }
    }
}
