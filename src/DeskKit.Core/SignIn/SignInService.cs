namespace DeskKit.Core.SignIn;

/// <summary>要登入的服務，以及你的程式在那裡註冊的資料。沒有密鑰：桌面程式裡的密鑰誰都看得到，所以註冊時要選桌面程式或公開用戶端。</summary>
/// <param name="AuthorizeAddress">登入網頁的網址，要是 https。服務另外要求的參數可以先寫在 query，會原樣留著。</param>
/// <param name="TokenAddress">換通行碼的網址，要是 https。</param>
/// <param name="ClientId">註冊後拿到的程式編號，不是秘密。轉址的網址要註冊 <c>http://localhost</c>，而且服務不能比對 port。</param>
/// <param name="Scopes">要哪些權限。很多服務要加上 <c>offline_access</c> 才會給長期的登入資料。</param>
public sealed record SignInService(Uri AuthorizeAddress, Uri TokenAddress, string ClientId, IReadOnlyList<string> Scopes);
