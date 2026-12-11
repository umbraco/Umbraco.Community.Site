using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UmbracoCommunity.Web.Features.Profiles.Data.Migrations
{
    /// <inheritdoc />
    public partial class StoreAllProfileActivity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Rows so far were all feed items; issues and routine package releases are now stored too (InFeed = false),
            // so the profile directory can order members by any activity.
            migrationBuilder.AddColumn<bool>(
                name: "InFeed",
                table: "ProfileFeedItems",
                nullable: false,
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM ProfileFeedItems WHERE InFeed = 0");

            migrationBuilder.DropColumn(
                name: "InFeed",
                table: "ProfileFeedItems");
        }
    }
}
