using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Umbraco.Cms.Core.Security;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Models;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

public class ProfileAccessServiceTests
{
    private const string Handle = "octocat";

    private static readonly CommunityProfile HiddenProfile = new(
        Handle: Handle,
        PlatformId: null,
        Identity: new ProfileIdentity(
            DisplayName: "The Octocat",
            Headline: null,
            Bio: null,
            AvatarUrl: "https://github.com/octocat.png",
            Location: null,
            Pronouns: null,
            IsMvp: false,
            MvpYears: [],
            GitHubHandle: Handle,
            YouTubeChannelUrl: null,
            SocialLinks: [],
            HasCustomAvatar: false),
        BlogPosts: [],
        Videos: [],
        ForumPosts: [],
        Packages: [],
        Talks: [],
        Badges: [],
        SocialPosts: [],
        Meetups: []);

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, true, true, true)]
    [InlineData(true, false, false, true)]
    [InlineData(true, false, true, true)]
    [InlineData(true, true, false, true)]
    [InlineData(true, true, true, true)]
    public void CanSeeEnrichedSections_follows_the_decision_table(
        bool openToAll, bool isOwnProfile, bool isInEarlyAccess, bool expected)
    {
        Assert.Equal(expected, ProfileAccessService.CanSeeEnrichedSections(openToAll, isOwnProfile, isInEarlyAccess));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public void MemberArea_is_open_with_sign_in_switched_on_or_early_access(
        bool signInEnabled, bool isInEarlyAccess, bool expected)
    {
        Assert.Equal(expected, UmbracoCommunity.Web.Features.Members.MemberAreaAccess.IsOpen(signInEnabled, isInEarlyAccess));
    }

    [Fact]
    public void Early_access_group_name_matches_the_backoffice_group()
    {
        Assert.Equal("Early access", ProfileAccessService.EarlyAccessGroupName);
    }

    [Theory]
    [InlineData("octocat")]
    [InlineData("OctoCat")]
    public async Task The_owner_gets_a_preview_of_their_hidden_profile(string signedInHandle)
    {
        var (service, provider) = CreateService(signedInHandle);

        var viewable = await service.GetViewableProfileAsync(Handle);

        Assert.Same(HiddenProfile, viewable.Profile);
        Assert.True(viewable.IsHiddenPreview);
        provider.Verify(p => p.GetProfileAsync(Handle, true, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("hubot")]
    public async Task Anyone_else_gets_nothing_for_a_hidden_profile(string? signedInHandle)
    {
        var (service, provider) = CreateService(signedInHandle);

        var viewable = await service.GetViewableProfileAsync(Handle);

        Assert.Equal(ViewableProfile.None, viewable);
        provider.Verify(p => p.GetProfileAsync(It.IsAny<string>(), true, It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task A_visible_profile_is_not_a_preview_even_for_its_owner()
    {
        var provider = new Mock<IProfileDataProvider>();
        provider
            .Setup(p => p.GetProfileAsync(Handle, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(HiddenProfile);
        var service = new ProfileAccessService(MemberManagerFor(Handle).Object, provider.Object, NullLogger<ProfileAccessService>.Instance);

        var viewable = await service.GetViewableProfileAsync(Handle);

        Assert.Same(HiddenProfile, viewable.Profile);
        Assert.False(viewable.IsHiddenPreview);
    }

    [Fact]
    public async Task A_failing_member_lookup_is_treated_as_anonymous()
    {
        var memberManager = new Mock<IMemberManager>();
        memberManager.Setup(m => m.IsLoggedIn()).Returns(true);
        memberManager.Setup(m => m.GetCurrentMemberAsync()).ThrowsAsync(new InvalidOperationException());
        var provider = HiddenProfileProvider();
        var service = new ProfileAccessService(memberManager.Object, provider.Object, NullLogger<ProfileAccessService>.Instance);

        var viewable = await service.GetViewableProfileAsync(Handle);

        Assert.Equal(ViewableProfile.None, viewable);
    }

    [Theory]
    [InlineData(new[] { "Community Members", "Early access" }, true)]
    [InlineData(new[] { "Community Members", "early ACCESS" }, true)]
    [InlineData(new[] { "Community Members" }, false)]
    public async Task Early_access_is_read_from_the_member_groups_of_an_external_member(string[] groups, bool expected)
    {
        // External-only members have a GUID identity Id, which IsMemberAuthorizedAsync can't
        // handle (it int.Parse()s the Id), so membership must come from GetRolesAsync.
        var member = new MemberIdentityUser { Id = Guid.NewGuid().ToString(), UserName = Handle, IsExternalOnly = true };
        var memberManager = new Mock<IMemberManager>();
        memberManager.Setup(m => m.IsLoggedIn()).Returns(true);
        memberManager.Setup(m => m.GetCurrentMemberAsync()).ReturnsAsync(member);
        memberManager.Setup(m => m.GetRolesAsync(member)).ReturnsAsync(groups);
        var service = new ProfileAccessService(memberManager.Object, HiddenProfileProvider().Object, NullLogger<ProfileAccessService>.Instance);

        var isInEarlyAccess = await service.IsCurrentMemberInEarlyAccessAsync();

        Assert.Equal(expected, isInEarlyAccess);
        memberManager.Verify(
            m => m.IsMemberAuthorizedAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<IEnumerable<string>>(), It.IsAny<IEnumerable<int>>()),
            Times.Never);
    }

    [Fact]
    public async Task Nobody_signed_in_is_not_in_early_access()
    {
        var service = new ProfileAccessService(MemberManagerFor(null).Object, HiddenProfileProvider().Object, NullLogger<ProfileAccessService>.Instance);

        var isInEarlyAccess = await service.IsCurrentMemberInEarlyAccessAsync();

        Assert.False(isInEarlyAccess);
    }

    [Theory]
    [InlineData(Handle, true)]
    [InlineData(null, false)]
    public async Task Every_signed_in_member_gets_the_profile_tools_not_only_early_access(string? signedInHandle, bool expected)
    {
        // MemberManagerFor gives the member no groups at all, so this is a member outside Early access.
        var (service, _) = CreateService(signedInHandle);

        Assert.Equal(expected, await service.CanChooseProfileDisplayAsync());
        Assert.Equal(expected, await service.CanAddActivityAsync());
        Assert.Equal(expected, await service.CanMatchLinksAsync());
    }

    [Fact]
    public async Task A_DevRel_member_gets_nothing_for_someone_elses_hidden_profile()
    {
        var provider = HiddenProfileProvider();
        var service = new ProfileAccessService(DevRelMemberManager().Object, provider.Object, NullLogger<ProfileAccessService>.Instance);

        var viewable = await service.GetViewableProfileAsync(Handle);

        Assert.Equal(ViewableProfile.None, viewable);
        provider.Verify(p => p.GetProfileAsync(It.IsAny<string>(), true, It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task A_DevRel_member_does_not_see_the_enriched_sections_on_someone_elses_profile()
    {
        var service = new ProfileAccessService(DevRelMemberManager().Object, HiddenProfileProvider().Object, NullLogger<ProfileAccessService>.Instance);

        var access = await service.ResolveAsync(openToAll: false, Handle);

        Assert.Equal(EnrichedSectionsAccess.None, access);
    }

    private static (ProfileAccessService Service, Mock<IProfileDataProvider> Provider) CreateService(string? signedInHandle)
    {
        var provider = HiddenProfileProvider();
        var service = new ProfileAccessService(
            MemberManagerFor(signedInHandle).Object,
            provider.Object,
            NullLogger<ProfileAccessService>.Instance);
        return (service, provider);
    }

    // A provider holding one hidden profile: returned only when hidden profiles are requested.
    private static Mock<IProfileDataProvider> HiddenProfileProvider()
    {
        var provider = new Mock<IProfileDataProvider>();
        provider
            .Setup(p => p.GetProfileAsync(Handle, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CommunityProfile?)null);
        provider
            .Setup(p => p.GetProfileAsync(Handle, true, It.IsAny<CancellationToken>()))
            .ReturnsAsync(HiddenProfile);
        return provider;
    }

    // A signed-in member who is in the DevRel group (and early access), looking at someone else's profile.
    private static Mock<IMemberManager> DevRelMemberManager()
    {
        var member = new MemberIdentityUser { Id = Guid.NewGuid().ToString(), UserName = "hubot", IsExternalOnly = true };
        var memberManager = new Mock<IMemberManager>();
        memberManager.Setup(m => m.IsLoggedIn()).Returns(true);
        memberManager.Setup(m => m.GetCurrentMemberAsync()).ReturnsAsync(member);
        memberManager.Setup(m => m.GetRolesAsync(member)).ReturnsAsync(["Community Members", "DevRel", ProfileAccessService.EarlyAccessGroupName]);
        return memberManager;
    }

    private static Mock<IMemberManager> MemberManagerFor(string? signedInHandle)
    {
        var memberManager = new Mock<IMemberManager>();
        memberManager.Setup(m => m.IsLoggedIn()).Returns(signedInHandle != null);
        memberManager
            .Setup(m => m.GetCurrentMemberAsync())
            .ReturnsAsync(signedInHandle != null ? new MemberIdentityUser { UserName = signedInHandle } : null);
        return memberManager;
    }
}
