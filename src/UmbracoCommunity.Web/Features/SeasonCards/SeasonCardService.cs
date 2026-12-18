using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Umbraco.Cms.Core.Cache;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.Data.Entities;
using UmbracoCommunity.Web.Features.SeasonCards.Data;
using UmbracoCommunity.Web.Features.SeasonCards.Svg;

namespace UmbracoCommunity.Web.Features.SeasonCards;

/// <summary>
/// Makes, keeps and looks up season cards. A member can make up to <see cref="SeasonCardOptions.MaxCardsPerSeason"/>
/// cards per season, each with its own share id, one after another if they like; then they are done for the season (cards are never replaced or removed). Requests for one member run one at a time
/// (a lock per member here, and the unique index on the card's place across servers), and nothing is stored unless the
/// model's answer passes every check (<see cref="SeasonCardSvgSanitizer"/> for the drawing). Each model call is given
/// up after <see cref="SeasonCardOptions.GenerationTimeoutSeconds"/> and tried once more. The model is told only what
/// the member's public profile shows a visitor (<see cref="ISeasonCardProfileSource"/>). Logs never carry profile text,
/// the prompt or the model's plan, at most the member key.
/// </summary>
public sealed partial class SeasonCardService
{
    private const string ModelDownCacheKey = "SeasonCard:modelDown";
    private static readonly TimeSpan ModelDownDuration = TimeSpan.FromMinutes(2);

    /// <summary>How long whether a member has made a card this season is remembered (see <see cref="HasCardAsync"/>).</summary>
    internal static readonly TimeSpan HasCardCacheDuration = TimeSpan.FromMinutes(2);

