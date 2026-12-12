using Moq;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Models;
using UmbracoCommunity.Web.Features.SeasonCards;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.SeasonCards;

public class SeasonCardPromptInputTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    // A profile with activity, the way ProfileActivityService returns it: some items hidden by the member, one
    // section switched off, one item pinned.
    private static CommunityProfile ProfileWithChoices() =>
        SeasonCardTestProfiles.Profile() with
        {
            Identity = SeasonCardTestProfiles.Profile().Identity with { MvpYears = [2024, 2026], IsMvp = true },
            BlogPosts =
            [
                new ProfileBlogPost("Shown blog post", "https://blog.example/1", Now.AddDays(-1), "Blog", ActivityId: "b1"),
                new ProfileBlogPost("Hidden blog post", "https://blog.example/2", Now.AddDays(-2), "Blog", ActivityId: "b2"),
            ],
            SocialPosts =
            [
                new ProfileSocialPost("Mastodon", "https://social.example/1", "Post in a switched-off section", Now.AddDays(-3), "s1"),
            ],
            Packages =
            [
                new ProfilePackage("Pinned package", "https://nuget.example/p", ["1.0.0"], ActivityId: "p1", Date: Now.AddDays(-30), IsNew: true),
            ],
            DisplayChoices = new ProfileDisplayChoices(
                HiddenSections: [PlatformActivityGroups.Social],
                HiddenActivityIds: ["b2"],
                Pins: [new ProfilePin("p1", "My first package")]),
        };

    [Fact]
    public void Only_what_the_profile_shows_a_visitor_goes_to_the_model()
    {
        // The same steps the profile page takes for a visitor.
        var shown = ProfileDisplay.Apply(ProfileWithChoices());
        var input = SeasonCardPromptInput.From(shown, ProfileTimeline.Entries(shown));

        var message = SeasonCardPrompt.UserMessage(input);

        Assert.Contains("The Octocat", message);
        Assert.Contains("Developer advocate", message);
        Assert.Contains("Loves packages and meetups.", message);
        Assert.Contains("Shown blog post", message);
        Assert.Contains("Pinned package", message);
        Assert.Contains("My first package", message);
        Assert.Contains("2026, 2024", message);
        Assert.DoesNotContain("Hidden blog post", message);
        Assert.DoesNotContain("switched-off section", message);
    }

    [Fact]
    public void Nothing_private_is_sent()
    {
        var shown = ProfileDisplay.Apply(ProfileWithChoices());
        var input = SeasonCardPromptInput.From(shown, ProfileTimeline.Entries(shown));

        var message = SeasonCardPrompt.UserMessage(input) + SeasonCardPrompt.Instructions;

        // No address at all: the profile model has no email, and no link reaches the prompt either.
        Assert.DoesNotContain("@", message);
        Assert.DoesNotContain("https://", message);
        Assert.Equivalent(
            new[] { "DisplayName", "Headline", "Bio", "MvpYears", "Pinned", "RecentActivity", "Involvement", "SeasonYear", "EarlierActivity", "ExistingAnimals", "AnimalGroup" },
            typeof(SeasonCardPromptInput).GetProperties().Select(p => p.Name),
            strict: true);
    }

    [Fact]
    public void The_input_is_kept_compact()
    {
        var longText = new string('x', 5000);
        var profile = SeasonCardTestProfiles.Profile(displayName: longText, headline: longText, bio: longText) with
        {
            BlogPosts = [.. Enumerable.Range(0, 50).Select(i => new ProfileBlogPost($"{i} {longText}", $"https://blog.example/{i}", Now.AddDays(-i), "Blog"))],
        };

        var input = SeasonCardPromptInput.From(profile, ProfileTimeline.Entries(profile));

        Assert.True(input.DisplayName.Length <= SeasonCardPromptInput.MaxNameLength + 1);
        Assert.True(input.Headline!.Length <= SeasonCardPromptInput.MaxHeadlineLength + 1);
        Assert.True(input.Bio!.Length <= SeasonCardPromptInput.MaxBioLength + 1);
        Assert.Equal(SeasonCardPromptInput.DefaultPerSection, input.RecentActivity.Count); // one section gives only its newest few
        Assert.All(input.RecentActivity, line => Assert.True(line.Length < SeasonCardPromptInput.MaxTitleLength + 30));
        Assert.True(SeasonCardPrompt.UserMessage(input).Length < 4000);
    }

    [Fact]
    public void Every_section_reaches_the_model_with_repositories_and_event_roles_however_busy_the_others_are()
    {
        var profile = SeasonCardTestProfiles.Profile() with
        {
            SocialPosts = [.. Enumerable.Range(0, 40).Select(i => new ProfileSocialPost("Mastodon", $"https://social.example/{i}", $"Post {i}", Now.AddHours(-i), $"s{i}"))],
            PullRequests =
            [
                new ProfileGitHubItem("Fix the block grid sorter", "https://github.com/umbraco/Umbraco-CMS/pull/1", "umbraco/Umbraco-CMS", Now.AddDays(-60), "pr1"),
            ],
            Issues =
            [
                new ProfileGitHubItem("Docs miss the v17 upgrade step", "https://github.com/umbraco/UmbracoDocs/issues/2", "umbraco/UmbracoDocs", Now.AddDays(-70), "i1"),
            ],
            Meetups =
            [
                new ProfileMeetup("Spoke at", "Codegarden", null, Now.AddDays(-200)) { Spoke = true, Hosted = true },
                new ProfileMeetup("Signed up", "Umbraco Spark", null, Now.AddDays(-10)),
                new ProfileMeetup("Hosted", "Copenhagen meetup", null, Now.AddDays(-100)) { Hosted = true },
            ],
            OtherActivities =
            [
                new ProfileOtherActivity("Talk", "Umbraco in Docker on a Raspberry Pi", "https://talk.example/1", Now.AddDays(-30)) { IsTalk = true },
            ],
        };

        var input = SeasonCardPromptInput.From(profile, ProfileTimeline.Entries(profile));

        Assert.Contains("Pull requests (umbraco/Umbraco-CMS): Fix the block grid sorter", input.RecentActivity);
        Assert.Contains("Issues (umbraco/UmbracoDocs): Docs miss the v17 upgrade step", input.RecentActivity);
        Assert.Equal(new[]
        {
            "Events (hosted): Copenhagen meetup",
            "Events (spoke at and hosted): Codegarden",
            "Events: Umbraco Spark",
        }, input.RecentActivity.Where(l => l.StartsWith("Events")));
        Assert.Contains("Other activity (a talk they gave): Umbraco in Docker on a Raspberry Pi", input.RecentActivity);
        Assert.Equal(SeasonCardPromptInput.PerSection[PlatformActivityGroups.Social], input.RecentActivity.Count(l => l.StartsWith("Social")));
    }

    [Fact]
    public void The_ways_they_took_part_are_named_without_any_numbers()
    {
        var profile = SeasonCardTestProfiles.Profile() with
        {
            ForumStats = new PlatformForumStats(TopicsCreated: 0, Replies: 56, Solutions: 0),
            Meetups = [new ProfileMeetup("Spoke at", "Codegarden", null, Now.AddDays(-20)) { Spoke = true }],
        };
        var counts = new Dictionary<string, int>
        {
            [PlatformActivityGroups.PullRequests] = 99,
            [ProfileActivityGraph.ReviewsKey] = 30,
            [ProfileActivityGraph.IssueCommentsKey] = 212,
            [PlatformActivityGroups.Issues] = 0,
        };

        var input = SeasonCardPromptInput.From(profile, ProfileTimeline.Entries(profile), counts);
        var message = SeasonCardPrompt.UserMessage(input);

        Assert.Equal(new[]
        {
            "replied to forum topics",
            "got pull requests merged into Umbraco projects",
            "reviewed pull requests",
            "commented on issues",
            "gave talks",
        }, input.Involvement);
        Assert.Contains("Ways they have taken part in the community: replied to forum topics; got pull requests", message);
        Assert.DoesNotContain("99", message);
        Assert.DoesNotContain("212", message);
        Assert.DoesNotContain("56", message);
        Assert.DoesNotContain("30", message);
    }

    [Fact]
    public void The_instructions_fix_the_style_and_the_palette()
    {
        var instructions = SeasonCardPrompt.Instructions;

        Assert.Contains("viewBox=\"0 0 400 400\"", instructions);
        Assert.Contains("No gradients", instructions);
        Assert.Contains("- story: two to four sentences", instructions);
        Assert.Contains("200 to 450 characters", instructions);
        Assert.Contains("no invented", instructions);
        Assert.Contains("Don't repeat the reason sentence", instructions);
        Assert.Contains("under 150 characters", instructions);
        Assert.Contains("light touch of", instructions);
        Assert.Contains("never a joke at the member's expense", instructions);
        foreach (var colour in SeasonCardPalette.Colours)
        {
            Assert.Contains(colour, instructions);
        }
    }

    [Fact]
    public async Task A_hidden_profile_gives_no_input_and_only_the_visitor_view_is_ever_asked_for()
    {
        var provider = new Mock<IProfileDataProvider>(MockBehavior.Strict);
        provider.Setup(p => p.GetProfileAsync("octocat", false, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CommunityProfile?)null);

        // The activity service isn't reached for a hidden profile.
        var source = new SeasonCardProfileSource(provider.Object, null!);

        Assert.Null(await source.GetPromptInputAsync("octocat", sectionsOpenToAll: true, seasonYear: 2026, CancellationToken.None));
        Assert.Null(await source.GetVisibleProfileAsync("octocat", CancellationToken.None));
        provider.Verify(p => p.GetProfileAsync(It.IsAny<string>(), true, It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Without_open_sections_a_visitor_sees_only_the_identity_and_so_does_the_model()
    {
        var provider = new Mock<IProfileDataProvider>(MockBehavior.Strict);
        provider.Setup(p => p.GetProfileAsync("octocat", false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ProfileWithChoices());

        // Activity isn't loaded when the tenant doesn't show the sections to everyone.
        var source = new SeasonCardProfileSource(provider.Object, null!);

        var input = await source.GetPromptInputAsync("octocat", sectionsOpenToAll: false, seasonYear: 2026, CancellationToken.None);

        Assert.Equal("The Octocat", input!.DisplayName);
        Assert.Empty(input.RecentActivity);
        Assert.Empty(input.Pinned);
    }

    [Fact]
    public void The_animals_of_earlier_cards_are_listed_outside_the_profile_data_and_the_model_is_told_to_choose_another()
    {
        var input = new SeasonCardPromptInput("The Octocat", null, null, [], [], []) { ExistingAnimals = ["Red fox", "Meerkat"] };

        var message = SeasonCardPrompt.UserMessage(input);

        var line = "They already have cards with: Red fox, Meerkat. Choose a different animal.";
        Assert.Contains(line, message);
        Assert.True(message.IndexOf(line, StringComparison.Ordinal) > message.IndexOf("</profile>", StringComparison.Ordinal));
        Assert.Contains("choose a different animal from all of them", SeasonCardPrompt.Instructions);
    }

    [Fact]
    public void The_first_card_mentions_no_earlier_animals()
    {
        Assert.DoesNotContain("already have cards", SeasonCardPrompt.UserMessage(new SeasonCardPromptInput("The Octocat", null, null, [], [], [])));
    }

    [Fact]
    public void The_suggested_group_of_animals_is_given_outside_the_profile_data()
    {
        var input = new SeasonCardPromptInput("The Octocat", null, null, [], [], []) { AnimalGroup = "birds of prey" };

        var message = SeasonCardPrompt.UserMessage(input);

        var line = "To keep cards varied, look first among birds of prey. Pick the animal there that fits the member best; only choose from elsewhere if nothing there fits at all.";
        Assert.Contains(line, message);
        Assert.True(message.IndexOf(line, StringComparison.Ordinal) > message.IndexOf("</profile>", StringComparison.Ordinal));
        Assert.DoesNotContain("To keep cards varied", SeasonCardPrompt.UserMessage(input with { AnimalGroup = null }));
        Assert.Contains("meerkat, owl, fox", SeasonCardPrompt.Instructions);
    }

    [Fact]
    public void Instructions_ask_for_one_of_the_animal_kinds()
    {
        Assert.Contains($"animalKind: the kind of animal it is, exactly one of: {string.Join(", ", SeasonCardAnimalKinds.All)}.", SeasonCardPrompt.Instructions);
    }

    // Two blog posts this year and three from years ago.
    private static CommunityProfile ProfileAcrossYears(int postsThisYear) =>
        SeasonCardTestProfiles.Profile() with
        {
            BlogPosts =
            [
                .. Enumerable.Range(0, postsThisYear).Select(i => new ProfileBlogPost($"This year {i}", $"https://blog.example/n{i}", Now.AddDays(-10 - i), "Blog", ActivityId: $"n{i}")),
                new ProfileBlogPost("Old post A", "https://blog.example/a", new DateTimeOffset(2021, 5, 1, 0, 0, 0, TimeSpan.Zero), "Blog", ActivityId: "a"),
                new ProfileBlogPost("Old post B", "https://blog.example/b", new DateTimeOffset(2020, 5, 1, 0, 0, 0, TimeSpan.Zero), "Blog", ActivityId: "b"),
            ],
            Meetups = [new ProfileMeetup("Spoke at", "Codegarden 2019", null, new DateTimeOffset(2019, 6, 1, 0, 0, 0, TimeSpan.Zero)) { Spoke = true }],
        };

    [Fact]
    public void Only_the_year_being_wrapped_is_the_activity_and_a_quiet_year_gets_a_little_earlier_background()
    {
        var profile = ProfileAcrossYears(postsThisYear: 2);

        var input = SeasonCardPromptInput.From(profile, ProfileTimeline.Entries(profile), seasonYear: 2026);
        var message = SeasonCardPrompt.UserMessage(input);

        Assert.Equal(new[] { "Blog posts: This year 0", "Blog posts: This year 1" }, input.RecentActivity);
        Assert.Contains("Blog posts: Old post A", input.EarlierActivity);
        Assert.DoesNotContain(input.RecentActivity, l => l.Contains("Old post") || l.Contains("Codegarden"));
        Assert.DoesNotContain("gave talks", input.Involvement);
        Assert.Contains("The year being wrapped: 2026.", message);
        Assert.Contains("Their activity in 2026", message);
        Assert.True(message.IndexOf("Earlier, before 2026 (background only", StringComparison.Ordinal) > message.IndexOf("This year 1", StringComparison.Ordinal));
    }

    [Fact]
    public void A_busy_year_gets_no_earlier_background()
    {
        var profile = ProfileAcrossYears(postsThisYear: SeasonCardPromptInput.DefaultPerSection);
        profile = profile with
        {
            Packages = [.. Enumerable.Range(0, 3).Select(i => new ProfilePackage($"Package {i}", $"https://nuget.example/{i}", ["1.0.0"], ActivityId: $"p{i}", Date: Now.AddDays(-5 - i), IsNew: true))],
        };

        var input = SeasonCardPromptInput.From(profile, ProfileTimeline.Entries(profile), seasonYear: 2026);

        Assert.True(input.RecentActivity.Count >= SeasonCardPromptInput.EarlierActivityBelow);
        Assert.Empty(input.EarlierActivity);
        Assert.DoesNotContain("Earlier, before", SeasonCardPrompt.UserMessage(input));
    }

    [Fact]
    public void A_year_with_nothing_dated_says_so_and_the_instructions_keep_the_card_on_that_year()
    {
        var profile = ProfileAcrossYears(postsThisYear: 0);

        var input = SeasonCardPromptInput.From(profile, ProfileTimeline.Entries(profile), seasonYear: 2026);
        var message = SeasonCardPrompt.UserMessage(input);

        Assert.Empty(input.RecentActivity);
        Assert.Contains("Their profile shows no activity dated 2026.", message);
        Assert.True(input.EarlierActivity.Count <= SeasonCardPromptInput.MaxEarlierActivity);
        Assert.Contains("never present them as this year's", SeasonCardPrompt.Instructions);
        Assert.Contains("don't dig into the past", SeasonCardPrompt.Instructions);
    }

    [Fact]
    public void A_uProfile_is_told_as_a_feature_about_the_member_not_a_post_they_wrote()
    {
        var profile = SeasonCardTestProfiles.Profile() with
        {
            UProfiles =
            [
                new ProfileUProfile("uProfile September 2026 - Octocat", "https://umbraco.com/blog/uprofile-september-2026-octocat/", Now.AddMonths(-3),
                    ProfileUProfile.ActivityIdFor("https://umbraco.com/blog/uprofile-september-2026-octocat/")),
            ],
        };

        var input = SeasonCardPromptInput.From(profile, ProfileTimeline.Entries(profile));

        Assert.Contains(input.RecentActivity, line => line.StartsWith("Featured in uProfile", StringComparison.Ordinal) && line.Contains("uProfile September 2026 - Octocat"));
        Assert.DoesNotContain("wrote blog posts", input.Involvement);
        Assert.Contains("were featured in Umbraco's uProfile community spotlight", input.Involvement);
    }
}
