using UmbracoCommunity.Web.Features.OpenBadges.Infrastructure;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.OpenBadges;

public class MvpBadgeTokenServiceTests
{
    private static readonly byte[] Hash = OpenBadgeRecipient.HashEmail("octocat@example.com", "abc123");

    [Fact]
    public void A_token_reads_back_to_its_handle_year_and_email_hash()
    {
        var tokens = OpenBadgesTestData.Tokens();

        var token = tokens.Create("Octo-Cat", 2026, Hash);

        Assert.True(tokens.TryRead(token, out var handle, out var year, out var emailHash));
        Assert.Equal("Octo-Cat", handle);
        Assert.Equal(2026, year);
        Assert.Equal(Hash, emailHash);
    }

    [Fact]
    public void A_token_is_stable_and_url_safe()
    {
        var tokens = OpenBadgesTestData.Tokens();

        var token = tokens.Create("octocat", 2026, Hash);

        Assert.Equal(token, tokens.Create("octocat", 2026, Hash));
        Assert.Matches("^[A-Za-z0-9_-]+$", token);
    }

    [Fact]
    public void A_token_for_another_year_or_handle_differs()
    {
        var tokens = OpenBadgesTestData.Tokens();

        Assert.NotEqual(tokens.Create("octocat", 2026, Hash), tokens.Create("octocat", 2025, Hash));
        Assert.NotEqual(tokens.Create("octocat", 2026, Hash), tokens.Create("octodog", 2026, Hash));
    }

    [Fact]
    public void A_token_for_another_email_differs()
    {
        var tokens = OpenBadgesTestData.Tokens();

        Assert.NotEqual(tokens.Create("octocat", 2026, Hash),
            tokens.Create("octocat", 2026, OpenBadgeRecipient.HashEmail("other@example.com", "abc123")));
    }

    [Fact]
    public void A_token_fits_the_longest_github_handle()
    {
        var tokens = OpenBadgesTestData.Tokens();
        var handle = new string('a', 39);

        Assert.True(tokens.TryRead(tokens.Create(handle, 2026, Hash), out var read, out _, out _));
        Assert.Equal(handle, read);
    }

    [Fact]
    public void The_salt_is_stable_per_member_and_year_and_differs_between_them()
    {
        var tokens = OpenBadgesTestData.Tokens();

        Assert.Equal(tokens.Salt("octocat", 2026), tokens.Salt("octocat", 2026));
        Assert.Matches("^[0-9a-f]{16}$", tokens.Salt("octocat", 2026));
        Assert.NotEqual(tokens.Salt("octocat", 2026), tokens.Salt("octocat", 2025));
        Assert.NotEqual(tokens.Salt("octocat", 2026), tokens.Salt("octodog", 2026));
    }

    [Fact]
    public void A_tampered_token_is_rejected()
    {
        var tokens = OpenBadgesTestData.Tokens();
        var token = tokens.Create("octocat", 2026, Hash);

        foreach (var index in new[] { 0, token.Length / 2, token.Length - 1 })
        {
            var swapped = token[index] == 'A' ? 'B' : 'A';
            var tampered = token[..index] + swapped + token[(index + 1)..];

            Assert.False(tokens.TryRead(tampered, out _, out _, out _), $"character {index} was changed");
        }
    }

    [Fact]
    public void A_token_made_up_without_the_key_is_rejected()
    {
        var forged = System.Buffers.Text.Base64Url.EncodeToString(
            [.. System.Text.Encoding.UTF8.GetBytes("octocat:2026"), .. Hash, .. new byte[16]]);

        Assert.False(OpenBadgesTestData.Tokens().TryRead(forged, out _, out _, out _));
    }

    [Fact]
    public void A_token_signed_with_another_key_is_rejected()
    {
        var token = OpenBadgesTestData.Tokens("another-signing-key-that-is-long-enough-987654").Create("octocat", 2026, Hash);

        Assert.False(OpenBadgesTestData.Tokens().TryRead(token, out _, out _, out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not base64!")]
    [InlineData("AAAA")]
    public void Garbage_is_rejected(string? token) =>
        Assert.False(OpenBadgesTestData.Tokens().TryRead(token, out _, out _, out _));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("too-short")]
    public void Without_a_usable_key_the_feature_is_off(string? key)
    {
        var tokens = OpenBadgesTestData.Tokens(key);

        Assert.False(tokens.IsConfigured);
        Assert.False(tokens.TryRead(OpenBadgesTestData.Tokens().Create("octocat", 2026, Hash), out _, out _, out _));
    }
}
