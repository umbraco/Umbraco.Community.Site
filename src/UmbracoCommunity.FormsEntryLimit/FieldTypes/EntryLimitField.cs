using Umbraco.Forms.Core;
using Umbraco.Forms.Core.Attributes;
using Umbraco.Forms.Core.Enums;

namespace UmbracoCommunity.FormsEntryLimit.FieldTypes;

/// <summary>
/// A hidden field that closes its form once the form has the set number of stored entries.
/// The limit itself is enforced by <see cref="EntryLimitService"/> and <see cref="EntryLimitValidationHandler"/>.
/// </summary>
public class EntryLimitField : FieldType
{
    public EntryLimitField()
    {
        Id = new Guid(Constants.FieldTypeId);
        Name = "Entry limit";
        Alias = Constants.FieldTypeAlias;
        Description = "Closes the form once it has this many entries. Needs \"Store records locally\" on.";
        Icon = "icon-lock";
        DataType = FieldDataType.String;
        FieldTypeViewName = "FieldType.EntryLimit.cshtml";
        PreviewView = "Forms.FieldPreview.HiddenField";
        Category = "Common";
        SortOrder = 150;
        HideLabel = true;
        RenderInputType = RenderInputType.Custom;
        SupportsMandatory = false;
        SupportsRegex = false;
    }

    [Setting(
        "Maximum entries",
        Description = "The form closes once it has this many entries. Raise it, or delete entries, to open it again.",
        View = "Umb.PropertyEditorUi.Integer",
        DisplayOrder = 10)]
    public virtual string MaximumEntries { get; set; } = string.Empty;

    [Setting(
        "Message when full",
        Description = "Shown instead of the form once it's full, and to anyone who submits after that.",
        View = "Umb.PropertyEditorUi.TextArea",
        DisplayOrder = 20)]
    public virtual string FullMessage { get; set; } = string.Empty;

    public override bool StoresData => false;
}
