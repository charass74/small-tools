using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace ShotTrick
{
    // GVAS v3, UE 5.8 full property type names. All offsets are derived from the
    // original stream. Only known 32-bit values can be overwritten, plus a
    // bounded append to an existing all-normal CurrentSkillItemIDs array.
    public sealed class SaveData
    {
        public readonly Dictionary<string, int> Values = new Dictionary<string, int>(StringComparer.Ordinal);
        public readonly Dictionary<string, string[]> Lists = new Dictionary<string, string[]>(StringComparer.Ordinal);
        public readonly Dictionary<string, string> Names = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> offsets = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly byte[] bytes;
        private int pos, limit;
        private int handSizeAt = -1, handContentsAt = -1;
        private int storedHandCount;
        internal const int FullHand = 8;
        internal bool CanFillHand { get; private set; }
        private const string Search = "SearchState.";
        internal const string HandField = "CurrentSkillItemIDs";
        internal const string HandLength = HandField + ".Count";
        internal static string HandKey(int index)
        {
            return HandField + "[" + index.ToString(CultureInfo.InvariantCulture) + "]";
        }
        internal static bool IsHandKey(string key)
        {
            return key.StartsWith(HandField + "[", StringComparison.Ordinal);
        }
        internal int HandCount { get { return storedHandCount; } }
        private static readonly Encoding Wide = new UnicodeEncoding(false, false, true);
        private static readonly Encoding Narrow = new UTF8Encoding(false, true);

        private SaveData(byte[] input)
        {
            bytes = (byte[])input.Clone();
            limit = input.Length;
        }

        public static SaveData Parse(byte[] data)
        {
            if (data == null || data.Length < 48 || data.Length > 16 * 1024 * 1024)
                throw new InvalidDataException("存檔長度異常，請選擇遊戲的 GameData.sav。");
            SaveData r = new SaveData(data);
            try { r.ReadFile(); }
            catch (DecoderFallbackException) { throw new InvalidDataException("存檔中的文字編碼異常，已停止讀取。"); }
            return r;
        }

        public byte[] Apply(IDictionary<string, int> changes)
        {
            if (changes == null) throw new ArgumentNullException("changes");
            byte[] result = (byte[])bytes.Clone();
            int requested;
            bool extend = changes.TryGetValue(HandLength, out requested);
            if (extend && (!CanFillHand || requested != FullHand))
                throw new InvalidDataException("只有含 1 至 7 張普通牌的存檔可以補到 8 張。");
            foreach (KeyValuePair<string, int> change in changes)
            {
                if (change.Key == HandLength) continue;
                int p;
                if (change.Key == null || !offsets.TryGetValue(change.Key, out p))
                {
                    bool added = false;
                    if (extend && CardCatalog.Valid(change.Value))
                        for (int i = HandCount; i < FullHand; i++)
                            if (change.Key == HandKey(i)) { added = true; break; }
                    if (!added) throw new InvalidDataException("欄位不存在或為唯讀，已取消寫入「" + change.Key + "」。");
                    continue;
                }
                int value = change.Value;
                if (IsHandKey(change.Key) && !CardCatalog.Valid(value))
                    throw new InvalidDataException("請選擇清單內的酒詭卡，已取消寫入。");
                unchecked
                {
                    result[p] = (byte)value;
                    result[p + 1] = (byte)(value >> 8);
                    result[p + 2] = (byte)(value >> 16);
                    result[p + 3] = (byte)(value >> 24);
                }
            }
            if (!extend) return result;

            // Apply fixed offsets first, then move the complete suffix once.
            // No changes to the serialized data after the array are lost.
            int end = handContentsAt + HandCount * 4;
            int extra = (FullHand - HandCount) * 4;
            var longer = new byte[result.Length + extra];
            Buffer.BlockCopy(result, 0, longer, 0, end);
            Buffer.BlockCopy(result, end, longer, end + extra, result.Length - end);
            Buffer.BlockCopy(BitConverter.GetBytes(4 + FullHand * 4), 0, longer, handSizeAt, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(FullHand), 0, longer, handContentsAt - 4, 4);
            for (int i = HandCount; i < FullHand; i++)
            {
                int id;
                if (!changes.TryGetValue(HandKey(i), out id) || !CardCatalog.Valid(id))
                    throw new InvalidDataException("補牌資料不完整，請重新選擇「補到 8 張」。");
                Buffer.BlockCopy(BitConverter.GetBytes(id), 0, longer, handContentsAt + i * 4, 4);
            }
            return longer;
        }

        private static void Require(bool ok)
        {
            if (!ok) throw new InvalidDataException("存檔結構異常或格式不相容，請檢查 GameData.sav 是否完整。");
        }

        private void Need(int n) { Require(n >= 0 && n <= limit - pos); }
        private void Skip(int n) { Need(n); pos += n; }
        private int Int()
        {
            Need(4);
            int n = BitConverter.ToInt32(bytes, pos);
            pos += 4;
            return n;
        }
        private int Count(int minSize)
        {
            int n = Int();
            Require(n >= 0 && n <= 65536 && n <= (limit - pos) / minSize);
            return n;
        }

        private string Str()
        {
            int n = Int();
            if (n == 0) return "";
            Require(n >= -32768 && n <= 65536);
            bool wide = n < 0;
            int size = wide ? -2 * n : n;
            int start = pos;
            Skip(size);
            Require(bytes[pos - 1] == 0 && (!wide || bytes[pos - 2] == 0));
            string value = (wide ? Wide : Narrow).GetString(bytes, start, size - (wide ? 2 : 1));
            Require(value.IndexOf('\0') < 0);
            return value;
        }

        private void ReadFile()
        {
            if (Int() != 0x53415647 || Int() != 3)
                throw new InvalidDataException("請選擇 GVAS 格式的 GameData.sav。");
            Skip(8); // Serialized package versions.
            Require(Int() == 0x00080005); // Engine major and minor as two little-endian uint16 values.
            Skip(6); // Patch, changelist.
            Str(); // Engine branch.
            Require(Int() == 3);
            Skip(20 * Count(20)); // Custom versions, each a GUID and an int32.
            if (Str() != "/Script/Bacchus.BCS_SaveGame")
                throw new InvalidDataException("請選擇《酒鬼女神的酒詭》的 GameData.sav，系統設定檔請保留原樣。");
            Need(1);
            Require(bytes[pos++] == 0); // No root object serialization extensions.
            Properties("");
            Require(Int() == 0 && pos == limit);
            int version;
            if (!Values.TryGetValue("SaveDataVersion", out version) || version != 19)
                throw new InvalidDataException("目前支援第 19 版遊戲存檔，這份存檔的版本不相容。");
            Require(offsets.ContainsKey("Coins") && offsets.ContainsKey("PlayerLevel") &&
                    offsets.ContainsKey("TotalXP") && offsets.ContainsKey("AlcoholMax"));
        }

        // Read the complete nested UE property type, including all child counts.
        private string TypeName(int depth, ref int budget)
        {
            Require(depth < 8 && --budget >= 0);
            string name = Str();
            Require(name.Length > 0 && name.Length < 256 && name.IndexOfAny(new char[] {'(', ')', ','}) < 0);
            int n = Int();
            Require(n >= 0 && n <= 8);
            if (n == 0) return name;
            string[] parts = new string[n];
            for (int i = 0; i < n; i++) parts[i] = TypeName(depth + 1, ref budget);
            return name + "(" + string.Join(",", parts) + ")";
        }

        private void AddNumber(string key)
        {
            Require(!Values.ContainsKey(key));
            if (key != "SaveDataVersion") offsets.Add(key, pos);
            Values.Add(key, Int());
        }

        private void Map(string key, bool named)
        {
            Require(Int() == 0); // Full maps only. No deleted keys or delta serialization.
            int n = Count(8);
            for (int i = 0; i < n; i++)
            {
                string id = named ? Str() : Int().ToString(CultureInfo.InvariantCulture);
                Require(id.Length > 0 && id.Length <= 256);
                AddNumber(key + ":" + id);
            }
        }

        private void ArrayValues(string key, bool named)
        {
            string[] ids = new string[Count(4)];
            if (key == HandField)
            {
                storedHandCount = ids.Length;
                Values.Add(HandLength, storedHandCount);
                handContentsAt = pos;
                CanFillHand = ids.Length > 0 && ids.Length < FullHand && handSizeAt >= 0 &&
                    handContentsAt == handSizeAt + 9 && limit - pos == ids.Length * 4;
            }
            for (int i = 0; i < ids.Length; i++)
            {
                if (key != HandField)
                {
                    ids[i] = named ? Str() : Int().ToString(CultureInfo.InvariantCulture);
                    continue;
                }
                // Only existing, recognised player cards may be replaced. Never
                // expose an offset for sentinels, special cards, or the count.
                int offset = pos, id = Int();
                string slot = HandKey(i);
                Values.Add(slot, id);
                if (CardCatalog.Valid(id)) offsets.Add(slot, offset);
                else CanFillHand = false;
                ids[i] = id.ToString(CultureInfo.InvariantCulture);
            }
            Lists.Add(key, ids);
        }

        private void Properties(string prefix)
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            for (;;)
            {
                string name = Str();
                if (name == "None") return;
                Require(name.Length > 0 && name.Length <= 256 && seen.Count < 4096 && seen.Add(name));
                Require(name.IndexOfAny(new char[] {'.', ':', '[', ']'}) < 0);
                int budget = 32;
                string type = TypeName(0, ref budget);
                if (prefix.Length == 0 && name == HandField) handSizeAt = pos;
                int size = Int();
                Need(1);
                byte flags = bytes[pos++];
                Require(flags == 0 || (flags == 16 && type == "BoolProperty") ||
                        (flags == 8 && type.StartsWith("StructProperty(", StringComparison.Ordinal)));
                Need(size);
                int outerLimit = limit;
                limit = pos + size;
                string key = prefix + name;
                switch (key)
                {
                    case "SaveDataVersion": case "ClearRoundIndex": case "GameLevel":
                    case "LevelWinCount": case "AlcoholMax": case "PersistentAlcoholMaxBonus":
                    case "Coins": case "PlayerLevel": case "TotalXP":
                    case Search + "PlayerAlcohol": case Search + "RemainingSearchCount":
                    case Search + "MaxSearchCount":
                        Require(type == "IntProperty" && size == 4);
                        AddNumber(key);
                        break;
                    case "SkillItemRanks": case "EachRoundWinCounts": case "SeenSkillRanks":
                        Require(type == "MapProperty(IntProperty,IntProperty)");
                        Map(key, false);
                        break;
                    case "AcquiredSoulCounts":
                        Require(type == "MapProperty(NameProperty,IntProperty)");
                        Map(key, true);
                        break;
                    case "UnlockedDrinkIDs": case HandField:
                        Require(type == "ArrayProperty(IntProperty)");
                        ArrayValues(key, false);
                        break;
                    case "AcquiredTipIDs": case "ReadTipIDs": case "EverAcquiredKeyItemIDs":
                    case "PendingNextRoundSoulIDs": case "RecentAcquiredSoulIDs":
                        Require(type == "ArrayProperty(NameProperty)");
                        ArrayValues(key, true);
                        break;
                    case "SearchState":
                        Require(type == "StructProperty(BCS_SearchSaveState(/Script/Bacchus))" && flags == 0);
                        Properties(Search);
                        break;
                    case Search + "RabbitAssignments":
                        Require(type == "ArrayProperty(StructProperty(BCS_SearchSavedRabbitAssignment(/Script/Bacchus)))");
                        int n = Count(9);
                        for (int i = 0; i < n; i++)
                            Properties(key + "[" + i.ToString(CultureInfo.InvariantCulture) + "].");
                        break;
                    default:
                        if (type == "BoolProperty")
                        {
                            Require(size == 0);
                            Values.Add(key, flags == 16 ? 1 : 0);
                        }
                        else if (type == "NameProperty") Names.Add(key, Str());
                        else pos = limit; // Preserve other properties, including the original timestamp.
                        break;
                }
                Require(pos == limit);
                limit = outerLimit;
            }
        }
    }
}
