using System;
using System.Collections.Generic;
using EG.Core;
using UnityEngine;

namespace EG.Data
{
    [CreateAssetMenu(menuName = "EG/Boss")]
    public sealed class BossAsset : ScriptableObject
    {
        public BossDef Def = new();
        /// Attack assets per phase, same order as Def.Phases (ids are filled into a copy at build time).
        public List<PhaseAttacks> Phases = new();
        [Tooltip("A kit model with rigid parts (T35+); none: the arena guardian built in code.")]
        public GameObject Model;
    }

    [Serializable]
    public sealed class PhaseAttacks { public List<BossAttackAsset> Attacks = new(); }
}
