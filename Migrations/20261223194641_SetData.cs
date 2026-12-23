using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NetTopologySuite.Geometries;

#nullable disable

namespace OreBrain.Migrations
{
    /// <inheritdoc />
    public partial class SetData : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SetDatasets",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SetId = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    Label = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    Audience = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Colour = table.Column<string>(type: "nvarchar(9)", maxLength: 9, nullable: false),
                    Source = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    FileName = table.Column<string>(type: "nvarchar(260)", maxLength: 260, nullable: true),
                    ReadNote = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    Count = table.Column<int>(type: "int", nullable: false),
                    W = table.Column<double>(type: "float", nullable: false),
                    S = table.Column<double>(type: "float", nullable: false),
                    E = table.Column<double>(type: "float", nullable: false),
                    N = table.Column<double>(type: "float", nullable: false),
                    Hidden = table.Column<bool>(type: "bit", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SetDatasets", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SetFeatures",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DatasetId = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Shape = table.Column<Geometry>(type: "geometry", nullable: false),
                    Props = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SetFeatures", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SetFeatures_SetDatasets_DatasetId",
                        column: x => x.DatasetId,
                        principalTable: "SetDatasets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SetDatasets_SetId",
                table: "SetDatasets",
                column: "SetId");

            migrationBuilder.CreateIndex(
                name: "IX_SetFeatures_DatasetId",
                table: "SetFeatures",
                column: "DatasetId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SetFeatures");

            migrationBuilder.DropTable(
                name: "SetDatasets");
        }
    }
}
