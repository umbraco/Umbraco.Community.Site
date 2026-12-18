using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UmbracoCommunity.Web.Features.Profiles.Data.Migrations
{
    /// <summary>
    /// A row per GitHub account a moderator blocked (GitHub user id when known, handle, member key, reason, when, by
    /// whom), so it can't sign up or sign in again and its profile is shown nowhere.
    /// </summary>
    public partial class AddBlockedAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BlockedAccounts",
                columns: table => new
                {
                    Id = table.Column<int>(nullable: false)
                        .Annotation("Sqlite:Autoincrement", true)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    GitHubUserId = table.Column<string>(maxLength: 50, nullable: true),
                    GitHubHandle = table.Column<string>(maxLength: 100, nullable: false),
                    MemberKey = table.Column<Guid>(nullable: true),
                    Reason = table.Column<string>(maxLength: 500, nullable: true),
                    BlockedUtc = table.Column<DateTime>(nullable: false),
                    BlockedBy = table.Column<string>(maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BlockedAccounts", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BlockedAccounts_GitHubHandle",
                table: "BlockedAccounts",
                column: "GitHubHandle");

            migrationBuilder.CreateIndex(
                name: "IX_BlockedAccounts_GitHubUserId",
                table: "BlockedAccounts",
                column: "GitHubUserId",
                unique: true,
                filter: "[GitHubUserId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BlockedAccounts");
        }
    }
}
