using EG.Core;
using UnityEngine;

namespace EG.Data
{
    [CreateAssetMenu(menuName = "EG/Element")]
    public sealed class ElementAsset : ScriptableObject { public ElementDef Def = new(); public Color Color = Color.white; }
}
