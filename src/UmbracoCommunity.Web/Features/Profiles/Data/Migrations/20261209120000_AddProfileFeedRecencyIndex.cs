using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UmbracoCommunity.Web.Features.Profiles.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddProfileFeedRecencyIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Lets the profile directory pick each member's newest feed items per section without sorting the whole table.
            migrationBuilder.CreateIndex(
                name: "IX_ProfileFeedItems_MemberKey_Group_DateUtc",
                table: "ProfileFeedItems",
                columns: new[] { "MemberKey", "Group", "DateUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ProfileFeedItems_MemberKey_Group_DateUtc",
                table: "ProfileFeedItems");
        }
    }
}
