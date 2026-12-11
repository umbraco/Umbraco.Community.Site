using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.Data.Entities;
using UmbracoCommunity.Web.Tests.Features.Feeds.Calendar;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

public class GitHubProfileDefaultsServiceTests : IDisposable
{
    private const string Handle = "octocat";
    private const string GitHubProfileJson = """{ "bio": "Bio from GitHub", "company": "@umbraco" }""";

    private readonly MemberProfilesTestDatabase _database = new();
    private readonly MemberProfileStore _store;

    public GitHubProfileDefaultsServiceTests()
    {
        _store = new MemberProfileStore(_database);
    }

    public void Dispose() => _database.Dispose();

    private GitHubProfileDefaultsService CreateService(StubHandler handler) =>
        new(
            new GitHubProfileClient(
                new HttpClient(handler) { BaseAddress = new Uri("https://api.github.com/") },
                NullLogger<GitHubProfileClient>.Instance),
            _store,
            NullLogger<GitHubProfileDefaultsService>.Instance);

    private async Task<MemberProfileEntity> CreateProfileAsync()
    {
        await using (var context = _database.CreateDbContext())
        {
            await context.Database.MigrateAsync();
        }

        return await _store.GetOrStartOnboardingAsync(Guid.NewGuid(), Handle, "The Octocat");
    }

    [Fact]
    public async Task Fetches_and_stores_the_GitHub_bio_and_company()
    {
        var profile = await CreateProfileAsync();
        var service = CreateService(StubHandler.Json(GitHubProfileJson));

        await service.BackfillFromGitHubOnceAsync(profile);

        Assert.Equal("Bio from GitHub", profile.GitHubBio);
        Assert.Equal("umbraco", profile.GitHubCompany);
        Assert.NotNull(profile.GitHubFetchedUtc);

        var stored = await _store.GetByMemberKeyAsync(profile.MemberKey);
        Assert.Equal("Bio from GitHub", stored!.GitHubBio);
        Assert.Equal("umbraco", stored.GitHubCompany);
        Assert.NotNull(stored.GitHubFetchedUtc);
    }

    [Fact]
    public async Task Copies_the_GitHub_bio_and_company_into_the_members_own_empty_bio_and_headline()
    {
        var profile = await CreateProfileAsync();

        await CreateService(StubHandler.Json(GitHubProfileJson)).BackfillFromGitHubOnceAsync(profile);

        Assert.Equal("Bio from GitHub", profile.Bio);
        Assert.Equal("umbraco", profile.Headline);
        var stored = await _store.GetByMemberKeyAsync(profile.MemberKey);
        Assert.Equal("Bio from GitHub", stored!.Bio);
        Assert.Equal("umbraco", stored.Headline);
        Assert.Null(stored.DisplayNameOverride);
    }

    [Fact]
    public async Task Never_overwrites_text_the_member_already_has()
    {
        var profile = await CreateProfileAsync();
        await _store.UpdateHeadlineAsync(profile.MemberKey, "Umbraco developer");
        profile = (await _store.GetByMemberKeyAsync(profile.MemberKey))!;

        await CreateService(StubHandler.Json(GitHubProfileJson)).BackfillFromGitHubOnceAsync(profile);

        var stored = await _store.GetByMemberKeyAsync(profile.MemberKey);
        Assert.Equal("Umbraco developer", stored!.Headline);
        Assert.Equal("Bio from GitHub", stored.Bio);
    }

    [Fact]
    public async Task Never_refills_text_the_member_cleared_after_the_one_fetch()
    {
        var profile = await CreateProfileAsync();
        var service = CreateService(StubHandler.Json(GitHubProfileJson));
        await service.BackfillFromGitHubOnceAsync(profile);
        await _store.UpdateBioAsync(profile.MemberKey, "");

        await service.BackfillFromGitHubOnceAsync((await _store.GetByMemberKeyAsync(profile.MemberKey))!);

        Assert.Null((await _store.GetByMemberKeyAsync(profile.MemberKey))!.Bio);
    }

    [Fact]
    public async Task Fetches_only_once()
    {
        await CreateProfileAsync();
        var handler = StubHandler.Json(GitHubProfileJson);
        var service = CreateService(handler);

        await service.BackfillFromGitHubOnceAsync((await _store.GetByHandleAsync(Handle))!);
        await service.BackfillFromGitHubOnceAsync((await _store.GetByHandleAsync(Handle))!);

        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task A_user_without_a_bio_or_company_is_remembered_as_fetched()
    {
        await CreateProfileAsync();
        var handler = StubHandler.Status(HttpStatusCode.NotFound);
        var service = CreateService(handler);

        await service.BackfillFromGitHubOnceAsync((await _store.GetByHandleAsync(Handle))!);
        await service.BackfillFromGitHubOnceAsync((await _store.GetByHandleAsync(Handle))!);

        Assert.Equal(1, handler.CallCount);
        var stored = await _store.GetByHandleAsync(Handle);
        Assert.Null(stored!.GitHubBio);
        Assert.Null(stored.GitHubCompany);
        Assert.NotNull(stored.GitHubFetchedUtc);
    }

    [Fact]
    public async Task A_failed_fetch_is_not_stored_and_is_tried_again()
    {
        var profile = await CreateProfileAsync();

        await CreateService(StubHandler.Throws()).BackfillFromGitHubOnceAsync(profile);

        Assert.Null(profile.GitHubFetchedUtc);
        Assert.Null((await _store.GetByHandleAsync(Handle))!.GitHubFetchedUtc);

        await CreateService(StubHandler.Json(GitHubProfileJson)).BackfillFromGitHubOnceAsync(profile);

        var stored = await _store.GetByHandleAsync(Handle);
        Assert.Equal("Bio from GitHub", stored!.GitHubBio);
        Assert.Equal("umbraco", stored.GitHubCompany);
    }
}
