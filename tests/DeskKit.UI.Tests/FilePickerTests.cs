using System.Reflection;
using System.Text;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace DeskKit.UI.Tests;

public sealed class FilePickerTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("deskkit-").FullName;

    private string FilePath => Path.Combine(_folder, "設定.json");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public Task WrittenText_CanBeReadBack() => HeadlessApp.RunAsync(async () =>
    {
        var storage = await FakeStorage.With(FilePath);
        var picker = new FilePicker(storage.Provider, "設定檔", "json", 1000);

        Assert.True(await picker.WriteTextAsync("我的設定", "{\r\n  \"名稱\": \"😀\"\r\n}"));

        Assert.Equal("{\r\n  \"名稱\": \"😀\"\r\n}", await picker.ReadTextAsync());
        Assert.Equal("我的設定", storage.Save!.SuggestedFileName);
        Assert.Equal("json", storage.Save.DefaultExtension);
        Assert.False(storage.Open!.AllowMultiple);
        foreach (var type in new[] { storage.Open.FileTypeFilter!.Single(), storage.Save.FileTypeChoices!.Single() })
        {
            Assert.Equal("設定檔", type.Name);
            Assert.Equal(["*.json"], type.Patterns!);
        }

        // UTF-8，沒有 BOM
        Assert.Equal((byte)'{', File.ReadAllBytes(FilePath)[0]);
    });

    [Fact]
    public Task Cancelling_IsNotAnError() => HeadlessApp.RunAsync(async () =>
    {
        var picker = new FilePicker((await FakeStorage.With(null)).Provider, "設定檔", "json", 1000);

        Assert.Null(await picker.ReadTextAsync());
        Assert.False(await picker.WriteTextAsync("設定", "{}"));
    });

    [Fact]
    public Task LongerOldContent_IsGoneCompletely() => HeadlessApp.RunAsync(async () =>
    {
        File.WriteAllText(FilePath, new string('x', 5000));
        var storage = await FakeStorage.With(FilePath);

        // 有的平台打開檔案時不會清空
        storage.OpenWrite = () => new FileStream(FilePath, FileMode.OpenOrCreate, FileAccess.Write);
        await new FilePicker(storage.Provider, "設定檔", "json", 1000).WriteTextAsync("設定", "短");
        Assert.Equal("短", File.ReadAllText(FilePath));

        File.WriteAllText(FilePath, new string('x', 5000));
        storage.OpenWrite = null;
        await new FilePicker(storage.Provider, "設定檔", "json", 1000).WriteTextAsync("設定", "");
        Assert.Equal(0, new FileInfo(FilePath).Length);
    });

    [Fact]
    public Task FileOverTheLimit_IsRefused_WithoutReadingAllOfIt() => HeadlessApp.RunAsync(async () =>
    {
        var storage = await FakeStorage.With(FilePath);
        var picker = new FilePicker(storage.Provider, "設定檔", "json", 1024 * 1024);

        File.WriteAllText(FilePath, new string('x', 1024 * 1024));
        Assert.Equal(1024 * 1024, (await picker.ReadTextAsync())!.Length);

        // 讀不完的檔案。全部讀完才檢查的話，這個測試不會結束
        var endless = new EndlessStream();
        storage.OpenRead = () => endless;
        var error = await Assert.ThrowsAsync<InvalidDataException>(picker.ReadTextAsync);
        Assert.Contains("1 MB", error.Message);
        Assert.InRange(endless.BytesRead, 1024 * 1024, 1024 * 1024 * 2);
        Assert.True(endless.IsClosed);

        storage.OpenRead = () => new MemoryStream(new byte[1537]);
        error = await Assert.ThrowsAsync<InvalidDataException>(new FilePicker(storage.Provider, "設定檔", "json", 1536).ReadTextAsync);
        Assert.Contains("1.5 KB", error.Message);
    });

    [Fact]
    public Task OnlyUtf8_IsAccepted() => HeadlessApp.RunAsync(async () =>
    {
        var storage = await FakeStorage.With(FilePath);
        var picker = new FilePicker(storage.Provider, "設定檔", "json", 1000);

        File.WriteAllText(FilePath, "有 BOM", new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        Assert.Equal("有 BOM", await picker.ReadTextAsync());

        File.WriteAllText(FilePath, "UTF-16 的檔案", Encoding.Unicode);
        var error = await Assert.ThrowsAsync<InvalidDataException>(picker.ReadTextAsync);
        Assert.Contains("UTF-8", error.Message);

        // Big5 的「設定」
        File.WriteAllBytes(FilePath, [0xB3, 0x5D, 0xA9, 0x77]);
        await Assert.ThrowsAsync<InvalidDataException>(picker.ReadTextAsync);
    });

    [Fact]
    public Task SlowStreams_AreReadToTheEnd() => HeadlessApp.RunAsync(async () =>
    {
        // Stream 一次可以只給一個 byte，不代表檔案結束了
        var storage = await FakeStorage.With(FilePath);
        storage.OpenRead = () => new OneByteAtATime(Encoding.UTF8.GetBytes("一個字一個字來"));

        Assert.Equal("一個字一個字來", await new FilePicker(storage.Provider, "設定檔", "json", 1000).ReadTextAsync());
    });

    [Fact]
    public Task TextThatCannotBeSaved_DoesNotTouchTheFile() => HeadlessApp.RunAsync(async () =>
    {
        File.WriteAllText(FilePath, "舊的內容");
        var storage = await FakeStorage.With(FilePath);

        await Assert.ThrowsAnyAsync<ArgumentException>(() => new FilePicker(storage.Provider, "設定檔", "json", 1000).WriteTextAsync("設定", "壞掉的字元 \uD83D"));

        Assert.Equal("舊的內容", File.ReadAllText(FilePath));
        Assert.Null(storage.Save);
    });

    [Fact]
    public Task ReadBytes_ReturnsTheWholeFile() => HeadlessApp.RunAsync(async () =>
    {
        // 不是 UTF-8 的文字，讀二進位檔不能檢查內容
        byte[] content = [0x50, 0x4B, 0x03, 0x04, 0xFF];
        File.WriteAllBytes(FilePath, content);
        var storage = await FakeStorage.With(FilePath);

        var bytes = await new FilePicker(storage.Provider, "設定檔", "json", 1000).ReadBytesAsync();

        Assert.Equal(content, bytes);
        Assert.Equal(["*.json"], storage.Open!.FileTypeFilter!.Single().Patterns!);
    });

    [Fact]
    public Task ReadBytes_ReturnsNull_WhenCancelled() => HeadlessApp.RunAsync(async () =>
    {
        var picker = new FilePicker((await FakeStorage.With(null)).Provider, "設定檔", "json", 1000);

        Assert.Null(await picker.ReadBytesAsync());
    });

    [Fact]
    public Task ReadBytes_RejectsAFileOverTheLimit() => HeadlessApp.RunAsync(async () =>
    {
        var storage = await FakeStorage.With(FilePath);
        var picker = new FilePicker(storage.Provider, "設定檔", "json", 10);

        File.WriteAllBytes(FilePath, new byte[10]);
        Assert.Equal(10, (await picker.ReadBytesAsync())!.Length);

        File.WriteAllBytes(FilePath, new byte[11]);
        var error = await Assert.ThrowsAsync<InvalidDataException>(picker.ReadBytesAsync);
        var textError = await Assert.ThrowsAsync<InvalidDataException>(picker.ReadTextAsync);
        Assert.Equal(textError.Message, error.Message);
        Assert.Contains("10 byte", error.Message);
    });

    [Fact]
    public Task Window_IsEnoughToCreateOne_AndInvalidArgumentsAreRejected() => HeadlessApp.Run(() =>
    {
        var window = new Window();

        Assert.IsAssignableFrom<IFilePicker>(new FilePicker(window, "設定檔", "json"));

        Assert.Throws<ArgumentNullException>(() => new FilePicker((TopLevel)null!, "設定檔", "json"));
        Assert.Throws<ArgumentNullException>(() => new FilePicker(window, null!, "json"));
        Assert.Throws<ArgumentException>(() => new FilePicker(window, "", "json"));
        Assert.Throws<ArgumentNullException>(() => new FilePicker(window, "設定檔", null!));
        Assert.Throws<ArgumentException>(() => new FilePicker(window, "設定檔", ""));
        Assert.Throws<ArgumentException>(() => new FilePicker(window, "設定檔", ".json"));
        Assert.Throws<ArgumentException>(() => new FilePicker(window, "設定檔", "*"));
        Assert.Throws<ArgumentOutOfRangeException>(() => new FilePicker(window, "設定檔", "json", 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new FilePicker(window, "設定檔", "json", int.MaxValue));
        Assert.Throws<ArgumentNullException>(() => { _ = new FilePicker(window, "設定檔", "json").WriteTextAsync(null!, ""); });
        Assert.Throws<ArgumentNullException>(() => { _ = new FilePicker(window, "設定檔", "json").WriteTextAsync("", null!); });
    });

    /// <summary>
    /// 假的檔案選擇視窗，一律選同一個檔案，檔案是真的。
    /// Avalonia 不讓別人實作 <see cref="IStorageProvider"/>，所以用執行時才產生的 proxy。
    /// </summary>
    public class FakeStorage : DispatchProxy
    {
        private IStorageFile? _file;

        public IStorageProvider Provider { get; private set; } = null!;

        public FilePickerOpenOptions? Open { get; private set; }

        public FilePickerSaveOptions? Save { get; private set; }

        public Func<Stream>? OpenRead { get; set; }

        public Func<Stream>? OpenWrite { get; set; }

        /// <param name="path">使用者選的檔案，null 代表按了取消。</param>
        public static async Task<FakeStorage> With(string? path)
        {
            var provider = Create<IStorageProvider, FakeStorage>();
            var fake = (FakeStorage)(object)provider;
            fake.Provider = provider;
            if (path is not null)
            {
                if (!File.Exists(path))
                    File.WriteAllText(path, "");
                var file = Create<IStorageFile, FakeFile>();
                ((FakeFile)(object)file).Set(fake, (await new Window().StorageProvider.TryGetFileFromPathAsync(path))!);
                fake._file = file;
            }

            return fake;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            switch (args)
            {
                case [FilePickerOpenOptions open]:
                    Open = open;
                    return Task.FromResult<IReadOnlyList<IStorageFile>>(_file is null ? [] : [_file]);
                case [FilePickerSaveOptions save]:
                    Save = save;
                    return Task.FromResult(_file);
                default:
                    throw new NotSupportedException(method?.Name);
            }
        }
    }

    public class FakeFile : DispatchProxy
    {
        private FakeStorage _owner = null!;
        private IStorageFile _real = null!;

        public void Set(FakeStorage owner, IStorageFile real) => (_owner, _real) = (owner, real);

        protected override object? Invoke(MethodInfo? method, object?[]? args) => method!.Name switch
        {
            nameof(IStorageFile.OpenReadAsync) when _owner.OpenRead is { } open => Task.FromResult(open()),
            nameof(IStorageFile.OpenWriteAsync) when _owner.OpenWrite is { } open => Task.FromResult(open()),
            _ => method.Invoke(_real, args),
        };
    }

    private sealed class EndlessStream : MemoryStream
    {
        public long BytesRead { get; private set; }

        public bool IsClosed { get; private set; }

        public override int Read(Span<byte> buffer)
        {
            BytesRead += buffer.Length;
            buffer.Fill((byte)'x');
            return buffer.Length;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => new(Read(buffer.Span));

        protected override void Dispose(bool disposing)
        {
            IsClosed = true;
            base.Dispose(disposing);
        }
    }

    private sealed class OneByteAtATime(byte[] bytes) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(1, buffer.Length)], cancellationToken);
    }
}
