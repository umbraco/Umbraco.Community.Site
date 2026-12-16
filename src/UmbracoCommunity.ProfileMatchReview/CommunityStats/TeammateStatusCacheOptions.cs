namespace UmbracoCommunity.ProfileMatchReview.CommunityStats;

/// <summary>How <see cref="TeammateStatusCache"/> asks the content platform. The defaults are what the site uses.</summary>
public sealed record TeammateStatusCacheOptions
{
    /// <summary>How long an answer is kept.</summary>
    public TimeSpan AnswerLifetime { get; init; } = TimeSpan.FromHours(24);

    /// <summary>How long a failed lookup is remembered (as unknown) before the handle is asked about again.</summary>
    public TimeSpan FailureLifetime { get; init; } = TimeSpan.FromMinutes(15);

    /// <summary>How long one lookup may take before it counts as failed.</summary>
    public TimeSpan LookupTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How long one request waits for missing answers; lookups still running then carry on in the background.</summary>
    public TimeSpan RequestBudget { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>How many lookups run at once, across all requests.</summary>
    public int MaxConcurrentLookups { get; init; } = 4;
}
