using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UmbracoCommunity.Web.Features.Profiles.Data.Migrations
{
    /// <summary>
    /// Whether the content platform marks a member as an Umbraco HQ teammate (the Community activity block leaves them
    /// out; filled in by <c>ProfileFeedJob</c>), and the picture a feed item comes with, such as a video's thumbnail.
    /// </summary>
    public partial class AddTeammateAndFeedPreviewSource : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsTeammate",
                table: "MemberProfiles",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "PreviewSourceUrl",
                table: "ProfileFeedItems",
                maxLength: 2048,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsTeammate",
                table: "MemberProfiles");

            migrationBuilder.DropColumn(
                name: "PreviewSourceUrl",
                table: "ProfileFeedItems");
        }
    }
}
