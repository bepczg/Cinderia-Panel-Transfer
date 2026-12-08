using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UI;
using UnityEngine;

namespace CinderiaTeammatePanel
{
    [Flags]
    internal enum EquipmentIndicators : byte
    {
        None = 0, Cooling = 1, Dimmed = 2, Triggered = 4, Bank = 8, Combined = 16, PickedUp = 32
    }

    [Flags]
    internal enum EquipmentVisuals : byte
    {
        None = 0, HiddenIcon = 1, HiddenRarity = 2, HiddenCombinedRarity = 4, Acquisition = 8
    }

    internal struct EquipmentDisplay
    {
        private const int MaxTextCharacters = 16;
        internal const int MaxTextBytes = 48;
        internal const EquipmentIndicators Animations = EquipmentIndicators.Triggered | EquipmentIndicators.Bank
            | EquipmentIndicators.Combined | EquipmentIndicators.PickedUp;
        internal const EquipmentIndicators Allowed = EquipmentIndicators.Cooling | EquipmentIndicators.Dimmed | Animations;

        internal string Count;
        internal string CooldownText;
        internal ushort Cooldown;
        internal LiveTimer Timer;
        internal int Salvage;
        internal byte Hint;
        internal byte Grade;
        internal uint IconTint;
        internal uint IconAsset;
        internal byte IconOpacity;
        internal EquipmentIndicators Indicators;
        internal EquipmentVisuals Visuals;
        internal EquipmentEffectState[] Effects;

        internal static EquipmentDisplay Read(UI_左侧道具 slot)
        {
            bool cooling = slot.m_是否在CD.selectedPage == "True";
            var mask = slot.m_cd遮罩;
            double extent = mask.max - mask.min;
            float fraction = cooling && extent > 0 ? (float)((mask.value - mask.min) / extent) : 0f;
            byte grade;
            byte.TryParse(slot.m_c等级.selectedPage, NumberStyles.None, CultureInfo.InvariantCulture, out grade);
            Color32 tint = slot.m_道具图标.color;
            return new EquipmentDisplay
            {
                Salvage = -1,
                Count = slot.m_层数.visible ? CleanText(slot.m_层数.text) : "",
                CooldownText = cooling || HudLayout.IsShown(slot.m_剩余CD) ? CleanText(slot.m_剩余CD.text) : "",
                Cooldown = (ushort)Mathf.RoundToInt(Mathf.Clamp01(fraction) * 1000f),
                Hint = (byte)Mathf.Clamp(slot.m_生效时间提示.selectedIndex, 0, byte.MaxValue),
                Grade = grade,
                IconTint = tint.r | (uint)tint.g << 8 | (uint)tint.b << 16 | (uint)tint.a << 24,
                IconAsset = EquipmentReadout.ReadIcon(slot.m_道具图标),
                IconOpacity = (byte)Mathf.RoundToInt(Mathf.Clamp01(slot.m_道具图标.alpha) * 255f),
                Effects = EquipmentEffects.Read(slot),
                Visuals = (slot.m_道具图标.visible ? EquipmentVisuals.None : EquipmentVisuals.HiddenIcon)
                    | (slot.m_稀有度.visible ? EquipmentVisuals.None : EquipmentVisuals.HiddenRarity)
                    | (slot.m_合成稀有度.visible ? EquipmentVisuals.None : EquipmentVisuals.HiddenCombinedRarity)
                    | (slot.m_拾取特效_2.playing ? EquipmentVisuals.Acquisition : EquipmentVisuals.None),
                Indicators = (cooling ? EquipmentIndicators.Cooling : EquipmentIndicators.None)
                    | (slot.m_道具图标.grayed ? EquipmentIndicators.Dimmed : EquipmentIndicators.None)
                    | (slot.m_cd转好.playing ? EquipmentIndicators.Triggered : EquipmentIndicators.None)
                    | (slot.m_存钱罐动效.playing ? EquipmentIndicators.Bank : EquipmentIndicators.None)
                    | (slot.m_合成特效_2.playing ? EquipmentIndicators.Combined : EquipmentIndicators.None)
                    | (slot.m_拾取动效.playing ? EquipmentIndicators.PickedUp : EquipmentIndicators.None)
            };
        }

