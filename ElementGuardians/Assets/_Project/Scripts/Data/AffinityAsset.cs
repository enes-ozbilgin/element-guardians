using EG.Core;
using UnityEngine;

namespace EG.Data
{
    /// The attacker × defender damage multipliers (SPEC-v3 §5.1): row = attacker, column = defender, index = (int)Element.
    [CreateAssetMenu(menuName = "EG/Affinity Matrix")]
    public sealed class AffinityAsset : ScriptableObject { public AffinityDef Def = new(); }
}
