using EG.Core;
using UnityEngine;

namespace EG.Data
{
    [CreateAssetMenu(menuName = "EG/Item")]
    public sealed class ItemAsset : ScriptableObject { public ItemDef Def = new(); }
}
