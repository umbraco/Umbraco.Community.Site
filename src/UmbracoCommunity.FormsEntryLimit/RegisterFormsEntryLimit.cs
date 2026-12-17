using Microsoft.Extensions.DependencyInjection;
using Umbraco.Cms.Core.Composing;
using Umbraco.Cms.Core.DependencyInjection;
using Umbraco.Forms.Core.Providers.Extensions;
using Umbraco.Forms.Core.Services.Notifications;
using UmbracoCommunity.FormsEntryLimit.FieldTypes;

namespace UmbracoCommunity.FormsEntryLimit;

public sealed class RegisterFormsEntryLimit : IComposer
{
    public void Compose(IUmbracoBuilder builder)
    {
        builder.Services.AddSingleton<IEntryLimitService, EntryLimitService>();
        builder.AddNotificationHandler<FormValidateNotification, EntryLimitValidationHandler>();
        builder.FormsFields().Add<EntryLimitField>();
    }
}
