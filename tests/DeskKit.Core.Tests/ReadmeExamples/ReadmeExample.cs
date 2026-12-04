namespace DeskKit.Core.Tests.ReadmeExamples;

/// <summary>
/// src/DeskKit.Core/README.md 的範例共用的部分。範例和 README 要一樣，由 Architecture.Tests 的 ReadmeTests 檢查。
/// 範例寫的 Console 和 Environment 會用到這裡的，測試才看得到印出什麼，也不會寫進使用者真正的資料夾。
/// </summary>
public abstract class ReadmeExample : IDisposable
{
    private readonly TempFolder _localApplicationData = new();

    protected ReadmeExample()
    {
        Console = new FakeConsole();
        Environment = new FakeEnvironment(_localApplicationData.Path);
    }

    protected FakeConsole Console { get; }

    protected FakeEnvironment Environment { get; }

    public void Dispose()
    {
        _localApplicationData.Dispose();
        GC.SuppressFinalize(this);
    }

    protected sealed class FakeConsole
    {
        private readonly TaskCompletionSource _enter = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly List<string> _printed = [];

        /// <summary>印出這段文字的時候，使用者按下 Enter。</summary>
        public string? EnterAfter { get; set; }

        public IReadOnlyList<string> Printed
        {
            get
            {
                lock (_printed) return [.. _printed];
            }
        }

        public void WriteLine(string text)
        {
            lock (_printed) _printed.Add(text);
            if (EnterAfter is not null && text.Contains(EnterAfter)) _enter.TrySetResult();
        }

        public void ReadLine() => Assert.True(_enter.Task.Wait(TimeSpan.FromSeconds(30)), $"等了 30 秒還沒有印出「{EnterAfter}」。");
    }

    protected sealed class FakeEnvironment(string localApplicationData)
    {
        public FakeFolders SpecialFolder { get; } = new(localApplicationData);

        public string GetFolderPath(string folder) => folder;
    }

    protected sealed class FakeFolders(string localApplicationData)
    {
        public string LocalApplicationData => localApplicationData;
    }
}
