using FluentAssertions;
using UmbracoCommunity.Web.Features.YouTube;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.YouTube;

public class YouTubePosterServiceTests
{
    [Fact]
    public void Picks_the_start_folder_named_after_the_site()
    {
        YouTubePosterService.PickStartFolder([(1, "Community"), (2, "Codegarden")], "codegarden").Should().Be(2);
    }

    [Fact]
    public void Falls_back_to_the_first_start_folder()
    {
        YouTubePosterService.PickStartFolder([(1, "Community"), (2, "Codegarden")], "Shared").Should().Be(1);
        YouTubePosterService.PickStartFolder([(3, "Codegarden")], null).Should().Be(3);
    }

    [Fact]
    public void Returns_null_without_start_folders()
    {
        YouTubePosterService.PickStartFolder([], "Codegarden").Should().BeNull();
    }
}
