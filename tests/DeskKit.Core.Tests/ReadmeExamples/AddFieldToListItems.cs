using DeskKit.Core.Storage;

namespace DeskKit.Core.Tests.ReadmeExamples;

public class AddFieldToListItems : ReadmeExample
{
    // 範例寫的 Path 會用到這裡的，才不會寫進真正的暫存資料夾
    private FakePath Path => new(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    private void Run()
    {
        #region README
        // 舊版程式存的檔案，清單裡的項目還沒有 Sound
        var file = Path.Combine(Path.GetTempPath(), "deskkit-channels.json");
        File.WriteAllText(file, """{ "Channels": [{ "Id": "general" }] }""");

        var channels = new JsonStore<ChannelSettings>(file, new ChannelSettings([])).Current.Channels;
        Console.WriteLine($"{channels[0].Id} 的音效是 {channels[0].Sound}"); // general 的音效是 ding
        #endregion
    }

    #region README
    sealed record ChannelSettings(IReadOnlyList<Channel> Channels);

    // Sound 是後來才加的，所以要有預設值
    sealed record Channel(string Id, string Sound = "ding");
    #endregion

    [Fact]
    public void Example_GivesOldItemsTheDefault()
    {
        Run();

        Assert.Equal(["general 的音效是 ding"], Console.Printed);
    }

    private sealed class FakePath(string temp)
    {
        public string GetTempPath() => temp;

        public string Combine(string folder, string name) => System.IO.Path.Combine(folder, name);
    }
}
