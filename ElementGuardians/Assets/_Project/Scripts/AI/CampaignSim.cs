using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using EG.Core;

namespace EG.AI
{
    /// A level, or only its boss fight, played out by AI with no network (SPEC-v3 §4.3, plan §3.6): the AI player in
    /// slot 0 leads, the others follow as solo allies, and new stat points go where each brain wants them, as on the
    /// server. One attempt: a team defeat or the time limit ends the run (the server would go on from the last
    /// checkpoint). Used for completability (AC-B6), ML data and the balance report. The same seed plays the same run.
    public static class CampaignSim
    {
        public sealed class Result
        {
            public Outcome Outcome;
            public uint Ticks;
            /// The boss's decisions whose reward came in, oldest first.
            public readonly List<BossDecision> Decisions = new();
            /// The sim as the run left it (chests, players, the boss).
            public CombatSim Sim;

            public float Seconds => Ticks / (float)SimConstants.TickRate;

            public string Summary
            {
                get
                {
                    var sb = new StringBuilder().Append(Outcome).Append(" after ").Append((int)Seconds).Append(" s, battle ").Append(Sim.BattleStarted)
                        .Append(", boss ").Append(Sim.Boss.Hp).Append('/').Append(Sim.Boss.MaxHp).Append(", hp");
                    foreach (var p in Sim.Players) sb.Append(' ').Append(p.Hp);
                    return sb.Append(", decisions ").Append(Decisions.Count).ToString();
                }
            }
        }

        /// The whole level, from its spawns. `watch`: called after every step (AC-DG1: who could see an NPC appear).
        public static Result Level(Content c, MapDef map, Element[] elements, int seed, PlayStyle style = PlayStyle.Ranged,
                                   CharacterState[] characters = null, float maxSeconds = 900f, Action<CombatSim> watch = null)
            => Run(c, map, elements, seed, style, characters, maxSeconds, null, null, watch);

        /// Only the boss fight: the party starts inside the ring, which seals on the first step.
        /// `brains`: who plays each slot (ML data: both lead in the same style); the leader and its ally when missing.
        public static Result Boss(Content c, MapDef map, Element[] elements, int seed, PlayStyle style = PlayStyle.Ranged,
                                  CharacterState[] characters = null, float maxSeconds = 600f, IPlayerBrain[] brains = null)
            => Run(c, map, elements, seed, style, characters, maxSeconds, InsideTheArena(map), brains, null);

        /// 3 m inside the ring, on the gate's side.
        public static Vector2 InsideTheArena(MapDef map) =>
            map.ArenaCenter + Geo.SafeNormalize(map.Gate - map.ArenaCenter, new Vector2(0f, -1f)) * (map.ArenaRadius - 3f);

        static Result Run(Content c, MapDef map, Element[] elements, int seed, PlayStyle style, CharacterState[] characters, float maxSeconds, Vector2? start, IPlayerBrain[] brains,
                          Action<CombatSim> watch)
        {
            Brains.Factory ??= new AiFactory();   // the same brains the server registers
            var sim = new CombatSim(c, elements, seed, 100, characters: characters, map: map, respawn: start);
            if (brains == null)
            {
                brains = new IPlayerBrain[elements.Length];
                for (int i = 0; i < brains.Length; i++) brains[i] = i == 0 ? Brains.Factory.Leader(i, style) : Brains.Factory.Ally(i, false);
            }
            var r = new Result { Sim = sim };
            uint limit = Ticks.From(maxSeconds);
            while (r.Ticks < limit && sim.Outcome == Outcome.None)
            {
                for (int i = 0; i < brains.Length; i++)
                {
                    var ch = sim.Players[i].Character;
                    if (ch.StatPoints > 0 && ch.Allocate((byte)brains[i].PreferredStat(elements[i]), ch.StatPoints) == Reject.None) sim.RefreshStats(i);
                    sim.SetInput(i, brains[i].Think(sim));
                }
                sim.Step();
                watch?.Invoke(sim);
                if (sim.Brain != null) r.Decisions.AddRange(sim.Brain.Rewarded);
                r.Ticks++;
            }
            r.Outcome = sim.Outcome;
            return r;
        }
    }
}
