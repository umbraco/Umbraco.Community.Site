using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UmbracoCommunity.Web.Features.Profiles.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddProfileHighlightChoices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Existing profiles keep the default highlights (null) and have no single items added. No store type, like the
            // other migrations here, so the same migration runs on SQLite and SQL Server.
            migrationBuilder.AddColumn<string>(
                name: "HighlightSections",
                table: "MemberProfiles",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HighlightedActivityIds",
                table: "MemberProfiles",
                nullable: false,
                defaultValue: "[]");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "HighlightSections",
                table: "MemberProfiles");

            migrationBuilder.DropColumn(
                name: "HighlightedActivityIds",
                table: "MemberProfiles");
        }
    }
}
