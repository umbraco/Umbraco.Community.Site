using UmbracoCommunity.Web.Services;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Services;

public class PublishedContentIndexFieldsTests
{
    [Fact]
    public void Field_NamesPropertyFieldsByKind()
    {
        Assert.Equal("Field_metaTitle_texts", PublishedContentIndexFields.Field("metaTitle"));
        Assert.Equal("Field_contentBlocks_textsr2", PublishedContentIndexFields.Field("contentBlocks", PublishedContentIndexFields.TextsR2));
    }

    [Fact]
    public void SystemFields_MatchTheIndexSchema()
    {
        Assert.Equal("Field_Umb_Name_textsr1", PublishedContentIndexFields.Name);
        Assert.Equal("Field_Umb_Id_keywords", PublishedContentIndexFields.Key);
    }

    [Fact]
    public void IsPublic_TrueForTheEmptyAccessId()
    {
        Assert.True(PublishedContentIndexFields.IsPublic(["00000000-0000-0000-0000-000000000000"]));
    }

    [Fact]
    public void IsPublic_FalseForMemberProtectedOrMissingProtection()
    {
        Assert.False(PublishedContentIndexFields.IsPublic(["5a4d3443-df6f-4670-87f4-e5eb2424d3b4", "0e2c4b3d-11aa-4c7e-9a43-7f0c9d1b2a33"]));
        Assert.False(PublishedContentIndexFields.IsPublic([]));
    }

    [Fact]
    public void FirstProse_SkipsFileNamesHostsAndLabels()
    {
        Assert.Equal("Get involved in the community", PublishedContentIndexFields.FirstProse(
            ["community_findyourpeople_16-9.mp4", "&nbsp;", "Discord", "  ", "Get involved in the community", "Later text here"]));
    }

    [Fact]
    public void FirstProse_NullWhenNothingReadsLikeProse()
    {
        Assert.Null(PublishedContentIndexFields.FirstProse(["forum.umbraco.com", "Mastodon"]));
    }
}
