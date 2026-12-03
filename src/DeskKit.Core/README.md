DeskKit.Core 放程式都會用到的基本功能：安全存檔、設定檔、加密檔、log、密碼保管的介面和載入插件。

`PluginLoader` 載入的插件能做主程式能做的任何事，`AssemblyLoadContext` 不是安全邊界，擋不住惡意的插件。使用 `PluginLoader` 的程式要自己確認插件來源可信，再交給它載入。
