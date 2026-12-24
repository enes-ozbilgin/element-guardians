using System;
using EG.Core;

namespace EG.AI.Learning
{
    /// The final boss's context (SPEC-v3 §6.1, plan §3.8), version 1. Every value is in [0, 1]. For each of two players:
    /// 0–4 the last 8 s (melee share, distance to the boss, projectile share, beam share, dash rate; Telemetry.Window),
    /// 5 health, 6–9 element (Fire, Water, Earth, Air), 10–14 campaign profile (the same five measures over the bosses
    /// of biomes 1–4). Then the players' spacing, the boss's health and its phase (1–3, one-hot).
    /// A model is trained on one version; a change to this layout is a new version.
    public static class Features
    {
        public const int Version = 1;
        public const int Players = 2;
        public const int PerPlayer = 5 + 1 + 4 + CharacterState.ProfileDim;
        public const int Phases = 3;
        public const int Dim = Players * PerPlayer + 2 + Phases;

        public static float[] Build(Telemetry t, CombatSim sim) => Build(t, sim, sim.Tick);

        public static float[] Build(Telemetry t, CombatSim sim, uint tick)
        {
            var v = new float[Dim];
            for (int i = 0; i < Players && i < sim.Players.Length; i++)
            {
                var p = sim.Players[i];
                int o = i * PerPlayer;
                t.Window(i, tick, v, o);
                v[o + 5] = Unit(p.MaxHp > 0 ? p.Hp / (float)p.MaxHp : 0f);
                int e = p.Element switch { Element.Fire => 0, Element.Water => 1, Element.Earth => 2, Element.Air => 3, _ => -1 };
                if (e >= 0) v[o + 6 + e] = 1f;
                var profile = p.Character?.Profile;
                for (int k = 0; profile != null && k < CharacterState.ProfileDim; k++) v[o + 10 + k] = Unit(profile[k]);
            }
            int b = Players * PerPlayer;
            v[b] = t.Pair(tick);
            v[b + 1] = Unit(sim.Boss.MaxHp > 0 ? sim.Boss.Hp / (float)sim.Boss.MaxHp : 0f);
            v[b + 2 + Math.Clamp(sim.Boss.Phase, 1, Phases) - 1] = 1f;
            return v;
        }

        static float Unit(float x) => Math.Clamp(x, 0f, 1f);
    }
}
