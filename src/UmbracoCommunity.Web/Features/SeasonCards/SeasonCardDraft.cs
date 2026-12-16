namespace UmbracoCommunity.Web.Features.SeasonCards;

/// <summary>
/// A card as the model answered it, before any checking: the animal, the line about why it fits, the model's plan for
/// the drawing, the SVG text, the longer personal story and where to hide the Umbraco "U" in the drawing (drawn by the
/// code, see <see cref="SeasonCardLogo"/>). Nothing here is shown or stored as it is (see
/// <see cref="SeasonCardService"/>), and the plan is never stored, shown or logged at all: it only makes the model think
/// the drawing through before writing it.
/// </summary>
/// <remarks>
/// The order of the parameters is the order of the fields in the output schema (<c>AIOutputSchema.FromType</c>), and so
/// the order the model writes them in: <see cref="Plan"/> must stay before <see cref="Svg"/>. <see cref="AnimalKind"/>
/// is one of <see cref="SeasonCardAnimalKinds.All"/>; any other answer is stored as no kind, never a reason to redraw.
/// </remarks>
public sealed record SeasonCardDraft(
    string? AnimalName,
    string? Reason,
    string? Plan,
    string? Svg,
    string? Story = null,
    SeasonCardLogoPlacement? Logo = null,
    string? AnimalKind = null);
