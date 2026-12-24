using EG.Core;
using UnityEngine;

namespace EG.Data
{
    [CreateAssetMenu(menuName = "EG/Weapon")]
    public sealed class WeaponAsset : ScriptableObject { public WeaponDef Def = new(); }
}
