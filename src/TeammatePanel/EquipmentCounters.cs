using System;
using System.Collections.Generic;
using System.Globalization;
using Rogue;
using CardDefinition = Rogue.Data.MagicCard;

namespace CinderiaTeammatePanel
{
    internal static class EquipmentCounters
    {
        internal static bool Supports(CardDefinition card)
        {
            return card != null && CounterKey(card) != null;
        }

        internal static string Read(CardDefinition card, Dictionary<string, string> values)
        {
            string key = CounterKey(card);
            string raw;
            int count;
            if (key == null || !values.TryGetValue(key, out raw)
                || !int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out count))
                return "";

            if (card.name == "恶魔蛋")
            {
                var buff = Game.Excel.GetBuff(card.buffs[0]);
                string parameters = buff == null ? "" : buff.scriptData ?? "";
                int separator = parameters.IndexOfAny(new[] { ',', '，' });
                int rooms;
                if (int.TryParse(separator < 0 ? parameters : parameters.Substring(0, separator),
                    NumberStyles.Integer, CultureInfo.InvariantCulture, out rooms))
                    count = Math.Max(0, rooms - count);
                else
                    return "";
            }
            return count.ToString(CultureInfo.InvariantCulture);
        }

        private static string CounterKey(CardDefinition card)
        {
            switch (card.name)
            {
                case "巨大豆茎":
                    return card.ItemLv >= 2 ? "叠层buff_巨人的豆茎进房间加生命值" : null;
                case "丑小鸭的羽毛":
                    return card.ItemLv >= 3 ? "叠层buff_丑小鸭的羽毛叠层" : null;
                case "人鱼的眼泪":
                    return card.ItemLv >= 3 ? "叠层buff_人鱼经过房间净化诅咒三" : null;
                case "恶魔契约":
                    return card.ItemLv == 3 ? "叠层buff_恶魔契约三" : null;
                case "神灯":
                    return card.ItemLv == 4 ? "buff数据_神灯四" : null;
                case "恶魔蛋":
                    return card.buffs != null && card.buffs.Length > 0 ? "buff数据_" + card.buffs[0] : null;
                default:
                    return null;
            }
        }
    }
}
