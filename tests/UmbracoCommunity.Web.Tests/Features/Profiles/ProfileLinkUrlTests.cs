using FluentAssertions;
using UmbracoCommunity.Web.Features.Profiles.LinkPreviews;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

public class ProfileLinkUrlTests
{
    [Theory]
    [InlineData("https://example.org/me")]
    [InlineData("  https://example.org/me  ")]
    public void Accepts_https_addresses(string url) => ProfileLinkUrl.TryParse(url, out _).Should().BeTrue();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("http://example.org/me")]
    [InlineData("ftp://example.org/me")]
    [InlineData("javascript:alert(1)")]
    [InlineData("/relative/path")]
    [InlineData("https://user:secret@example.org/me")]
    public void Refuses_everything_else(string? url) => ProfileLinkUrl.TryParse(url, out _).Should().BeFalse();

    [Theory]
    [InlineData("https://isitumbracoteesday", false)]
    [InlineData("https://isitumbracoteesday/", false)]
    [InlineData("https://myblog.c", false)]
    [InlineData("https://myblog.123", false)]
    [InlineData("https://isitumbracoteesday.com", true)]
    [InlineData("https://isitumbracoteesday.com./", true)]
    [InlineData("https://blog.example.co.uk/post", true)]
    [InlineData("https://例え.テスト/", true)]
    [InlineData("https://93.184.216.34/", true)]
    [InlineData("https://[2606:4700::1]/", true)]
    public void Only_addresses_with_a_domain_ending_count_as_real_sites(string url, bool expected)
    {
        ProfileLinkUrl.TryParse(url, out var uri).Should().BeTrue();
        ProfileLinkUrl.HasDomainEnding(uri).Should().Be(expected);
    }
}
