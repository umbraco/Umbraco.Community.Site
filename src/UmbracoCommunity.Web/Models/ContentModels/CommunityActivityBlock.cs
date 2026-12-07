using UmbracoCommunity.Web.Utilities;

namespace UmbracoCommunity.Web.Models.PublishedModels
{
    public partial class CommunityActivityBlock
    {
        public string IdHash { get; } = "community-activity-" + StringUtilities.RandomString(5);
    }
}
