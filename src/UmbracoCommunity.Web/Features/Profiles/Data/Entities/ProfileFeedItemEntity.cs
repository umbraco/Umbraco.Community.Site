namespace UmbracoCommunity.Web.Features.Profiles.Data.Entities;

/// <summary>
/// One item of a member's activity, copied from their profile timeline by <c>ProfileFeedJob</c>: for the community
/// activity feed (see <c>ProfileFeedService</c>) when <see cref="InFeed"/>, and for the profile directory's order (when
/// each member was last active, <c>ProfileRecencyService</c>) always. One row per member and activity id. Nothing decides
/// visibility here: who and what may be shown is checked when the rows are read.
/// </summary>
public class ProfileFeedItemEntity
{
    public const int MaxActivityIdLength = ProfileDisplay.MaxActivityIdLength;
    public const int MaxGroupLength = 50;
    public const int MaxIconKeyLength = 50;
    public const int MaxTitleLength = 500;
    public const int MaxUrlLength = 2048;
    public const int MaxMetaLength = 200;

    public int Id { get; set; }

    /// <summary>The Umbraco member's key (<see cref="MemberProfileEntity.MemberKey"/>).</summary>
    public Guid MemberKey { get; set; }

    /// <summary>The item's activity id, as the profile's hidden and pinned items refer to it.</summary>
    public string ActivityId { get; set; } = string.Empty;

    /// <summary>The activity section it is in (see <see cref="Models.PlatformActivityGroups"/>).</summary>
    public string Group { get; set; } = string.Empty;

    /// <summary>The icon it is drawn with (see <c>ProfileTimelineEntry.IconKey</c>).</summary>
    public string IconKey { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    /// <summary>Where it links to. Null for an item without a page, such as a Codegarden attended.</summary>
    public string? Url { get; set; }

    /// <summary>The timeline's short line of context, e.g. the repository of a pull request.</summary>
    public string? Meta { get; set; }

    /// <summary>A picture the member attached themselves, already served from this site. Null for the rest.</summary>
    public string? ImageUrl { get; set; }

    /// <summary>
    /// A picture the activity itself comes with (a video's thumbnail), at its address on its own site. Never shown as is:
    /// only our stored copy (<c>ProfileTimelineImageStore</c>) is, once there is one.
    /// </summary>
    public string? PreviewSourceUrl { get; set; }

    /// <summary>When it happened (UTC), as on the timeline.</summary>
    public DateTime DateUtc { get; set; }

    /// <summary>
    /// True when the community activity feed shows it (its highlights); false for issues and routine package releases,
    /// kept only so the profile directory can order members by any activity.
    /// </summary>
    public bool InFeed { get; set; } = true;

    /// <summary>When the job first found it.</summary>
    public DateTime FirstSeenUtc { get; set; }

    /// <summary>When the job last changed it.</summary>
    public DateTime UpdatedUtc { get; set; }
}
