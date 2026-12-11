namespace UmbracoCommunity.Web.Features.Profiles.LinkPreviews;

/// <summary>A member's link whose page is due another look, see <see cref="LinkPreviewRecheckJob"/>.</summary>
public sealed record FeedToRecheck(int Id, string Url);
