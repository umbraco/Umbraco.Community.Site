using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UmbracoCommunity.Web.Features.Profiles.Data.Migrations
{
    /// <summary>
    /// Data only: timeline previews of GitHub pages were saved with HTML entities left in their description
    /// ("profile&amp;#39;s"). GitHub puts <c>twitter:description</c> before <c>og:description</c> and encodes it once more,
    /// and the link preview parser took whichever came first, so one layer of encoding was left. The parser now prefers
    /// <c>og:description</c>; this removes that one layer from the descriptions already saved.
    /// </summary>
    /// <remarks>
    /// Plain SQL (<c>REPLACE</c>) so it runs unchanged on SQLite and SQL Server. Only GitHub pages, where every stored
    /// description has exactly one layer left; <c>&amp;amp;</c> is replaced last, so "&amp;amp;lt;" becomes "&amp;lt;",
    /// as one decode would. Down does nothing: the encoded text was never wanted.
    /// </remarks>
    public partial class DecodeGitHubPreviewDescriptions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "UPDATE ProfileTimelinePreviews SET Description = " +
                "REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(Description, '&#39;', ''''), '&#x27;', ''''), '&quot;', '\"'), '&lt;', '<'), '&gt;', '>'), '&amp;', '&') " +
                "WHERE PageUrl LIKE 'https://github.com/%' AND Description LIKE '%&%;%'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
