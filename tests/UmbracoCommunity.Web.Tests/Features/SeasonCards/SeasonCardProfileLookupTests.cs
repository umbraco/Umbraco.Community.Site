using System.Reflection;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Moq;
using Umbraco.AI.Core.Chat;
using Umbraco.AI.Core.InlineChat;
using Umbraco.AI.Core.Models;
using Umbraco.AI.Core.Profiles;
using Umbraco.Cms.Core.Cache;
using UmbracoCommunity.Web.Features.SeasonCards;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.SeasonCards;

/// <summary>
/// The card generator uses the <c>season-card</c> chat profile when Umbraco.AI has it, and the default chat profile when
/// it doesn't or the lookup fails.
/// </summary>
public class SeasonCardProfileLookupTests
{
    private readonly Mock<IAIProfileService> _profiles = new();
    private readonly AppCaches _caches = new(new ObjectCacheAppCache(), NoAppCache.Instance, new IsolatedCaches(_ => NoAppCache.Instance));
    private readonly Mock<ILogger<SeasonCardProfileLookup>> _logger = new();

    private SeasonCardProfileLookup Lookup() => new(_profiles.Object, _caches, _logger.Object);

    private static AIProfile Profile(AICapability capability = AICapability.Chat) =>
        new() { Alias = SeasonCardPrompt.ProfileAlias, Name = "Season card", ConnectionId = Guid.NewGuid(), Capability = capability };

    private void ProfileIs(AIProfile? profile) =>
        _profiles.Setup(p => p.GetProfileByAliasAsync(SeasonCardPrompt.ProfileAlias, It.IsAny<CancellationToken>())).ReturnsAsync(profile);

    [Fact]
    public async Task The_season_card_chat_profile_is_used_when_it_exists()
    {
        ProfileIs(Profile());

        Assert.Equal("season-card", await Lookup().GetProfileAliasAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Without_it_the_default_chat_profile_is_used()
    {
        ProfileIs(null);

        Assert.Null(await Lookup().GetProfileAliasAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_profile_with_that_alias_that_isnt_for_chat_is_not_used()
    {
        ProfileIs(Profile(AICapability.Embedding));

        Assert.Null(await Lookup().GetProfileAliasAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_failed_lookup_is_logged_and_falls_back_to_the_default_profile_without_being_cached()
    {
        _profiles.Setup(p => p.GetProfileByAliasAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("database is locked"));

        Assert.Null(await Lookup().GetProfileAliasAsync(CancellationToken.None));

        _logger.Verify(
            l => l.Log(LogLevel.Warning, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(), It.IsAny<InvalidOperationException>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);

        ProfileIs(Profile());
        Assert.Equal("season-card", await Lookup().GetProfileAliasAsync(CancellationToken.None));
    }

    [Fact]
    public async Task The_answer_is_cached_briefly_so_a_new_profile_is_picked_up_once_it_expires()
    {
        ProfileIs(null);
        Assert.Null(await Lookup().GetProfileAliasAsync(CancellationToken.None));

        ProfileIs(Profile());
        Assert.Null(await Lookup().GetProfileAliasAsync(CancellationToken.None));
        _profiles.Verify(p => p.GetProfileByAliasAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        Assert.True(SeasonCardProfileLookup.CacheDuration <= TimeSpan.FromMinutes(1));

        // What expiry does: the entry is gone and the next card looks again.
        _caches.RuntimeCache.Clear();
        Assert.Equal("season-card", await Lookup().GetProfileAliasAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData("season-card")]
    [InlineData(null)]
    public async Task The_generator_names_the_profile_only_when_there_is_one(string? alias)
    {
        var lookup = new Mock<ISeasonCardProfileLookup>();
        lookup.Setup(l => l.GetProfileAliasAsync(It.IsAny<CancellationToken>())).ReturnsAsync(alias);
        Action<AIChatBuilder>? configure = null;
        var chat = new Mock<IAIChatService>();
        chat.Setup(c => c.GetChatResponseAsync(It.IsAny<Action<AIChatBuilder>>(), It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<CancellationToken>()))
            .Callback<Action<AIChatBuilder>, IEnumerable<ChatMessage>, CancellationToken>((c, _, _) => configure = c)
            .ReturnsAsync(new ChatResponse(new ChatMessage(ChatRole.Assistant,
                """{"animalName":"Red fox","reason":"You are kind.","plan":"p","svg":"<svg/>","story":"s"}""")));

        var draft = await new AiSeasonCardGenerator(chat.Object, lookup.Object)
            .GenerateAsync(new SeasonCardPromptInput("The Octocat", null, null, [], [], []), CancellationToken.None);

        Assert.Equal("Red fox", draft.AnimalName);
        var builder = new AIChatBuilder();
        configure!(builder);
        Assert.Equal(alias, ProfileAliasOf(builder));
        Assert.Equal(SeasonCardPrompt.ChatAlias, builder.GetType().GetProperty("Alias", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(builder));
    }

    private static string? ProfileAliasOf(AIChatBuilder builder) =>
        (string?)typeof(AIChatBuilder).GetProperty("ProfileAlias", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(builder);
}