    // Requests for the same member wait for each other; different members rarely share a lock.
    private static readonly SemaphoreSlim[] MemberLocks = [.. Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1))];

    // Members whose card is being drawn on this server right now, with how many drawings are running for them. Only this
    // server knows: with several servers, the panel served by another one doesn't say a card is being drawn and offers
    // the button. Pressing it there doesn't use up a second card while the first is drawing: both servers start from the
    // same stored cards and so pick the same place number, the unique index lets only one save, and the other request
    // gets that card back (AddOrGetExistingAsync). The model is asked twice then, and the lock below only covers requests
    // on one server.
    private static readonly ConcurrentDictionary<Guid, int> Drawing = new();

    private readonly SeasonCardStore _store;
    private readonly MemberProfileStore _profileStore;
    private readonly Profiles.Blocking.IBlockedAccounts? _blockedAccounts;
    private readonly ISeasonCardProfileSource _profileSource;
    private readonly ISeasonCardGenerator _generator;
    private readonly ISeasonCardAnimalGroupPicker _animalGroups;
    private readonly AppCaches _appCaches;
    private readonly IOptionsMonitor<SeasonCardOptions> _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SeasonCardService> _logger;

    public SeasonCardService(
        SeasonCardStore store,
        MemberProfileStore profileStore,
        ISeasonCardProfileSource profileSource,
        ISeasonCardGenerator generator,
        ISeasonCardAnimalGroupPicker animalGroups,
        AppCaches appCaches,
        IOptionsMonitor<SeasonCardOptions> options,
        TimeProvider timeProvider,
        ILogger<SeasonCardService> logger,
        Profiles.Blocking.IBlockedAccounts? blockedAccounts = null)
    {
        _blockedAccounts = blockedAccounts;
        _store = store;
        _profileStore = profileStore;
        _profileSource = profileSource;
        _generator = generator;
        _animalGroups = animalGroups;
        _appCaches = appCaches;
        _options = options;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>How many cards a member can make per season, at least 1.</summary>
    public int MaxCardsPerSeason => Math.Max(1, _options.CurrentValue.MaxCardsPerSeason);

    /// <summary>True while a card for the member is being drawn on this server (see the note on <c>Drawing</c>).</summary>
    public static bool IsDrawing(Guid memberKey) => Drawing.TryGetValue(memberKey, out var count) && count > 0;

    /// <summary>The member's cards for the season, newest first (empty before they have made one).</summary>
    public Task<List<SeasonCardEntity>> ListAsync(Guid memberKey, int seasonYear, CancellationToken cancellationToken = default) =>
        _store.ListAsync(memberKey, seasonYear, cancellationToken);

    /// <summary>
    /// True when the member has made at least one card for the season. Asked on every page a signed-in member views (the
    /// header's "new" marker), so the answer is kept in the runtime cache for <see cref="HasCardCacheDuration"/>, per
    /// member and season; a card made on this server sets it straight away, on another server the marker goes when the
    /// cached answer expires. Throws when the store can't be read: the caller decides how to fail.
    /// </summary>
    public async Task<bool> HasCardAsync(Guid memberKey, int seasonYear, CancellationToken cancellationToken = default)
    {
        var key = HasCardCacheKey(memberKey, seasonYear);
        if (_appCaches.RuntimeCache.Get(key) is bool cached)
        {
            return cached;
        }

        var hasCard = await _store.AnyAsync(memberKey, seasonYear, cancellationToken);
        _appCaches.RuntimeCache.Insert(key, () => hasCard, HasCardCacheDuration);
        return hasCard;
    }

    internal static string HasCardCacheKey(Guid memberKey, int seasonYear) => $"SeasonCard:hasCard:{memberKey:N}:{seasonYear}";

    /// <summary>
    /// Makes the member's next card for the season. Refused (with a message, and their cards unchanged) when they have
    /// made all <see cref="MaxCardsPerSeason"/> already (<see cref="SeasonCardCreateResult.LimitReached"/>), when they
    /// have no finished profile or their profile is hidden, and when the model fails twice.
    /// <para>
    /// A request that has to wait because another request for the member is already making a card (a member who came
    /// back and pressed the button again) gets that card back, if one was stored while it waited, instead of making
    /// another; only when none was (the other request failed) does it draw one itself.
    /// </para>
    /// </summary>
    /// <param name="memberKey">The signed-in member.</param>
    /// <param name="seasonYear">The season, already checked as open to this member (see <see cref="SeasonCardAccessService"/>).</param>
    /// <param name="sectionsOpenToAll">The tenant's setting for whether visitors see profile activity.</param>
    /// <param name="cancellationToken">
    /// Stops the work. Pass a token that outlives the request (the API passes the app's stopping token), so the card is
    /// still drawn and stored when the member leaves the page; each model call is bounded by
    /// <see cref="SeasonCardOptions.GenerationTimeoutSeconds"/>.
    /// </param>
    public async Task<SeasonCardCreateResult> CreateNextAsync(
        Guid memberKey,
        int seasonYear,
        bool sectionsOpenToAll,
        CancellationToken cancellationToken = default)
    {
        var options = _options.CurrentValue;
        var maxCards = MaxCardsPerSeason;
        var memberLock = LockFor(memberKey);
        int? countBeforeWaiting = null;
        var waitStartedUtc = DateTime.MaxValue;
        if (!memberLock.Wait(0))
        {
            waitStartedUtc = _timeProvider.GetUtcNow().UtcDateTime;
            countBeforeWaiting = (await _store.ListAsync(memberKey, seasonYear, cancellationToken)).Count;
            await memberLock.WaitAsync(cancellationToken);
        }

        try
        {
            var existing = await _store.ListAsync(memberKey, seasonYear, cancellationToken);

            // Another request was making a card while this one waited, and stored it: that is the card this one asked for.
            // (The time covers a card stored between the wait starting and the count being read.)
            if (countBeforeWaiting is { } before && existing.Count > 0 && (existing.Count > before || existing[0].CreatedUtc >= waitStartedUtc))
            {
                return SeasonCardCreateResult.Success(existing[0], Math.Max(0, maxCards - existing.Count));
            }

            if (existing.Count >= maxCards)
            {
                return SeasonCardCreateResult.AllMade(maxCards);
            }

            var (input, error) = await PrepareAsync(memberKey, sectionsOpenToAll, seasonYear, cancellationToken);
            if (input == null)
            {
                return SeasonCardCreateResult.Failure(error!);
            }

            // A random group of animals to look in first, so cards vary across members (never logged), and the member's
            // earlier cards, so the model picks another animal (and a repeat is asked for again).
            input = input with
            {
                AnimalGroup = _animalGroups.Pick(),
                ExistingAnimals = [.. existing.OrderBy(c => c.Number).Select(c => c.AnimalName)],
            };

            Drawing.AddOrUpdate(memberKey, 1, (_, count) => count + 1);
            try
            {
                return await DrawAndStoreAsync(memberKey, seasonYear, input, existing, maxCards, cancellationToken);
            }
            finally
            {
                if (Drawing.AddOrUpdate(memberKey, 0, (_, count) => count - 1) <= 0)
                {
                    Drawing.TryRemove(KeyValuePair.Create(memberKey, 0));
                }
            }
        }
        finally
        {
            memberLock.Release();
        }
    }

    private async Task<SeasonCardCreateResult> DrawAndStoreAsync(
        Guid memberKey,
        int seasonYear,
        SeasonCardPromptInput input,
        List<SeasonCardEntity> existing,
        int maxCards,
        CancellationToken cancellationToken)
    {
        if (await DrawAsync(memberKey, input, cancellationToken) is not { } valid)
        {
            return SeasonCardCreateResult.Failure(SeasonCardCreateResult.TryAgainLaterError);
        }

        var number = existing.Count == 0 ? 1 : existing.Max(c => c.Number) + 1;
        var stored = await _store.AddOrGetExistingAsync(
            new SeasonCardEntity
            {
                MemberKey = memberKey,
                SeasonYear = seasonYear,
                Number = number,
                AnimalName = valid.AnimalName,
                AnimalKind = valid.AnimalKind,
                Reason = valid.Reason,
                Svg = valid.Svg,
                Story = valid.Story,
                ShareId = NewShareId(),
                CreatedUtc = _timeProvider.GetUtcNow().UtcDateTime,
            },
            cancellationToken);
        _logger.LogInformation("Season card {SeasonYear} number {Number} stored for member {MemberKey}", seasonYear, number, memberKey);
        _appCaches.RuntimeCache.Insert(HasCardCacheKey(memberKey, seasonYear), () => true, HasCardCacheDuration);
        return SeasonCardCreateResult.Success(stored, Math.Max(0, maxCards - (existing.Count + 1)));
    }

    /// <summary>
    /// The card behind a share link, as the share page shows it, or null when there is no such card or the member's
    /// profile is hidden now (the card is then not shown anywhere).
    /// </summary>
    public async Task<SeasonCardShare?> GetShareAsync(string shareId, CancellationToken cancellationToken = default)
    {
        if (!IsShareId(shareId))
        {
            return null;
        }

        var card = await _store.GetByShareIdAsync(shareId, cancellationToken);
        if (card == null)
        {
            return null;
        }

        var member = await _profileStore.GetByMemberKeyAsync(card.MemberKey, cancellationToken);
        if (member == null)
        {
            return null;
        }

        var profile = await _profileSource.GetVisibleProfileAsync(member.GitHubHandle, cancellationToken);
        if (profile == null)
        {
            return null;
        }

        return new SeasonCardShare(card.ShareId, profile.Handle, profile.Identity.DisplayName, card.AnimalName, card.Reason, card.Svg, card.SeasonYear, card.Story, profile.Identity.AvatarUrl);
    }

    /// <summary>
    /// What the member did in the year the card wraps up (<see cref="SeasonCardYearStats"/>), for the share page, or
    /// null when a visitor to the member's profile page wouldn't see that activity (the profile is hidden, the tenant
    /// doesn't show activity sections to visitors, the timeline is still being built), or when there is nothing to
    /// count. The same rules as the profile page for an anonymous visitor, whoever views the share page, as share links
    /// travel; the member's choices (sections switched off, hidden items) apply. Uses the profile page's cached activity.
    /// </summary>
    public async Task<SeasonCardYearStats?> GetYearStatsAsync(SeasonCardShare share, bool sectionsOpenToAll, CancellationToken cancellationToken = default)
    {
        var activity = await _profileSource.GetVisitorActivityAsync(share.Handle, sectionsOpenToAll, cancellationToken);
        return activity == null
            ? null
            : SeasonCardYearStats.For(
                activity.Timeline,
                share.SeasonYear,
                DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime),
                activity.ForumStats?.Replies ?? 0,
                activity.ActivityCounts?.GetValueOrDefault(ProfileActivityGraph.IssueCommentsKey) ?? 0,
                activity.ActivityCounts?.GetValueOrDefault(ProfileActivityGraph.ReviewsKey) ?? 0);
    }

    /// <summary>
    /// The stored drawing of the card behind a share link, for its share image, or null when there is no such card or
    /// the member's profile is hidden now. Unlike <see cref="GetShareAsync"/> it doesn't build the profile (no photo,
    /// links or badges): the image is served from a plain endpoint without an Umbraco context, where resolving an
    /// uploaded photo's media URL would fail, and it needs nothing but the drawing.
    /// </summary>
    public async Task<string?> GetShareImageSvgAsync(string shareId, CancellationToken cancellationToken = default)
    {
        if (!IsShareId(shareId) || await _store.GetByShareIdAsync(shareId, cancellationToken) is not { } card)
        {
            return null;
        }

        var member = await _profileStore.GetByMemberKeyAsync(card.MemberKey, cancellationToken);
        return member != null
            && MemberProfileDataProvider.IsShownToVisitors(member)
            && (_blockedAccounts == null || !await _blockedAccounts.IsBlockedMemberAsync(member.MemberKey, member.GitHubHandle, cancellationToken))
            ? card.Svg
            : null;
    }

    /// <summary>True for something shaped like a share id (<see cref="NewShareId"/>): 22 URL-safe base64 characters.</summary>
    public static bool IsShareId(string? value) => value != null && ShareIdPattern().IsMatch(value);

    /// <summary>A new share id: 128 random bits, URL-safe base64 without padding.</summary>
    public static string NewShareId() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16));

    /// <summary>
    /// Checks and cleans the model's answer: the animal's name, its kind (one of <see cref="SeasonCardAnimalKinds.All"/>,
    /// else null; never a reason to ask again), the reason (one line, no numbers, cut at a word to
    /// <see cref="SeasonCardPrompt.MaxReasonLength"/>), the drawing (sanitised, with the Umbraco U added, see <see cref="SeasonCardLogo"/>) and the story (<see cref="CleanStory"/>).
    /// Null when any of them doesn't pass, or when the animal is one of <paramref name="existingAnimals"/> (compared
    /// trimmed and ignoring case), so the model is asked once more.
    /// </summary>
    internal static (string AnimalName, string? AnimalKind, string Reason, string Svg, string Story)? Validate(SeasonCardDraft? draft, IReadOnlyCollection<string>? existingAnimals = null)
    {
        if (draft == null)
        {
            return null;
        }

        var name = Collapse(draft.AnimalName).Trim('"', '\'', '.', ' ');
        if (name.Length == 0 || name.Length > SeasonCardPrompt.MaxAnimalNameLength || !AnimalNamePattern().IsMatch(name))
        {
            return null;
        }

        if (existingAnimals?.Any(existing => string.Equals(Collapse(existing), name, StringComparison.OrdinalIgnoreCase)) == true)
        {
            return null;
        }

        var reason = Collapse(draft.Reason).Trim('"', ' ');
        if (reason.Length == 0 || reason.Length > SeasonCardEntity.MaxReasonLength * 2 || reason.Any(char.IsDigit))
        {
            return null;
        }

        if (reason.Length > SeasonCardPrompt.MaxReasonLength)
        {
            var cut = reason[..(SeasonCardPrompt.MaxReasonLength - 1)];
            var lastSpace = cut.LastIndexOf(' ');
            reason = (lastSpace > 40 ? cut[..lastSpace] : cut).TrimEnd(',', ';', ':', ' ') + "…";
        }

        // The model's drawing, made safe, with the Umbraco U hidden in it where the model said (or a default spot).
        if (!SeasonCardSvgSanitizer.TrySanitize(draft.Svg, out var drawing) || SeasonCardLogo.AddTo(drawing, draft.Logo) is not { } svg)
        {
            return null;
        }

        if (CleanStory(draft.Story) is not { } story)
        {
            return null;
        }

        return (char.ToUpperInvariant(name[0]) + name[1..], SeasonCardAnimalKinds.Normalize(draft.AnimalKind), reason, svg, story);
    }

    private static SemaphoreSlim LockFor(Guid memberKey) => MemberLocks[(memberKey.GetHashCode() & int.MaxValue) % MemberLocks.Length];

    // What the model may be told, or why there is no card to make.
    private async Task<(SeasonCardPromptInput? Input, string? Error)> PrepareAsync(Guid memberKey, bool sectionsOpenToAll, int seasonYear, CancellationToken cancellationToken)
    {
        var member = await _profileStore.GetByMemberKeyAsync(memberKey, cancellationToken);
        if (member is not { OnboardingStatus: OnboardingStatus.Completed })
        {
            return (null, SeasonCardCreateResult.NoProfileError);
        }

        var input = await _profileSource.GetPromptInputAsync(member.GitHubHandle, sectionsOpenToAll, seasonYear, cancellationToken);
        if (input == null)
        {
            return (null, SeasonCardCreateResult.HiddenProfileError);
        }

        return _appCaches.RuntimeCache.Get(ModelDownCacheKey) is not null
            ? (null, SeasonCardCreateResult.TryAgainLaterError)
            : (input, null);
    }

    // Asks the model, with one retry: a second go usually fixes a malformed drawing or a call that timed out. Null when
    // neither answer passes.
    private async Task<(string AnimalName, string? AnimalKind, string Reason, string Svg, string Story)?> DrawAsync(Guid memberKey, SeasonCardPromptInput input, CancellationToken cancellationToken)
    {
        var timeout = TimeSpan.FromSeconds(_options.CurrentValue.GenerationTimeoutSeconds is > 0 and var seconds
            ? seconds
            : SeasonCardOptions.DefaultGenerationTimeoutSeconds);

        for (var attempt = 1; attempt <= 2; attempt++)
        {
            SeasonCardDraft draft;
            try
            {
                using var attemptToken = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                attemptToken.CancelAfter(timeout);
                draft = await _generator.GenerateAsync(input, attemptToken.Token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Season card model call failed for member {MemberKey} (attempt {Attempt})", memberKey, attempt);
                if (attempt == 2)
                {
                    _appCaches.RuntimeCache.Insert(ModelDownCacheKey, () => true, ModelDownDuration);
                }

                continue;
            }

            if (Validate(draft, input.ExistingAnimals) is { } valid)
            {
                return valid;
            }

            _logger.LogWarning("Season card answer for member {MemberKey} did not pass the checks (attempt {Attempt})", memberKey, attempt);
        }

        return null;
    }

    /// <summary>
    /// The story as plain text: markup taken out, whitespace collapsed, cut at a sentence (or else a word) with "…" when
    /// longer than <see cref="SeasonCardPrompt.MaxStoryLength"/>. Null when nothing is left. Digits are allowed: titles
    /// quoted from the profile can carry years and versions.
    /// </summary>
    internal static string? CleanStory(string? value)
    {
        var text = Collapse(System.Net.WebUtility.HtmlDecode(MarkupPattern().Replace(value ?? string.Empty, " "))).Trim('"', ' ');

        // Anything that still looks like markup after the tags are gone (a stray < or >) is left out too.
        text = Collapse(text.Replace('<', ' ').Replace('>', ' '));
        if (text.Length == 0)
        {
            return null;
        }

        if (text.Length <= SeasonCardPrompt.MaxStoryLength)
        {
            return text;
        }

        var cut = text[..(SeasonCardPrompt.MaxStoryLength - 1)];
        var sentenceEnd = cut.LastIndexOfAny(['.', '!', '?']);
        if (sentenceEnd > SeasonCardPrompt.MaxStoryLength / 2)
        {
            return cut[..(sentenceEnd + 1)];
        }

        var lastSpace = cut.LastIndexOf(' ');
        return (lastSpace > 0 ? cut[..lastSpace] : cut).TrimEnd(',', ';', ':', ' ') + "…";
    }

    private static string Collapse(string? value) =>
        value == null ? string.Empty : string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    [GeneratedRegex(@"<[^>]*>")]
    private static partial Regex MarkupPattern();

    [GeneratedRegex(@"^[A-Za-z0-9_-]{22}$")]
    private static partial Regex ShareIdPattern();

    [GeneratedRegex(@"^\p{L}[\p{L}\p{M} '’-]*$")]
    private static partial Regex AnimalNamePattern();
}