        internal bool Matches(EquipmentDisplay other)
        {
            return Count == other.Count && Timer.Revision == other.Timer.Revision && Salvage == other.Salvage
                && (Timer.Revision != 0 || (CooldownText == other.CooldownText && Cooldown == other.Cooldown))
                && Hint == other.Hint && Grade == other.Grade && IconTint == other.IconTint
                && IconAsset == other.IconAsset && IconOpacity == other.IconOpacity
                && (Indicators & ~Animations) == (other.Indicators & ~Animations)
                && (Visuals & ~EquipmentVisuals.Acquisition) == (other.Visuals & ~EquipmentVisuals.Acquisition) && SameEffects(other)
#if DEBUG
                && (!GameSnapshots.SoloEquipmentPreview || (Indicators == other.Indicators && Visuals == other.Visuals))
#endif
                ;
        }

        internal bool ImportantChange(EquipmentDisplay previous)
        {
            if (Hint != previous.Hint || Grade != previous.Grade || IconAsset != previous.IconAsset || !SameEffects(previous)
                || ((Visuals ^ previous.Visuals) & ~EquipmentVisuals.Acquisition) != 0
                || Timer.Revision != previous.Timer.Revision || ((Indicators ^ previous.Indicators) & EquipmentIndicators.Cooling) != 0)
                return true;
            int value, oldValue;
            return int.TryParse(Count, NumberStyles.Integer, CultureInfo.InvariantCulture, out value)
                && int.TryParse(previous.Count, NumberStyles.Integer, CultureInfo.InvariantCulture, out oldValue)
                && (value < oldValue || (value == 100 && oldValue != value));
        }

        private bool SameEffects(EquipmentDisplay other)
        {
            if (ReferenceEquals(Effects, other.Effects))
                return true;
            if (Effects == null || other.Effects == null || Effects.Length != other.Effects.Length)
                return false;
            for (int index = 0; index < Effects.Length; index++)
                if (!Effects[index].Matches(other.Effects[index]))
                    return false;
            return true;
        }

