using EG.Core;
using UnityEngine;

namespace EG.Data
{
    [CreateAssetMenu(menuName = "EG/Shop")]
    public sealed class ShopAsset : ScriptableObject { public ShopDef Def = new(); }
}
