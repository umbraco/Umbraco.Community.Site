using System.Globalization;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace UmbracoCommunity.Web.Features.Feeds.CommunityBlogs;

public sealed class CommunityBlogsApiClient
{
    private readonly HttpClient _http;
    private readonly IOptionsMonitor<CommunityBlogsOptions> _options;

    public CommunityBlogsApiClient(CommunityBlogsHttpClient typedClient, IOptionsMonitor<CommunityBlogsOptions> options)
    {
        _http = typedClient.Client;
        _options = options;
    }

    /// <summary>True when an API address and key are configured; without them no request is attempted.</summary>
    public bool IsConfigured =>
        _http.BaseAddress != null && !string.IsNullOrWhiteSpace(_options.CurrentValue.ApiKey);

    /// <summary>Looks a profile up by GitHub username. Returns <c>null</c> when the platform has no matching profile (404).</summary>
    public async Task<ProfileLookupDto?> LookupProfileAsync(string github, CancellationToken cancellationToken)
    {
        var requestUri = $"profiles/lookup?github={Uri.EscapeDataString(github)}";
        try
        {
            using var response = await SendWithRetryAsync(
                () => new HttpRequestMessage(HttpMethod.Get, requestUri),
                cancellationToken);

            var envelope = await response.Content.ReadFromJsonAsync<ProfileLookupResponseDto>(CommunityBlogsJsonOptions.Default, cancellationToken);
            return envelope?.Data;
        }
        catch (CommunityBlogsApiException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    /// <summary>
    /// Asks whether the platform already ties each of <paramref name="links"/> (at most 20 https addresses) to the
    /// profile of the GitHub user <paramref name="github"/>.
    /// </summary>
    public async Task<IReadOnlyList<VerifyLinkResultDto>> VerifyLinksAsync(
        string github, IReadOnlyList<string> links, CancellationToken cancellationToken)
    {
        using var response = await SendWithRetryAsync(
            () => new HttpRequestMessage(HttpMethod.Post, "profiles/verify-links")
            {
                Content = CreateJsonContent(new { github, links }),
            },
            cancellationToken);

        var envelope = await response.Content.ReadFromJsonAsync<VerifyLinksResponseDto>(CommunityBlogsJsonOptions.Default, cancellationToken);
        return envelope?.Data ?? [];
    }

    /// <summary>Fetches the newest activity of one group (e.g. "blog", "forum") for a platform profile.</summary>
    public async Task<IReadOnlyList<ProfileActivityDto>> GetProfileActivitiesAsync(
        string profileId, string group, int limit, CancellationToken cancellationToken)
    {
        var requestUri = $"profiles/{Uri.EscapeDataString(profileId)}/activities"
            + $"?group={Uri.EscapeDataString(group)}&limit={limit.ToString(CultureInfo.InvariantCulture)}";
        using var response = await SendWithRetryAsync(
            () => new HttpRequestMessage(HttpMethod.Get, requestUri),
            cancellationToken);

        var envelope = await response.Content.ReadFromJsonAsync<ProfileActivitiesResponseDto>(CommunityBlogsJsonOptions.Default, cancellationToken);
        return envelope?.Data ?? [];
    }

    /// <summary>Fetches one page of a group's activity from <paramref name="from"/> (inclusive), newest first, following <paramref name="cursor"/>.</summary>
    public async Task<ProfileActivitiesResponseDto> GetProfileActivitiesPageAsync(
        string profileId, string group, DateOnly from, int limit, string? cursor, CancellationToken cancellationToken)
    {
        var requestUri = $"profiles/{Uri.EscapeDataString(profileId)}/activities"
            + $"?group={Uri.EscapeDataString(group)}&limit={limit.ToString(CultureInfo.InvariantCulture)}"
            + $"&from={from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";
        if (!string.IsNullOrEmpty(cursor))
        {
            requestUri += $"&cursor={Uri.EscapeDataString(cursor)}";
        }

        using var response = await SendWithRetryAsync(
            () => new HttpRequestMessage(HttpMethod.Get, requestUri),
            cancellationToken);

        var envelope = await response.Content.ReadFromJsonAsync<ProfileActivitiesResponseDto>(CommunityBlogsJsonOptions.Default, cancellationToken);
        return envelope ?? new ProfileActivitiesResponseDto([], new PaginationDto(null, false));
    }

    /// <summary>
    /// Fetches one page of a group's activity on or before <paramref name="to"/> (roughly: the platform may draw the line
    /// a little either side of that day), newest first, following <paramref name="cursor"/> (from an earlier page asked
    /// for with the same <paramref name="to"/>). Used to page through a member's older activity.
    /// </summary>
    public async Task<ProfileActivitiesResponseDto> GetProfileActivitiesBeforeAsync(
        string profileId, string group, DateOnly to, int limit, string? cursor, CancellationToken cancellationToken)
    {
        var requestUri = $"profiles/{Uri.EscapeDataString(profileId)}/activities"
            + $"?group={Uri.EscapeDataString(group)}&limit={limit.ToString(CultureInfo.InvariantCulture)}"
            + $"&to={to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";
        if (!string.IsNullOrEmpty(cursor))
        {
            requestUri += $"&cursor={Uri.EscapeDataString(cursor)}";
        }

        using var response = await SendWithRetryAsync(
            () => new HttpRequestMessage(HttpMethod.Get, requestUri),
            cancellationToken);

        var envelope = await response.Content.ReadFromJsonAsync<ProfileActivitiesResponseDto>(CommunityBlogsJsonOptions.Default, cancellationToken);
        return envelope ?? new ProfileActivitiesResponseDto([], new PaginationDto(null, false));
    }

    /// <summary>
    /// Fetches the exact forum counts (topics created, replies, accepted solutions) for a platform profile over the
    /// trailing <paramref name="months"/> UTC calendar months. Null when the platform returns no body.
    /// </summary>
    public async Task<ProfileForumStatsDto?> GetProfileForumStatsAsync(string profileId, int months, CancellationToken cancellationToken)
    {
        var requestUri = $"profiles/{Uri.EscapeDataString(profileId)}/forum-stats?months={months.ToString(CultureInfo.InvariantCulture)}";
        using var response = await SendWithRetryAsync(
            () => new HttpRequestMessage(HttpMethod.Get, requestUri),
            cancellationToken);

        return await response.Content.ReadFromJsonAsync<ProfileForumStatsDto>(CommunityBlogsJsonOptions.Default, cancellationToken);
    }

    /// <summary>
    /// Fetches the exact GitHub counts (merged pull requests, issues opened, issue comments, pull request reviews) for a
    /// platform profile from <paramref name="from"/> to <paramref name="to"/>, both included. Null when the platform
    /// returns no body.
    /// </summary>
    public async Task<ProfileGitHubStatsDto?> GetProfileGitHubStatsAsync(string profileId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var requestUri = $"profiles/{Uri.EscapeDataString(profileId)}/github-stats" +
            $"?from={from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}&to={to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";
        using var response = await SendWithRetryAsync(
            () => new HttpRequestMessage(HttpMethod.Get, requestUri),
            cancellationToken);

        return await response.Content.ReadFromJsonAsync<ProfileGitHubStatsDto>(CommunityBlogsJsonOptions.Default, cancellationToken);
    }

    /// <summary>Fetches one page of blog posts. <paramref name="cursor"/> null fetches the first page.</summary>
    public async Task<PostsResponseDto?> GetBlogPostsAsync(string? cursor, int limit, CancellationToken cancellationToken)
    {
        var requestUri = $"blog-posts?limit={limit.ToString(CultureInfo.InvariantCulture)}";
        if (!string.IsNullOrEmpty(cursor))
        {
            requestUri += $"&cursor={Uri.EscapeDataString(cursor)}";
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        request.Headers.TryAddWithoutValidation("Authorization", _options.CurrentValue.ApiKey);

        using var response = await _http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<PostsResponseDto>(CommunityBlogsJsonOptions.Default, cancellationToken);
    }

    /// <summary>Fetches-and-parses a feed URL without persisting, returning the posts it would produce.</summary>
    public async Task<PostsResponseDto?> PreviewFeedAsync(string feedUrl, string? name, string? github, int limit, CancellationToken cancellationToken)
    {
        using var response = await SendWithRetryAsync(
            () => new HttpRequestMessage(HttpMethod.Post, "blog-posts/preview")
            {
                Content = CreateJsonContent(new { url = feedUrl, name = name ?? string.Empty, github = github ?? string.Empty, limit }),
            },
            cancellationToken);

        return await response.Content.ReadFromJsonAsync<PostsResponseDto>(CommunityBlogsJsonOptions.Default, cancellationToken);
    }

    /// <summary>Looks up whether a feed URL is already listed, has a pending submission, or neither.</summary>
    public async Task<FeedSubmissionStatusResponseDto?> GetFeedSubmissionStatusAsync(string feedUrl, CancellationToken cancellationToken)
    {
        var requestUri = $"feed-submissions/status?url={Uri.EscapeDataString(feedUrl)}";
        using var response = await SendWithRetryAsync(
            () => new HttpRequestMessage(HttpMethod.Get, requestUri),
            cancellationToken);

        return await response.Content.ReadFromJsonAsync<FeedSubmissionStatusResponseDto>(CommunityBlogsJsonOptions.Default, cancellationToken);
    }

    /// <summary>Submits a feed URL for manual review (idempotent).</summary>
    public async Task<FeedSubmissionResponseDto?> SubmitFeedAsync(string feedUrl, string? name, string? github, CancellationToken cancellationToken)
    {
        using var response = await SendWithRetryAsync(
            () => new HttpRequestMessage(HttpMethod.Put, "feed-submissions")
            {
                Content = CreateJsonContent(new { url = feedUrl, name = name ?? string.Empty, github = github ?? string.Empty }),
            },
            cancellationToken);

        return await response.Content.ReadFromJsonAsync<FeedSubmissionResponseDto>(CommunityBlogsJsonOptions.Default, cancellationToken);
    }

    /// <summary>
    /// Builds a JSON request body via <see cref="StringContent"/> rather than <see cref="JsonContent"/>. The
    /// upstream API 500s on a chunked-encoded request body, and <see cref="JsonContent"/> never sets Content-Length (it has
    /// no <c>TryComputeLength</c> override), which forces HTTP/1.1 to fall back to Transfer-Encoding: chunked.
    /// </summary>
    private static StringContent CreateJsonContent<T>(T value) =>
        new(JsonSerializer.Serialize(value, CommunityBlogsJsonOptions.Default), Encoding.UTF8, "application/json");

    /// <summary>
    /// Sends a request, retrying once after a short delay on a 5xx response. The upstream API has been observed to
    /// intermittently return a transient 500 that succeeds on an immediate retry; 4xx responses are not retried
    /// since they indicate a genuine client-side problem (e.g. an invalid feed URL).
    /// </summary>
    private async Task<HttpResponseMessage> SendWithRetryAsync(
        Func<HttpRequestMessage> requestFactory, CancellationToken cancellationToken)
    {
        const int maxAttempts = 3;
        HttpResponseMessage? response = null;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            response?.Dispose();

            using var request = requestFactory();
            request.Headers.TryAddWithoutValidation("Authorization", _options.CurrentValue.ApiKey);

            response = await _http.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode || (int)response.StatusCode < 500 || attempt == maxAttempts)
            {
                break;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(300 * attempt), cancellationToken);
        }

        if (!response!.IsSuccessStatusCode)
        {
            var statusCode = response.StatusCode;
            var errorBody = await response.Content.ReadAsStringAsync(cancellationToken);
            response.Dispose();

            var detail = TryParseErrorDetail(errorBody);
            var message = detail?.Message ?? $"Request to the content platform failed with {(int)statusCode} {statusCode}. Body: {errorBody}";
            throw new CommunityBlogsApiException(statusCode, detail?.Code, message);
        }

        return response;
    }

    private static CommunityBlogsErrorDetail? TryParseErrorDetail(string body)
    {
        try
        {
            return JsonSerializer.Deserialize<CommunityBlogsErrorEnvelope>(body, CommunityBlogsJsonOptions.Default)?.Error;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