        internal static string CleanText(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length > MaxTextCharacters)
                return "";
            foreach (char character in value)
                if (char.IsControl(character))
                    return "";
            return value;
        }
    }

    internal enum CombatWire
    {
        Legacy, EquipmentDetails, SkillEffects, PassiveCooldowns, Timers
    }

    internal sealed class CombatFrame
    {
        internal const int HelloSize = sizeof(uint) * 2 + sizeof(ulong) * 2;
        private const uint HelloMagic = 0x35504C43;
        private const uint EquipmentHelloMagic = 0x36504C43;
        private const uint SkillEffectsHelloMagic = 0x37504C43;
        private const uint PassiveCooldownsHelloMagic = 0x38504C43;
        internal const uint VersionCode = 0x00070000;
        internal const int VersionHelloSize = HelloSize + sizeof(uint);
        private const uint TimersHelloMagic = 0x39504C43;
        private const int ActiveCardSlots = (1 << 2) | (1 << 3) | (1 << 4);
        internal const int MaxItems = 64;
        private const int HeaderSize = sizeof(ulong) + sizeof(uint) + 3 * sizeof(byte);
        private const int ItemSize = 3 * sizeof(uint) + sizeof(ushort) + 8 * sizeof(byte);
        private const int MaxPacketSize = HeaderSize + sizeof(ulong) + sizeof(byte) + MaxItems * (ItemSize + 2 * EquipmentDisplay.MaxTextBytes
            + EquipmentEffects.Limit * (sizeof(uint) + 4 * sizeof(ushort))) + SkillDisplay.SlotCount * SkillDisplay.MaxSize + 4096
            + sizeof(byte) + MaxItems * (sizeof(uint) + sizeof(ushort) + sizeof(byte) + EquipmentDisplay.MaxTextBytes);
        private static readonly Encoding WireText = new UTF8Encoding(false, true);
        internal readonly Dictionary<uint, EquipmentDisplay> Items = new Dictionary<uint, EquipmentDisplay>();
        internal readonly SkillDisplay[] Skills = new SkillDisplay[SkillDisplay.SlotCount];
        internal readonly Dictionary<uint, PassiveCooldown> Passives = new Dictionary<uint, PassiveCooldown>();
        internal readonly HashSet<uint> SuppressedCurses = new HashSet<uint>();
        internal ulong Token;
        internal uint Sequence;
        internal ulong EnhancedEquipmentSlots;
        internal bool HasDisplay
        {
            get
            {
                if (Items.Count > 0 || EnhancedEquipmentSlots != 0 || Passives.Count != 0 || SuppressedCurses.Count != 0)
                    return true;
                foreach (var skill in Skills)
                    if (skill.Uid != 0)
                        return true;
                return false;
            }
        }

        internal static bool ValidLength(int length)
        {
            return length >= HeaderSize && length <= MaxPacketSize;
        }

        internal static byte[] EncodeHello(uint netId, ulong token, ulong echo, CombatWire wire)
        {
            using (var stream = new MemoryStream(HelloSize))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(wire == CombatWire.Timers ? TimersHelloMagic : wire == CombatWire.PassiveCooldowns ? PassiveCooldownsHelloMagic
                    : wire == CombatWire.SkillEffects ? SkillEffectsHelloMagic
                    : wire == CombatWire.EquipmentDetails ? EquipmentHelloMagic : HelloMagic);
                writer.Write(netId);
                writer.Write(token);
                writer.Write(echo);
                if (wire == CombatWire.Timers) writer.Write(VersionCode);
                return stream.ToArray();
            }
        }

        internal static bool IsHello(byte[] bytes)
        {
            if (bytes.Length != HelloSize && bytes.Length != VersionHelloSize)
                return false;
            uint magic = BitConverter.ToUInt32(bytes, 0);
            return magic >= HelloMagic && magic <= TimersHelloMagic && (magic & 0xFFFFFF) == (HelloMagic & 0xFFFFFF);
        }

        internal static bool TryReadHello(byte[] bytes, uint netId, out ulong token, out ulong echo, out CombatWire wire, out uint version)
        {
            token = echo = 0;
            version = 0;
            wire = CombatWire.Legacy;
            if (bytes == null || (bytes.Length != HelloSize && bytes.Length != VersionHelloSize))
                return false;
            using (var reader = new BinaryReader(new MemoryStream(bytes, false)))
            {
                uint magic = reader.ReadUInt32();
                if ((magic != HelloMagic && magic != EquipmentHelloMagic && magic != SkillEffectsHelloMagic
                    && magic != PassiveCooldownsHelloMagic && magic != TimersHelloMagic)
                    || (magic == TimersHelloMagic) != (bytes.Length == VersionHelloSize)
                    || reader.ReadUInt32() != netId)
                    return false;
                wire = magic == TimersHelloMagic ? CombatWire.Timers : magic == PassiveCooldownsHelloMagic ? CombatWire.PassiveCooldowns
                    : magic == SkillEffectsHelloMagic ? CombatWire.SkillEffects
                    : magic == EquipmentHelloMagic ? CombatWire.EquipmentDetails : CombatWire.Legacy;
                token = reader.ReadUInt64();
                echo = reader.ReadUInt64();
                if (wire == CombatWire.Timers) version = reader.ReadUInt32();
                return token != 0;
            }
        }

        internal byte[] Encode(CombatWire wire)
        {
            if (wire != CombatWire.Timers) throw new ArgumentOutOfRangeException("wire");
            using (var stream = new MemoryStream(HeaderSize + Items.Count * ItemSize + 96))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(Token);
                writer.Write(Sequence);
                writer.Write((byte)Items.Count);
                byte skillMask = 0, enlightenmentMask = 0;
                for (int index = 0; index < Skills.Length; index++)
                {
                    if (Skills[index].Uid != 0)
                    {
                        skillMask |= (byte)(1 << index);
                        if (Skills[index].Enlightened && (ActiveCardSlots & (1 << index)) != 0)
                            enlightenmentMask |= (byte)(1 << index);
                    }
                }
                writer.Write(skillMask);
                writer.Write(enlightenmentMask);
                writer.Write(EnhancedEquipmentSlots);
                foreach (var item in Items)
                {
                    writer.Write(item.Key);
                    writer.Write(item.Value.Timer.Revision == 0 ? item.Value.Cooldown : (ushort)0);
#if DEBUG
                    writer.Write((byte)(GameSnapshots.SoloEquipmentPreview ? item.Value.Indicators : item.Value.Indicators & ~EquipmentDisplay.Animations));
#else
                    writer.Write((byte)(item.Value.Indicators & ~EquipmentDisplay.Animations));
#endif
                    writer.Write(item.Value.Hint);
                    writer.Write(item.Value.Grade);
                    writer.Write(item.Value.IconTint);
#if DEBUG
                    writer.Write((byte)(GameSnapshots.SoloEquipmentPreview ? item.Value.Visuals : item.Value.Visuals & ~EquipmentVisuals.Acquisition));
#else
                    writer.Write((byte)(item.Value.Visuals & ~EquipmentVisuals.Acquisition));
#endif
                    writer.Write(item.Value.IconOpacity);
                    writer.Write(item.Value.IconAsset);
                    WriteText(writer, item.Value.Count);
                    WriteText(writer, item.Value.Timer.Revision == 0 || string.IsNullOrEmpty(item.Value.CooldownText) ? item.Value.CooldownText : "0.0");
                    WriteEffects(writer, item.Value.Effects);
                    writer.Write(item.Value.Salvage);
                    item.Value.Timer.Write(writer);
                }
                for (int index = 0; index < Skills.Length; index++)
                    if ((skillMask & (1 << index)) != 0)
                        Skills[index].Write(writer);
                writer.Write((byte)Passives.Count);
                foreach (var passive in Passives)
                {
                    writer.Write(passive.Key);
                    writer.Write(passive.Value.Timer.Revision == 0 ? passive.Value.Mask : (ushort)0);
                    WriteText(writer, passive.Value.Timer.Revision == 0 ? passive.Value.Text : "0.0");
                    passive.Value.Timer.Write(writer);
                }
                writer.Write((byte)SuppressedCurses.Count);
                foreach (uint uid in SuppressedCurses)
                    writer.Write(uid);
                return stream.ToArray();
            }
        }

        internal static bool TryDecode(byte[] bytes, ulong expectedToken, uint lastSequence, out CombatFrame frame)
        {
            frame = null;
            if (bytes == null || !ValidLength(bytes.Length))
                return false;
            try
            {
                using (var stream = new MemoryStream(bytes, false))
                using (var reader = new BinaryReader(stream))
                {
                    ulong token = reader.ReadUInt64();
                    uint sequence = reader.ReadUInt32();
                    int count = reader.ReadByte();
                    int skillMask = reader.ReadByte();
                    int enlightenmentMask = reader.ReadByte();
                    if (token == 0 || token != expectedToken || sequence <= lastSequence || count > MaxItems
                        || skillMask >= (1 << SkillDisplay.SlotCount))
                        return false;
                    var decoded = new CombatFrame { Token = token, Sequence = sequence, EnhancedEquipmentSlots = reader.ReadUInt64() };
                    if ((enlightenmentMask & ~(skillMask & ActiveCardSlots)) != 0)
                        return false;
                    for (int index = 0; index < count; index++)
                    {
                        uint uid = reader.ReadUInt32();
                        var display = new EquipmentDisplay
                        {
                            Cooldown = reader.ReadUInt16(),
                            Indicators = (EquipmentIndicators)reader.ReadByte(),
                            Hint = reader.ReadByte(), Grade = reader.ReadByte(), IconTint = reader.ReadUInt32(),
                            Visuals = (EquipmentVisuals)reader.ReadByte(),
                            IconOpacity = reader.ReadByte(),
                            IconAsset = reader.ReadUInt32(),
                            Count = ReadText(reader), CooldownText = ReadText(reader), Effects = ReadEffects(reader),
                            Salvage = reader.ReadInt32(), Timer = LiveTimer.Read(reader)
                        };
                        if (uid == 0 || decoded.Items.ContainsKey(uid) || display.Cooldown > 1000
                            || (display.Indicators & ~EquipmentDisplay.Allowed) != 0
                            || (display.Visuals & ~(EquipmentVisuals.HiddenIcon | EquipmentVisuals.HiddenRarity
                                | EquipmentVisuals.HiddenCombinedRarity | EquipmentVisuals.Acquisition)) != 0)
                            return false;
                        decoded.Items.Add(uid, display);
                    }
                    for (int index = 0; index < decoded.Skills.Length; index++)
                    {
                        if ((skillMask & (1 << index)) != 0)
                        {
                            decoded.Skills[index] = SkillDisplay.Read(reader);
                            decoded.Skills[index].Enlightened = (enlightenmentMask & (1 << index)) != 0;
                        }
                    }
                    int passives = reader.ReadByte();
                    if (passives > MaxItems)
                        return false;
                    for (int index = 0; index < passives; index++)
                    {
                        uint uid = reader.ReadUInt32();
                        ushort mask = reader.ReadUInt16();
                        if (uid == 0 || mask > 1000 || decoded.Passives.ContainsKey(uid))
                            return false;
                        decoded.Passives.Add(uid, new PassiveCooldown { Mask = mask, Text = ReadText(reader), Timer = LiveTimer.Read(reader) });
                    }
                    int suppressed = reader.ReadByte();
                    if (suppressed > MaxItems)
                        return false;
                    for (int index = 0; index < suppressed; index++)
                        if (!decoded.SuppressedCurses.Add(reader.ReadUInt32()))
                            return false;
                    if (stream.Position != stream.Length)
                        return false;
                    frame = decoded;
                    return true;
                }
            }
            catch (EndOfStreamException) { return false; }
            catch (DecoderFallbackException) { return false; }
            catch (InvalidDataException) { return false; }
        }

        internal static void WriteText(BinaryWriter writer, string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                writer.Write((byte)0);
                return;
            }
            byte[] bytes = WireText.GetBytes(text);
            writer.Write((byte)bytes.Length);
            writer.Write(bytes);
        }

        internal static string ReadText(BinaryReader reader)
        {
            int length = reader.ReadByte();
            if (length == 0)
                return "";
            if (length > EquipmentDisplay.MaxTextBytes)
                throw new EndOfStreamException();
            byte[] bytes = reader.ReadBytes(length);
            if (bytes.Length != length)
                throw new EndOfStreamException();
            return EquipmentDisplay.CleanText(WireText.GetString(bytes));
        }

        internal static void WriteEffects(BinaryWriter writer, EquipmentEffectState[] effects)
        {
            writer.Write((byte)(effects == null ? 0 : effects.Length));
            if (effects == null)
                return;
            foreach (var effect in effects)
            {
                writer.Write(effect.Key);
                writer.Write(effect.Start);
                writer.Write(effect.OffsetX);
                writer.Write(effect.OffsetY);
                writer.Write(effect.Layer);
            }
        }

        internal static EquipmentEffectState[] ReadEffects(BinaryReader reader)
        {
            int count = reader.ReadByte();
            if (count == 0)
                return null;
            if (count > EquipmentEffects.Limit)
                throw new EndOfStreamException();
            var effects = new EquipmentEffectState[count];
            for (int index = 0; index < count; index++)
            {
                uint key = reader.ReadUInt32();
                ushort start = reader.ReadUInt16();
                if (key == 0 || start == 0)
                    throw new EndOfStreamException();
                effects[index] = new EquipmentEffectState { Key = key, Start = start,
                    OffsetX = reader.ReadInt16(),
                    OffsetY = reader.ReadInt16(),
                    Layer = reader.ReadInt16() };
            }
            return effects;
        }

        internal void AnchorTimers(CombatFrame previous, float now)
        {
            foreach (uint uid in new List<uint>(Items.Keys))
            {
                var next = Items[uid];
                EquipmentDisplay old = default(EquipmentDisplay);
                if (previous != null) previous.Items.TryGetValue(uid, out old);
                next.Timer = next.Timer.OnReceipt(old.Timer, now);
                Items[uid] = next;
            }
            foreach (uint uid in new List<uint>(Passives.Keys))
            {
                var next = Passives[uid];
                PassiveCooldown old = default(PassiveCooldown);
                if (previous != null) previous.Passives.TryGetValue(uid, out old);
                next.Timer = next.Timer.OnReceipt(old.Timer, now);
                Passives[uid] = next;
            }
            for (int i = 0; i < Skills.Length; i++)
            {
                var old = previous != null && previous.Skills[i].Uid == Skills[i].Uid
                    ? previous.Skills[i] : default(SkillDisplay);
                Skills[i].AnchorTimers(old, now);
            }
        }

        internal bool HasChangeSince(CombatFrame previous, out bool important)
        {
            important = Items.Count != previous.Items.Count || EnhancedEquipmentSlots != previous.EnhancedEquipmentSlots
                || Passives.Count != previous.Passives.Count || !SuppressedCurses.SetEquals(previous.SuppressedCurses);
            bool changed = important;
            foreach (var item in Items)
            {
                EquipmentDisplay oldDisplay;
                if (!previous.Items.TryGetValue(item.Key, out oldDisplay))
                {
                    changed = important = true;
                    continue;
                }
                changed |= !item.Value.Matches(oldDisplay);
                important |= item.Value.ImportantChange(oldDisplay);
            }
            for (int index = 0; index < Skills.Length; index++)
            {
                changed |= Skills[index].Changed(previous.Skills[index]);
                important |= Skills[index].ImportantChange(previous.Skills[index]);
            }
            foreach (var passive in Passives)
            {
                PassiveCooldown old;
                if (!previous.Passives.TryGetValue(passive.Key, out old))
                    changed = important = true;
                else
                {
                    important |= old.Timer.Revision != passive.Value.Timer.Revision;
                    changed |= old.Timer.Revision != passive.Value.Timer.Revision
                        || (old.Timer.Revision == 0 && (old.Mask != passive.Value.Mask || old.Text != passive.Value.Text));
                }
            }
            return changed || important;
        }
    }
}
