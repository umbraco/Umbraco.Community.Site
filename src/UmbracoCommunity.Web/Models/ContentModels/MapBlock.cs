using System.Globalization;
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

        /// <summary>Places grouped by category in dropdown order, numbered as listed so map pins can match.</summary>
        public IReadOnlyList<MapPlaceGroup> Groups => _groups ??= BuildGroups();

        private List<MapPlaceGroup>? _groups;

        private List<MapPlaceGroup> BuildGroups()
        {
            var used = new HashSet<string>(StringComparer.Ordinal);
            var number = 0;
            return Items
                .GroupBy(location => location.ResolvedCategory)
                .OrderBy(group => group.First().CategoryOrder)
                .Select(group => new MapPlaceGroup(
                    group.Key,
                    group.First().ResolvedCategoryLabel,
                    group.Select(location => new MapPlace(location, ++number, UniqueSlug(location.LocationName, used))).ToList()))
                .ToList();
        }

        internal static string UniqueSlug(string? name, HashSet<string> used)
        {
            var slug = ToSlug(name);
            if (slug.Length == 0) slug = "place";
            var unique = slug;
            for (var i = 2; !used.Add(unique); i++) unique = $"{slug}-{i}";
            return unique;
        }

        public static string ToSlug(string? value) =>
            PersonaPickerBlock.ToSlug(value?
                .Replace("æ", "ae").Replace("Æ", "Ae")
                .Replace("ø", "oe").Replace("Ø", "Oe")
                .Replace("å", "aa").Replace("Å", "Aa"));

        public static string Pad(int number) => number.ToString("00", CultureInfo.InvariantCulture);

        public static bool IsTall(SettingsMapBlock? settings) =>
            string.Equals(settings?.MapHeight, "tall", StringComparison.OrdinalIgnoreCase);
    }

    public sealed record MapPlace(MapLocation Location, int Number, string Slug);

    public sealed record MapPlaceGroup(string Category, string Label, IReadOnlyList<MapPlace> Places);
}
