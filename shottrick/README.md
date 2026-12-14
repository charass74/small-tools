# ShotTrick 1.2.1

《酒鬼女神的酒詭》Windows 單機輔助工具。可以在遊戲關閉時調整手牌與存檔，遊戲中可用 F8 切換酒杯資訊。即時發牌另需安裝 UE4SS 模組。

## 從原始碼建置

使用 Windows x64、.NET Framework 4.8 和 Windows PowerShell。下載整個目錄後，在此資料夾開啟 PowerShell。

```powershell
cd .\Source
.\Build.ps1
.\ShotTrick.exe
```

建置會產生圖示，並把介面和 Lua 模組一併嵌入執行檔。存檔操作前請先關閉遊戲，等待 Steam 雲端同步完成，再另存一份備份。

## 相容性與測試

酒杯資訊對應 Steam Windows 版 1.0.1.3088（組建 27263398）。遊戲升級後可能需要重新適配。發牌模組的實際載入和遊戲內效果仍待實機驗證。安裝說明、操作方式、備份還原與參考來源見 [完整手冊](README.txt)。

在 `Source` 中可選用 Lua 5.4 執行 `lua DealTests.lua`。完整整合測試請明確傳入存檔副本，例如 `.\Build.ps1 -Test -SavePath "C:\Temp\GameData.sav"`。省略路徑時測試會讀取預設存檔。請將測試產生的存檔與畫面留在本機。
