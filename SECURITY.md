# 安全

DeskKit 會保管密碼、解密檔案、載入別人寫的 DLL，所以漏洞會直接影響使用者的電腦。

## 回報漏洞

**不要開公開的 issue。** 大家看得到，包含想利用漏洞的人。

用 GitHub 的私下回報：

1. 打開 repo 的 [Security](https://github.com/Mukula1221/deskkit/security) 分頁。
2. 按「Report a vulnerability」。
3. 寫下這些內容：
   - 用哪個套件、哪個版本、什麼作業系統。
   - 怎麼重現。最好有一小段程式。
   - 攻擊的人可以做到什麼。

不要附上真正的密碼、token 或別人的個人資料，用假的資料重現。

修好之後會寫進 [CHANGELOG.md](CHANGELOG.md)。

## 擋得住什麼

要保護的東西：密碼和 token、加密檔案的內容、使用者的電腦。

表格最後一項靠編譯設定，其他每一項都有測試。

| 攻擊方式 | 防護 |
|---|---|
| 從設定檔、log、錯誤訊息找到密碼 | 密碼只放在 `ISecretStore`。任何型別的 `ToString()` 和例外訊息都不含密碼 |
| 改掉加密檔案的內容 | 用 AES-GCM，改一個 byte 就解不開，會丟例外，不會回傳錯的內容 |
| 在暫存檔的位置先放好連結，讓程式覆蓋別的檔案 | 暫存檔用隨機檔名，而且只能新建，已經存在就失敗 |
| 在 log 內容塞換行，偽造別的紀錄 | 換行會轉成看得見的符號 |
| 在插件資料夾放連結，指到別的地方 | 不載入連結指到的資料夾和檔案 |
| 用外部來的文字騙使用者，例如倒過來顯示的副檔名 | `DisplayText.Clean` 拿掉控制字元和改變文字方向的字元，並限制長度。`ToastService` 一定會先處理 |
| 在程式旁邊放假的系統 DLL | 呼叫系統功能時，只從系統資料夾載入 |
| 第三方套件有已知漏洞 | 版本寫死，只從 nuget.org 下載，編譯時檢查漏洞，有就編譯失敗 |

## 擋不住什麼

- **同一個作業系統帳號底下的惡意程式。** 能讀到這個帳號存的密碼。
- **惡意的插件。** `PluginLoader` 載入的插件，能做主程式能做的任何事。
- **Avalonia 的 `Verbose` log。** 會記下使用者輸入的密碼，所有 Avalonia 程式都一樣。
- **看著螢幕或聽著喇叭的人。** 密碼欄位看得到有幾個字。螢幕報讀程式設成「念出按下的鍵」的話，可能會念出打的字。

## 用 DeskKit 的程式要自己做的事

- 密碼只存進 `ISecretStore`。不要放進 `JsonStore` 的設定，也不要寫進 log。
- 存好或放棄修改之後，呼叫 `FormModel.ForgetTypedSecrets()`。
- 確認插件的來源可信，再交給 `PluginLoader`。插件資料夾不要讓別人能寫入。
- 發布的程式不要把 Avalonia 的 log 開到 `Verbose`。
- 顯示外面來的文字之前，先呼叫 `DisplayText.Clean`。
- 準備好密碼或金鑰不見的情況。使用者可以刪掉，Windows 也可能漏存。
- 自己的專案也打開 NuGet 的漏洞檢查。寫法看 [`DeskKitSample.csproj`](samples/DeskKitSample/DeskKitSample.csproj) 的 `NuGetAudit` 開頭那三行。
