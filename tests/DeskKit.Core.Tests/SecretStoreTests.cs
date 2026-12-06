using DeskKit.Core.Secrets;

namespace DeskKit.Core.Tests;

public class SecretStoreTests
{
    [Fact]
    public void Write_ThenRead_GivesTheValue_AndWriteAgainReplacesIt()
    {
        var store = new MemorySecretStore();

        Assert.Null(store.Read("pw"));
        store.Write("pw", "one");
        store.Write("pw", "two");

        Assert.Equal("two", store.Read("pw"));
    }

    [Fact]
    public void Delete_RemovesTheValue_AndUnknownNameDoesNothing()
    {
        var store = new MemorySecretStore();
        store.Write("pw", "one");

        store.Delete("pw");
        store.Delete("never-existed");

        Assert.Null(store.Read("pw"));
    }

    [Fact]
    public void DeleteStartingWith_DeletesOnlyMatchingNames()
    {
        var store = new MemorySecretStore();
        store.Write("connection/demo/password@x", "one");
        store.Write("connection/demo/token@y", "two");
        store.Write("connection/demo2/password@x", "three");

        store.DeleteStartingWith("connection/demo/");

        Assert.Null(store.Read("connection/demo/password@x"));
        Assert.Null(store.Read("connection/demo/token@y"));
        Assert.Equal("three", store.Read("connection/demo2/password@x"));
    }

    [Fact]
    public void DeleteStartingWith_NothingMatches_DoesNothing()
    {
        var store = new MemorySecretStore();
        store.Write("pw", "one");

        store.DeleteStartingWith("other/");

        Assert.Equal("one", store.Read("pw"));
    }

    [Fact]
    public void DeleteStartingWith_EmptyOrWildcard_Throws()
    {
        var store = new MemorySecretStore();
        store.Write("pw", "one");

        foreach (var prefix in new[] { "", "a*", "a\0" })
            Assert.Equal("prefix", Assert.Throws<ArgumentException>(() => store.DeleteStartingWith(prefix)).ParamName);

        Assert.Equal("one", store.Read("pw"));
    }

    [Fact]
    public void DeleteStartingWith_Null_Throws() =>
        Assert.Throws<ArgumentNullException>(() => new MemorySecretStore().DeleteStartingWith(null!));

    [Fact]
    public void ToString_DoesNotShowTheSecrets()
    {
        var store = new MemorySecretStore();
        store.Write("pw", "hunter2-secret");

        Assert.DoesNotContain("hunter2-secret", store.ToString());
    }

    [Fact]
    public void NullArguments_Throw()
    {
        var store = new MemorySecretStore();

        Assert.Throws<ArgumentNullException>(() => store.Read(null!));
        Assert.Throws<ArgumentNullException>(() => store.Write(null!, "v"));
        Assert.Throws<ArgumentNullException>(() => store.Write("n", null!));
        Assert.Throws<ArgumentNullException>(() => store.Delete(null!));
    }

    [Fact]
    public async Task ManyThreads_DoNotCorruptTheStore()
    {
        var store = new MemorySecretStore();

        await Task.WhenAll(Enumerable.Range(0, 100).Select(i => Task.Run(() =>
        {
            store.Write($"n{i}", $"v{i}");
            Assert.Equal($"v{i}", store.Read($"n{i}"));
            store.Delete($"n{i}");
        })));

        Assert.Null(store.Read("n0"));
    }
}
