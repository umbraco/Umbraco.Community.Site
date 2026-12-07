using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UmbracoCommunity.Web.Features.Profiles.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddProfileFeedItems : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The community activity feed's items, filled by ProfileFeedJob.
            migrationBuilder.CreateTable(
                name: "ProfileFeedItems",
                columns: table => new
                {
                    Id = table.Column<int>(nullable: false)
                        .Annotation("Sqlite:Autoincrement", true)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MemberKey = table.Column<Guid>(nullable: false),
                    ActivityId = table.Column<string>(maxLength: 100, nullable: false),
                    Group = table.Column<string>(maxLength: 50, nullable: false),
                    IconKey = table.Column<string>(maxLength: 50, nullable: false),
                    Title = table.Column<string>(maxLength: 500, nullable: false),
                    Url = table.Column<string>(maxLength: 2048, nullable: true),
                    Meta = table.Column<string>(maxLength: 200, nullable: true),
                    ImageUrl = table.Column<string>(maxLength: 2048, nullable: true),
                    DateUtc = table.Column<DateTime>(nullable: false),
                    FirstSeenUtc = table.Column<DateTime>(nullable: false),
                    UpdatedUtc = table.Column<DateTime>(nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProfileFeedItems", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProfileFeedItems_DateUtc_Id",
                table: "ProfileFeedItems",
                columns: new[] { "DateUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_ProfileFeedItems_MemberKey_ActivityId",
                table: "ProfileFeedItems",
                columns: new[] { "MemberKey", "ActivityId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ProfileFeedItems");
        }
    }
}
