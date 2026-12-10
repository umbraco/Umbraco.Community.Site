using System.Globalization;
using Umbraco.Forms.Core.Models;
using Umbraco.Forms.Core.Services;
using UmbracoCommunity.FormsEntryLimit.FieldTypes;

namespace UmbracoCommunity.FormsEntryLimit;

public interface IEntryLimitService
{
    EntryLimitStatus GetStatus(Guid formId);

    EntryLimitStatus GetStatus(Form form);
}

public sealed record EntryLimitStatus(bool IsFull, string? Message, Guid? FieldId)
{
    public static readonly EntryLimitStatus Open = new(false, null, null);
}

internal sealed class EntryLimitService(IFormService formService, IRecordService recordService) : IEntryLimitService
{
    private static readonly Guid FieldTypeId = new(Constants.FieldTypeId);

    public EntryLimitStatus GetStatus(Guid formId) =>
        formService.Get(formId) is { } form ? GetStatus(form) : EntryLimitStatus.Open;

    public EntryLimitStatus GetStatus(Form form)
    {
        if (!form.StoreRecordsLocally)
        {
            return EntryLimitStatus.Open;
        }

        var limits = form.AllFields
            .Where(f => f.FieldTypeId == FieldTypeId)
            .Select(f => (Field: f, Maximum: ReadMaximum(f)))
            .Where(x => x.Maximum is not null)
            .ToList();

        if (limits.Count == 0)
        {
            return EntryLimitStatus.Open;
        }

        var (field, maximum) = limits.MinBy(x => x.Maximum);
        if (recordService.GetRecordCount(form) < maximum)
        {
            return EntryLimitStatus.Open;
        }

        var message = ReadSetting(field, nameof(EntryLimitField.FullMessage));
        return new EntryLimitStatus(
            true,
            string.IsNullOrWhiteSpace(message) ? Constants.DefaultFullMessage : message.Trim(),
            field.Id);
    }

    internal static int? ReadMaximum(Field field) =>
        int.TryParse(ReadSetting(field, nameof(EntryLimitField.MaximumEntries)), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value >= 0
            ? value
            : null;

    private static string? ReadSetting(Field field, string key) =>
        field.Settings?.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase)).Value;
}
