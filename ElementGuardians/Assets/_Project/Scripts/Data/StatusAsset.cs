using EG.Core;
using UnityEngine;

namespace EG.Data
{
    [CreateAssetMenu(menuName = "EG/Status")]
    public sealed class StatusAsset : ScriptableObject { public StatusDef Def = new(); }
}
