using System.Numerics;

namespace EG.Core
{
    /// Push/pull (SPEC-v2 §3.3): the target slides linearly for the duration, stops when blocked,
    /// ignores move intents meanwhile but may dash out. Boss counters and the rune staff share this rule.
    public sealed partial class CombatSim
    {
        /// `actor` is a player slot or Actor.Enemy(id). The arena boss is an immovable anchor and ignores it.
        public void Displace(int actor, Vector2 dir, float distance, float duration)
        {
            dir = Geo.SafeNormalize(dir, Vector2.Zero);
            if (dir == Vector2.Zero || distance <= 0f) return;
            uint ticks = Ticks.From(duration);
            // note: positions are point-sampled per tick, so steps over ~2 m could tunnel thin obstacles; sweep if data ever needs that
            Vector2 velocity = dir * (distance / (ticks * Dt));
            if (Actor.IsEnemy(actor))
            {
                var e = EnemyOf(actor);
                if (e == null || e == Boss) return;
                e.DisplaceVel = velocity; e.DisplaceStart = Tick; e.DisplaceEnd = Tick + ticks;
            }
            else if (actor >= 0 && actor < Players.Length && Players[actor].Alive)
            {
                var p = Players[actor];
                p.DisplaceVel = velocity; p.DisplaceStart = Tick; p.DisplaceEnd = Tick + ticks;
            }
        }

        /// One displaced step. Returns the new position; ends the displacement when less than half the step got through.
        Vector2 DisplaceStep(Vector2 pos, ref uint end, Vector2 velocity, float radius, bool npc)
        {
            var next = Walk(pos, velocity, radius, npc);
            if (Vector2.Distance(pos, next) < velocity.Length() * Dt * 0.5f) end = 0;
            return next;
        }

        void MoveEnemies()
        {
            foreach (var e in Enemies)
                if (Tick > e.DisplaceStart && Tick <= e.DisplaceEnd) e.Pos = DisplaceStep(e.Pos, ref e.DisplaceEnd, e.DisplaceVel, e.Radius, npc: true);
        }
    }
}
