using UmbracoCommunity.Web.Features.YouTube;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.YouTube;

public class YouTubePosterServiceTests
{
    [Fact]
    public void Picks_the_start_folder_named_after_the_site()
    {
        Assert.Equal(2, YouTubePosterService.PickStartFolder([(1, "Community"), (2, "Codegarden")], "codegarden"));
    }

    [Fact]
    public void Falls_back_to_the_first_start_folder()
    {
        Assert.Equal(1, YouTubePosterService.PickStartFolder([(1, "Community"), (2, "Codegarden")], "Shared"));
        Assert.Equal(3, YouTubePosterService.PickStartFolder([(3, "Codegarden")], null));
    }

    [Fact]
    public void Returns_null_without_start_folders()
    {
        Assert.Null(YouTubePosterService.PickStartFolder([], "Codegarden"));
    }
}
