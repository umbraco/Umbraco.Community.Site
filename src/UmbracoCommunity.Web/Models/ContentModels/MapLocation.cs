namespace UmbracoCommunity.Web.Models.PublishedModels
{
    public partial class MapLocation
    {
        private static readonly Dictionary<string, string> CategoryLabels = new(StringComparer.OrdinalIgnoreCase)
        {
            ["main-venue"] = "Main venue",
            ["venue"] = "Venue",
            ["food"] = "Food & drinks",
            ["social"] = "Social",
            ["hotel"] = "Hotel",
            ["transport"] = "Transport",
            ["parking"] = "Parking",
            ["other"] = "Other",
        };

        /// <summary>Matches the item names in the *Dropdown - map location categories* data type.</summary>
        public string? CategoryLabel =>
            !string.IsNullOrWhiteSpace(Category) && CategoryLabels.TryGetValue(Category, out var label) ? label : null;

        public string ResolvedCategory =>
            CategoryLabel is null ? "other" : Category!.Trim().ToLowerInvariant();

        public string ResolvedCategoryLabel => CategoryLabel ?? CategoryLabels["other"];

        internal int CategoryOrder => CategoryLabels.Keys.ToList().IndexOf(ResolvedCategory);
    }
}
