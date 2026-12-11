using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UmbracoCommunity.Web.Features.Profiles.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPlatformLookupPaused : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Existing profiles are not paused: only a profile created for a handle that deleted its account is.
            migrationBuilder.AddColumn<bool>(
                name: "PlatformLookupPaused",
                table: "MemberProfiles",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PlatformLookupPaused",
                table: "MemberProfiles");
        }
    }
}
