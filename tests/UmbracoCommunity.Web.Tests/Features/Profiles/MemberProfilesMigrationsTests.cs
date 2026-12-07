using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

public class MemberProfilesMigrationsTests
{
    /// <summary>
    /// The same migrations run on SQLite locally and SQL Server in the cloud, so none of them may name a
    /// column type: EF's tooling writes SQLite's (<c>TEXT</c>, <c>INTEGER</c>) when run against the SQLite
    /// design-time database, which SQL Server turns into <c>text</c> columns that reject dates.
    /// </summary>
    [Fact]
    public void No_migration_names_a_provider_specific_column_type()
    {
        using var database = new MemberProfilesTestDatabase();
        using var context = database.CreateDbContext();
        var migrationsAssembly = context.GetService<IMigrationsAssembly>();

        var offenders = migrationsAssembly.Migrations
            .SelectMany(m => migrationsAssembly.CreateMigration(m.Value, context.Database.ProviderName!).UpOperations
                .OfType<ColumnOperation>()
                .Where(c => c.ColumnType != null)
                .Select(c => $"{m.Key}: {c.Name} ({c.ColumnType})"))
            .ToList();

        offenders.Should().BeEmpty();
    }

    /// <summary>
    /// Profiles used to show the cached GitHub company, bio and name when the member's own were null. The
    /// <c>CopyGitHubTextIntoOwnProfileText</c> migration copies them in, so nothing disappears now the fallback is gone.
    /// </summary>
    [Fact]
    public async Task Copying_GitHub_text_keeps_what_each_profile_showed_before()
    {
        using var database = new MemberProfilesTestDatabase();
        await using (var context = database.CreateDbContext())
        {
            await context.GetService<IMigrator>().MigrateAsync("AddShownForumBadges");
        }

        await using (var command = database.Connection.CreateCommand())
        {
            command.CommandText = """
                INSERT INTO MemberProfiles (MemberKey, GitHubHandle, DisplayName, DisplayNameOverride, Headline, Bio, GitHubBio, GitHubCompany,
                    OnboardingStatus, IsProfileVisible, HiddenSections, HiddenActivityIds, ShownForumBadgeIds, HideActivityGraph, HideTimelineCards,
                    NoCardActivityIds, CreatedUtc, UpdatedUtc)
                VALUES
                    ('00000000-0000-0000-0000-000000000001', 'fallback', 'GitHub Name', NULL, NULL, NULL, 'GitHub bio', 'umbraco', 2, 1, '[]', '[]', '[]', 0, 0, '[]', '2026-01-01', '2026-01-01'),
                    ('00000000-0000-0000-0000-000000000002', 'own', 'GitHub Name', 'Own Name', 'Own headline', 'Own bio', 'GitHub bio', 'umbraco', 2, 1, '[]', '[]', '[]', 0, 0, '[]', '2026-01-01', '2026-01-01'),
                    ('00000000-0000-0000-0000-000000000003', 'hidden', 'GitHub Name', 'Own Name', '', NULL, NULL, 'umbraco', 2, 1, '[]', '[]', '[]', 0, 0, '[]', '2026-01-01', '2026-01-01'),
                    ('00000000-0000-0000-0000-000000000004', 'nothing', 'GitHub Name', NULL, NULL, NULL, NULL, '', 2, 1, '[]', '[]', '[]', 0, 0, '[]', '2026-01-01', '2026-01-01');
                """;
            await command.ExecuteNonQueryAsync();
        }

        await using (var context = database.CreateDbContext())
        {
            await context.Database.MigrateAsync();
        }

        var store = new UmbracoCommunity.Web.Features.Profiles.Data.MemberProfileStore(database);
        var fallback = (await store.GetByHandleAsync("fallback"))!;
        fallback.Headline.Should().Be("umbraco");
        fallback.Bio.Should().Be("GitHub bio");
        fallback.DisplayNameOverride.Should().Be("GitHub Name");

        var own = (await store.GetByHandleAsync("own"))!;
        own.Headline.Should().Be("Own headline");
        own.Bio.Should().Be("Own bio");
        own.DisplayNameOverride.Should().Be("Own Name");

        // A headline the member had chosen to hide stays hidden, now as null.
        var hidden = (await store.GetByHandleAsync("hidden"))!;
        hidden.Headline.Should().BeNull();
        hidden.Bio.Should().BeNull();

        var nothing = (await store.GetByHandleAsync("nothing"))!;
        nothing.Headline.Should().BeNull();
        nothing.Bio.Should().BeNull();
        nothing.DisplayNameOverride.Should().Be("GitHub Name");
    }

