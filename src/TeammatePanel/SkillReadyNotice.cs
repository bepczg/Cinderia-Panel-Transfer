using System;
using System.IO;

namespace CinderiaTeammatePanel
{
    internal struct SkillReadyNotice
    {
        private const uint Magic = 0x31524443;
        private const int Size = sizeof(uint) * 3 + sizeof(ulong) + sizeof(int) + sizeof(byte);

        internal uint Sequence;
        internal uint CardUid;
        internal int Room;
        internal byte Slot;
        internal float ReceivedAt;

        internal static bool IsPacket(byte[] bytes)
        {
            return bytes != null && bytes.Length == Size && BitConverter.ToUInt32(bytes, 0) == Magic;
        }

        internal byte[] Encode(ulong token)
        {
            using (var stream = new MemoryStream(Size))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(Magic);
                writer.Write(token);
                writer.Write(Sequence);
                writer.Write(Room);
                writer.Write(CardUid);
                writer.Write(Slot);
                return stream.ToArray();
            }
        }

        internal static bool TryRead(byte[] bytes, ulong token, int room, out SkillReadyNotice notice)
        {
            notice = default(SkillReadyNotice);
            if (!IsPacket(bytes) || token == 0 || room <= 0)
                return false;
            using (var reader = new BinaryReader(new MemoryStream(bytes, false)))
            {
                reader.ReadUInt32();
                if (reader.ReadUInt64() != token)
                    return false;
                notice.Sequence = reader.ReadUInt32();
                notice.Room = reader.ReadInt32();
                notice.CardUid = reader.ReadUInt32();
                notice.Slot = reader.ReadByte();
                return notice.Sequence != 0 && notice.Room == room && notice.CardUid != 0
                    && notice.Slot >= 2 && notice.Slot < SkillDisplay.SlotCount;
            }
        }
    }
    internal struct EquipmentNotice
    {
        private const uint Magic = 0x31455143;
        private const int Header = 4 + 8 + 4 + 4 + 4 + 1;

        internal uint Sequence, CardUid;
        internal int Room;
        internal float ReceivedAt;
        internal EquipmentIndicators Indicators;
        internal bool Acquisition;
        internal EquipmentEffectState[] Effects;

        internal static bool IsPacket(byte[] bytes)
        {
            return bytes.Length > Header && BitConverter.ToUInt32(bytes, 0) == Magic;
        }

        internal byte[] Encode(ulong token)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(Magic);
                writer.Write(token);
                writer.Write(Sequence);
                writer.Write(Room);
                writer.Write(CardUid);
                writer.Write((byte)((byte)Indicators | (Acquisition ? 0x80 : 0)));
                CombatFrame.WriteEffects(writer, Effects);
                return stream.ToArray();
            }
        }

        internal static bool TryRead(byte[] bytes, ulong token, int room, out EquipmentNotice notice)
        {
            notice = default(EquipmentNotice);
            if (!IsPacket(bytes) || token == 0 || room <= 0)
                return false;
            try
            {
                using (var stream = new MemoryStream(bytes, false))
                using (var reader = new BinaryReader(stream))
                {
                    reader.ReadUInt32();
                    if (reader.ReadUInt64() != token)
                        return false;
                    notice.Sequence = reader.ReadUInt32();
                    notice.Room = reader.ReadInt32();
                    notice.CardUid = reader.ReadUInt32();
                    byte flags = reader.ReadByte();
                    notice.Indicators = (EquipmentIndicators)(flags & 0x7F);
                    notice.Acquisition = (flags & 0x80) != 0;
                    notice.Effects = CombatFrame.ReadEffects(reader);
                    return stream.Position == stream.Length && notice.Sequence != 0 && notice.Room == room
                        && notice.CardUid != 0 && (notice.Indicators & ~EquipmentDisplay.Animations) == 0;
                }
            }
            catch (EndOfStreamException) { return false; }
        }
    }

}
