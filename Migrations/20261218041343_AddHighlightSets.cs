using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NetTopologySuite.Geometries;

#nullable disable

namespace OreBrain.Migrations
{
    /// <inheritdoc />
    public partial class AddHighlightSets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "HighlightSets",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Slug = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Client = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: true),
                    Blurb = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    LogoText = table.Column<string>(type: "nvarchar(8)", maxLength: 8, nullable: true),
                    LogoPath = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    ColourMain = table.Column<string>(type: "nvarchar(9)", maxLength: 9, nullable: false),
                    ColourAccent = table.Column<string>(type: "nvarchar(9)", maxLength: 9, nullable: false),
                    ColourNeighbour = table.Column<string>(type: "nvarchar(9)", maxLength: 9, nullable: false),
                    Contact = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    Visibility = table.Column<int>(type: "int", nullable: false),
                    IsDefault = table.Column<bool>(type: "bit", nullable: false),
                    Confirmed = table.Column<bool>(type: "bit", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HighlightSets", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "HighlightDocs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SetId = table.Column<int>(type: "int", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(260)", maxLength: 260, nullable: false),
                    StoredName = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    Size = table.Column<long>(type: "bigint", nullable: false),
                    Sha256 = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    Kind = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    UploadedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UploadedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    Hidden = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HighlightDocs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HighlightDocs_HighlightSets_SetId",
                        column: x => x.SetId,
                        principalTable: "HighlightSets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "HighlightProperties",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SetId = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    Operator = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: true),
                    Ticker = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    Commodity = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    Stage = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    Area = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: true),
                    Blurb = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    IsNeighbour = table.Column<bool>(type: "bit", nullable: false),
                    Confirmed = table.Column<bool>(type: "bit", nullable: false),
                    SourceNote = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Outline = table.Column<Geometry>(type: "geography", nullable: true),
                    Lat = table.Column<double>(type: "float", nullable: true),
                    Lon = table.Column<double>(type: "float", nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HighlightProperties", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HighlightProperties_HighlightSets_SetId",
                        column: x => x.SetId,
                        principalTable: "HighlightSets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "HighlightSetAccess",
                columns: table => new
                {
                    SetId = table.Column<int>(type: "int", nullable: false),
                    UserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    GrantedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    GrantedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HighlightSetAccess", x => new { x.SetId, x.UserId });
                    table.ForeignKey(
                        name: "FK_HighlightSetAccess_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_HighlightSetAccess_HighlightSets_SetId",
                        column: x => x.SetId,
                        principalTable: "HighlightSets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "HighlightViews",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SetId = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    Query = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    IsTourStop = table.Column<bool>(type: "bit", nullable: false),
                    Text = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HighlightViews", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HighlightViews_HighlightSets_SetId",
                        column: x => x.SetId,
                        principalTable: "HighlightSets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "HighlightClaims",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PropertyId = table.Column<int>(type: "int", nullable: false),
                    Number = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HighlightClaims", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HighlightClaims_HighlightProperties_PropertyId",
                        column: x => x.PropertyId,
                        principalTable: "HighlightProperties",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_HighlightClaims_PropertyId_Number",
                table: "HighlightClaims",
                columns: new[] { "PropertyId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_HighlightDocs_SetId",
                table: "HighlightDocs",
                column: "SetId");

            migrationBuilder.CreateIndex(
                name: "IX_HighlightProperties_SetId_SortOrder",
                table: "HighlightProperties",
                columns: new[] { "SetId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_HighlightSetAccess_UserId",
                table: "HighlightSetAccess",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_HighlightSets_Slug",
                table: "HighlightSets",
                column: "Slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_HighlightViews_SetId",
                table: "HighlightViews",
                column: "SetId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "HighlightClaims");

            migrationBuilder.DropTable(
                name: "HighlightDocs");

            migrationBuilder.DropTable(
                name: "HighlightSetAccess");

            migrationBuilder.DropTable(
                name: "HighlightViews");

            migrationBuilder.DropTable(
                name: "HighlightProperties");

            migrationBuilder.DropTable(
                name: "HighlightSets");
        }
    }
}
