using System.Security.Cryptography;
using System.Text;
using DeskKit.Core.Secrets;
using DeskKit.Core.Storage;

namespace DeskKit.Core.Tests.ReadmeExamples;

public class EncryptNotes : ReadmeExample
{
    private void Run()
    {
        #region README
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyApp", "notes.bin");

        // 示範用的，程式關掉就忘記。要換成 DeskKit.Platform 的 WindowsSecretStore 或 MacSecretStore
        ISecretStore secrets = new MemorySecretStore();

        // 密碼庫裡沒有金鑰的話，會產生一把新的存進去
        var notes = new EncryptedFile(path, "notes", SecretKey.GetOrCreate(secrets, "notes-key"));
        try
        {
            Console.WriteLine(notes.Read() is { } saved ? Encoding.UTF8.GetString(saved) : "還沒有存過");
        }
        catch (CryptographicException)
        {
            // 以前的金鑰不見了，或檔案被改過，內容再也打不開。先改名留著，再重新開始
            File.Move(path, path + ".broken", overwrite: true);
            Console.WriteLine("以前的筆記打不開了");
        }

        notes.Write(Encoding.UTF8.GetBytes("今天的筆記"));
        #endregion
    }

    [Fact]
    public void Example_StartsAgain_WhenTheKeyIsGone()
    {
        Run();
        Run();

        Assert.Equal(["還沒有存過", "以前的筆記打不開了"], Console.Printed);
    }
}