    /// <summary>The <c>AddProfileSlugs</c> migration gives every existing profile its GitHub handle as its address.</summary>
    [Fact]
    public async Task Existing_profiles_keep_their_handle_as_their_address()
    {
        using var database = new MemberProfilesTestDatabase();
        await using (var context = database.CreateDbContext())
        {
            await context.GetService<IMigrator>().MigrateAsync("CopyGitHubTextIntoOwnProfileText");
        }

        await using (var command = database.Connection.CreateCommand())
        {
            command.CommandText = """
                INSERT INTO MemberProfiles (MemberKey, GitHubHandle, DisplayName, OnboardingStatus, IsProfileVisible, HiddenSections,
                    HiddenActivityIds, ShownForumBadgeIds, HideActivityGraph, HideTimelineCards, NoCardActivityIds, CreatedUtc, UpdatedUtc)
                VALUES ('00000000-0000-0000-0000-000000000001', 'OctoCat', 'Octo', 2, 1, '[]', '[]', '[]', 0, 0, '[]', '2026-01-01', '2026-01-01');
                """;
            await command.ExecuteNonQueryAsync();
        }

        await using (var context = database.CreateDbContext())
        {
            await context.Database.MigrateAsync();
        }

        var store = new UmbracoCommunity.Web.Features.Profiles.Data.MemberProfileStore(database);
        var profile = (await store.GetByHandleAsync("octocat"))!;
        profile.Slug.Should().Be("OctoCat");
        profile.SlugNeedsChoosing.Should().BeFalse();
    }

    /// <summary>
    /// GitHub previews were saved with one layer of HTML entities left (<c>twitter:description</c> won over
    /// <c>og:description</c>); <c>DecodeGitHubPreviewDescriptions</c> removes that layer and leaves other sites alone.
    /// </summary>
    [Fact]
    public async Task GitHub_preview_descriptions_lose_their_leftover_entities()
    {
        using var database = new MemberProfilesTestDatabase();
        await using (var context = database.CreateDbContext())
        {
            await context.GetService<IMigrator>().MigrateAsync("AddProfileHighlightChoices");
        }

        await using (var command = database.Connection.CreateCommand())
        {
            command.CommandText = """
                INSERT INTO ProfileTimelinePreviews (PageUrlHash, PageUrl, ImageUrl, Description, CheckedUtc)
                VALUES
                    ('a', 'https://github.com/umbraco/Site/pull/413', '/media/a.png', 'their profile&#39;s &quot;Highlights&quot; &amp;lt;b&amp;gt; &amp; more', '2026-12-07'),
                    ('b', 'https://example.org/post', '/media/b.png', 'Writing about &amp; entities', '2026-12-07'),
                    ('c', 'https://github.com/umbraco/Site/pull/1', '/media/c.png', NULL, '2026-12-07');
                """;
            await command.ExecuteNonQueryAsync();
        }

        await using (var context = database.CreateDbContext())
        {
            await context.Database.MigrateAsync();
        }

        await using (var context = database.CreateDbContext())
        {
            var descriptions = await context.ProfileTimelinePreviews.ToDictionaryAsync(p => p.PageUrlHash, p => p.Description);
            descriptions["a"].Should().Be("their profile's \"Highlights\" &lt;b&gt; & more");
            descriptions["b"].Should().Be("Writing about &amp; entities");
            descriptions["c"].Should().BeNull();
        }
    }
}
