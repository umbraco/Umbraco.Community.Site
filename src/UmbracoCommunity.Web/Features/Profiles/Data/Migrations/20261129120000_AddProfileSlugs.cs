using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UmbracoCommunity.Web.Features.Profiles.Data.Migrations
{
    /// <summary>
    /// Members can choose their own profile address (<c>MemberProfiles.Slug</c>), which starts as their GitHub handle.
    /// Every existing profile keeps its handle as its address.
    /// </summary>
    /// <remarks>
    /// The <c>Slug</c> index isn't unique: uniqueness is case-insensitive and checked by <c>MemberProfileStore</c>,
    /// and a unique index would make this migration fail on any two old rows that happen to share a handle.
    /// </remarks>
    public partial class AddProfileSlugs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Slug",
                table: "MemberProfiles",
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "SlugNeedsChoosing",
                table: "MemberProfiles",
                nullable: false,
                defaultValue: false);

            migrationBuilder.Sql("UPDATE MemberProfiles SET Slug = GitHubHandle");


            migrationBuilder.CreateIndex(
                name: "IX_MemberProfiles_Slug",
                table: "MemberProfiles",
                column: "Slug");

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MemberProfiles_Slug",
                table: "MemberProfiles");

            migrationBuilder.DropColumn(
                name: "Slug",
                table: "MemberProfiles");

            migrationBuilder.DropColumn(
                name: "SlugNeedsChoosing",
                table: "MemberProfiles");
        }
    }
}
