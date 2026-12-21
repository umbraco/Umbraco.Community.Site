using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UmbracoCommunity.Web.Features.Profiles.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddProfileFeedWallIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Lets the Community activity block read the newest feed items without sorting the whole table.
            migrationBuilder.CreateIndex(
                name: "IX_ProfileFeedItems_InFeed_DateUtc_Id",
                table: "ProfileFeedItems",
                columns: new[] { "InFeed", "DateUtc", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ProfileFeedItems_InFeed_DateUtc_Id",
                table: "ProfileFeedItems");
        }
    }
}
