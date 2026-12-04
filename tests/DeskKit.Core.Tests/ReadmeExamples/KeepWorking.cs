using DeskKit.Core.Work;

namespace DeskKit.Core.Tests.ReadmeExamples;

public class KeepWorking : ReadmeExample
{
    private async Task RunAsync()
    {
        #region README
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
        #endregion
    }

    [Fact]
    public async Task Example_WaitsForTheFile_AndStopsAfterEnter()
    {
        Console.EnterAfter = "Waiting";

        await RunAsync();

        Assert.Contains(Console.Printed, line => line.StartsWith("Waiting ") && line.Contains("status.txt"));
        Assert.Equal("Stopped ", Console.Printed[^1]);
    }
}
