using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core.Events;
using Umbraco.Forms.Core.Services.Notifications;

namespace UmbracoCommunity.FormsEntryLimit;

/// <summary>Refuses a submission to a form that filled up after the visitor opened it.</summary>
internal sealed class EntryLimitValidationHandler(IEntryLimitService entryLimitService, ILogger<EntryLimitValidationHandler> logger)
    : INotificationHandler<FormValidateNotification>
{
    public void Handle(FormValidateNotification notification)
    {
        EntryLimitStatus status = entryLimitService.GetStatus(notification.Form);
        if (!status.IsFull)
        {
            return;
        }

        notification.ModelState.AddModelError(status.FieldId!.Value.ToString(), status.Message!);
        logger.LogInformation("Refused a submission to the full form '{FormName}' ({FormId}).", notification.Form.Name, notification.Form.Id);
    }
}
