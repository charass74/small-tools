# 網路檢測工具

| 工具 | 適合用來檢查 | 執行環境 |
| --- | --- | --- |
| [NetScope 1.4.0](netscope/) | 公網 IP、DNS 出口、TCP/TLS、UDP、IP 評分與五座城市的延遲 | Windows、macOS，或 Python 3.9+ 搭配瀏覽器 |
| [Windows 網路診斷](netdiag/) | 分段查看閘道與外網的回覆、連線失敗時間，以及各個程式的遠端連線 | Windows PowerShell 5.1 或更新版本 |

## 開始使用

[下載原始碼 ZIP](https://github.com/charass74/small-tools/archive/refs/heads/main.zip) 並解壓縮。在解壓後的根目錄開啟終端機，選擇一種方式啟動 NetScope 瀏覽器版。

| 系統 | 指令 |
| --- | --- |
| Windows | `py -3 -B netscope/src/netcheck.py` |
| macOS 或 Linux | `python3 -B netscope/src/netcheck.py` |

需要 Python 3.9 或更新版本。啟動後會自動開啟本機網頁，按「開始體檢」即可檢測。原生應用程式的編譯方式見 [NetScope 說明](netscope/README.md)。只想檢查 Windows 上的短暫斷線，可直接使用 [PowerShell 診斷腳本](netdiag/README.md)。

## 資料與隱私

NetScope 會向外部檢測站查詢網路資訊。選擇回測並確認後，Globalping 會收到所選公網 IP，測量結果可公開查詢。匯出的報告可能包含 IP 位址、DNS 出口、連接埠和程序名稱，分享前請先檢查內容。
