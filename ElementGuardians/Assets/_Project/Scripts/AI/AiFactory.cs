using System.Numerics;
using EG.AI.Learning;
using EG.Core;

namespace EG.AI
{
    /// The game's brains: the NPC trees, the boss and the AI player (as a teammate or leading the party).
    public sealed class AiFactory : IBrainFactory
    {
        /// The reward model a `Model` boss asks (T32: the server loads it at startup; tests register it too).
        public IRewardModel Model { get; set; }

        public IEnemyBrain Npc(EnemyDef def, Vector2 home) => new NpcBrain(def, home);
        public IBossBrain Boss(Content c, BossDef boss, int seed) => new BossBrain(c, boss, seed, Model);
        public IPlayerBrain Ally(int slot, bool standIn) => new AllyBrain(slot) { StandIn = standIn };
        public IPlayerBrain Leader(int slot, PlayStyle style) => new AllyBrain(slot) { Leader = true, Style = style };
        public Element AllyElement(Content c, Element player, Element level) => AllyBrain.ElementFor(c.Affinity, player, level);
    }
}
