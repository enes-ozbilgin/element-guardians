using EG.Core;
using UnityEngine;

namespace EG.Data
{
    [CreateAssetMenu(menuName = "EG/Talisman")]
    public sealed class TalismanAsset : ScriptableObject { public TalismanDef Def = new(); }
}
