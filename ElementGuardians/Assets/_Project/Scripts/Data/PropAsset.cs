using EG.Core;
using UnityEngine;

namespace EG.Data
{
    [CreateAssetMenu(menuName = "EG/Prop")]
    public sealed class PropAsset : ScriptableObject
    {
        public PropDef Def = new();
        public GameObject Model, Broken;   // the biome kit's standing and broken pieces (T33b)
    }
}
