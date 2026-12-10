using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UmbracoCommunity.Web.Features.Profiles.Data.Migrations
{
    /// <inheritdoc />
    public partial class AllowSeveralSeasonCards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // A member had at most one card per season until now, so every existing card is their first.
            migrationBuilder.AddColumn<int>(
                name: "Number",
                table: "SeasonCards",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.DropIndex(
                name: "IX_SeasonCards_MemberKey_SeasonYear",
                table: "SeasonCards");

            migrationBuilder.CreateIndex(
                name: "IX_SeasonCards_MemberKey_SeasonYear_Number",
                table: "SeasonCards",
                columns: new[] { "MemberKey", "SeasonYear", "Number" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Only the first card of each member and season fits the old one-card index.
            migrationBuilder.Sql("DELETE FROM SeasonCards WHERE Number <> 1");

            migrationBuilder.DropIndex(
                name: "IX_SeasonCards_MemberKey_SeasonYear_Number",
                table: "SeasonCards");

            migrationBuilder.DropColumn(
                name: "Number",
                table: "SeasonCards");

            migrationBuilder.CreateIndex(
                name: "IX_SeasonCards_MemberKey_SeasonYear",
                table: "SeasonCards",
                columns: new[] { "MemberKey", "SeasonYear" },
                unique: true);
        }
    }
}
