using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OreBrain.Migrations
{
    /// <inheritdoc />
    public partial class ClaimSearchNear : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_MlasClaims_Lat_Lon",
                table: "MlasClaims",
                columns: new[] { "Lat", "Lon" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MlasClaims_Lat_Lon",
                table: "MlasClaims");
        }
    }
}
