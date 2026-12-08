using System;
using System.Collections.Generic;
using System.IO;

namespace CinderiaWalletTransfer
{
    internal enum Currency : byte { Coins, Fragments }
    internal enum Step : byte { Offer, Ready, Commit, Done, Rejected }
    internal enum Refusal : byte { None, Funds, Capacity, Busy, Room }

    internal struct Transfer
    {
        internal Guid Id;
        internal Currency Currency;
        internal int Amount;
        internal int Room;

        internal static bool ValidAmount(int value) { return value >= 10 && value % 10 == 0; }
        internal bool Matches(Transfer other)
        {
            return Id == other.Id && Currency == other.Currency && Amount == other.Amount && Room == other.Room;
        }
    }

    internal struct Packet
    {
        internal const int Size = 44;
        internal const byte Version = 3;
        internal ulong From, To;
        internal Step Step;
        internal Refusal Refusal;
        internal Transfer Transfer;

        internal byte[] Encode()
        {
            using (var data = new MemoryStream(Size))
            using (var writer = new BinaryWriter(data))
            {
                writer.Write(Version);
                writer.Write(From);
                writer.Write(To);
                writer.Write((byte)Step);
                writer.Write((byte)Refusal);
                writer.Write(Transfer.Id.ToByteArray());
                writer.Write((byte)Transfer.Currency);
                writer.Write(Transfer.Amount);
                writer.Write(Transfer.Room);
                return data.ToArray();
            }
        }

        internal static bool Decode(byte[] bytes, ulong from, ulong to, out Packet packet)
        {
            packet = default(Packet);
            if (bytes == null || bytes.Length != Size || from == 0 || to == 0)
                return false;
            using (var reader = new BinaryReader(new MemoryStream(bytes, false)))
            {
                if (reader.ReadByte() != Version || reader.ReadUInt64() != from || reader.ReadUInt64() != to)
                    return false;
                var step = (Step)reader.ReadByte();
                var refusal = (Refusal)reader.ReadByte();
                var transfer = new Transfer
                {
                    Id = new Guid(reader.ReadBytes(16)), Currency = (Currency)reader.ReadByte(),
                    Amount = reader.ReadInt32(), Room = reader.ReadInt32()
                };
                if (step > Step.Rejected || refusal > Refusal.Room || (step == Step.Rejected) != (refusal != Refusal.None)
                    || transfer.Id == Guid.Empty || transfer.Currency > Currency.Fragments || transfer.Room <= 0
                    || !Transfer.ValidAmount(transfer.Amount))
                    return false;
                packet = new Packet { From = from, To = to, Step = step, Refusal = refusal, Transfer = transfer };
                return true;
            }
        }
    }

    internal sealed class TransferHandshake
    {
        internal const int Size = sizeof(byte) + sizeof(uint) + sizeof(ulong) * 2;
        internal ulong PeerToken { get; private set; }

        internal static byte[] Encode(uint netId, ulong token, ulong challenge)
        {
            using (var data = new MemoryStream(Size))
            using (var writer = new BinaryWriter(data))
            {
                writer.Write(Packet.Version);
                writer.Write(netId);
                writer.Write(token);
                writer.Write(challenge);
                return data.ToArray();
            }
        }

        internal ulong Receive(byte[] bytes, uint expectedNetId, ulong localToken)
        {
            if (bytes == null || bytes.Length != Size || expectedNetId == 0 || localToken == 0)
                return 0;
            using (var reader = new BinaryReader(new MemoryStream(bytes, false)))
            {
                if (reader.ReadByte() != Packet.Version || reader.ReadUInt32() != expectedNetId)
                    return 0;
                ulong token = reader.ReadUInt64();
                ulong challenge = reader.ReadUInt64();
                if (token == 0)
                    return 0;
                if (challenge == 0)
                    return token;
                if (challenge != localToken || token == PeerToken)
                    return 0;
                PeerToken = token;
                return token;
            }
        }

        internal void Reset()
        {
            PeerToken = 0;
        }
    }

    internal interface IWallet
    {
        Refusal Check(Currency currency, int delta, bool idle);
        Refusal Change(Currency currency, int delta, bool idle);
    }

