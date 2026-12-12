using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Umbraco.AI.Core.Chat;
using Moq;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Cache;
using Umbraco.Cms.Core.Routing;
using Umbraco.Cms.Core.Security;
using Umbraco.Cms.Core.Web;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.Models;
using UmbracoCommunity.Web.Features.SeasonCards;
using UmbracoCommunity.Web.Features.SeasonCards.Controllers;
using UmbracoCommunity.Web.Features.SeasonCards.Data;
using UmbracoCommunity.Web.Features.SeasonCards.Models;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.SeasonCards;

public class SeasonCardServiceTests : IDisposable
{
    private const string Handle = "octocat";
    private const int Season = 2026;

    private const string GoodSvg =
        "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 400 400\"><circle cx=\"200\" cy=\"200\" r=\"150\" fill=\"#f79c37\"/></svg>";

    private const string GoodStory =
        "Like a fox with a well-stocked den, you keep Umbraco.Community.Contentment 6.0 tidy for everyone, and your talk on block grids made it all look easy.";

    private const string Plan = "Sitting, head tilted; head centre 230,140 about 90 wide; body 200,260; tail curling left.";

    private static readonly SeasonCardDraft GoodDraft = new("red fox", "You share what you learn with warmth and curiosity.", Plan, GoodSvg, GoodStory);

