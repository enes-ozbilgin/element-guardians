using EG.Core;
using UnityEngine;

namespace EG.Data
{
    [CreateAssetMenu(menuName = "EG/Spell Set")]
    public sealed class SpellSetAsset : ScriptableObject { public SpellSetDef Def = new(); }
}