    internal sealed class TransferSession
    {
        private const float OfferLifetime = 10f;
        private const float RetryInterval = 0.6f;
        private const int MaxReceived = 1024;
        private readonly Dictionary<Guid, Incoming> received = new Dictionary<Guid, Incoming>();
        private readonly IWallet wallet;
        private readonly Action<ulong, Packet> send;
        private readonly Func<Currency, bool> canSend;
        private readonly Func<Currency, bool> canReceive;
        private readonly Action<Transfer, bool> settled;
        private readonly Action failed;
        private readonly Action<string> log;
        private Outgoing outgoing;
        internal bool Pending { get { return outgoing != null; } }

        internal TransferSession(IWallet wallet, Action<ulong, Packet> send,
            Func<Currency, bool> canSend = null, Action<Transfer, bool> settled = null,
            Func<Currency, bool> canReceive = null, Action failed = null, Action<string> log = null)
        {
            this.wallet = wallet;
            this.send = send;
            this.canSend = canSend;
            this.canReceive = canReceive;
            this.settled = settled;
            this.failed = failed;
            this.log = log;
        }

        internal bool Begin(ulong peerToken, int room, Currency currency, int amount, float now)
        {
            if (Pending || peerToken == 0 || room <= 0 || !Transfer.ValidAmount(amount) || currency > Currency.Fragments)
                return false;
            var refusal = CanSend(currency) ? wallet.Check(currency, -amount, true) : Refusal.Room;
            if (refusal != Refusal.None)
            {
                if (log != null)
                    log("发送端未发出请求：" + Message(refusal));
                return false;
            }
            outgoing = new Outgoing
            {
                Peer = peerToken, Start = now, Next = now + RetryInterval,
                Transfer = new Transfer { Id = Guid.NewGuid(), Room = room, Currency = currency, Amount = amount }
            };
            Trace(outgoing.Transfer, "发送端发出请求，金额 " + Format(outgoing.Transfer));
            Send(peerToken, Step.Offer, outgoing.Transfer);
            return true;
        }

        internal void Update(float now, ulong currentPeer, int room)
        {
            if (outgoing == null)
                return;
            if (!outgoing.Debited && (now - outgoing.Start > OfferLifetime || (room > 0 && room != outgoing.Transfer.Room)))
            {
                Fail(room > 0 && room != outgoing.Transfer.Room ? "发送端已换房，未扣款" : "收款端未应答，未扣款");
                return;
            }
            if (outgoing.Refund != Refusal.None)
            {
                if (wallet.Change(outgoing.Transfer.Currency, outgoing.Transfer.Amount, false) == Refusal.None)
                {
                    Fail("收款端拒绝：" + Message(outgoing.Refund) + "，款项已退回");
                }
                return;
            }
            if (now < outgoing.Next)
                return;
            outgoing.Next = now + RetryInterval;
            if (outgoing.Debited && !outgoing.LoggedDelay && now - outgoing.Start > OfferLifetime)
            {
                outgoing.LoggedDelay = true;
                Trace(outgoing.Transfer, "发送端已扣款，尚未收到到账回执，继续重试");
            }
            if (currentPeer == outgoing.Peer)
                Send(outgoing.Peer, outgoing.Debited ? Step.Commit : Step.Offer, outgoing.Transfer);
        }

        internal void Receive(ulong peer, Packet packet, int room, float now)
        {
            var transfer = packet.Transfer;
            if (packet.Step == Step.Offer || packet.Step == Step.Commit)
            {
                HandleIncoming(peer, packet, room);
                return;
            }
            if (outgoing == null || outgoing.Peer != peer || !outgoing.Transfer.Matches(transfer))
                return;
            if (packet.Step == Step.Ready && !outgoing.Debited)
            {
                var refusal = room == transfer.Room && CanSend(transfer.Currency)
                    ? wallet.Change(transfer.Currency, -transfer.Amount, true) : Refusal.Room;
                if (refusal != Refusal.None)
                {
                    Fail("发送端复检失败：" + Message(refusal) + "，未扣款");
                    return;
                }
                outgoing.Debited = true;
                outgoing.Next = now + RetryInterval;
                Trace(transfer, "发送端实际扣款，等待到账回执");
                Send(peer, Step.Commit, transfer);
            }
            else if (packet.Step == Step.Done && outgoing.Debited)
            {
                Trace(transfer, "发送端收到到账回执");
                outgoing = null;
                if (settled != null)
                    settled(transfer, false);
            }
            else if (packet.Step == Step.Rejected)
            {
                if (outgoing.Debited)
                {
                    outgoing.Refund = packet.Refusal;
                    Update(now, peer, room);
                }
                else
                    Fail("收款端拒绝：" + Message(packet.Refusal) + "，未扣款");
            }
        }

