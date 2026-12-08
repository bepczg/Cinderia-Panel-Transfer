using System.Collections.Generic;
using FairyGUI;
using Rogue;
using Rogue.Buffs;
using Rogue.Items;
using UI;
using UnityEngine;
using CardDefinition = Rogue.Data.MagicCard;

namespace CinderiaTeammatePanel
{
    internal sealed class EquipmentReadout
    {
        private const string NecklaceId = "项链";
        private static readonly Dictionary<Texture, uint> IconKeys = new Dictionary<Texture, uint>();
        private static readonly Dictionary<uint, Sprite> IconsByKey = new Dictionary<uint, Sprite>();
        internal readonly CardDefinition DisplayedCard;
        internal readonly 属性宝石.镶嵌效果 Gems;
        internal readonly string Stacks;
        private EquipmentReadout(CardDefinition displayed, 属性宝石.镶嵌效果 gems, string stacks)
        {
            DisplayedCard = displayed;
            Gems = gems;
            Stacks = stacks;
        }

        internal static EquipmentReadout FromSnapshot(CardDefinition displayed, string serializedBuffs)
        {
            if (string.IsNullOrEmpty(serializedBuffs))
                return new EquipmentReadout(displayed, default(属性宝石.镶嵌效果), "");

            var values = 联机公共道具管理器.反序列化Buff数据(serializedBuffs);
            return new EquipmentReadout(MagicCard.道具显示data(displayed, values, false),
                MagicCard.获取属性宝石效果(values), EquipmentCounters.Read(displayed, values));
        }

#if DEBUG
        internal static EquipmentReadout FromLocal(MagicCard card, CardDefinition displayed)
        {
            return new EquipmentReadout(displayed, card.获取属性宝石效果(), "");
        }

#endif

        internal static uint ReadIcon(GLoader loader)
        {
            var texture = loader.texture;
            if (texture == null || !texture.nativeTexture)
                return 0;
            LoadIconKeys();
            uint key;
            return IconKeys.TryGetValue(texture.nativeTexture, out key) ? key : 0;
        }

        internal static Sprite ResolveIcon(uint key)
        {
            if (key == 0)
                return null;
            LoadIconKeys();
            Sprite sprite;
            return IconsByKey.TryGetValue(key, out sprite) ? sprite : null;
        }

        private static void LoadIconKeys()
        {
            if (IconsByKey.Count != 0 || Game.Icons == null || Game.Icons.道具图标 == null)
                return;
            // The native SetLoaderSprite stores the source sprite's whole texture in the FairyGUI loader.
            foreach (var entry in Game.Icons.道具图标)
            {
                if (!entry.Value || !entry.Value.texture)
                    continue;
                uint key = EquipmentEffects.AssetKey(entry.Key);
                IconsByKey[key] = entry.Value;
                IconKeys[entry.Value.texture] = key;
            }
        }

        internal static bool IsRegularDismantle(CardDefinition data)
        {
            // These native items have a special use or no salvage action in the equipment bar.
            return data != null && data.id != NecklaceId && 道具.道具价值(data) > 0f && !礼物盒.分解不给碎片(data);
        }

    }
}
