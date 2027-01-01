using System.Diagnostics;
using DeskKit.Core.Secrets;
using DeskKit.Core.SignIn;

namespace DeskKit.Core.Tests.ReadmeExamples;

// 範例會打開瀏覽器，只檢查編譯得過。行為由 BrowserSignInTests 檢查
public class SignInWithBrowser : ReadmeExample
{
    public async Task RunAsync()
    {
        #region README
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
        #endregion
    }
}
