using DeskKit.Core.Look;
using DeskKit.Core.Storage;

namespace DeskKit.Core.Tests;

public sealed class AppearanceTests : IDisposable
{
    private readonly TempFolder _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Default_IsCards_FollowingTheSystem_InTheWindowsAccent() =>
        Assert.Equal(new Appearance(LookStyle.Cards, ColorMode.System, AccentColor.System), Appearance.Default);

    [Fact]
    public void Appearance_SurvivesASaveAndLoad()
    {
        var chosen = new Appearance(LookStyle.Compact, ColorMode.Dark, AccentColor.Coral);
        new JsonStore<Appearance>(_dir.File("look.json"), Appearance.Default).Update(_ => chosen);

        var loaded = new JsonStore<Appearance>(_dir.File("look.json"), Appearance.Default);

        Assert.False(loaded.WasBroken);
        Assert.Equal(chosen, loaded.Current);
    }
}
