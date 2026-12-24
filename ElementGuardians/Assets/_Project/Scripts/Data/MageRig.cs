using UnityEngine;

namespace EG.Data
{
    /// Lives on each mage visual prefab (built by EG.EditorTools.ProjectSetup from the Blender FBX).
    public sealed class MageRig : MonoBehaviour
    {
        public AnimationClip Idle, Move, Cast, Dash, Hit, Death;
        public Transform CastPoint;
        public Renderer[] Renderers;
    }
}
