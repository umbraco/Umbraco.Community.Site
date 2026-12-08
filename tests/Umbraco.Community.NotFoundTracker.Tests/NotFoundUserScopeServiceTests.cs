using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Models.Membership;
using Umbraco.Cms.Core.Security;
using Umbraco.Cms.Core.Services;
using Umbraco.Community.NotFoundTracker.Services;

namespace Umbraco.Community.NotFoundTracker.Tests;

public class NotFoundUserScopeServiceTests
{
    [Fact]
    public async Task Full_access_when_start_nodes_include_root()
    {
        var user = MockUser(startNodes: new[] { -1 });
        var sut = Build(user, domains: Array.Empty<IDomain>());

        var scope = await sut.GetCurrentScopeAsync();

        Assert.True(scope.HasFullAccess);
        Assert.Empty(scope.AccessibleHostnames);
        Assert.True(scope.CanAccessHostname("any-host.example"));
    }

    [Fact]
    public async Task No_user_returns_empty_scope_without_full_access()
    {
        var sut = Build(currentUser: null, domains: Array.Empty<IDomain>());

        var scope = await sut.GetCurrentScopeAsync();

        Assert.False(scope.HasFullAccess);
        Assert.Empty(scope.AccessibleHostnames);
        Assert.False(scope.CanAccessHostname("any"));
    }

    [Fact]
    public async Task Single_start_node_collects_its_domains()
    {
        var user = MockUser(startNodes: new[] { 100 });
        var domains = new[]
        {
            MockDomain("site-a.example", contentId: 100),
            MockDomain("site-b.example", contentId: 200),  // not accessible
        };
        var sut = Build(user, domains);

        var scope = await sut.GetCurrentScopeAsync();

        Assert.False(scope.HasFullAccess);
        Assert.Equivalent(new[] { "site-a.example" }, scope.AccessibleHostnames, strict: true);
        Assert.True(scope.CanAccessHostname("site-a.example"));
        Assert.False(scope.CanAccessHostname("site-b.example"));
    }

    [Fact]
    public async Task Hostnames_are_lowercased_in_the_scope()
    {
        var user = MockUser(startNodes: new[] { 100 });
        var domains = new[] { MockDomain("Site-A.Example", contentId: 100) };
        var sut = Build(user, domains);

        var scope = await sut.GetCurrentScopeAsync();

        Assert.Contains("site-a.example", scope.AccessibleHostnames);
        Assert.True(scope.CanAccessHostname("site-a.example"));
    }

    [Fact]
    public async Task Multiple_start_nodes_union_their_hostnames()
    {
        var user = MockUser(startNodes: new[] { 100, 200 });
        var domains = new[]
        {
            MockDomain("a.example", contentId: 100),
            MockDomain("b.example", contentId: 200),
            MockDomain("c.example", contentId: 300),  // not in start nodes
        };
        var sut = Build(user, domains);

        var scope = await sut.GetCurrentScopeAsync();

        Assert.Equivalent(new[] { "a.example", "b.example" }, scope.AccessibleHostnames, strict: true);
    }

    [Fact]
    public async Task Wildcard_domain_without_name_is_ignored()
    {
        var user = MockUser(startNodes: new[] { 100 });
        var domains = new[]
        {
            MockDomain(null, contentId: 100),               // wildcard — no hostname to expose
            MockDomain("a.example", contentId: 100),
        };
        var sut = Build(user, domains);

        var scope = await sut.GetCurrentScopeAsync();

        Assert.Equivalent(new[] { "a.example" }, scope.AccessibleHostnames, strict: true);
    }

    private static IUser MockUser(int[] startNodes)
    {
        var user = new Mock<IUser>();
        user.Setup(u => u.StartContentIds).Returns(startNodes);
        return user.Object;
    }

    private static IDomain MockDomain(string? name, int contentId)
    {
        var d = new Mock<IDomain>();
        d.Setup(x => x.DomainName).Returns(name!);
        d.Setup(x => x.RootContentId).Returns(contentId);
        return d.Object;
    }

    private static NotFoundUserScopeService Build(IUser? currentUser, IEnumerable<IDomain> domains)
    {
        var security = new Mock<IBackOfficeSecurityAccessor>();
        var backOfficeSecurity = new Mock<IBackOfficeSecurity>();
        backOfficeSecurity.Setup(b => b.CurrentUser).Returns(currentUser);
        security.Setup(s => s.BackOfficeSecurity).Returns(backOfficeSecurity.Object);

        var domainService = new Mock<IDomainService>();
        domainService.Setup(d => d.GetAllAsync(It.IsAny<bool>())).ReturnsAsync(domains);

        return new NotFoundUserScopeService(
            security.Object,
            domainService.Object,
            NullLogger<NotFoundUserScopeService>.Instance);
    }
}
