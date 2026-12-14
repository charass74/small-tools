using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace ShotTrick
{
    public sealed class SaveStore
    {
        const string Game = "PUKEY_GODDESS_SHOT_TRICK";
        const long MaxSize = 32L * 1024 * 1024;
        static readonly StringComparison PathComparison = StringComparison.OrdinalIgnoreCase;
        readonly string id;
        readonly bool demo;
        byte[] original;
        DateTime writeUtc;

        public static string DefaultPath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                                    "AppData", "LocalLow", "AllianceArts", Game, "GameData.sav");
            }
        }
        public string FilePath { get; private set; }
        public string BackupDir { get; private set; }
        public byte[] Original { get { return (byte[])original.Clone(); } }
        public SaveData Data { get; private set; }
        public DateTime LastWrite { get { return writeUtc.ToLocalTime(); } }

        public SaveStore(string path) : this(path, null) { }

        internal SaveStore(string path, string testBackupDir)
        {
            if (String.IsNullOrWhiteSpace(path)) throw new ArgumentException("請選擇遊戲存檔。");
            FilePath = Path.GetFullPath(path);
            using (var sha = SHA256.Create())
                id = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(FilePath.ToUpperInvariant())), 0, 16).Replace("-", "");

            demo = testBackupDir != null;
            if (demo)
            {
                BackupDir = Path.GetFullPath(testBackupDir);
                var prefix = BackupDir.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
                if (!FilePath.StartsWith(prefix, PathComparison) ||
                    !String.Equals(Path.GetFileName(FilePath), "Demo.sav", PathComparison) ||
                    FilePath.IndexOf("\\" + Game + "\\", PathComparison) >= 0)
                    throw new ArgumentException("測試模式只允許指定資料夾中的 Demo.sav 副本。");
            }
            else
                BackupDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                         "ShotTrickEditor", "Backups", id);
            Reload();
        }

        static void CheckRegularFile(string path)
        {
            if (!File.Exists(path)) throw new FileNotFoundException("找不到存檔，請確認路徑及雲端同步狀態。", path);
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("請直接開啟存檔原檔，避免經由符號連結寫入。");
        }

        void CheckTarget()
        {
            CheckRegularFile(FilePath);
            if (!demo) return;
            for (var dir = new DirectoryInfo(Path.GetDirectoryName(FilePath)); dir != null; dir = dir.Parent)
                if ((dir.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("測試副本必須放在普通資料夾。");
        }

        static byte[] ReadBytes(FileStream file)
        {
            if (file.Length <= 0 || file.Length > MaxSize)
                throw new InvalidDataException("存檔大小異常，請確認選取了正確的 GameData.sav。");
            byte[] result = new byte[(int)file.Length];
            for (int i = 0; i < result.Length; )
            {
                int count = file.Read(result, i, result.Length - i);
                if (count <= 0) throw new EndOfStreamException("讀取存檔時內容發生變化，請重新載入。");
                i += count;
            }
            return result;
        }

        static byte[] ReadFile(string path)
        {
            CheckRegularFile(path);
            using (var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                return ReadBytes(file);
        }

        void LoadChecked(byte[] expected)
        {
            CheckTarget();
            using (var file = File.Open(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var bytes = ReadBytes(file);
                if (expected != null && !bytes.SequenceEqual(expected))
                    throw new IOException("存檔在寫入後又被變更。已保留原檔備份，請重新載入確認。");
                var parsed = SaveData.Parse(bytes);
                writeUtc = File.GetLastWriteTimeUtc(FilePath);
                original = bytes;
                Data = parsed;
            }
        }

        public void Reload() { LoadChecked(null); }

        public static bool IsGameRunning()
        {
            foreach (var name in new[] { Game, Game + "-Win64-Shipping" })
            {
                var processes = Process.GetProcessesByName(name);
                foreach (var process in processes) process.Dispose();
                if (processes.Length != 0) return true;
            }
            return false;
        }

        void CheckClosed()
        {
            if (!demo && IsGameRunning())
                throw new InvalidOperationException("遊戲仍在執行。請先結束遊戲，等待 Steam 雲端同步完成，再重新載入存檔。");
        }

        void CheckUnchanged(FileStream file)
        {
            if (File.GetLastWriteTimeUtc(FilePath) != writeUtc || !ReadBytes(file).SequenceEqual(original))
                throw new IOException("存檔已由遊戲或其他程式更新。請重新載入後再修改，以保留最新進度。");
        }

        static void WriteVerified(string path, byte[] bytes)
        {
            using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                file.Write(bytes, 0, bytes.Length);
                file.Flush(true);
                file.Position = 0;
                if (!ReadBytes(file).SequenceEqual(bytes))
                    throw new IOException("檔案寫入校驗失敗，請檢查磁碟空間。");
            }
        }

        string MakeBackup(byte[] bytes)
        {
            Directory.CreateDirectory(BackupDir);
            var name = "GameData-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)
                       + "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".sav";
            var path = Path.Combine(BackupDir, name);
            WriteVerified(path + ".tmp", bytes);
            File.Move(path + ".tmp", path);
            return path;
        }

        public string Backup()
        {
            CheckTarget();
            using (var file = File.Open(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                CheckUnchanged(file);
                return MakeBackup(original);
            }
        }

        public string[] Backups()
        {
            if (!Directory.Exists(BackupDir)) return new string[0];
            return Directory.GetFiles(BackupDir, "GameData-*.sav")
                            .Where(f => String.Equals(Path.GetExtension(f), ".sav", PathComparison))
                            .OrderByDescending(f => File.GetLastWriteTimeUtc(f)).ToArray();
        }

        public string Commit(IDictionary<string, int> changes)
        {
            if (changes == null || changes.Count == 0) throw new ArgumentException("尚未選擇要修改的項目。");
            var next = SaveData.Parse(Original).Apply(changes);
            if (original.SequenceEqual(next)) throw new InvalidOperationException("設定的數值與存檔相同。");
            return Replace(next);
        }

        public string Restore(string backupFile)
        {
            var path = Path.GetFullPath(backupFile);
            if (!Backups().Contains(path, StringComparer.OrdinalIgnoreCase))
                throw new ArgumentException("請選擇屬於此存檔的備份。");
            return Replace(ReadFile(path));
        }

        string Replace(byte[] next)
        {
            CheckClosed();
            var parsed = SaveData.Parse(next);
            if (parsed.Values["SaveDataVersion"] != SaveData.Parse(Original).Values["SaveDataVersion"])
                throw new InvalidDataException("備份與目前的存檔版本不同，已停止還原。");

            using (var gate = new Mutex(false, @"Local\ShotTrickEditor-" + id))
            {
                bool acquired;
                try { acquired = gate.WaitOne(0); }
                catch (AbandonedMutexException) { acquired = true; }
                if (!acquired) throw new IOException("另一個視窗正在寫入此存檔，請稍後重新載入。");
                try { return ReplaceExclusive(next); }
                finally { gate.ReleaseMutex(); }
            }
        }

        string ReplaceExclusive(byte[] next)
        {
            string backup = Backup();
            // Sibling files keep the atomic swap on the save volume even with a redirected profile.
            string prefix = Path.Combine(Path.GetDirectoryName(FilePath), ".shottrick-" + Guid.NewGuid().ToString("N"));
            string staged = prefix + ".tmp", previous = prefix + ".old";
            bool stagedByUs = false;
            try
            {
                WriteVerified(staged, next);
                stagedByUs = true;
                CheckClosed();
                CheckTarget();
                // Deny ordinary writes until the swap. Keep the displaced file in case a sync
                // client performs its own rename between the final comparison and File.Replace.
                using (var file = File.Open(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                {
                    CheckUnchanged(file);
                    File.Replace(staged, FilePath, previous);
                    stagedByUs = false;
                }
                byte[] displaced = ReadFile(previous);
                if (!displaced.SequenceEqual(original))
                {
                    string recovery = MakeBackup(displaced);
                    using (var file = File.Open(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                    {
                        if (ReadBytes(file).SequenceEqual(next))
                            File.Replace(previous, FilePath, null);
                    }
                    throw new IOException("同步時發現另一份進度。請重新載入確認，已另存該進度至 " + recovery);
                }
                LoadChecked(next);
                TryRemove(previous);
                return backup;
            }
            finally
            {
                if (stagedByUs) TryRemove(staged);
                if (!File.Exists(FilePath) && File.Exists(previous))
                    File.Move(previous, FilePath);
            }
        }

        static void TryRemove(string path)
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
