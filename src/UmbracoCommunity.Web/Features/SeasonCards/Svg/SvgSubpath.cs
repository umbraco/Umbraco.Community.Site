using System.Numerics;

namespace UmbracoCommunity.Web.Features.SeasonCards.Svg;

/// <summary>One run of connected points of a shape, curves already flattened to straight lines.</summary>
public sealed record SvgSubpath(IReadOnlyList<Vector2> Points, bool Closed);
