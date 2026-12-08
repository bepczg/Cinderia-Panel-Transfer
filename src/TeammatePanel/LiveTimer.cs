using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace CinderiaTeammatePanel
{
    internal struct LiveTimer
    {
        internal uint Revision;
        internal float Remaining, Duration, Rate, ReceivedAt;

        internal float Seconds(float now)
        {
            return Mathf.Max(0f, Remaining - Mathf.Max(0f, now - ReceivedAt) * Rate);
        }

        internal float Fraction(float now)
        {
            return Mathf.Clamp01(Seconds(now) / Duration);
        }

        internal string Text(float now, string original)
        {
            if (Revision == 0 || string.IsNullOrEmpty(original))
                return original;
            float seconds = Seconds(now);
            if (seconds <= 0f)
                return "";
            bool decimals = original.IndexOf('.') >= 0 || original.IndexOf(',') >= 0;
            return (decimals ? seconds : Mathf.Ceil(seconds)).ToString(decimals ? "F1" : "0", CultureInfo.CurrentCulture);
        }

        internal LiveTimer OnReceipt(LiveTimer previous, float now)
        {
            if (Revision != 0 && Revision == previous.Revision)
                return previous;
            var value = this;
            value.ReceivedAt = now;
            return value;
        }

        internal static LiveTimer FromGauge(ushort mask, string text)
        {
            if (mask == 0 || string.IsNullOrEmpty(text))
                return default(LiveTimer);
            // Native seconds counters use a decimal. Integer-only counters also represent rooms or stacks.
            if (text.IndexOf('.') < 0 && text.IndexOf(',') < 0)
                return default(LiveTimer);
            float seconds;
            if (!float.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out seconds) &&
                !float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out seconds))
                return default(LiveTimer);
            return Create(seconds, seconds * 1000f / mask, Time.timeScale);
        }

        internal static LiveTimer Create(float remaining, float duration, float rate)
        {
            if (!(remaining > 0f && duration > 0f && remaining < 86400f && duration < 86400f) ||
                !(rate >= 0f && rate <= 100f))
                return default(LiveTimer);
            return new LiveTimer { Remaining = remaining, Duration = duration, Rate = rate };
        }

        internal void Write(BinaryWriter writer)
        {
            writer.Write(Revision);
            if (Revision == 0)
                return;
            writer.Write(Remaining);
            writer.Write(Duration);
            writer.Write(Rate);
        }

        internal static LiveTimer Read(BinaryReader reader)
        {
            uint revision = reader.ReadUInt32();
            if (revision == 0)
                return default(LiveTimer);
            var value = Create(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            if (value.Duration == 0f)
                throw new InvalidDataException();
            value.Revision = revision;
            return value;
        }
    }

    internal sealed class LiveTimerSampler
    {
        private struct Sample
        {
            internal LiveTimer Timer;
            internal string Cycle;
        }
        private readonly Dictionary<ulong, Sample> previous = new Dictionary<ulong, Sample>();
        private readonly HashSet<ulong> seen = new HashSet<ulong>();
        private readonly List<ulong> expired = new List<ulong>();
        private uint revision;
        internal void Begin() { seen.Clear(); }

        internal LiveTimer Track(uint uid, int lane, LiveTimer value, float now, string cycle = null)
        {
            if (value.Duration <= 0f)
                return value;
            ulong key = ((ulong)uid << 3) | (uint)lane;
            Sample cached;
            bool found = previous.TryGetValue(key, out cached);
            var old = cached.Timer;
            if (!found || cached.Cycle != cycle || old.Rate != value.Rate ||
                Mathf.Abs(old.Seconds(now) - value.Remaining) > Mathf.Clamp(old.Duration * .12f, .12f, .26f))
            {
                if (++revision == 0)
                    revision++;
                old = value;
                old.Revision = revision;
                old.ReceivedAt = now;
                previous[key] = new Sample { Timer = old, Cycle = cycle };
            }
            seen.Add(key);
            value.Revision = old.Revision;
            value.Duration = old.Duration;
            return value;
        }

        internal void End()
        {
            expired.Clear();
            foreach (ulong key in previous.Keys)
                if (!seen.Contains(key))
                    expired.Add(key);
            foreach (ulong key in expired)
                previous.Remove(key);
        }

        internal void Reset() { previous.Clear(); seen.Clear(); }
    }
}
