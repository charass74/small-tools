# MOSS 啟動工具

這兩個 Windows 批次檔適用於已配置好 Python 虛擬環境、ComfyUI 與 `moss_openai_api.py` 的本機 MOSS 圖像服務。模型、Python 和橋接程式需另外準備。

## 設定目錄

把兩個批次檔放在 `moss_openai_api.py` 所在的資料夾，確認同一層有 `venv\Scripts\python.exe`。也可以在命令提示字元指定安裝目錄，從本工具資料夾執行以下命令。

```bat
set "MOSS_ROOT=D:\Apps\moss-image"
MOSS-Autostart.cmd
```

如果已經設置 `MOSS_ROOT`，腳本會優先使用該路徑。

## 登入 Windows 時啟動

執行 `MOSS-Autostart.cmd` 會在目前使用者的啟動資料夾建立或更新 `MOSS-Image-Cherry.lnk`。下次登入時，捷徑會以最小化視窗啟動橋接程式，API 位址為 `http://127.0.0.1:8190/v1`，ComfyUI 位址為 `127.0.0.1:8189`。

要取消自動啟動，按 Win + R，輸入 `shell:startup`，移除上述捷徑。搬移服務目錄後請重新執行腳本。

## 選用 30 分鐘等待時間

先停止橋接程式，再執行 `MOSS-Wait-30min.cmd`。它會檢查程式中是否只有一行符合預期的 `return run_graph(graph, timeout=900)`，先備份原檔，再把等待上限改為 1800 秒。原本就設為 1800 秒會保持原樣，匹配失敗則停止。重新啟動服務後生效。

如需還原，先停止服務，將同目錄下對應的 `moss_openai_api.py.before-wait-*.bak` 複製回 `moss_openai_api.py`，再重新啟動。
