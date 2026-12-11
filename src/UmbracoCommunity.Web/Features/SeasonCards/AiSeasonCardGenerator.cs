using Microsoft.Extensions.AI;
using Umbraco.AI.Core.Chat;
using Umbraco.AI.Extensions;

namespace UmbracoCommunity.Web.Features.SeasonCards;

/// <summary>
/// Draws a season card with Umbraco.AI, as an inline chat (<see cref="SeasonCardPrompt.ChatAlias"/>) constrained to the
/// <see cref="SeasonCardDraft"/> shape by a structured output schema. Uses the chat profile with alias
/// <see cref="SeasonCardPrompt.ProfileAlias"/> when it exists (<see cref="ISeasonCardProfileLookup"/>), otherwise the
/// default chat profile. The prompt is
/// <see cref="SeasonCardPrompt"/>.
/// </summary>
public sealed class AiSeasonCardGenerator : ISeasonCardGenerator
{
    private readonly IAIChatService _chatService;
    private readonly ISeasonCardProfileLookup _profileLookup;

    public AiSeasonCardGenerator(IAIChatService chatService, ISeasonCardProfileLookup profileLookup)
    {
        _chatService = chatService;
        _profileLookup = profileLookup;
    }

    public async Task<SeasonCardDraft> GenerateAsync(SeasonCardPromptInput input, CancellationToken cancellationToken)
    {
        ChatMessage[] messages =
        [
            new(ChatRole.System, SeasonCardPrompt.Instructions),
            new(ChatRole.User, SeasonCardPrompt.UserMessage(input)),
        ];

        var profileAlias = await _profileLookup.GetProfileAliasAsync(cancellationToken);
        var response = await _chatService.GetChatResponseAsync(
            chat =>
            {
                chat
                    .WithAlias(SeasonCardPrompt.ChatAlias)
                    .WithName(SeasonCardPrompt.ChatName)
                    .WithOutputSchema(AIOutputSchema.FromType<SeasonCardDraft>());
                if (profileAlias != null)
                {
                    chat.WithProfile(profileAlias);
                }
            },
            messages,
            cancellationToken);

        return response.GetResult<SeasonCardDraft>();
    }
}
