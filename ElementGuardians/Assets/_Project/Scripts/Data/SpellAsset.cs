using EG.Core;
using UnityEngine;

namespace EG.Data
{
    [CreateAssetMenu(menuName = "EG/Spell")]
    public sealed class SpellAsset : ScriptableObject { public SpellDef Def = new(); }
}