        private void HandleIncoming(ulong peer, Packet packet, int room)
        {
            var transfer = packet.Transfer;
            Incoming entry;
            if (!received.TryGetValue(transfer.Id, out entry))
            {
                if (packet.Step != Step.Offer || received.Count >= MaxReceived)
                {
                    Send(peer, Step.Rejected, transfer, Refusal.Room);
                    return;
                }
                var refusal = room == transfer.Room && CanReceive(transfer.Currency)
                    ? wallet.Check(transfer.Currency, transfer.Amount, true) : Refusal.Room;
                entry = new Incoming { Peer = peer, Transfer = transfer, Refusal = refusal };
                received.Add(transfer.Id, entry);
                Trace(transfer, refusal == Refusal.None ? "收款端准备接收" : "收款端拒绝请求：" + Message(refusal));
            }
            if (entry.Peer != peer || !entry.Transfer.Matches(transfer))
                return;
            if (packet.Step == Step.Commit && !entry.Credited && entry.Refusal == Refusal.None)
            {
                entry.Refusal = room == transfer.Room && CanReceive(transfer.Currency)
                    ? wallet.Change(transfer.Currency, transfer.Amount, true) : Refusal.Room;
                entry.Credited = entry.Refusal == Refusal.None;
                Trace(transfer, entry.Credited ? "收款端实际到账" : "收款端结算失败：" + Message(entry.Refusal));
                if (entry.Credited)
                {
                    Send(peer, Step.Done, transfer);
                    if (settled != null)
                        settled(transfer, true);
                    return;
                }
            }
            if (entry.Refusal != Refusal.None)
                Send(peer, Step.Rejected, transfer, entry.Refusal);
            else
                Send(peer, entry.Credited ? Step.Done : Step.Ready, transfer);
        }

        private bool CanSend(Currency currency)
        {
            return canSend == null || canSend(currency);
        }

        private bool CanReceive(Currency currency)
        {
            return canReceive == null || canReceive(currency);
        }

        private void Fail(string reason)
        {
            Trace(outgoing.Transfer, reason);
            outgoing = null;
            if (failed != null)
                failed();
        }

        private void Trace(Transfer transfer, string line)
        {
            if (log != null)
                log(transfer.Id.ToString("N").Substring(0, 8) + " " + line);
        }

        private void Send(ulong peer, Step step, Transfer transfer, Refusal refusal = Refusal.None)
        {
            send(peer, new Packet { Step = step, Refusal = refusal, Transfer = transfer });
        }

        private static string Format(Transfer transfer)
        {
            return transfer.Amount + (transfer.Currency == Currency.Coins ? " 金币" : " 装备碎片");
        }

        private static string Message(Refusal reason)
        {
            switch (reason)
            {
                case Refusal.Funds: return "余额不足";
                case Refusal.Capacity: return "收款会超过余额上限";
                case Refusal.Busy: return "玩家正在交互，请结束操作后再试";
                default: return "房间已切换或队友暂不可用";
            }
        }

        private sealed class Incoming
        {
            internal ulong Peer;
            internal Transfer Transfer;
            internal Refusal Refusal;
            internal bool Credited;
        }

        private sealed class Outgoing
        {
            internal ulong Peer;
            internal Transfer Transfer;
            internal float Start, Next;
            internal bool Debited, LoggedDelay;
            internal Refusal Refund;
        }
    }
}
