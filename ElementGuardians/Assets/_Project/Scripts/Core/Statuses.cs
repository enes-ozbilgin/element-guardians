using System;
using System.Collections.Generic;

namespace EG.Core
{
    public struct ActiveStatus
    {
        public ushort Id; public StatusKind Kind; public Element Element;
        public float Magnitude, Remaining; // Remaining: absorb pool
        public uint EndTick; public int Source;
    }

    /// Stacking rule (plan 4.2): same status id refreshes duration and keeps the larger magnitude;
    /// different statuses coexist; at most one absorb shield.
    public sealed class StatusSet
    {
        public readonly List<ActiveStatus> Items = new();

        public void Apply(StatusDef def, Element element, uint tick, int source)
        {
            uint end = tick + Ticks.From(def.Duration);
            for (int i = 0; i < Items.Count; i++)
            {
                var s = Items[i];
                if (s.Id == def.Id)
                {
                    s.EndTick = end; s.Magnitude = Math.Max(s.Magnitude, def.Magnitude);
                    if (def.Kind == StatusKind.Absorb) s.Remaining = Math.Max(s.Remaining, def.Magnitude);
                    s.Source = source; Items[i] = s;
                    return;
                }
                if (def.Kind == StatusKind.Absorb && s.Kind == StatusKind.Absorb)
                {
                    if (def.Magnitude < s.Remaining) return;
                    Items.RemoveAt(i); break;
                }
            }
            Items.Add(new ActiveStatus
            {
                Id = def.Id, Kind = def.Kind, Element = element, Magnitude = def.Magnitude,
                Remaining = def.Kind == StatusKind.Absorb ? def.Magnitude : 0f, EndTick = end, Source = source,
            });
        }

        public float SpeedMultiplier() => Product(StatusKind.MoveSpeedMultiplier, 0.5f, 1.5f);
        public float DamageTakenMultiplier() => Product(StatusKind.DamageTakenMultiplier, 0.5f, 2f);
        public float DamageDealtMultiplier() => Product(StatusKind.DamageDealtMultiplier, 0.5f, 2f);

        float Product(StatusKind kind, float min, float max)
        {
            float m = 1f;
            foreach (var s in Items) if (s.Kind == kind) m *= s.Magnitude;
            return Math.Clamp(m, min, max);
        }

        /// Consumes the absorb pool first and returns what gets through.
        public float Absorb(float amount)
        {
            for (int i = 0; i < Items.Count; i++)
            {
                var s = Items[i];
                if (s.Kind != StatusKind.Absorb) continue;
                float taken = Math.Min(s.Remaining, amount);
                s.Remaining -= taken; amount -= taken;
                if (s.Remaining <= 0f) Items.RemoveAt(i); else Items[i] = s;
                break;
            }
            return amount;
        }

        public void Expire(uint tick) => Items.RemoveAll(s => tick >= s.EndTick);
        public void Clear() => Items.Clear();

        /// Bit per status id (ids 1..16), for UI icons.
        public ushort Mask()
        {
            ushort m = 0;
            foreach (var s in Items) if (s.Id >= 1 && s.Id <= 16) m |= (ushort)(1 << (s.Id - 1));
            return m;
        }
    }

    public static class Ticks
    {
        public static uint From(float seconds) => seconds <= 0f ? 0u : Math.Max(1u, (uint)Math.Round(seconds * SimConstants.TickRate));
    }

    public static class Damage
    {
        public const float MinResist = 0.25f, MaxResist = 2f;
        /// A damage event's Code bits: a critical hit, and how the affinity matrix took it (T25, AC-E5).
        public const byte Crit = 1, Strong = 2, Weak = 4;
        public static byte Mark(float affinity) => affinity > 1f ? Strong : affinity < 1f ? Weak : (byte)0;

        /// Plan 4.1 steps 1-3: base x clamped resistance x clamped taken-multiplier (already clamped by StatusSet).
        public static float Compute(float baseAmount, float resist, float takenMultiplier)
            => baseAmount * Math.Clamp(resist, MinResist, MaxResist) * takenMultiplier;

        /// Plan 4.1 step 5: fractional damage accumulates so totals do not depend on tick rate.
        public static int Accumulate(ref float accumulator, float amount)
        {
            accumulator += amount;
            int whole = (int)Math.Floor(accumulator);
            accumulator -= whole;
            return whole;
        }
    }
}
