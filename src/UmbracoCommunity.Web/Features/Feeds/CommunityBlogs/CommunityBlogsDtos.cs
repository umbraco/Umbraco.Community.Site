using System.Text.Json;
using System.Text.Json.Serialization;

namespace UmbracoCommunity.Web.Features.Feeds.CommunityBlogs;

/// <summary>Response envelope from GET /v1/blog-posts.</summary>
public sealed record PostsResponseDto(
    IReadOnlyList<PublicPostDto> Data,
    PaginationDto Pagination);

/// <summary>
/// A post from GET /v1/blog-posts (and the feed preview). <see cref="Author"/> is the first author;
/// <see cref="Authors"/> lists every author in order. Older versions of the API only send
/// <see cref="Author"/>, so <see cref="Authors"/> can be missing. <see cref="Source"/> is the shared
/// blog the post was published on (e.g. 24 Days In Umbraco); null for a personal blog, and missing
/// with older versions of the API.
/// </summary>
public sealed record PublicPostDto(
    string Id,
    string Type,
    string? Platform,
    string? Title,
    string? Url,
    string? Content,
    string? CoverImageUrl,
    DateTimeOffset PublishedAt,
    PublicAuthorDto? Author,
    IReadOnlyList<PublicAuthorDto>? Authors = null,
    PublicPostSourceDto? Source = null);

public sealed record PublicAuthorDto(
    string? Name,
    string? ProfileUrl,
    string? AvatarUrl,
    string? Type);

/// <summary>The shared or joint blog a post comes from, e.g. <c>{ "id": "24days", "name": "24 Days In Umbraco", "url": "https://24days.in/umbraco-cms/" }</c>.</summary>
public sealed record PublicPostSourceDto(
    string? Id,
    string? Name,
    string? Url);

public sealed record PaginationDto(
    string? NextCursor,
    bool HasMore);

/// <summary>Response envelope from GET /v1/profiles/lookup.</summary>
public sealed record ProfileLookupResponseDto(ProfileLookupDto Data);

public sealed record ProfileLookupDto(
    string Id,
    IReadOnlyList<int>? MvpYears,
    IReadOnlyList<ProfileIdentityDto>? Identities = null,
    IReadOnlyList<ProfileFeedDto>? Feeds = null,
    bool IsTeammate = false,
    [property: JsonPropertyName("uprofiles")] IReadOnlyList<ProfileUProfileDto>? UProfiles = null);

/// <summary>A uProfile article on umbraco.com that features the member (Umbraco's community member spotlight).</summary>
public sealed record ProfileUProfileDto(
    string? Title,
    string? Url,
    DateTimeOffset? PublishedAt);

/// <summary>An account on another platform that the content platform ties to the profile.</summary>
public sealed record ProfileIdentityDto(
    string? Platform,
    string? Username,
    string? ProfileUrl);

/// <summary>A feed (blog, podcast, …) that the content platform ties to the profile.</summary>
public sealed record ProfileFeedDto(
    string? Url,
    string? Name);

/// <summary>Response envelope from POST /v1/profiles/verify-links.</summary>
public sealed record VerifyLinksResponseDto(IReadOnlyList<VerifyLinkResultDto>? Data);

/// <summary>What the content platform knows about one link: <c>confirmed</c>, <c>conflict</c>, <c>unknown</c> or <c>unsupported</c>.</summary>
public sealed record VerifyLinkResultDto(
    string? Url,
    string? Status,
    string? Platform);

/// <summary>Response envelope from GET /v1/profiles/{id}/activities.</summary>
public sealed record ProfileActivitiesResponseDto(
    IReadOnlyList<ProfileActivityDto> Data,
    PaginationDto Pagination);

public sealed record ProfileActivityDto(
    string Id,
    string Type,
    string? Platform,
    string? Title,
    string? Url,
    string? Summary,
    string? ImageUrl,
    DateTimeOffset OccurredAt);

/// <summary>Response from GET /v1/profiles/{id}/forum-stats: exact counts over the trailing months, the current one included.</summary>
public sealed record ProfileForumStatsDto(int TopicsCreated, int Replies, int Solutions);

/// <summary>Response from GET /v1/profiles/{id}/github-stats: exact counts from one date to another, both included. Bots are left out.</summary>
public sealed record ProfileGitHubStatsDto(int PullRequestsMerged, int IssuesOpened, int IssueComments, int Reviews);

public static class CommunityBlogsJsonOptions
{
    public static readonly JsonSerializerOptions Default = new(JsonSerializerDefaults.Web);
}

/// <summary>Error envelope the content platform returns on a non-success response, e.g. <c>{"error":{"code":"invalid_feed","message":"..."}}</c>.</summary>
public sealed record CommunityBlogsErrorEnvelope(CommunityBlogsErrorDetail? Error);

public sealed record CommunityBlogsErrorDetail(string? Code, string? Message);
