# DeskKit.Core

桌面程式都會用到的基本功能：安全存檔、設定檔、加密檔、log、背景工作的重試和停止，載入插件，以及用瀏覽器登入別的服務。沒有依賴其他套件，也不需要畫面。

## 安裝

看 [DeskKit 的安裝說明](https://github.com/Mukula1221/DeskKit#安裝)，那裡會說現在要從哪裡裝。

## 要用哪個類別

| 你要做的事 | 用哪個 |
|---|---|
| 存程式的設定 | `JsonStore<T>` |
| 存任何檔案，而且寫到一半當機時舊的還在 | `AtomicFile` |
| 存別人看不懂的檔案，被改過也會發現 | `EncryptedFile` |
| 加密存一份會改版的資料 | `EncryptedJsonFile<T>` |
| 加密存很多個小檔，用名稱存取 | `EncryptedFolder` |
| 寫 log | `FileLog` |
| 讓背景工作一直活著 | `Supervisor` |
| 載入別人寫的功能 | `PluginLoader<T>` |
| 兩支程式之間傳一則則訊息 | `MessageChannel` |
| 把外面來的文字顯示給使用者看 | `DisplayText` |
| 把外面來的整篇內文分段、找出網址 | `MultilineText`、`PlainTextBlocks`、`RichLinks` |
| 讓使用者在瀏覽器登入別的服務，不用經手密碼 | `BrowserSignIn` |
| 下載更新，確認是自己發的 | `Downloader`、`SignatureCheck`、`SignedIndex` |
| 把下載或寫檔失敗換成給使用者看的原因 | `DownloadErrors`、`WriteErrors` |

## 設定檔和 log

貼進新的 console 專案的 `Program.cs` 就能執行，多執行幾次會看到次數增加：

```csharp
using DeskKit.Core.Storage;

var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyApp");
var log = new FileLog(Path.Combine(folder, "logs"), TimeProvider.System);
var settings = new JsonStore<Settings>(Path.Combine(folder, "settings.json"), new Settings("小明", 0));

if (settings.WasBroken)
    log.Write("設定", "設定檔壞了，改用預設值。舊的內容留在 settings.broken.json");

settings.Update(old => old with { Starts = old.Starts + 1 });
Console.WriteLine($"{settings.Current.Name}，這是第 {settings.Current.Starts} 次啟動");

sealed record Settings(string Name, int Starts);
```

- `JsonStore` 用 `AtomicFile` 存檔：先寫到旁邊的暫存檔，確定寫進磁碟，再換掉原本的檔案。當機或斷電之後，讀到的是完整的舊內容或新內容。
- 設定檔壞掉時，`JsonStore` 把檔案改名成 `settings.broken.json` 留著，用預設值繼續。只留最近一次壞掉的。記得告訴使用者，不然他只會看到設定不見了。
- 新版程式多了欄位，舊的設定檔照樣讀得進來，缺的欄位用預設值。**清單和字典裡面的物件例外**，看下面。
- 密碼不要放進設定檔，用下面的 `ISecretStore`。

`FileLog` 每天一個檔案，預設留下今天和前 7 天的：

- 內容裡的換行會變成 `⏎`，其他控制字元會變成 `\u001B` 這種看得見的寫法。所以別人不能假造另一筆紀錄，也不能在你用終端機看 log 的時候把別的紀錄藏起來。
- 一筆最多 16,000 個字，後面的不寫，結尾會寫出少了幾個字。
- 一天的檔案到 20 MB 就寫最後一行說明，當天不再寫，明天的檔案再繼續。
- 一個資料夾只用一個 `FileLog`。

**`FileLog` 寫不進去的時候不會丟例外**，會改寫到 `Trace`。**`JsonStore` 會丟例外，要自己接住：**

| 什麼時候 | 丟什麼 | 這時候的狀況 |
|---|---|---|
| 建立的時候讀不到檔案，或壞掉的檔案改不了名 | `IOException` 或 `UnauthorizedAccessException` | 檔案沒有變 |
| `Update` 的時候寫不進去 | `IOException` 或 `UnauthorizedAccessException` | 檔案和 `Current` 都沒有變 |
| `Update` 的新值不能存成 JSON，例如不能是 null 的欄位是 null | `JsonException` 或 `NotSupportedException` | 檔案和 `Current` 都沒有變 |
| `Changed` 的 handler 丟例外 | 那個例外。有兩個以上就是 `AggregateException` | **設定已經存好了**，其他 handler 也都呼叫過 |

前兩列最常見的原因是別的程式正開著設定檔。建立的時候丟例外的話，告訴使用者原因，不要改用預設值繼續執行，不然下次存檔會蓋掉他原本的設定。[範例程式](https://github.com/Mukula1221/DeskKit/blob/HEAD/samples/DeskKitSample/App.axaml.cs)有示範。

其他例外代表程式要改，例如設定的型別沒辦法從 JSON 讀回來。

### 替清單裡的項目加欄位

清單和字典裡面的物件，`JsonStore` 沒有預設值可以補。之後加欄位的時候，要在建構子的參數寫預設值，或讓欄位可以是 null：

```csharp
using DeskKit.Core.Storage;

// 舊版程式存的檔案，清單裡的項目還沒有 Sound
var file = Path.Combine(Path.GetTempPath(), "deskkit-channels.json");
File.WriteAllText(file, """{ "Channels": [{ "Id": "general" }] }""");

var channels = new JsonStore<ChannelSettings>(file, new ChannelSettings([])).Current.Channels;
Console.WriteLine($"{channels[0].Id} 的音效是 {channels[0].Sound}"); // general 的音效是 ding

sealed record ChannelSettings(IReadOnlyList<Channel> Channels);

// Sound 是後來才加的，所以要有預設值
sealed record Channel(string Id, string Sound = "ding");
```

忘了寫的話，舊的設定檔還是讀得進來，但是 `Sound` 是 null，之後每次 `Update` 都丟 `JsonException`。所以加欄位的時候，拿一份舊的設定檔測試讀取和存檔。

## 背景工作

`Supervisor` 照顧一件要一直執行的工作，例如維持連線或定時檢查。工作失敗了，等一下再試，越等越久。再試也沒用的話就停下來。

```csharp
using DeskKit.Core.Work;

var options = new SupervisorOptions
{
    Classify = error => error switch
    {
        IOException => FailureKind.Retry, // 暫時的問題，等一下再試，不限次數
        UnauthorizedAccessException => FailureKind.GiveUp, // 再試也沒用，停下來等人處理
        _ => FailureKind.Crash, // 沒有想到的錯誤，等一下再試，當掉 5 次就停下來
    },
};
var supervisor = new Supervisor(ReadStatusAsync, options, TimeProvider.System);
supervisor.StateChanged += state => Console.WriteLine($"{state.Condition} {state.Error?.Message}");
supervisor.Start();

Console.WriteLine("按 Enter 結束");
Console.ReadLine();

// 先等工作停下來，再收掉工作會用到的東西。最久等 StopTimeout，預設 10 秒
await supervisor.DisposeAsync();

// 每 5 秒讀一次 status.txt。檔案還沒有的話會丟 FileNotFoundException，是一種 IOException
async Task ReadStatusAsync(IWorkSignal signal, CancellationToken stopping)
{
    while (true)
    {
        var status = await File.ReadAllTextAsync("status.txt", stopping);
        signal.ReportRunning(); // 告訴 Supervisor 這次成功了，下次失敗從最短的等待開始
        Console.WriteLine(status);
        await Task.Delay(TimeSpan.FromSeconds(5), TimeProvider.System, stopping);
    }
}
```

`State` 和 `StateChanged` 會告訴你目前的狀況：

| 狀態 | 意思 | 怎麼離開 |
|---|---|---|
| `Starting` | 開始了，工作還沒說成功 | 工作呼叫 `ReportRunning()`，或失敗 |
| `Running` | 正常運作 | 工作失敗 |
| `Waiting` | 失敗了，等一下會再試 | 時間到，或呼叫 `RetryNow()` 馬上試 |
| `GaveUp` | 失敗了，再試也沒用 | 呼叫 `Start()` 重新開始 |
| `Crashed` | 當掉太多次 | 呼叫 `Start()` 重新開始 |
| `Stopped` | 還沒開始，或已經要求停止 | 呼叫 `Start()` |

在任何狀態呼叫 `StopAsync()`，都會變成 `Stopped`。

**當掉 5 次就會停下來，不會自己恢復。** 次數不會因為工作成功一次就歸零，要在 `Running` 待滿 10 分鐘才會。例如工作每次都正常執行 9 分鐘才當掉，第五次當掉就停了。

- 預期會發生的錯誤，例如斷線，要在 `Classify` 判斷成 `Retry`。這種失敗不算次數，會一直重試。
- 次數和時間可以用 `MaxCrashes` 和 `HealthyAfter` 改。
- 變成 `Crashed` 的時候要告訴使用者，或自己決定什麼時候再呼叫 `Start()`。

**工作要做到的事：**

- 一直執行，直到收到的 `CancellationToken` 取消。自己提早結束算當掉。
- 把 token 傳給每個會等的呼叫，例如網路、檔案和 `Task.Delay`。`Supervisor` 沒辦法強制結束不理會 token 的工作。
- 開始正常運作時呼叫 `ReportRunning()`。不呼叫的話，每次失敗都會越等越久，最久等 5 分鐘。

**`StopAsync` 保證的事：**

- 完成的時候，工作已經結束，或是等滿 `StopTimeout` 而被放棄。
- 完成之後，不會再開始呼叫 `StateChanged` 的 handler。又呼叫 `Start()` 的話，新的工作會照常通知。
- 工作丟的例外不會從 `StopAsync` 丟出來。

被放棄的工作可能還在背景跑，只是不再理會它回報的事。所以 token 一定要處理。

**容易卡住的寫法：**

- 不要在工作裡面 `await` 自己的 `StopAsync`，會等到時限。要從裡面停下來，就丟一個會判斷成 `GiveUp` 的例外。
- `StateChanged` 在背景執行緒觸發。要更新畫面，用 `Dispatcher.UIThread.Post` 這種不等的方式。用會等的 `Invoke`，關閉程式時可能和畫面執行緒互等到時限。
- `StateChanged` 的 handler 丟例外，預設會讓程式結束。不想這樣的話，設定 `HandlerFailed`。

## 加密的檔案

```csharp
using System.Security.Cryptography;
using System.Text;
using DeskKit.Core.Secrets;
using DeskKit.Core.Storage;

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
```

這個範例每次執行都會換一把金鑰，所以第二次會印出「以前的筆記打不開了」。真的程式也會遇到，因為使用者可以刪掉密碼庫裡的金鑰。金鑰不見，檔案就救不回來，所以不要只把唯一的一份資料存在這裡。

`EncryptedFile` 用 AES-GCM，這種加密方式會同時檢查內容有沒有被改過。改掉一個 byte 就會丟例外，不會回傳錯的內容。

第二個參數是用途，自己取一個短名稱，說明這個檔案放什麼、是誰的，例如 `notes`。每個檔案用不一樣的。這樣有人把兩個檔案對調，讀的時候就會丟例外。用途決定之後不能改，不然舊檔案打不開。

**擋不住有人把檔案換回以前的版本。** 以前的版本也是真的，所以讀得出來。

`SecretKey.GetOrCreate` 在兩種情況會丟 `CryptographicException`：

- 密碼庫裡有金鑰，但是格式不對。不會自動換一把新的。
- 產生了新的金鑰，但是沒有真的存進密碼庫。再呼叫一次就好。

### 很多個加密的小檔

每封信的內文、每份草稿各存一個檔案時，用 `EncryptedFolder`。用名稱存取，名稱可以是任何字串：

```csharp
using System.Text;
using DeskKit.Core.Secrets;
using DeskKit.Core.Storage;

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
```

- 檔名是名稱的 SHA-256 加上 `.dat`，名稱裡有 `../` 也沒關係，看檔名也看不出名稱。
- 每個檔案的用途是「資料夾的用途加檔名」。把 A 的檔案改名成 B 的檔名，讀 B 時會丟 `CryptographicException`。
- `DeleteAllExcept` 也會清掉寫到一半當機留下的暫存檔，回傳刪不掉的檔案數。刪不掉通常是別的程式正開著，下次再清就好。

### 會改版的加密資料

存的是一份資料（不是任意的位元組），而且之後程式可能會改它的格式，就用 `EncryptedJsonFile<T>`。它把資料存成 JSON 再用 `EncryptedFile` 加密，檔案裡記著格式的版本。

```csharp
using System.Text.Json;
using DeskKit.Core.Secrets;
using DeskKit.Core.Storage;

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

sealed record DiaryV1(IReadOnlyList<string> Lines);

sealed record Diary(IReadOnlyList<Entry> Entries);

sealed record Entry(string Text, string Date);
```

- 檔案是一個 JSON 物件，第一個屬性是 `"Version"`，後面是資料的屬性，例如 `{"Version":2,"Entries":[...]}`。所以資料自己不能有叫 `Version` 的屬性，`Write` 會丟 `ArgumentException`。
- 資料的格式一改就把 `version` 加一。檔案的版本比 `version` 舊時，`Read` 把版本和整份 JSON 交給你給的轉換函式，回傳值就是 `Read` 的結果。轉換不會寫回檔案，要等你呼叫 `Write`。
- 檔案的版本和 `version` 一樣時，直接讀成 `T`。
- 檔案壞掉時，`Read` 回傳 null，`WasBroken` 是 true，檔案改名成 `diary.broken.dat` 留著。壞掉的意思是：金鑰不對或被改過、不是有版本的 JSON 物件、內容對不上 `T`，或轉換函式丟了 `JsonException`。告訴使用者，不然他只會看到日記不見了。
- 檔案比程式新時，`Read` 丟 `NewerFileVersionException`，檔案不動。這是新版程式存的，叫使用者更新程式，不要當作壞掉，不然新版的資料會被蓋掉。
- 轉換函式丟其他例外，或讀寫檔案失敗（`IOException`、`UnauthorizedAccessException`），原樣往上丟，檔案不動。

## 插件

插件是放在資料夾裡的 DLL，主程式執行時才載入。主程式和插件先約定一個介面，放在自己的專案，兩邊都參考：

```csharp
namespace Contract;

// 主程式和插件之間的約定
public interface IGreeter
{
    string Greet();
}
```

主程式這樣載入：

```csharp
using Contract;
using DeskKit.Core.Plugins;

var plugins = new PluginLoader<IGreeter>().LoadAll(Path.Combine(AppContext.BaseDirectory, "plugins"));
foreach (var (folder, greeter, error) in plugins)
{
    if (greeter is null)
    {
        Console.WriteLine(error!.Message); // 寫了是哪個資料夾、哪裡有問題
        continue;
    }

    try
    {
        Console.WriteLine($"{folder}：{greeter.Greet()}");
    }
    catch (Exception ex)
    {
        // 插件可能丟任何例外，一個插件壞掉不能讓整支程式結束
        Console.WriteLine($"{folder} 執行失敗：{ex.Message}");
    }
}
```

插件是一般的 class library 專案，參考約定的專案，裡面剛好有一個實作 `IGreeter` 的公開類別，可以不帶參數建立。每個插件一個資料夾，主檔和資料夾同名：

```text
plugins/
  Hello/
    Hello.dll
    Hello.deps.json
    OtherLibrary.dll   插件自己用的函式庫，兩個插件可以用不同版本
```

**用 `dotnet publish` 產生插件的資料夾，不要複製 `dotnet build` 的輸出：**

```bash
dotnet publish Hello -c Release -o 主程式的資料夾/plugins/Hello
```

class library 編譯的時候，不會把 NuGet 套件的 DLL 複製到輸出資料夾，`publish` 才會全部放在一起。少了 DLL 的插件，`LoadAll` 不一定看得出來，可能會當作載入成功，第一次用到那個 DLL 才丟 `FileNotFoundException`。所以範例呼叫插件的時候也要接住例外。

資料夾名稱和主檔名稱不同時（例如資料夾用隨機的名稱），用 `Load(資料夾完整路徑, "Hello")` 載入單一插件。主檔是 `Hello.dll`，函式庫清單是 `Hello.deps.json`，其他規則和 `LoadAll` 一樣。主檔名稱不能有路徑。

一個插件載入失敗不影響其他插件，原因在 `Error`。訊息是寫給人看的，後半段可能是插件自己的文字，所以放到畫面上之前先經過 `DisplayText.Clean`。

`Error` 是 `PluginLoadException`。中文原因在 `Reason`，接在後面的 .NET 或插件訊息在 `Detail`，可能是英文，也可能帶著完整路徑。只想給一般使用者看中文原因的話，顯示 `Reason`，整個例外寫進 log。`ThrownByPlugin` 是 true 時，`Detail` 是插件的建構式自己丟的訊息。

**插件能做主程式能做的任何事，包含讀密碼和刪檔案。** `PluginLoader` 只分開函式庫的版本，擋不住惡意的插件。只能載入你確認過來源的插件。

會載入失敗的情況：

- **插件資料夾裡有連結。** 連結是指到別的位置的檔案或資料夾。OneDrive 這類雲端同步資料夾裡的檔案也可能算連結，所以插件不要放在那裡。
- **完整路徑裡有系統用來分隔路徑的字元。** Windows 是 `;`，macOS 是 `:`。.NET 會把路徑切成兩段，找不到插件的函式庫。
- **插件用到原生 DLL。** 也就是不是 .NET 寫的 DLL，目前不支援。這種插件可能載入成功，用到那個 DLL 時才丟例外。

Windows 會鎖住載入過的 DLL，要先關掉程式才能更新插件。

## 外面來的文字

別人寄來的信、伺服器回傳的名稱，顯示之前先呼叫 `DisplayText.Clean(text, maxLength)`。這種文字可以夾看不見的字元騙人，例如讓 `photo[U+202E]gpj.exe` 看起來像 `photoexe.jpg`，或是用一長串空白把真正的副檔名推到看不見的地方。

`Clean` 會做這些事：

- 拿掉控制字元、改變文字方向的字元，以及看不見的字元。組成 emoji 需要的會留下。
- 換行變成空白，連在一起的空白變成一個，開頭和結尾的空白拿掉。
- 一個字最多留 4 個組合符號，2 個 ZWJ 或 ZWNJ（組成 emoji 和一些語言要用的看不見的字元）。
- 太長就截斷，結尾加上 `…`。

**結果可能是空字串**，例如別人寄來的標題全部是看不見的字元。要準備好這時候顯示什麼，例如「（沒有標題）」。

只用在顯示。要存起來或拿去比對的值，不要經過 `Clean`。

自己解開 Markdown 或 HTML 的話，**解開之後要再整理一次**。`&#x202E;` 在解開之前是一般的文字，`Clean` 看不出來，解開之後才變成 U+202E。解開的每一小段用 `DisplayText.CleanFragment(text)`，它不合併空白，也不拿掉開頭和結尾的空白，和前後的文字接起來才不會少掉空白。

### 整篇的內文

信件或聊天訊息的內文要保留換行，改用 `MultilineText.Clean(text, maxLength)`：

- 和 `DisplayText.Clean` 一樣拿掉看不見的字元，但是保留換行和 Tab。
- 每行結尾的空白拿掉，連續三行以上的空行變成一行，開頭和結尾的空行拿掉。
- 太長就截斷，**不加** `…`。結果的 `IsTruncated` 是 true，讓畫面自己寫「內文太長，只顯示前面一部分」。

接著用 `PlainTextBlocks.Parse` 切成段落交給 DeskKit.UI 的 `RichTextView` 顯示：

- 空一行是新的一段，單一換行保留成段落裡的換行。
- `http://` 和 `https://` 開頭的網址變成連結。網址後面的句號、逗號、全形標點和沒有成對的括號不算網址的一部分。
- 段落最多 `MaxBlocks`（2000）段，多的併進最後一段。

自己解析 Markdown 這種格式時，用 `PlainTextBlocks.LinkLengthAt(text, at)` 問「從這個字開始的網址有幾個字」，規則和 `Parse` 一樣。

`RichLinks.TryCreate` 檢查一個網址能不能當連結：只接受完整的 http 和 https 網址，不能帶帳號密碼，長度最多 2000 字，主機名稱要轉得成 `xn--` 的寫法。`RichLinks.Display` 把網址轉成要給使用者看的樣子，中文網域會顯示成 `xn--` 開頭的寫法，看得出是不是假冒的網站。


## 用瀏覽器登入別的服務

有些服務不收密碼，要使用者在它的網頁登入，同意你的程式用他的資料。`BrowserSignIn` 打開瀏覽器，等使用者登入完，拿到通行碼。密碼只打在那個服務的網頁上，你的程式看不到。

```csharp
using System.Diagnostics;
using DeskKit.Core.Secrets;
using DeskKit.Core.SignIn;

// 程式編號是在那個服務的網站註冊之後拿到的，轉址的網址註冊 http://localhost
var service = new SignInService(
    new Uri("https://login.example.com/authorize"), new Uri("https://login.example.com/token"), "your-client-id", ["files.read", "offline_access"]);
using var signIn = new BrowserSignIn(service, "MyApp", TimeProvider.System);
ISecretStore secrets = new MemorySecretStore(); // 換成 DeskKit.Platform 的 WindowsSecretStore 或 MacSecretStore

try
{
    // 存過的話直接換新，使用者不用再登入一次
    var tokens = secrets.Read("sign-in") is { } saved
        ? await signIn.RenewAsync(saved)
        : await signIn.SignInAsync(address => Process.Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true })?.Dispose());
    if (tokens.RefreshToken is not null) secrets.Write("sign-in", tokens.RefreshToken);
    Console.WriteLine($"登入好了，通行碼 {tokens.ExpiresAt:HH:mm} 失效");
}
catch (SignInException ex) when (ex.Failure == SignInFailure.Expired)
{
    secrets.Delete("sign-in");
    Console.WriteLine("要重新登入");
}
catch (SignInException ex) when (ex.Failure == SignInFailure.Network)
{
    Console.WriteLine("連不上，之後再試");
}
```

- 先到那個服務的網站註冊你的程式，種類選桌面程式或公開用戶端，轉址的網址填 `http://localhost`。拿到的程式編號不是秘密，可以寫在程式裡。**不要放密鑰**，裝在別人電腦上的程式藏不住東西。
- 登入時在這台電腦上開一個暫時的 port 等瀏覽器回來，只收自己電腦的連線。登入完、時間到（預設 5 分鐘，`Patience` 可以改）或取消就關掉。別的程式連進來不理它，繼續等。
- `AccessToken` 是通行碼，通常一小時左右失效。`RefreshToken` 是長期的登入資料，用 `RenewAsync` 換新的通行碼。兩個都和密碼一樣，`RefreshToken` 存在 `ISecretStore`，不要寫進設定檔或 log。
- **換新之後要把 `RefreshToken` 存回去。** 很多服務每次都給新的，舊的過一陣子就不能用。
- 失敗丟 `SignInException`。`Failure` 是 `Expired` 才要請使用者重新登入，`Network` 之後再試就好。`Description` 是服務給的說明，可能有使用者的帳號，可以顯示，不要寫進 log。
- 使用者可以在網頁上換成別的帳號，所以登入完要自己確認是不是同一個。
- 認證管理員一筆最多 2,560 bytes，有的服務給的登入資料比較長，存不進去時 `Write` 會丟例外。

## 下載更新

程式要自己下載更新時，用 `Downloader` 下載，用 `SignatureCheck` 確認更新清單是你簽的。GitHub 帳號被盜、檔案被換掉時，簽章對不上就不會裝。

```csharp
using System.Text;
using System.Text.Json;
using DeskKit.Core.Updates;

var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyApp", "downloads");
Directory.CreateDirectory(folder);
using var downloader = new Downloader(TimeProvider.System, "MyApp/1.2.0");

// 更新清單和簽章都很小，整份抓進記憶體。TrustedKeys 是寫在程式裡的公鑰
var list = await downloader.GetBytesAsync(new Uri("https://example.com/releases/update.json"), 256 * 1024, TimeSpan.FromSeconds(30));
var signature = Convert.FromBase64String(Encoding.ASCII.GetString(
    await downloader.GetBytesAsync(new Uri("https://example.com/releases/update.json.sig"), 1024, TimeSpan.FromSeconds(30))));
if (!SignatureCheck.IsValid(list, signature, TrustedKeys))
{
    Console.WriteLine("更新清單沒有正確的簽章，不用");
    return;
}

// 大小和 SHA-256 從簽過章的清單拿，檔案本身不用另外簽
using var update = JsonDocument.Parse(list);
var file = update.RootElement.GetProperty("file").GetString()!;
try
{
    await downloader.DownloadFileAsync(
        new Uri($"https://example.com/releases/{file}"),
        Path.Combine(folder, file),
        update.RootElement.GetProperty("size").GetInt64(),
        Convert.FromHexString(update.RootElement.GetProperty("sha256").GetString()!),
        TimeSpan.FromMinutes(5));
}
catch (DownloadException ex) when (ex.Failure == DownloadFailure.Network)
{
    // 留著 .part，下次接著下載
    Console.WriteLine("連不上，之後再試");
}
```

- `Downloader` 只走 https，轉址最多 5 次，每一次都要是 https。不帶任何帳密，所以轉址到別的主機也沒關係。
- 給大小上限和整次的時間上限。超過 `StallTimeout`（預設 30 秒）沒收到資料也會停。
- `DownloadFileAsync` 先寫到 `.part`，大小和 SHA-256 都對了才改名。網路斷掉時留著 `.part` 和伺服器給的 ETag，下次用 `Range` 接著下載，伺服器不接受就從頭來。
- 失敗丟 `DownloadException`。`Failure` 是 `Network` 時多半等一下就好，其他的（伺服器錯誤、憑證、太大、雜湊不對、不是 https）再試也一樣。取消丟 `OperationCanceledException`，寫不進硬碟丟原本的 `IOException`。
- `SignatureCheck` 只接受 ECDSA P-256 加 SHA-256，簽章是 IEEE P1363 格式（64 bytes）。公鑰用 SubjectPublicKeyInfo 的 DER，可以給好幾把，換鑰的時候新舊一起放。
- 測試時把假的 `HttpMessageHandler` 交給建構式，不用真的連網路。
- 更新清單是 JSON 時，用 `SignedIndex.Open` 檢查大小、驗章，驗過才讀成 JSON。`Header` 檢查共同的 `format`、`source`、`serial` 欄位，`IsFileName` 和 `IsSha256` 檢查清單裡寫的檔名和雜湊。錯誤由你給的函式建立，原因是 `IndexProblem`：簽章或格式不對是 `BadSignature`，清單比程式新是 `NewerFormat`。
- `ReleaseAddress.Under` 組出 GitHub Releases 底下的網址，例如 `latest/download/index.json`。
- `DownloadErrors.Reason` 把 `DownloadException` 換成給使用者看的原因，例如「連不到 GitHub，請確認網路」。找不到資料和檔案被改過的字由你給。`IsNetwork` 判斷是不是網路失敗。
- `WriteErrors.Reason` 把寫檔失敗換成原因：沒有權限、檔案被占用、磁碟空間不夠。認不得的回傳 null，要記到 log。
- `FileNames.IsDeviceName` 判斷 `CON`、`nul.txt` 這種 Windows 的裝置名稱。

## 其他規定

- 能不能從多個執行緒使用，寫在類別的說明，IDE 會顯示。
- `Toast`、`IToastService` 和 `Appearance` 放在這裡，沒有畫面的程式碼才能要求跳通知和存外觀。實際做事的類別在 DeskKit.UI。
- 只在 Windows 11 上執行過。macOS 只跑過自動測試，還沒有人實際用過。Windows 10 還沒有試過。
