using System.Globalization;
using UmbracoCommunity.Web.Utilities;

namespace UmbracoCommunity.Web.Models.PublishedModels
{
    public partial class GroupedListBlock
    {
        public string IdHash { get; } = "gl-" + StringUtilities.RandomString(5);

        public IReadOnlyList<(GroupedListGroup Group, IReadOnlyList<GroupedListItem> Rows)> Items =>
            _items ??= Groups?
                .Select(block => block.Content).OfType<GroupedListGroup>()
                .Select(group => (group, (IReadOnlyList<GroupedListItem>)group.Rows))
                .Where(entry => entry.Item2.Count > 0)
                .ToList()
            ?? [];

        private List<(GroupedListGroup, IReadOnlyList<GroupedListItem>)>? _items;

        public int RowCount => Items.Sum(entry => entry.Rows.Count);

        public string? ResolvedHighlightNumber =>
            !string.IsNullOrWhiteSpace(HighlightNumber) ? HighlightNumber.Trim()
            : !string.IsNullOrWhiteSpace(HighlightLabel) ? RowCount.ToString(CultureInfo.InvariantCulture)
            : null;

        public static bool IsNumbered(SettingsGroupedListBlock? settings) =>
            settings?.Numbering is "continuous" or "per-group";

        public IReadOnlyList<(GroupedListGroup Group, IReadOnlyList<GroupedListItem> Rows, int Start)> NumberedGroups(SettingsGroupedListBlock? settings)
        {
            var continuous = settings?.Numbering == "continuous";
            var next = 1;
            var groups = new List<(GroupedListGroup, IReadOnlyList<GroupedListItem>, int)>();
            foreach (var (group, rows) in Items)
            {
                var start = continuous ? next : 1;
                groups.Add((group, rows, start));
                next = start + rows.Count;
            }
            return groups;
        }

        public static string Pad(int number) => number.ToString("00", CultureInfo.InvariantCulture);
    }

    public partial class GroupedListGroup
    {
        public IReadOnlyList<GroupedListItem> Rows =>
            Items?.Select(block => block.Content).OfType<GroupedListItem>()
                .Where(row => !string.IsNullOrWhiteSpace(row.ItemTitle))
                .ToList()
            ?? [];
    }
}
