using UmbracoCommunity.Web.Utilities;

namespace UmbracoCommunity.Web.Models.PublishedModels
{
    public partial class MapBlock
    {
        public const string DefaultListHeading = "Places";

        public string IdHash { get; } = "map-" + StringUtilities.RandomString(5);

        public IReadOnlyList<MapLocation> Items =>
            _items ??= Locations?
                .Select(block => block.Content)
                .OfType<MapLocation>()
                .Where(location => location.Point is not null && !string.IsNullOrWhiteSpace(location.LocationName))
                .ToList()
            ?? [];

        private List<MapLocation>? _items;

        public string ResolvedListHeading =>
            string.IsNullOrWhiteSpace(ListHeading) ? DefaultListHeading : ListHeading.Trim();

        public static bool IsTall(SettingsMapBlock? settings) =>
            string.Equals(settings?.MapHeight, "tall", StringComparison.OrdinalIgnoreCase);
    }
}
