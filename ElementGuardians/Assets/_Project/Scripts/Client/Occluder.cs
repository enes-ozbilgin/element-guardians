using System.Collections.Generic;
using EG.Net;
using UnityEngine;

namespace EG.Client
{
    /// Tall objects between the camera and a player (the guardian, the back pillars, a level's decor) dissolve with a
    /// screen-door fade while someone stands behind them, so a character is never hidden (SPEC AC-C2, SPEC-v2 AC-M3).
    public sealed class Occluder : MonoBehaviour
    {
        public const float FadeAmount = 0.6f, LowestSample = 0.3f;
        static readonly int FadeId = Shader.PropertyToID("_Fade");
        static readonly Vector3[] Samples = { new(0f, 0.3f, 0f), new(0f, 1.1f, 0f), new(0f, 1.9f, 0f), new(0.3f, 1f, 0f), new(-0.3f, 1f, 0f) };

        Renderer[] _renderers;
        Renderer[] Renderers => _renderers ??= GetComponentsInChildren<MeshRenderer>();
        public float Fade { get; private set; }
        public bool ManagedExternally;   // BossView applies Fade itself because it rewrites its property blocks every frame
        public bool InsideHides;         // map decor: standing inside its bounds (under a canopy, in a ruin's corner) counts as hidden
        float _applied = -1f;

        /// Every piece of level decor (each child of `root`) tall enough to cover a character gets a fade. Returns how many.
        public static int ApplyToDecor(Transform root)
        {
            int n = 0;
            foreach (Transform piece in root)
            {
                if (piece.GetComponent<Occluder>() != null) { n++; continue; }
                var probe = piece.gameObject.AddComponent<Occluder>();
                var b = probe.WorldBounds();
                if (b.size.y <= 0f || b.max.y <= LowestSample) { DestroyImmediate(probe); continue; }   // flat or low: nothing to hide behind
                probe.InsideHides = true;
                n++;
            }
            return n;
        }

        public Bounds WorldBounds()
        {
            Bounds b = default; bool first = true;
            foreach (var r in Renderers)
            {
                if (r == null || r.sharedMaterial == null || r.sharedMaterial.shader.name != "EG/Stylized") continue;
                if (first) { b = r.bounds; first = false; } else b.Encapsulate(r.bounds);
            }
            return b;
        }

        /// True if any sample point of a character standing at `feet` is hidden behind these bounds from the camera.
        public static bool Hides(Bounds occluder, Vector3 feet, Transform camera, bool insideHides = false)
        {
            Vector3 toCamera = -camera.forward;
            foreach (var s in Samples)
            {
                var p = feet + s;
                if (occluder.Contains(p)) { if (insideHides) return true; continue; }
                if (occluder.IntersectRay(new Ray(p, toCamera))) return true;
            }
            return false;
        }

        void LateUpdate()
        {
            var cam = Camera.main;
            if (cam == null) return;
            var bounds = WorldBounds();
            bool hide = false;
            foreach (var a in PlayerAvatar.All)
                if (a != null && a.Alive.Value && Hides(bounds, a.transform.position, cam.transform, InsideHides)) { hide = true; break; }
            Fade = Mathf.MoveTowards(Fade, hide ? FadeAmount : 0f, Time.deltaTime * 4f);
            if (ManagedExternally || Fade == _applied) return;   // a map has hundreds of these: touch the renderers only on a change
            _applied = Fade;
            var block = new MaterialPropertyBlock();
            foreach (var r in Renderers)
            {
                if (r == null) continue;
                r.GetPropertyBlock(block);
                block.SetFloat(FadeId, Fade);
                r.SetPropertyBlock(block);
            }
        }
    }
}
