using DeskKit.Core.Storage;

namespace DeskKit.Core.Tests;

public sealed class JsonStoreTests : IDisposable
{
    private enum Theme { Light, Dark }

    private sealed record Server(string Host, int Port);

    private sealed record Settings(
        string Name,
        int Count,
        Theme Theme,
        Server Server,
        Dictionary<string, string> Map,
        string? Note = null);

    private static Settings Defaults() => new(
        "default", 5, Theme.Light, new Server("localhost", 80), new() { ["a"] = "1" });

    private readonly TempFolder _dir = new();

    public void Dispose() => _dir.Dispose();

    private string SettingsPath => _dir.File("settings.json");

    private JsonStore<Settings> Open() => new(SettingsPath, Defaults());

    [Fact]
    public void MissingFile_GivesTheDefaultValue()
    {
        var store = Open();

        Assert.Equal(Defaults().Name, store.Current.Name);
        Assert.False(store.WasBroken);
        Assert.False(File.Exists(SettingsPath));
    }

    [Fact]
    public void Update_IsKept_AfterRestart()
    {
        Open().Update(s => s with { Name = "changed", Theme = Theme.Dark });

        var again = Open();

        Assert.Equal("changed", again.Current.Name);
        Assert.Equal(Theme.Dark, again.Current.Theme);
        Assert.False(again.WasBroken);
    }

    [Fact]
    public void Enums_AreStoredAsText()
    {
        Open().Update(s => s with { Theme = Theme.Dark });

        Assert.Contains("\"Dark\"", File.ReadAllText(SettingsPath));
    }

    [Fact]
    public void BrokenFile_StartsOver_AndKeepsTheOldFile()
    {
        File.WriteAllText(SettingsPath, "{ not json");

        var store = Open();

        Assert.True(store.WasBroken);
        Assert.Equal("default", store.Current.Name);
        Assert.False(File.Exists(SettingsPath));
        Assert.Equal("{ not json", File.ReadAllText(_dir.File("settings.broken.json")));
    }

    [Fact]
    public void BrokenFile_ReplacesAnEarlierBrokenFile()
    {
        File.WriteAllText(_dir.File("settings.broken.json"), "from long ago");
        File.WriteAllText(SettingsPath, "{ not json");

        var store = Open();

        Assert.True(store.WasBroken);
        Assert.Equal("{ not json", File.ReadAllText(_dir.File("settings.broken.json")));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("42")]
    [InlineData("")]
    [InlineData("{\"Count\":\"many\"}")]
    [InlineData("{\"Name\":null}")]
    [InlineData("{\"Theme\":\"Sepia\"}")]
    [InlineData("{\"Server\":5}")]
    public void FileThatIsNotUsable_CountsAsBroken(string content)
    {
        File.WriteAllText(SettingsPath, content);

        var store = Open();

        Assert.True(store.WasBroken);
        Assert.Equal(Defaults().Count, store.Current.Count);
        Assert.Equal(content, File.ReadAllText(_dir.File("settings.broken.json")));
    }

    [Fact]
    public void OlderFile_StillLoads()
    {
        File.WriteAllText(SettingsPath, """{ "Name": "mine", "Removed": 1, "Server": { "Port": 9, "Extra": true } }""");

        var store = Open();

        Assert.False(store.WasBroken);
        Assert.Equal("mine", store.Current.Name);
        Assert.Equal(5, store.Current.Count);
        Assert.Equal(new Server("localhost", 9), store.Current.Server);
        Assert.Equal(Theme.Light, store.Current.Theme);
    }

    [Fact]
    public void Dictionary_GetsTheEntriesOfTheDefaultValueBack()
    {
        File.WriteAllText(SettingsPath, """{ "Map": { "b": "2" } }""");

        var store = Open();

        Assert.Equal(new Dictionary<string, string> { ["a"] = "1", ["b"] = "2" }, store.Current.Map);
    }

    [Fact]
    public void NullableProperty_CanBeNull()
    {
        File.WriteAllText(SettingsPath, """{ "Note": null }""");

        var store = Open();

        Assert.False(store.WasBroken);
        Assert.Null(store.Current.Note);
    }

    [Fact]
    public void Changed_IsRaised_AfterTheFileIsWritten()
    {
        var store = Open();
        var seenInFile = "";
        var raised = 0;
        store.Changed += () =>
        {
            raised++;
            seenInFile = File.ReadAllText(SettingsPath);
        };

        store.Update(s => s with { Name = "after" });

        Assert.Equal(1, raised);
        Assert.Contains("after", seenInFile);
    }

    [Fact]
    public void Changed_IsRaisedOutsideTheLock()
    {
        var store = Open();
        var otherThreadFinished = false;
        store.Changed += () =>
        {
            if (store.Current.Name == "outer")
                otherThreadFinished = Task.Run(() => store.Update(s => s with { Name = "inner" })).Wait(TimeSpan.FromSeconds(10));
        };

        store.Update(s => s with { Name = "outer" });

        Assert.True(otherThreadFinished);
        Assert.Equal("inner", store.Current.Name);
    }

    [Fact]
    public void Update_ThatFailsToWrite_KeepsTheOldValue()
    {
        var store = Open();
        Directory.CreateDirectory(SettingsPath);
        var raised = false;
        store.Changed += () => raised = true;

        Assert.ThrowsAny<Exception>(() => store.Update(s => s with { Name = "lost" }));

        Assert.Equal("default", store.Current.Name);
        Assert.False(raised);
    }

    [Fact]
    public void Update_ThatReturnsNull_Throws()
    {
        var store = Open();

        Assert.Throws<InvalidOperationException>(() => store.Update(_ => null!));

        Assert.Equal("default", store.Current.Name);
    }

    [Fact]
    public async Task ConcurrentUpdates_DoNotLoseAny()
    {
        var store = Open();

        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ =>
            Task.Run(() => store.Update(s => s with { Count = s.Count + 1 }))));

        Assert.Equal(25, store.Current.Count);
        Assert.Equal(25, Open().Current.Count);
    }

    [Fact]
    public void DefaultValue_ThatIsNotAJsonObject_Throws()
    {
        Assert.Throws<ArgumentException>(() => new JsonStore<List<string>>(SettingsPath, []));
    }
}
