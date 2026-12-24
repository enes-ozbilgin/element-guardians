using EG.Core;
using UnityEngine;

namespace EG.Data
{
    [CreateAssetMenu(menuName = "EG/Enemy")]
    public sealed class EnemyAsset : ScriptableObject
    {
        public EnemyDef Def = new();
        [Tooltip("The biome kit's model, built for this enemy's radius (T33). None: the procedural carved stone.")]
        public GameObject Model;
        [Tooltip("The model's size over the one it was built at (an elite wears its Brute's model, bigger).")]
        public float ModelScale = 1f;
    }
}
