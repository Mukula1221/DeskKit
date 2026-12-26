using System.Text.Json;
using DeskKit.Core.Secrets;
using DeskKit.Core.Storage;

namespace DeskKit.Core.Tests.ReadmeExamples;

public class KeepJournal : ReadmeExample
{
    private void Run()
    {
        #region README
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyApp", "diary.dat");

        // 示範用的，程式關掉就忘記。要換成 DeskKit.Platform 的 WindowsSecretStore 或 MacSecretStore
        var key = SecretKey.GetOrCreate(new MemorySecretStore(), "diary-key");

        // 舊版程式存的檔案。第 1 版的日記只有文字
        new EncryptedJsonFile<DiaryV1>(path, "diary", key, version: 1).Write(new DiaryV1(["今天很忙"]));

        // 新版程式是第 2 版，每一篇多了日期
        var file = new EncryptedJsonFile<Diary>(path, "diary", key, version: 2);
        var diary = file.Read((version, root) =>
        {
            // 只有比第 2 版舊的檔案會來這裡。不認得的版本丟 JsonException，檔案會當作壞掉
            if (version != 1) throw new JsonException($"不認得第 {version} 版");

            var old = root.Deserialize<DiaryV1>()!;
            return new Diary([.. old.Lines.Select(text => new Entry(text, "未知"))]);
        });

        if (file.WasBroken)
            Console.WriteLine("以前的日記打不開了，留在 diary.broken.dat");

        // 轉換的結果還在記憶體裡，Write 才會存成第 2 版
        diary ??= new Diary([]);
        diary = new Diary([.. diary.Entries, new Entry("新的一篇", "2026-12-07")]);
        file.Write(diary);
        Console.WriteLine($"共 {diary.Entries.Count} 篇，第一篇是「{diary.Entries[0].Text}」，日期 {diary.Entries[0].Date}");
        #endregion
    }

    #region README
    sealed record DiaryV1(IReadOnlyList<string> Lines);

    sealed record Diary(IReadOnlyList<Entry> Entries);

    sealed record Entry(string Text, string Date);
    #endregion

    [Fact]
    public void Example_UpgradesTheOldDiary()
    {
        Run();

        Assert.Equal(["共 2 篇，第一篇是「今天很忙」，日期 未知"], Console.Printed);
    }
}
