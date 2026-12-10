namespace UmbracoCommunity.Web.Features.SeasonCards;

/// <summary>Finds the Umbraco.AI chat profile that draws season cards, if there is one.</summary>
public interface ISeasonCardProfileLookup
{
    /// <summary>
    /// <see cref="SeasonCardPrompt.ProfileAlias"/> when Umbraco.AI has a chat profile with that alias, otherwise null
    /// (the cards then use the default chat profile). Never throws for a failed lookup: that also gives null.
    /// </summary>
    Task<string?> GetProfileAliasAsync(CancellationToken cancellationToken);
}
