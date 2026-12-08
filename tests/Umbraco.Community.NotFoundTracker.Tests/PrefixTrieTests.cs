using Umbraco.Community.NotFoundTracker.Matching;

namespace Umbraco.Community.NotFoundTracker.Tests;

public class PrefixTrieTests
{
    [Fact]
    public void Empty_trie_matches_nothing()
    {
        var trie = new PrefixTrie();
        Assert.False(trie.Matches("/anything"));
        Assert.False(trie.Matches("/"));
    }

    [Fact]
    public void Single_segment_rule_matches_exact_and_descendants()
    {
        var trie = new PrefixTrie();
        trie.Add("/wp-admin");

        Assert.True(trie.Matches("/wp-admin"));
        Assert.True(trie.Matches("/wp-admin/login"));
        Assert.True(trie.Matches("/wp-admin/sub/path"));
    }

    [Fact]
    public void Prefix_rule_does_not_match_non_segment_prefix()
    {
        var trie = new PrefixTrie();
        trie.Add("/wp-admin");

        // /wp-administrator shares the string prefix but is a different segment.
        Assert.False(trie.Matches("/wp-administrator"));
        Assert.False(trie.Matches("/wp-admin-old"));
    }

    [Fact]
    public void Multi_segment_rule_only_matches_under_that_path()
    {
        var trie = new PrefixTrie();
        trie.Add("/api/v1");

        Assert.True(trie.Matches("/api/v1"));
        Assert.True(trie.Matches("/api/v1/users"));
        Assert.False(trie.Matches("/api/v2"));
        Assert.False(trie.Matches("/api"));
    }

    [Fact]
    public void Shorter_rule_short_circuits_longer_match()
    {
        var trie = new PrefixTrie();
        trie.Add("/admin");
        trie.Add("/admin/users");   // redundant — short-circuited by /admin

        Assert.True(trie.Matches("/admin/anything"));
    }

    [Fact]
    public void Trailing_slash_on_rule_is_normalized()
    {
        var trie = new PrefixTrie();
        trie.Add("/foo/");

        Assert.True(trie.Matches("/foo"));
        Assert.True(trie.Matches("/foo/bar"));
    }

    [Fact]
    public void Trailing_slash_on_path_is_normalized()
    {
        var trie = new PrefixTrie();
        trie.Add("/foo");

        Assert.True(trie.Matches("/foo/"));
    }

    [Fact]
    public void Root_rule_matches_everything()
    {
        var trie = new PrefixTrie();
        trie.Add("/");

        Assert.True(trie.Matches("/"));
        Assert.True(trie.Matches("/anything"));
        Assert.True(trie.Matches("/a/b/c"));
    }
}
