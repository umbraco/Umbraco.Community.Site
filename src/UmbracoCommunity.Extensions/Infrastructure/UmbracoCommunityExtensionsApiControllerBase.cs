using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Umbraco.Cms.Api.Common.Attributes;
using Umbraco.Cms.Api.Common.Filters;
using Umbraco.Cms.Web.Common.Authorization;
using Umbraco.Cms.Web.Common.Routing;

namespace UmbracoCommunity.Extensions.Infrastructure;

[ApiController]
[BackOfficeRoute("umbracocommunityextensions/api/v{version:apiVersion}")]
[Authorize(Policy = AuthorizationPolicies.SectionAccessContent)]
[MapToApi(Constants.ApiName)]
// Serialise with the backoffice JSON options the OpenAPI document is built with (enums as strings), as the
// extension template does; without this, responses and the generated client disagree.
[JsonOptionsName(Umbraco.Cms.Core.Constants.JsonOptionsNames.BackOffice)]
public class UmbracoCommunityExtensionsApiControllerBase : ControllerBase
{
}
