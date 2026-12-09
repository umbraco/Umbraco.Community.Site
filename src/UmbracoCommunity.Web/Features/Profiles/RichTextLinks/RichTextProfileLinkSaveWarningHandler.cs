using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core.Events;
using Umbraco.Cms.Core.Notifications;

namespace UmbracoCommunity.Web.Features.Profiles.RichTextLinks;

/// <summary>
/// Warns an editor, when they save a page, about profile links in it that will show as plain text, naming them as
/// written (<see cref="RichTextProfileLinkCheck"/>). It never stops the save. Save and publish saves first, so this
/// covers it too, once.
/// </summary>
/// <remarks>
/// The check uses scoped services (the profile database), so it runs in its own scope. A failure is logged and the
/// save goes ahead without a warning.
/// </remarks>
internal sealed class RichTextProfileLinkSaveWarningHandler(
    IServiceScopeFactory scopeFactory,
    ILogger<RichTextProfileLinkSaveWarningHandler> logger) : INotificationAsyncHandler<ContentSavingNotification>
{
    public async Task HandleAsync(ContentSavingNotification notification, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var check = scope.ServiceProvider.GetRequiredService<RichTextProfileLinkCheck>();
            foreach (var content in notification.SavedEntities)
            {
                if (await check.CheckAsync(content, cancellationToken) is { } warning)
                {
                    notification.Messages.Add(new EventMessage(warning.Title, warning.Detail, EventMessageType.Warning));
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not check the profile links in a page being saved; saving without a warning");
        }
    }
}
