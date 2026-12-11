using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UmbracoCommunity.Web.Features.Profiles.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddListedInDirectory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Every profile starts listed in the profile directory; members can switch it off on the account page.
            migrationBuilder.AddColumn<bool>(
                name: "IsListedInDirectory",
                table: "MemberProfiles",
                nullable: false,
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsListedInDirectory",
                table: "MemberProfiles");
        }
    }
}
