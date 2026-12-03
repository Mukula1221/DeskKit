using DeskKit.Core.Look;

namespace DeskKit.UI.Tests;

internal static class Looks
{
    /// <summary>三種風格、兩種明暗、三種主題色的所有組合。</summary>
    public static IReadOnlyList<Appearance> All { get; } =
    [
        .. from style in Enum.GetValues<LookStyle>()
           from mode in new[] { ColorMode.Light, ColorMode.Dark }
           from accent in Enum.GetValues<AccentColor>()
           select new Appearance(style, mode, accent),
    ];
}
