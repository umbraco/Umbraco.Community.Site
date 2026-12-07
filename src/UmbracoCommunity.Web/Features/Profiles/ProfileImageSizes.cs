namespace UmbracoCommunity.Web.Features.Profiles;

/// <summary>
/// The sizes profile and activity-feed pictures are resized to for display (see <see cref="Services.IMediaImageResizer"/>),
/// about twice the largest size the CSS shows them at, for high-density screens. The stored copies stay full size.
/// </summary>
public static class ProfileImageSizes
{
    /// <summary>
    /// A timeline card's picture (<c>profile-timeline.css</c>): a 16:9 column 7.5rem × 16 / 9 ≈ 213px wide from <c>--sm</c>,
    /// the full card width (up to about 360px on a phone) below it. Also the add-activity editor's pictures, which show
    /// as the same cards (and a 10rem preview).
    /// </summary>
    public const int TimelineCardWidth = 720;

    /// <summary>
    /// The blurred, enlarged copy behind a card picture that is shown whole (<c>is-contained</c>): blurred by 16px, so a
    /// small picture is enough.
    /// </summary>
    public const int TimelineCardBackdropWidth = 160;

    /// <summary>
    /// A pinned item's picture (<c>community-profile.css</c>, <c>.community-profile__highlight-media</c>): grid columns of at
    /// least 220px sharing the 1360px page width (about 400px with three pins), at most 18rem beside the text with one or
    /// two pins, and the full width on a phone.
    /// </summary>
    public const int HighlightWidth = 800;

    /// <summary>The community activity block's picture (<c>community-activity-block.css</c>): 96 × 64px, cropped to cover.</summary>
    public const int ActivityFeedPictureWidth = 192;

    /// <inheritdoc cref="ActivityFeedPictureWidth"/>
    public const int ActivityFeedPictureHeight = 128;
}
