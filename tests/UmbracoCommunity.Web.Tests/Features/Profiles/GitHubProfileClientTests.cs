using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Tests.Features.Feeds.Calendar;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

public class GitHubProfileClientTests
{
    private static GitHubProfileClient CreateClient(StubHandler handler) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("https://api.github.com/") }, NullLogger<GitHubProfileClient>.Instance);

    [Fact]
    public async Task Reads_the_bio_from_the_users_endpoint()
    {
        Uri? requested = null;
        var handler = new StubHandler(request =>
        {
            requested = request.RequestUri;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{ "login": "octocat", "bio": "  Building things  " }"""),
            };
        });

        var result = await CreateClient(handler).GetProfileAsync("octocat");

        Assert.Equal(new Uri("https://api.github.com/users/octocat"), requested);
        Assert.True(result.Succeeded);
        Assert.Equal("Building things", result.Bio);
    }

    [Theory]
    [InlineData("""{ "login": "octocat", "bio": null }""")]
    [InlineData("""{ "login": "octocat", "bio": "   " }""")]
    [InlineData("""{ "login": "octocat" }""")]
    public async Task A_missing_or_empty_bio_is_a_successful_lookup_with_no_bio(string body)
    {
        var result = await CreateClient(StubHandler.Json(body)).GetProfileAsync("octocat");

        Assert.True(result.Succeeded);
        Assert.Null(result.Bio);
    }

    [Fact]
    public async Task An_unknown_user_is_a_successful_lookup_with_no_bio_or_company()
    {
        var result = await CreateClient(StubHandler.Status(HttpStatusCode.NotFound)).GetProfileAsync("octocat");

        Assert.True(result.Succeeded);
        Assert.Null(result.Bio);
        Assert.Null(result.Company);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task An_error_response_is_a_failure(HttpStatusCode status)
    {
        var result = await CreateClient(StubHandler.Status(status)).GetProfileAsync("octocat");

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task A_network_error_is_a_failure()
    {
        var result = await CreateClient(StubHandler.Throws()).GetProfileAsync("octocat");

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task A_timeout_is_a_failure()
    {
        var handler = new StubHandler(_ => throw new TaskCanceledException("simulated timeout"));

        var result = await CreateClient(handler).GetProfileAsync("octocat");

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task Malformed_json_is_a_failure()
    {
        var result = await CreateClient(StubHandler.Json("not json")).GetProfileAsync("octocat");

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task A_long_bio_is_cut_to_the_bio_limit()
    {
        var longBio = new string('a', ProfileText.MaxBioLength + 50);

        var result = await CreateClient(StubHandler.Json($$"""{ "bio": "{{longBio}}" }""")).GetProfileAsync("octocat");

        Assert.Equal(ProfileText.MaxBioLength, result.Bio?.Length);
    }

    [Theory]
    [InlineData("\"@umbraco\"", "umbraco")]
    [InlineData("\"  Umbraco HQ  \"", "Umbraco HQ")]
    [InlineData("\"@\"", null)]
    [InlineData("\"   \"", null)]
    [InlineData("null", null)]
    public async Task Reads_the_company_without_its_leading_at_sign(string companyJson, string? expected)
    {
        var result = await CreateClient(StubHandler.Json($$"""{ "bio": null, "company": {{companyJson}} }""")).GetProfileAsync("octocat");

        Assert.True(result.Succeeded);
        Assert.Equal(expected, result.Company);
    }

    [Fact]
    public async Task A_long_company_is_cut_to_the_headline_limit()
    {
        var longCompany = new string('a', ProfileText.MaxHeadlineLength + 50);

        var result = await CreateClient(StubHandler.Json($$"""{ "company": "@{{longCompany}}" }""")).GetProfileAsync("octocat");

        Assert.Equal(new string('a', ProfileText.MaxHeadlineLength), result.Company);
    }

    [Fact]
    public async Task Bio_and_company_come_from_one_request()
    {
        var handler = StubHandler.Json("""{ "bio": "Building things", "company": "@umbraco" }""");

        var result = await CreateClient(handler).GetProfileAsync("octocat");

        Assert.Equal("Building things", result.Bio);
        Assert.Equal("umbraco", result.Company);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task A_blank_handle_is_not_looked_up()
    {
        var handler = StubHandler.Json("""{ "bio": "x" }""");

        var result = await CreateClient(handler).GetProfileAsync(" ");

        Assert.False(result.Succeeded);
        Assert.Equal(0, handler.CallCount);
    }
}
