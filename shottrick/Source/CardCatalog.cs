using System.Globalization;

namespace ShotTrick
{
    // Normal player tricks in the Steam release 1.0.1.3088.
    // The 100/200 series are temporary status effects, not selectable cards.
    internal static class CardCatalog
    {
        private static readonly string[] Names = {
            "", "查驗", "雙杯雙飲", "冷靜", "惡魔的祝福", "錯亂之鐘",
            "碎杯破局", "興奮劑", "天堂地獄", "嘔吐之吻", "重置一飲"
        };
        private static readonly string[] NativeNames = {
            "", "檢查", "雙手", "醒酒", "惡魔的祝福", "錯亂之鐘",
            "突破", "禁藥", "天堂地獄", "嘔吐之吻", "重置槍擊"
        };
        private static readonly string[] Drinks = {
            "", "地獄香艾酒", "地獄龍舌蘭", "水", "地獄生命之水",
            "路西法苦艾酒", "貝爾菲格蜜酒", "阿斯摩太杏酒", "撒旦伏特加",
            "瑪門橙酒", "巨靈阿夸維特", "別西卜波本", "亞斯塔祿龍舌蘭"
        };
        // DA_Drink_0010 .. 0120. Every known drink references the weighted
        // base pool; seven of them additionally reference a specific trick.
        private static readonly int[] Extras = { -1, 0, 0, 0, 0, 8, 5, 9, 6, 4, 10, 7, 0 };

        internal static bool Valid(int id) { return id >= 1 && id < Names.Length; }
        internal static string Name(int id) { return Valid(id) ? Names[id] : "未知卡牌"; }
        internal static string NativeName(int id) { return Valid(id) ? NativeNames[id] : "未知卡牌"; }
        internal static string Tooltip(int id)
        {
            string label = "#" + id.ToString(CultureInfo.InvariantCulture) + "  " + Name(id);
            return NativeName(id) == Name(id) ? label : label + "    ·    繁中版「" + NativeName(id) + "」";
        }
        private static bool Known(int id) { return id > 0 && id % 10 == 0 && id / 10 < Drinks.Length; }
        internal static int Bonus(int drinkId) { return Known(drinkId) ? Extras[drinkId / 10] : -1; }
        internal static string Drink(int drinkId) { return Known(drinkId) ? Drinks[drinkId / 10] : "未知酒款"; }
    }
}