    private readonly SeasonCardTestDatabase _database = new();
    private readonly FakeGenerator _generator = new();
    private readonly FakeProfileSource _profileSource = new();
    private readonly FixedAnimalGroupPicker _animalGroups = new();
    private readonly Guid _memberKey = Guid.NewGuid();
    private readonly FixedTimeProvider _clock = new(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
    private readonly SeasonCardOptions _options = new() { Enabled = true };

    public void Dispose() => _database.Dispose();

    private async Task<SeasonCardService> ServiceAsync(bool completeProfile = true)
    {
        await using (var context = _database.CreateDbContext())
        {
            await context.Database.MigrateAsync();
        }

        var profiles = new MemberProfileStore(_database);
        await profiles.GetOrStartOnboardingAsync(_memberKey, Handle, "The Octocat");
        if (completeProfile)
        {
            await profiles.CompleteOnboardingAsync(_memberKey);
        }

        return new SeasonCardService(
            new SeasonCardStore(_database),
            profiles,
            _profileSource,
            _generator,
            _animalGroups,
            new AppCaches(new ObjectCacheAppCache(), NoAppCache.Instance, new IsolatedCaches(_ => NoAppCache.Instance)),
            new TestOptionsMonitor<SeasonCardOptions>(_options),
            _clock,
            NullLogger<SeasonCardService>.Instance);
    }

    [Fact]
    public async Task The_first_request_makes_and_stores_the_card()
    {
        var service = await ServiceAsync();

        var result = await service.CreateNextAsync(_memberKey, Season, sectionsOpenToAll: true);

        Assert.Null(result.Error);
        var card = result.Card!;
        Assert.Equal("Red fox", card.AnimalName);
        Assert.Equal(GoodDraft.Reason, card.Reason);
        Assert.StartsWith("<svg viewBox=\"0 0 400 400\"", card.Svg);
        Assert.Equal(2, card.Svg.Split(SeasonCardLogo.PathData).Length); // every new card hides exactly one Umbraco U
        Assert.Equal(Season, card.SeasonYear);
        Assert.Equal(1, card.Number);
        Assert.Equal(2, result.CardsLeft);
        Assert.Equal(new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc), card.CreatedUtc);
        Assert.True(SeasonCardService.IsShareId(card.ShareId));
        Assert.DoesNotContain(_memberKey.ToString("N")[..8], card.ShareId);
        Assert.DoesNotContain(Handle, card.ShareId, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(card.ShareId, (await service.ListAsync(_memberKey, Season)).Single().ShareId);
        Assert.Equal(1, _generator.Calls);
    }

    [Fact]
    public async Task The_story_is_stored_and_shared_with_the_card()
    {
        var service = await ServiceAsync();

        var card = (await service.CreateNextAsync(_memberKey, Season, true)).Card!;

        Assert.Equal(GoodStory, card.Story);
        Assert.Equal(GoodStory, (await service.ListAsync(_memberKey, Season)).Single().Story);
        Assert.Equal(GoodStory, (await service.GetShareAsync(card.ShareId))!.Story);
        Assert.Equal(GoodStory, SeasonCardPanelService.ToDto(card, "https://example.com/wrapped/x").Story);
    }

    [Fact]
    public async Task HasCard_is_false_before_the_first_card_and_true_once_it_is_made()
    {
        var service = await ServiceAsync();

        Assert.False(await service.HasCardAsync(_memberKey, Season));

        // The false answer is cached, but making a card on this server replaces it straight away.
        await service.CreateNextAsync(_memberKey, Season, true);

        Assert.True(await service.HasCardAsync(_memberKey, Season));
        Assert.False(await service.HasCardAsync(_memberKey, Season - 1));
    }

    [Fact]
    public async Task HasCard_is_cached_per_member_and_season()
    {
        var service = await ServiceAsync();
        Assert.False(await service.HasCardAsync(_memberKey, Season));

        // A card stored behind the service's back (as by another server) isn't seen until the cached answer expires.
        await new SeasonCardStore(_database).AddOrGetExistingAsync(new SeasonCardEntity
        {
            MemberKey = _memberKey,
            SeasonYear = Season,
            Number = 1,
            AnimalName = "Otter",
            Reason = "Playful and helpful.",
            Svg = GoodSvg,
            ShareId = SeasonCardService.NewShareId(),
            CreatedUtc = _clock.Now.UtcDateTime,
        });

        Assert.False(await service.HasCardAsync(_memberKey, Season));
        Assert.True(await new SeasonCardStore(_database).AnyAsync(_memberKey, Season));
        Assert.Equal(TimeSpan.FromMinutes(2), SeasonCardService.HasCardCacheDuration);
    }

    [Fact]
    public async Task An_empty_story_is_asked_for_again()
    {
        var service = await ServiceAsync();
        _generator.Drafts.Enqueue(GoodDraft with { Story = "  <p> </p> " });

        var card = (await service.CreateNextAsync(_memberKey, Season, true)).Card!;

        Assert.Equal(2, _generator.Calls);
        Assert.Equal(GoodStory, card.Story);
    }

    [Fact]
    public async Task A_card_without_a_story_is_still_shown()
    {
        var service = await ServiceAsync();
        var card = (await service.CreateNextAsync(_memberKey, Season, true)).Card!;
        await using (var context = _database.CreateDbContext())
        {
            await context.SeasonCards.ExecuteUpdateAsync(set => set.SetProperty(c => c.Story, (string?)null));
        }

        var share = await service.GetShareAsync(card.ShareId);

        Assert.Null(share!.Story);
        Assert.Null(SeasonCardPanelService.ToDto((await service.ListAsync(_memberKey, Season)).Single(), null).Story);
    }

    [Theory]
    [InlineData("<p>You <b>tend</b> your <a href=\"javascript:alert(1)\">package</a> lovingly.</p>", "You tend your package lovingly.")]
    [InlineData("You  write\n\nabout   Umbraco 17 and .NET 10.", "You write about Umbraco 17 and .NET 10.")]
    [InlineData("You &amp; your <script>alert(1)</script> den.", "You & your alert(1) den.")]
    [InlineData("You 1 < 2 and > 3", "You 1 3")]
    public void The_story_is_plain_text(string input, string expected)
    {
        Assert.Equal(expected, SeasonCardService.CleanStory(input));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("<br/> <hr>")]
    public void An_empty_story_is_refused(string? input)
    {
        Assert.Null(SeasonCardService.CleanStory(input));
        Assert.Null(SeasonCardService.Validate(GoodDraft with { Story = input }));
    }

    [Fact]
    public void A_long_story_is_cut_at_a_sentence()
    {
        var story = string.Concat(Enumerable.Repeat("You keep the den warm for everyone who drops by. ", 20));

        var clean = SeasonCardService.CleanStory(story)!;

        Assert.True(clean.Length <= SeasonCardPrompt.MaxStoryLength);
        Assert.EndsWith("by.", clean);
    }

    [Fact]
    public void A_long_story_without_sentence_ends_is_cut_at_a_word()
    {
        var story = "You " + string.Join(' ', Enumerable.Repeat("wander", 120));

        var clean = SeasonCardService.CleanStory(story)!;

        Assert.True(clean.Length <= SeasonCardPrompt.MaxStoryLength);
        Assert.EndsWith("wander…", clean);
    }

    [Fact]
    public async Task Each_request_makes_another_card_with_its_own_share_id_until_all_are_made()
    {
        var service = await ServiceAsync();

        var first = await service.CreateNextAsync(_memberKey, Season, true);
        _generator.Draft = GoodDraft with { AnimalName = "Snowy owl" };
        var second = await service.CreateNextAsync(_memberKey, Season, true);
        _generator.Draft = GoodDraft with { AnimalName = "Hedgehog" };
        var third = await service.CreateNextAsync(_memberKey, Season, true);

        Assert.Equal(new[] { 1, 2, 3 }, new[] { first, second, third }.Select(r => r.Card!.Number));
        Assert.Equal(new[] { 2, 1, 0 }, new[] { first, second, third }.Select(r => r.CardsLeft));
        var shareIds = new[] { first, second, third }.Select(r => r.Card!.ShareId).ToList();
        Assert.Equal(shareIds.Count, shareIds.Distinct().Count());
        Assert.Equal(new[] { "Hedgehog", "Snowy owl", "Red fox" }, (await service.ListAsync(_memberKey, Season)).Select(c => c.AnimalName));

        // Every card keeps working: nothing was replaced.
        foreach (var result in new[] { first, second, third })
        {
            Assert.NotNull(await service.GetShareAsync(result.Card!.ShareId));
        }
    }

    [Fact]
    public async Task A_later_card_is_told_the_earlier_animals_and_a_repeat_is_asked_for_again()
    {
        var service = await ServiceAsync();
        await service.CreateNextAsync(_memberKey, Season, true);
        _generator.Drafts.Enqueue(GoodDraft with { AnimalName = "  RED   FOX " });
        _generator.Draft = GoodDraft with { AnimalName = "Meerkat" };

        var second = await service.CreateNextAsync(_memberKey, Season, true);

        Assert.Equal("Meerkat", second.Card!.AnimalName);
        Assert.Equal(3, _generator.Calls);
        Assert.Empty(_generator.Inputs[0].ExistingAnimals);
        Assert.Equal(new[] { "Red fox" }, _generator.Inputs[1].ExistingAnimals);
        Assert.Equal(new[] { "Red fox" }, _generator.Inputs[2].ExistingAnimals);

        await service.CreateNextAsync(_memberKey, Season, true);
        Assert.Equal(new[] { "Red fox", "Meerkat" }, _generator.Inputs[3].ExistingAnimals);
    }

    [Fact]
    public async Task Repeating_an_earlier_animal_twice_stores_nothing()
    {
        var service = await ServiceAsync();
        await service.CreateNextAsync(_memberKey, Season, true);
        _generator.RepeatAnimals = true;

        var result = await service.CreateNextAsync(_memberKey, Season, true);

        Assert.Equal(SeasonCardCreateResult.TryAgainLaterError, result.Error);
        Assert.Equal(3, _generator.Calls);
        Assert.Single(await service.ListAsync(_memberKey, Season));
    }

    [Theory]
    [InlineData("Red fox")]
    [InlineData(" red FOX ")]
    [InlineData("\"red fox.\"")]
    public void An_animal_the_member_already_has_is_refused(string name)
    {
        Assert.Null(SeasonCardService.Validate(GoodDraft with { AnimalName = name }, ["Meerkat", "Red fox"]));
        Assert.NotNull(SeasonCardService.Validate(GoodDraft with { AnimalName = name }, ["Meerkat"]));
    }

    [Fact]
    public async Task Once_all_cards_are_made_the_member_is_done_for_the_season()
    {
        var service = await ServiceAsync();
        for (var i = 0; i < 3; i++)
        {
            await service.CreateNextAsync(_memberKey, Season, true);
        }

        var result = await service.CreateNextAsync(_memberKey, Season, true);

        Assert.Null(result.Card);
        Assert.True(result.LimitReached);
        Assert.Equal("You've made all 3 of your Umbraco Wrapped cards for this year.", result.Error);
        Assert.Equal(3, _generator.Calls);
        Assert.Equal(3, (await service.ListAsync(_memberKey, Season)).Count);
    }

    [Fact]
    public async Task The_number_of_cards_comes_from_the_options()
    {
        _options.MaxCardsPerSeason = 1;
        var service = await ServiceAsync();

        Assert.Equal(0, (await service.CreateNextAsync(_memberKey, Season, true)).CardsLeft);
        var refused = await service.CreateNextAsync(_memberKey, Season, true);

        Assert.True(refused.LimitReached);
        Assert.Equal("You've made your Umbraco Wrapped card for this year.", refused.Error);
        Assert.Equal(1, service.MaxCardsPerSeason);
    }

    [Fact]
    public async Task A_failed_card_leaves_the_earlier_cards_as_they_were()
    {
        var service = await ServiceAsync();
        var first = (await service.CreateNextAsync(_memberKey, Season, true)).Card!;
        _generator.Throw = true;

        var result = await service.CreateNextAsync(_memberKey, Season, true);

        Assert.Null(result.Card);
        Assert.False(result.LimitReached);
        Assert.Equal(SeasonCardCreateResult.TryAgainLaterError, result.Error);
        Assert.Equal(first.ShareId, Assert.Single(await service.ListAsync(_memberKey, Season)).ShareId);
        Assert.NotNull(await service.GetShareAsync(first.ShareId));
    }

    [Fact]
    public async Task A_member_can_make_their_next_card_straight_after_the_last()
    {
        var service = await ServiceAsync();
        await service.CreateNextAsync(_memberKey, Season, true);
        _clock.Now = _clock.Now.AddSeconds(5);

        var result = await service.CreateNextAsync(_memberKey, Season, true);

        Assert.NotNull(result.Card);
        Assert.Equal(2, result.Card!.Number);
        Assert.Equal(2, _generator.Calls);
    }

    [Fact]
    public async Task A_model_call_that_takes_too_long_is_given_up_and_tried_once_more()
    {
        _options.GenerationTimeoutSeconds = 1;
        var service = await ServiceAsync();
        _generator.Delays.Enqueue(TimeSpan.FromSeconds(30));

        var result = await service.CreateNextAsync(_memberKey, Season, true);

        Assert.NotNull(result.Card);
        Assert.Equal(2, _generator.Calls);
    }

    [Fact]
    public async Task Another_season_gets_its_own_cards()
    {
        var service = await ServiceAsync();
        for (var i = 0; i < 3; i++)
        {
            await service.CreateNextAsync(_memberKey, Season, true);
        }

        var next = await service.CreateNextAsync(_memberKey, Season + 1, true);

        Assert.Equal(1, next.Card!.Number);
        Assert.Equal(2, next.CardsLeft);
        Assert.Single(await service.ListAsync(_memberKey, Season + 1));
    }

    [Fact]
    public async Task Requests_that_wait_while_a_card_is_drawn_get_that_card_instead_of_making_another()
    {
        var service = await ServiceAsync();
        var gate = new TaskCompletionSource();
        _generator.BeforeReturn = () => gate.Task;

        // The member presses the button, leaves while the card is drawn, comes back and presses it again (twice).
        var first = service.CreateNextAsync(_memberKey, Season, true);
        await WaitUntilAsync(() => _generator.Calls == 1);
        var again = Enumerable.Range(0, 2).Select(_ => service.CreateNextAsync(_memberKey, Season, true)).ToList();
        await Task.Delay(50);
        gate.SetResult();

        var results = await Task.WhenAll([first, .. again]);

        Assert.All(results, r => Assert.True(r.Card != null && r.Error == null));
        Assert.Single(results.Select(r => r.Card!.ShareId).Distinct());
        Assert.All(results, r => Assert.Equal(2, r.CardsLeft));
        Assert.Equal(1, _generator.Calls);
        Assert.Single(await service.ListAsync(_memberKey, Season));
    }

    [Fact]
    public async Task A_request_that_waited_for_one_that_failed_draws_the_card_itself()
    {
        var service = await ServiceAsync();
        var gate = new TaskCompletionSource();
        _generator.BeforeReturn = () => gate.Task;
        var invalid = GoodDraft with { Svg = "<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>" };
        _generator.Drafts.Enqueue(invalid);
        _generator.Drafts.Enqueue(invalid);

        var first = service.CreateNextAsync(_memberKey, Season, true);
        await WaitUntilAsync(() => _generator.Calls == 1);
        var second = service.CreateNextAsync(_memberKey, Season, true);
        await Task.Delay(50);
        gate.SetResult();

        Assert.Equal(SeasonCardCreateResult.TryAgainLaterError, (await first).Error);
        Assert.Equal(1, (await second).Card!.Number);
        Assert.Equal(3, _generator.Calls);
    }

    [Fact]
    public async Task Requests_one_after_the_other_each_make_a_card_up_to_the_limit()
    {
        var service = await ServiceAsync();

        var results = new List<SeasonCardCreateResult>();
        for (var i = 0; i < 4; i++)
        {
            results.Add(await service.CreateNextAsync(_memberKey, Season, true));
        }

        Assert.Equal(3, results.Count(r => r.Card != null));
        Assert.True(results.Last().LimitReached);
        await using var context = _database.CreateDbContext();
        Assert.Equal(new[] { 1, 2, 3 }, await context.SeasonCards.Select(c => c.Number).OrderBy(n => n).ToListAsync());
    }

    [Fact]
    public async Task While_a_card_is_drawn_the_member_is_marked_as_drawing_until_it_ends()
    {
        var service = await ServiceAsync();
        bool? drawingDuringTheCall = null;
        _generator.BeforeReturn = () =>
        {
            drawingDuringTheCall = SeasonCardService.IsDrawing(_memberKey);
            return Task.CompletedTask;
        };

        Assert.False(SeasonCardService.IsDrawing(_memberKey));
        await service.CreateNextAsync(_memberKey, Season, true);

        Assert.True(drawingDuringTheCall);
        Assert.False(SeasonCardService.IsDrawing(_memberKey));

        // Also cleared when the drawing fails.
        _generator.Throw = true;
        await service.CreateNextAsync(_memberKey, Season, true);
        Assert.False(SeasonCardService.IsDrawing(_memberKey));
    }

    [Fact]
    public async Task The_api_keeps_drawing_and_stores_the_card_when_the_member_leaves_the_page()
    {
        var service = await ServiceAsync();
        using var request = new CancellationTokenSource();
        var httpContext = new DefaultHttpContext { RequestAborted = request.Token };
        httpContext.Request.Scheme = "https";
        httpContext.Request.Host = new HostString("community.example");
        var tokenSeen = CancellationToken.None;
        _generator.BeforeReturn = () =>
        {
            // The member closes the tab while the model is drawing.
            request.Cancel();
            return Task.CompletedTask;
        };
        _generator.OnCall = token => tokenSeen = token;

        var result = await ApiController(service, httpContext).Create();

        Assert.IsType<EmptyResult>(result);
        Assert.False(tokenSeen.IsCancellationRequested);
        Assert.Single(await service.ListAsync(_memberKey, Season));
    }

    [Fact]
    public async Task The_api_answers_with_the_card_while_the_member_is_still_there()
    {
        var service = await ServiceAsync();
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Scheme = "https";
        httpContext.Request.Host = new HostString("community.example");

        var result = await ApiController(service, httpContext).Create();

        var created = Assert.IsType<SeasonCardCreatedDto>(Assert.IsType<OkObjectResult>(result).Value);
        Assert.Equal("Red fox", created.Card.AnimalName);
        Assert.Equal(2, created.CardsLeft);
    }

    private SeasonCardApiController ApiController(SeasonCardService service, HttpContext httpContext)
    {
        var memberManager = new Mock<IMemberManager>();
        memberManager.Setup(m => m.GetCurrentMemberAsync()).ReturnsAsync(new MemberIdentityUser { Key = _memberKey, UserName = Handle });
        memberManager.Setup(m => m.GetRolesAsync(It.IsAny<MemberIdentityUser>())).ReturnsAsync([]);
        var access = new SeasonCardAccessService(
            new TestOptionsMonitor<SeasonCardOptions>(_options),
            _clock,
            memberManager.Object,
            NullLogger<SeasonCardAccessService>.Instance);
        var contextFactory = new Mock<IUmbracoContextFactory>();
        contextFactory.Setup(f => f.EnsureUmbracoContext())
            .Returns(() => new UmbracoContextReference(Mock.Of<IUmbracoContext>(), false, Mock.Of<IUmbracoContextAccessor>()));
        var tenant = new SeasonCardTenant(contextFactory.Object, Mock.Of<IPublishedContentQuery>(), Mock.Of<IPublishedUrlProvider>());
        var lifetime = Mock.Of<IHostApplicationLifetime>(l => l.ApplicationStopping == CancellationToken.None);

        return new SeasonCardApiController(memberManager.Object, access, service, tenant, lifetime)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    [Fact]
    public async Task When_another_server_stores_the_same_card_place_first_its_card_is_returned()
    {
        var service = await ServiceAsync();
        var otherShareId = SeasonCardService.NewShareId();

        // While the model is drawing, another server stores this member's first card for the same season.
        _generator.BeforeReturn = async () =>
        {
            await using var context = _database.CreateDbContext();
            context.SeasonCards.Add(new SeasonCardEntity
            {
                MemberKey = _memberKey,
                SeasonYear = Season,
                Number = 1,
                AnimalName = "Owl",
                Reason = "Elsewhere.",
                Svg = GoodSvg,
                ShareId = otherShareId,
                CreatedUtc = DateTime.UtcNow,
            });
            await context.SaveChangesAsync();
        };

        var result = await service.CreateNextAsync(_memberKey, Season, true);

        Assert.Equal(otherShareId, result.Card!.ShareId);
        Assert.Equal(2, result.CardsLeft);
        await using var check = _database.CreateDbContext();
        Assert.Equal(1, await check.SeasonCards.CountAsync());
    }

    [Fact]
    public async Task The_plan_is_never_kept()
    {
        var service = await ServiceAsync();

        var card = (await service.CreateNextAsync(_memberKey, Season, true)).Card!;

        Assert.NotNull(SeasonCardService.Validate(GoodDraft));
        Assert.DoesNotContain(new[] { card.AnimalName, card.Reason, card.Svg, card.Story }, value => value!.Contains("head centre"));
    }

    [Fact]
    public void The_model_writes_the_plan_before_the_drawing()
    {
        var format = Assert.IsType<ChatResponseFormatJson>(AIOutputSchema.FromType<SeasonCardDraft>().ResponseFormat);

        var names = format.Schema!.Value.GetProperty("properties").EnumerateObject().Select(p => p.Name).ToList();

        Assert.Contains("plan", names);
        Assert.Contains("svg", names);
        Assert.True(names.IndexOf("plan") < names.IndexOf("svg"));
    }

    [Fact]
    public async Task A_hidden_profile_is_refused_with_a_friendly_message_and_the_model_is_not_asked()
    {
        var service = await ServiceAsync();
        _profileSource.Hidden = true;

        var result = await service.CreateNextAsync(_memberKey, Season, true);

        Assert.Null(result.Card);
        Assert.Equal(SeasonCardCreateResult.HiddenProfileError, result.Error);
        Assert.Equal(0, _generator.Calls);
        Assert.Empty(await service.ListAsync(_memberKey, Season));
    }

    [Fact]
    public async Task A_member_without_a_finished_profile_is_refused()
    {
        var service = await ServiceAsync(completeProfile: false);

        var result = await service.CreateNextAsync(_memberKey, Season, true);

        Assert.Equal(SeasonCardCreateResult.NoProfileError, result.Error);
        Assert.Equal(0, _generator.Calls);
    }

    [Fact]
    public async Task The_model_is_given_the_visitor_view_with_the_tenant_setting()
    {
        var service = await ServiceAsync();

        await service.CreateNextAsync(_memberKey, Season, sectionsOpenToAll: false);

        Assert.Equal(new[] { (Handle, false) }, _profileSource.Requests);
        Assert.Equal(_profileSource.Input with
        {
            AnimalGroup = "songbirds",
            ExistingAnimals = _generator.Inputs.Single().ExistingAnimals,
        }, _generator.Inputs.Single());
    }

    [Fact]
    public async Task An_invalid_answer_is_retried_once()
    {
        var service = await ServiceAsync();
        _generator.Drafts.Enqueue(GoodDraft with { Svg = "<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>" });

        var result = await service.CreateNextAsync(_memberKey, Season, true);

        Assert.NotNull(result.Card);
        Assert.Equal(2, _generator.Calls);
    }

    [Fact]
    public async Task Two_failures_store_nothing_and_ask_to_try_again_later()
    {
        var service = await ServiceAsync();
        _generator.Throw = true;

        var result = await service.CreateNextAsync(_memberKey, Season, true);

        Assert.Null(result.Card);
        Assert.Equal(SeasonCardCreateResult.TryAgainLaterError, result.Error);
        Assert.Equal(2, _generator.Calls);
        Assert.Empty(await service.ListAsync(_memberKey, Season));

        // The model is left alone for a while after failing.
        _generator.Throw = false;
        Assert.Equal(SeasonCardCreateResult.TryAgainLaterError, (await service.CreateNextAsync(_memberKey, Season, true)).Error);
        Assert.Equal(2, _generator.Calls);
    }

    [Fact]
    public async Task Two_invalid_answers_store_nothing()
    {
        var service = await ServiceAsync();
        _generator.Draft = GoodDraft with { Reason = "You posted 42 times this year!" };

        var result = await service.CreateNextAsync(_memberKey, Season, true);

        Assert.Equal(SeasonCardCreateResult.TryAgainLaterError, result.Error);
        Assert.Empty(await service.ListAsync(_memberKey, Season));
    }

    [Fact]
    public async Task The_share_page_shows_the_card_while_the_profile_is_visible()
    {
        var service = await ServiceAsync();
        var card = (await service.CreateNextAsync(_memberKey, Season, true)).Card!;

        var share = await service.GetShareAsync(card.ShareId);

        Assert.NotNull(share);
        Assert.Equal("The Octocat", share!.DisplayName);
        Assert.Equal(Handle, share.Handle);
        Assert.Equal("Red fox", share.AnimalName);
        Assert.Equal(card.Svg, share.Svg);
    }

    [Fact]
    public async Task The_share_page_shows_the_photo_the_public_profile_shows()
    {
        var service = await ServiceAsync();
        var card = (await service.CreateNextAsync(_memberKey, Season, true)).Card!;

        Assert.Equal("https://github.com/octocat.png", (await service.GetShareAsync(card.ShareId))!.AvatarUrl);

        _profileSource.AvatarUrl = "/media/abc/avatar.jpg?width=512&height=512";
        Assert.Equal("/media/abc/avatar.jpg?width=512&height=512", (await service.GetShareAsync(card.ShareId))!.AvatarUrl);

        _profileSource.AvatarUrl = null;
        Assert.Null((await service.GetShareAsync(card.ShareId))!.AvatarUrl);
    }

    [Fact]
    public async Task The_share_image_gets_the_drawing_without_building_the_profile_so_an_uploaded_photo_cannot_break_it()
    {
        var service = await ServiceAsync();
        var card = (await service.CreateNextAsync(_memberKey, Season, true)).Card!;
        var profiles = new MemberProfileStore(_database);
        await profiles.SetProfileVisibleAsync(_memberKey, true);
        await profiles.UpdateAvatarAsync(_memberKey, Guid.NewGuid());
        _profileSource.ThrowOnLoad = true;

        Assert.Equal(card.Svg, await service.GetShareImageSvgAsync(card.ShareId));
    }

    [Fact]
    public async Task The_share_image_is_not_found_while_the_profile_is_hidden_or_for_an_unknown_card()
    {
        var service = await ServiceAsync();
        var card = (await service.CreateNextAsync(_memberKey, Season, true)).Card!;
        var profiles = new MemberProfileStore(_database);

        await profiles.SetProfileVisibleAsync(_memberKey, false);
        Assert.Null(await service.GetShareImageSvgAsync(card.ShareId));

        await profiles.SetProfileVisibleAsync(_memberKey, true);
        Assert.NotNull(await service.GetShareImageSvgAsync(card.ShareId));
        Assert.Null(await service.GetShareImageSvgAsync(SeasonCardService.NewShareId()));
        Assert.Null(await service.GetShareImageSvgAsync("not-a-share-id"));
    }

    [Fact]
    public async Task The_share_page_counts_the_wrapped_year_from_the_timeline_a_visitor_sees()
    {
        var service = await ServiceAsync();
        var card = (await service.CreateNextAsync(_memberKey, Season, true)).Card!;
        var share = (await service.GetShareAsync(card.ShareId))!;
        _profileSource.VisitorActivity = new(
        [
            new ProfileTimelineEntry(PlatformActivityGroups.Blog, "b1", "In the year", null, null, new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero), null, null),
            new ProfileTimelineEntry(PlatformActivityGroups.Blog, "b2", "Last year", null, null, new DateTimeOffset(2025, 12, 30, 0, 0, 0, TimeSpan.Zero), null, null),
        ],
            null);

        var stats = (await service.GetYearStatsAsync(share, sectionsOpenToAll: true))!;

        Assert.Equal(new ProfileActivitySummaryItem(1, "blog post", ProfileTimeline.IconKey(PlatformActivityGroups.Blog)), Assert.Single(stats.Items));
        Assert.Equal(new[] { (Handle, true) }, _profileSource.TimelineRequests);
    }

    [Fact]
    public async Task The_share_page_shows_no_figures_when_a_visitor_would_not_see_the_activity()
    {
        var service = await ServiceAsync();
        var card = (await service.CreateNextAsync(_memberKey, Season, true)).Card!;
        var share = (await service.GetShareAsync(card.ShareId))!;
        _profileSource.VisitorActivity = null;

        Assert.Null(await service.GetYearStatsAsync(share, sectionsOpenToAll: false));
        Assert.Equal(new[] { (Handle, false) }, _profileSource.TimelineRequests);
    }

    [Fact]
    public async Task The_share_page_shows_the_12_month_forum_replies_the_visitor_view_has_even_without_dated_activity()
    {
        var service = await ServiceAsync();
        var card = (await service.CreateNextAsync(_memberKey, Season, true)).Card!;
        var share = (await service.GetShareAsync(card.ShareId))!;
        _profileSource.VisitorActivity = new([], new PlatformForumStats(TopicsCreated: 4, Replies: 81, Solutions: 2));

        var stats = (await service.GetYearStatsAsync(share, sectionsOpenToAll: true))!;

        Assert.Equal(
            new ProfileActivitySummaryItem(81, "forum replies in the last 12 months", ProfileActivityGraph.ReplyIconKey),
            Assert.Single(stats.Items));
    }

    [Fact]
    public async Task The_share_page_shows_the_12_month_issue_comments_and_reviews_the_visitor_view_counts()
    {
        var service = await ServiceAsync();
        var card = (await service.CreateNextAsync(_memberKey, Season, true)).Card!;
        var share = (await service.GetShareAsync(card.ShareId))!;
        _profileSource.VisitorActivity = new([], null, new Dictionary<string, int>
        {
            [ProfileActivityGraph.IssueCommentsKey] = 120,
            [ProfileActivityGraph.ReviewsKey] = 1,
        });

        var stats = (await service.GetYearStatsAsync(share, sectionsOpenToAll: true))!;

        Assert.Equal(new[]
        {
            new ProfileActivitySummaryItem(1, "pull request review in the last 12 months", ProfileActivityGraph.ReviewIconKey),
            new ProfileActivitySummaryItem(120, "issue comments in the last 12 months", ProfileActivityGraph.IssueCommentIconKey),
        }, stats.Items);
    }

    [Fact]
    public async Task The_share_page_is_not_found_once_the_profile_is_hidden()
    {
        var service = await ServiceAsync();
        var card = (await service.CreateNextAsync(_memberKey, Season, true)).Card!;

        _profileSource.Hidden = true;

        Assert.Null(await service.GetShareAsync(card.ShareId));
    }

    [Theory]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAA.png")]
    [InlineData("../../../../etc/passwd00")]
    public async Task Share_ids_of_the_wrong_shape_are_not_looked_up(string shareId)
    {
        var service = await ServiceAsync();

        Assert.Null(await service.GetShareAsync(shareId));
    }

    [Fact]
    public void Share_ids_are_random_and_url_safe()
    {
        var ids = Enumerable.Range(0, 100).Select(_ => SeasonCardService.NewShareId()).ToList();

        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.All(ids, id => Assert.True(SeasonCardService.IsShareId(id)));
    }

    [Theory]
    [InlineData("Red fox", "You are kind.", "Red fox")]
    [InlineData("  \"snowy   owl.\" ", "You are kind.", "Snowy owl")]
    public void Valid_answers_are_cleaned(string name, string reason, string expectedName)
    {
        var valid = SeasonCardService.Validate(new SeasonCardDraft(name, reason, Plan, GoodSvg, GoodStory));

        Assert.NotNull(valid);
        Assert.Equal(expectedName, valid!.Value.AnimalName);
        Assert.Equal("You are kind.", valid.Value.Reason);
    }

    [Theory]
    [InlineData(null, "You are kind.")]
    [InlineData("", "You are kind.")]
    [InlineData("<script>", "You are kind.")]
    [InlineData("A very long animal name that goes on and on", "You are kind.")]
    [InlineData("Fox", "")]
    [InlineData("Fox", "You are number 1 in the community.")]
    public void Invalid_answers_are_refused(string? name, string reason)
    {
        Assert.Null(SeasonCardService.Validate(new SeasonCardDraft(name, reason, Plan, GoodSvg, GoodStory)));
    }

    [Theory]
    [InlineData("Bird", "Bird")]
    [InlineData("  spider AND scorpion ", "Spider and scorpion")]
    [InlineData("Dinosaur", null)]
    [InlineData(null, null)]
    public void Validate_keeps_a_known_animal_kind_and_drops_any_other(string? kind, string? expected)
    {
        var valid = SeasonCardService.Validate(new SeasonCardDraft("Fox", "You are kind.", Plan, GoodSvg, GoodStory, AnimalKind: kind));

        Assert.NotNull(valid);
        Assert.Equal(expected, valid.Value.AnimalKind);
    }

    [Fact]
    public void A_long_reason_is_cut_at_a_word()
    {
        var reason = "You " + string.Join(' ', Enumerable.Repeat("bring warmth", 30)) + ".";

        var valid = SeasonCardService.Validate(new SeasonCardDraft("Fox", reason, Plan, GoodSvg, GoodStory))!.Value;

        Assert.True(valid.Reason.Length <= SeasonCardPrompt.MaxReasonLength);
        Assert.EndsWith("…", valid.Reason);
        Assert.DoesNotContain("  ", valid.Reason);
    }

    [Fact]
    public async Task Each_card_is_given_a_group_of_animals_to_look_in_first()
    {
        var service = await ServiceAsync();
        _animalGroups.Next = "sea creatures";

        await service.CreateNextAsync(_memberKey, Season, true);

        Assert.Equal("sea creatures", _generator.Inputs.Single().AnimalGroup);
        Assert.Equal(1, _animalGroups.Picks);
    }

    [Fact]
    public void The_random_group_always_comes_from_the_list()
    {
        var picker = new RandomSeasonCardAnimalGroupPicker(new Random(42));

        var picks = Enumerable.Range(0, 200).Select(_ => picker.Pick()).ToList();

        Assert.All(picks, group => Assert.Contains(group, SeasonCardAnimalGroups.All));
        Assert.True(picks.Distinct().Count() > SeasonCardAnimalGroups.All.Count / 2);
    }

    private sealed class FixedAnimalGroupPicker : ISeasonCardAnimalGroupPicker
    {
        public string Next { get; set; } = "songbirds";

        public int Picks { get; private set; }

        public string Pick()
        {
            Picks++;
            return Next;
        }
    }

    private sealed class FakeGenerator : ISeasonCardGenerator
    {
        private int _calls;

        public int Calls => _calls;

        public SeasonCardDraft Draft { get; set; } = GoodDraft;

        public Queue<SeasonCardDraft> Drafts { get; } = new();

        public bool Throw { get; set; }

        public TimeSpan Delay { get; set; }

        /// <summary>Delays for the next calls, one each, before <see cref="Delay"/> applies.</summary>
        public Queue<TimeSpan> Delays { get; } = new();

        public Func<Task>? BeforeReturn { get; set; }

        public Action<CancellationToken>? OnCall { get; set; }

        /// <summary>
        /// False (the default): when <see cref="Draft"/>'s animal is one the member already has, answers with another
        /// animal, as the model is asked to. True: answers with it anyway.
        /// </summary>
        public bool RepeatAnimals { get; set; }

        public List<SeasonCardPromptInput> Inputs { get; } = [];

        public async Task<SeasonCardDraft> GenerateAsync(SeasonCardPromptInput input, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            OnCall?.Invoke(cancellationToken);
            lock (Inputs)
            {
                Inputs.Add(input);
            }

            var delay = Delays.TryDequeue(out var next) ? next : Delay;
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, cancellationToken);
            }

            if (Throw)
            {
                throw new HttpRequestException("The model is down.");
            }

            if (BeforeReturn != null)
            {
                await BeforeReturn();
            }

            if (Drafts.TryDequeue(out var queued))
            {
                return queued;
            }

            return RepeatAnimals || !input.ExistingAnimals.Contains(Draft.AnimalName, StringComparer.OrdinalIgnoreCase)
                ? Draft
                : Draft with { AnimalName = $"{Draft.AnimalName} {new[] { "cub", "elder", "twin" }[input.ExistingAnimals.Count % 3]}" };
        }
    }

    private sealed class FakeProfileSource : ISeasonCardProfileSource
    {
        public bool Hidden { get; set; }

        public SeasonCardPromptInput Input { get; } = new("The Octocat", "Developer advocate", null, [], [], []);

        public List<(string Handle, bool SectionsOpenToAll)> Requests { get; } = [];

        /// <summary>The photo of the visible profile; by default the GitHub one.</summary>
        public string? AvatarUrl { get; set; } = "https://github.com/octocat.png";

        /// <summary>Loading the profile fails, as resolving an uploaded photo does without an Umbraco context.</summary>
        public bool ThrowOnLoad { get; set; }

        /// <summary>The activity a visitor sees, or null when they see none (gated, hidden or still being built).</summary>
        public SeasonCardVisitorActivity? VisitorActivity { get; set; } = new([], null);

        public List<(string Handle, bool SectionsOpenToAll)> TimelineRequests { get; } = [];

        public Task<SeasonCardVisitorActivity?> GetVisitorActivityAsync(string handle, bool sectionsOpenToAll, CancellationToken cancellationToken)
        {
            TimelineRequests.Add((handle, sectionsOpenToAll));
            return Task.FromResult(Hidden ? null : VisitorActivity);
        }

        public Task<CommunityProfile?> GetVisibleProfileAsync(string handle, CancellationToken cancellationToken)
        {
            if (ThrowOnLoad)
            {
                throw new InvalidOperationException("Wasn't able to get an UmbracoContext");
            }

            if (Hidden)
            {
                return Task.FromResult<CommunityProfile?>(null);
            }

            var profile = SeasonCardTestProfiles.Profile(handle);
            return Task.FromResult<CommunityProfile?>(profile with { Identity = profile.Identity with { AvatarUrl = AvatarUrl } });
        }

        public Task<SeasonCardPromptInput?> GetPromptInputAsync(string handle, bool sectionsOpenToAll, int seasonYear, CancellationToken cancellationToken)
        {
            Requests.Add((handle, sectionsOpenToAll));
            return Task.FromResult(Hidden ? null : Input);
        }
    }
}
