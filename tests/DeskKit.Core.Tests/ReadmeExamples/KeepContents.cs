using System.Text;
using DeskKit.Core.Secrets;
using DeskKit.Core.Storage;

namespace DeskKit.Core.Tests.ReadmeExamples;

public class KeepContents : ReadmeExample
{
    private void Run()
    {
        #region README
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyApp", "contents");

        // 示範用的，程式關掉就忘記。要換成 DeskKit.Platform 的 WindowsSecretStore 或 MacSecretStore
        var key = SecretKey.GetOrCreate(new MemorySecretStore(), "contents-key");
        var contents = new EncryptedFolder(folder, "contents", key);

        contents.Write("信件 1234", Encoding.UTF8.GetBytes("明天下午三點開會"));
        contents.Write("信件 1235", Encoding.UTF8.GetBytes("會議取消了"));

        // 清單裡只剩 1235，其他的都刪掉
        contents.DeleteAllExcept(["信件 1235"]);

        var saved = contents.Read("信件 1234");
        Console.WriteLine(saved is null ? "1234 已經刪掉了" : Encoding.UTF8.GetString(saved));
        #endregion
    }

    [Fact]
    public void Example_KeepsOnlyTheListedContents()
    {
        Run();

        Assert.Equal(["1234 已經刪掉了"], Console.Printed);
    }
}
