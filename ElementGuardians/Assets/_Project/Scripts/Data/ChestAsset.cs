using EG.Core;
using UnityEngine;

namespace EG.Data
{
    [CreateAssetMenu(menuName = "EG/Chest")]
    public sealed class ChestAsset : ScriptableObject
    {
        public ChestDef Def = new();
        [Tooltip("The kit's chest; its child named Lid swings open (T33b).")]
        public GameObject Model;
    }
}
