using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using UmbracoCommunity.Web.Features.Profiles.Controllers;
using UmbracoCommunity.Web.Features.SeasonCards.Controllers;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

public class MemberApiAntiforgeryTests
{
    [Theory]
    [InlineData(typeof(ProfileApiController))]
    [InlineData(typeof(MemberFeedsApiController))]
    [InlineData(typeof(ProfileDisplayApiController))]
    [InlineData(typeof(ProfileActivityEntryApiController))]
    [InlineData(typeof(ProfileLinkMatchingApiController))]
    [InlineData(typeof(ProfileBadgesApiController))]
    [InlineData(typeof(AccountDeletionApiController))]
    [InlineData(typeof(SeasonCardApiController))]
    public void Member_api_controllers_validate_antiforgery_tokens(Type controllerType)
    {
        Assert.NotNull(controllerType.GetCustomAttribute<AutoValidateAntiforgeryTokenAttribute>());
    }

    [Theory]
    [InlineData(typeof(ProfileApiController))]
    [InlineData(typeof(MemberFeedsApiController))]
    [InlineData(typeof(ProfileDisplayApiController))]
    [InlineData(typeof(ProfileActivityEntryApiController))]
    [InlineData(typeof(ProfileLinkMatchingApiController))]
    [InlineData(typeof(ProfileBadgesApiController))]
    [InlineData(typeof(AccountDeletionApiController))]
    [InlineData(typeof(SeasonCardApiController))]
    public void No_member_api_action_opts_out_of_antiforgery_validation(Type controllerType)
    {
        Assert.DoesNotContain(
            controllerType.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly),
            m => m.GetCustomAttribute<IgnoreAntiforgeryTokenAttribute>() != null);
    }
}
