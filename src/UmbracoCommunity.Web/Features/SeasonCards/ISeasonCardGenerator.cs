namespace UmbracoCommunity.Web.Features.SeasonCards;

/// <summary>Asks a model for a season card. Throws when the model can't be reached or answers in the wrong shape.</summary>
public interface ISeasonCardGenerator
{
    Task<SeasonCardDraft> GenerateAsync(SeasonCardPromptInput input, CancellationToken cancellationToken);
}
