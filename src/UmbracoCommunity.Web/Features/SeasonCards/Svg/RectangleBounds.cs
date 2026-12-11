namespace UmbracoCommunity.Web.Features.SeasonCards.Svg;

/// <summary>A pixel rectangle: <see cref="Left"/>/<see cref="Top"/> inclusive, <see cref="Right"/>/<see cref="Bottom"/> exclusive.</summary>
public readonly record struct RectangleBounds(int Left, int Top, int Right, int Bottom);
