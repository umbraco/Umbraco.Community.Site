using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UmbracoCommunity.Web.Features.Profiles.Data.Migrations
{
    /// <summary>
    /// A row per member who deleted their account (handle, platform profile id, when), so an administrator can remove
    /// them from the external content platform by hand and then delete the row.
    /// </summary>
    public partial class AddDeletedAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DeletedAccounts",
                columns: table => new
                {
                    Id = table.Column<int>(nullable: false)
                        .Annotation("Sqlite:Autoincrement", true)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    GitHubHandle = table.Column<string>(maxLength: 100, nullable: false),
                    PlatformProfileId = table.Column<string>(maxLength: 100, nullable: true),
                    DeletedUtc = table.Column<DateTime>(nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeletedAccounts", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DeletedAccounts_GitHubHandle",
                table: "DeletedAccounts",
                column: "GitHubHandle");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DeletedAccounts");
        }
    }
}
