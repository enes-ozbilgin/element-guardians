using System;
using EG.Core;

namespace EG.AI.Learning
{
    /// How well an attack worked (SPEC-v2 §4.4), in [0, 1]. Computed `Delay` s after the attack's recovery ends.
    public static class Reward
    {
        public const float Delay = 1f, Window = 3f;

        /// w1 · damage to players / their total health
        /// + w2 · max(0, 1 − boss damage taken in the 3 s after / in the 3 s before)   (0 when nothing came before)
        /// + w3 · displaced players moved out of their range / displaced players       (0 when nobody was moved)
        public static float Compute(BossDef w, float damageToPlayers, float playersMaxHp, float bossDamageBefore, float bossDamageAfter, int displaced, int movedOut)
        {
            float hurt = playersMaxHp > 0f ? damageToPlayers / playersMaxHp : 0f;
            float respite = bossDamageBefore > 0f ? Math.Max(0f, 1f - bossDamageAfter / bossDamageBefore) : 0f;
            float moved = displaced > 0 ? movedOut / (float)displaced : 0f;
            return Math.Clamp(w.W1 * hurt + w.W2 * respite + w.W3 * moved, 0f, 1f);
        }
    }
}
