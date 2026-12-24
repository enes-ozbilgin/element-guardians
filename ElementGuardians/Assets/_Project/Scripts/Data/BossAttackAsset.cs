using EG.Core;
using UnityEngine;

namespace EG.Data
{
    [CreateAssetMenu(menuName = "EG/Boss Attack")]
    public sealed class BossAttackAsset : ScriptableObject { public BossAttackDef Def = new(); }
}
