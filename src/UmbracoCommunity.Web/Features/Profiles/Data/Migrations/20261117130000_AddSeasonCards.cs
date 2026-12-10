using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UmbracoCommunity.Web.Features.Profiles.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSeasonCards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SeasonCards",
                columns: table => new
                {
                    Id = table.Column<int>(nullable: false)
                        .Annotation("Sqlite:Autoincrement", true)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MemberKey = table.Column<Guid>(nullable: false),
                    SeasonYear = table.Column<int>(nullable: false),
                    AnimalName = table.Column<string>(maxLength: 60, nullable: false),
                    Reason = table.Column<string>(maxLength: 200, nullable: false),
                    Svg = table.Column<string>(nullable: false),
                    ShareId = table.Column<string>(maxLength: 32, nullable: false),
                    CreatedUtc = table.Column<DateTime>(nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SeasonCards", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SeasonCards_MemberKey_SeasonYear",
                table: "SeasonCards",
                columns: new[] { "MemberKey", "SeasonYear" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SeasonCards_ShareId",
                table: "SeasonCards",
                column: "ShareId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SeasonCards");
        }
    }
}
