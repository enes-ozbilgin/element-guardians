using System;
using System.Collections.Generic;
using System.Numerics;

namespace EG.Core
{
    /// What an NPC is doing, as clients see it (the snapshot carries it).
    public enum NpcState : byte { Idle = 0, Chase = 1, Windup = 2, Attack = 3, Recovery = 4, Stunned = 5, Return = 6 }

    /// What drives an NPC (plan §3.4). The sim calls Step once a tick (3b) and applies what the brain asks for through
    /// its public NPC actions (NearestTargetable, NpcAnnounce, NpcHit, NpcSwing, NpcShoot, Walk). State is what
    /// clients see; Def and Home are the NPC's (Enemy.Def is the sim's copy).
    public interface IEnemyBrain
    {
        EnemyDef Def { get; }
        Vector2 Home { get; }
        NpcState State { get; }
        int Target { get; }
        void Step(CombatSim sim, Enemy e);
        /// Player `slot` hurt it, or a group mate took `slot` as its target (SPEC-v4 §3.1): it turns on them, if it has no target.
        void Provoke(int slot);
    }

    /// What picks the boss's attacks (plan §3.5). The sim only calls the hooks; what the brain learns from them
    /// (telemetry, rewards) is its own. A brain outlives a battle: MatchMachine hands it to the next one with the same boss.
    public interface IBossBrain
    {
        /// The boss these arms belong to: a new boss brings a new brain (only the shared counters carry over).
        BossDef Boss { get; }
        /// Every attack it can pick; BossDecision.Scores follow this order.
        ushort[] Arms { get; }
        /// Every pick, oldest first.
        IReadOnlyList<(uint tick, ushort attack)> History { get; }
        /// Decisions whose reward landed in the last step (the server logs them as `boss_decision`); the sim clears it each step.
        List<BossDecision> Rewarded { get; }

        /// The boss is free to attack: which attack.
        BossDecision Decide(CombatSim sim);
        /// The decided attack is running (sim.Boss.Current).
        void Started(CombatSim sim, BossDecision d);
        void OnDash(uint tick, int slot);
        /// `sourceSlot`: the player who dealt it, -1 for none (statuses, the level); `def`: the spell.
        void OnBossDamaged(CombatSim sim, int amount, int sourceSlot, ushort def);
        /// Damage the boss itself dealt to a player.
        void OnPlayerDamaged(int amount);
        /// End of every step once the battle has started.
        void Step(CombatSim sim);
        /// A new battle with the same boss: what it learned stays.
        void NewBattle();
        /// How player `slot` fought this battle (CharacterState.ProfileDim values, for the campaign profile); null if not measured.
        float[] BattleBehaviour(int slot);
        List<CounterMemory> ExportCounters();
        void ImportCounters(List<CounterMemory> memory);
    }

    /// What drives an AI-played player slot (SPEC-v2 §7, SPEC-v3 §3.3) with the same intents a person sends.
    public interface IPlayerBrain
    {
        InputIntent Think(CombatSim sim);
        /// It plays the character of a person who is away: it spends nothing of theirs, neither gold nor stat points.
        bool StandIn { get; }
        /// Where its own stat points go when it plays as `element`.
        Stat PreferredStat(Element element);
        /// Ticks spent inside a boss attack's danger, and boss attacks seen (the server's `ally_report`).
        int DangerTicks { get; }
        int AttacksSeen { get; }
    }

    /// How an AI player fights (SPEC-v3 §4.3): its weapon, the spell it fires and how far from the boss it stands.
    /// Ranged is the solo ally's way (the book at 7 m); Mixed takes the sword and the book in turn.
    public enum PlayStyle : byte { Ranged = 0, Melee = 1, Beam = 2, Mixed = 3 }

    /// Makes every brain the game runs (plan §3.3).
    public interface IBrainFactory
    {
        IEnemyBrain Npc(EnemyDef def, Vector2 home);
        IBossBrain Boss(Content c, BossDef boss, int seed);
        IPlayerBrain Ally(int slot, bool standIn);
        /// An AI player that leads the party itself (-autoplay, CampaignSim): it walks the level and fights in `style`.
        IPlayerBrain Leader(int slot, PlayStyle style);
        /// The element an AI teammate takes next to `player` in a level of element `level` (None: not picked yet).
        Element AllyElement(Content c, Element player, Element level);
    }

    /// The one place brains come from: the server registers its factory on start, tests in a SetUpFixture.
    /// Without one NPCs have no brain, the boss uses the v1 picker and solo slots get no AI.
    public static class Brains
    {
        // note: one process-wide registration; there is one sim per process. Make it a constructor parameter
        // if one process ever needs two different sets of AI.
        public static IBrainFactory Factory;
    }

    /// One boss decision as plain data (SPEC-v2 §4.5): what it saw, how it scored each arm, the reward it got.
    public sealed class BossDecision
    {
        public uint Tick, AttackEnd, RewardTick;
        public ushort Attack; public int Arm;
        public float[] Context; public double[] Scores;
        /// The final boss's context (EG.AI.Learning.Features) and the arms the fairness rules allowed (ML data, plan §3.8).
        public float[] Features; public bool[] Allowed;
        public float Reward;
    }

    /// What a boss learned about one shared counter (SPEC-v2 §4.1): kept in the campaign save and handed to the next
    /// boss, keyed by the counter's attack id. Field names are the save file's.
    [Serializable]
    public sealed class CounterMemory
    {
        public ushort attack; public double[] aInv, b;

        /// How much the shared counters have been tried: Σ (d − trace A⁻¹), 0 for none, growing with every update (logs, AC-L6).
        public static float Knowledge(List<CounterMemory> memory)
        {
            double k = 0;
            if (memory != null)
                foreach (var m in memory)
                {
                    int d = (int)Math.Round(Math.Sqrt(m.aInv.Length));
                    for (int i = 0; i < d; i++) k += 1.0 - m.aInv[i * d + i];
                }
            return (float)k;
        }
    }
}
