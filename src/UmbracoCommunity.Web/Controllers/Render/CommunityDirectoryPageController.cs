using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewEngines;
using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core.Web;
using Umbraco.Cms.Web.Common.Controllers;
using UmbracoCommunity.Web.Features.Profiles.ProfileDirectory;
using UmbracoCommunity.Web.ViewModelBuilders.Pages;

namespace UmbracoCommunity.Web.Controllers.Render;

/// <summary>
/// The profile directory: the tenant's visible profiles, searched and filtered from a GET form, so it works without
/// JavaScript (see <see cref="ProfileDirectoryService"/>).
/// </summary>
public class CommunityDirectoryPageController : RenderController
{
    private readonly CommunityDirectoryPageViewModelBuilder _builder;

    public CommunityDirectoryPageController(
        ILogger<CommunityDirectoryPageController> logger,
        ICompositeViewEngine compositeViewEngine,
        IUmbracoContextAccessor umbracoContextAccessor,
        CommunityDirectoryPageViewModelBuilder builder)
        : base(logger, compositeViewEngine, umbracoContextAccessor)
    {
        _builder = builder;
    }

    [NonAction]
    public sealed override IActionResult Index() => throw new NotImplementedException();

    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var currentPage = CurrentPage ?? throw new InvalidOperationException($"Cannot build view model as {nameof(CurrentPage)} is null.");
        var query = ProfileDirectoryQuery.Parse(
            Request.Query[ProfileDirectoryQuery.SearchKey].FirstOrDefault(),
            Request.Query[ProfileDirectoryQuery.MvpKey].FirstOrDefault(),
            Request.Query[ProfileDirectoryQuery.PageKey].FirstOrDefault());

        var viewModel = await _builder.BuildAsync(currentPage, query, Request.Path.Value ?? "/", cancellationToken);
        return CurrentTemplate(viewModel);
    }
}
