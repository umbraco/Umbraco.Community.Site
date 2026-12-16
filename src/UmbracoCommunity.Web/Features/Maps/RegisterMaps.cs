using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.DependencyInjection;
using Umbraco.Cms.Core.Composing;
using Umbraco.Cms.Core.DependencyInjection;

namespace UmbracoCommunity.Web.Features.Maps;

public sealed class RegisterMaps : IComposer
{
    public void Compose(IUmbracoBuilder builder)
    {
        builder.Services.PostConfigure<StaticFileOptions>(options =>
        {
            FileExtensionContentTypeProvider provider = options.ContentTypeProvider as FileExtensionContentTypeProvider
                ?? new FileExtensionContentTypeProvider();
            provider.Mappings[".pmtiles"] = "application/vnd.pmtiles";
            provider.Mappings[".pbf"] = "application/x-protobuf";
            options.ContentTypeProvider = provider;
        });
    }
}
