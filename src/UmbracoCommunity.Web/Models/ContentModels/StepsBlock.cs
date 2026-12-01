using System.Globalization;
using UmbracoCommunity.Web.Utilities;

namespace UmbracoCommunity.Web.Models.PublishedModels
{
    public partial class StepsBlock
    {
        public const int MaxSteps = 6;

        public string IdHash { get; } = "steps-" + StringUtilities.RandomString(5);

        public IReadOnlyList<(StepItem Step, SettingsStepItem? Settings)> Items =>
            _items ??= Steps?
                .Where(block => block.Content is StepItem step && !string.IsNullOrWhiteSpace(step.StepTitle))
                .Select(block => ((StepItem)block.Content, block.Settings as SettingsStepItem))
                .Take(MaxSteps)
                .ToList()
            ?? [];

        private List<(StepItem, SettingsStepItem?)>? _items;

        public static bool ShowsNumbers(SettingsStepsBlock? settings) =>
            !string.Equals(settings?.Markers, "none", StringComparison.OrdinalIgnoreCase);
    }

    public partial class StepItem
    {
        public bool HasDate => Date != default;

        public string? ResolvedLabel =>
            !string.IsNullOrWhiteSpace(Label) ? Label.Trim()
            : HasDate ? Date.ToString("d MMMM yyyy", CultureInfo.CurrentCulture)
            : null;
    }
}
