using System.Collections.Generic;
using EG.Core;
using TMPro;
using UnityEngine;

namespace EG.Client
{
    /// Each element's spell reads differently by shape, not only colour (SPEC 6.2):
    /// fire = sharp comet, water = round orb, earth = jagged rock, an enemy's = a rune shard.
    /// An enemy's (T96, SPEC-v4 §4.1) is a dark core with a bright rim in its element's halo: a player's of the same element is a bright core.
    public static class ProjectileShapes
    {
        static readonly Dictionary<Element, Mesh> Meshes = new();

        public static GameObject Build(Transform parent, Element element, float radius, Color c, bool hostile = false)
        {
            if (!Meshes.TryGetValue(element, out var mesh)) Meshes[element] = mesh = Make(element);
            var go = Shapes.Spawn("Shape", mesh, Vfx.Mat(element == Element.Earth ? "M_Stone" : "M_SpellCore"), parent, false);
            go.transform.localScale = Vector3.one * radius * 2.8f;   // visual size > hit radius so small bolts read at 1080p
            var r = go.GetComponent<MeshRenderer>();
            var block = new MaterialPropertyBlock();
            if (hostile)
            {
                block.SetColor("_BaseColor", Color.Lerp(Color.black, c, 0.15f));
                block.SetColor("_EmissionColor", c * 0.15f);
                block.SetColor("_RimColor", c * 3f);
            }
            else
            {
                block.SetColor("_BaseColor", element == Element.Earth ? new Color(0.75f, 0.62f, 0.45f) : Color.Lerp(c, Color.white, 0.5f));
                block.SetColor("_EmissionColor", element == Element.Earth ? c * 0.6f : c * 3f);
            }
            r.SetPropertyBlock(block);
            if (element != Element.Earth) go.AddComponent<Spin>().Speed = element == Element.Water ? 90f : 400f;
            return go;
        }

        static Mesh Make(Element e)
        {
            var mb = new MeshBuilder();
            switch (e)
            {
                case Element.Fire:
                    Shapes.Crystal(mb, new Vector3(0f, 0f, -0.35f), 0.35f, 1.6f, Color.white, Quaternion.Euler(90f, 0f, 0f), 5);
                    break;
                case Element.Water:
                    Shapes.Rock(mb, Vector3.zero, Vector3.one * 0.5f, 9, 0.02f, Color.white);
                    break;
                case Element.Earth:
                    Shapes.Rock(mb, Vector3.zero, new Vector3(0.55f, 0.45f, 0.6f), 21, 0.3f, Color.white);
                    break;
                default:
                    Shapes.Crystal(mb, Vector3.zero, 0.3f, 1.3f, Color.white, Quaternion.Euler(90f, 0f, 0f), 4);
                    break;
            }
            return mb.Build($"Proj_{e}");
        }
    }

    public sealed class Spin : MonoBehaviour
    {
        public float Speed = 180f;
        void Update() => transform.Rotate(0f, 0f, Speed * Time.deltaTime, Space.Self);
    }

    /// Bulwark: a row of rising carved slabs along the server's wall segment. Ice: the Frost Giant's glacier, taller and pale.
    public static class WallShape
    {
        public static GameObject Build(Transform parent, Vector3 a, Vector3 b, Color accent, bool ice = false)
        {
            var go = new GameObject(ice ? "Glacier" : "Bulwark");
            go.transform.SetParent(parent, false);
            go.transform.position = (a + b) * 0.5f;
            Vector3 along = b - a;
            go.transform.rotation = Quaternion.LookRotation(Vector3.Cross(along.normalized, Vector3.up), Vector3.up);
            var mb = new MeshBuilder();
            int slabs = 5;
            float len = along.magnitude;
            for (int i = 0; i < slabs; i++)
            {
                float x = (i + 0.5f) / slabs * len - len * 0.5f;
                float h = (1.1f + (i % 2) * 0.35f) * (ice ? 1.5f : 1f);
                Shapes.Rock(mb, new Vector3(x, h * 0.5f, 0f), new Vector3(len / slabs * 0.62f, h * 0.55f, 0.32f), 300 + i, 0.18f, ice ? new Color(0.78f, 0.9f, 1f) : new Color(0.7f, 0.62f, 0.5f));
            }
            var slab = Shapes.Spawn("Slabs", mb.Build("Bulwark"), Vfx.Mat("M_Stone"), go.transform);
            var block = new MaterialPropertyBlock(); block.SetColor("_EmissionColor", accent * (ice ? 0.6f : 0.25f)); block.SetColor("_RimColor", accent * (ice ? 0.9f : 0.4f));
            slab.GetComponent<MeshRenderer>().SetPropertyBlock(block);
            go.AddComponent<RiseIn>();
            return go;
        }
    }

    public sealed class RiseIn : MonoBehaviour
    {
        float _t;
        void Update()
        {
            _t += Time.deltaTime * 5f;
            float k = Mathf.Clamp01(_t);
            transform.GetChild(0).localPosition = new Vector3(0f, (1f - (1f - k) * (1f - k)) * 1f - 1f, 0f);
            if (k >= 1f) enabled = false;
        }
    }

    /// Small rising damage/heal numbers, capped per second so numbers never cover the danger markings.
    public sealed class FloatingText : MonoBehaviour
    {
        static int _budget; static float _budgetReset;
        TextMeshPro _t; float _age, _life = 0.9f, _alpha = 1f; Vector3 _vel;

        /// A short line in the world (loot from a chest or a broken prop): rises slowly and lasts two seconds.
        public static void Say(Transform parent, Vector3 at, string text, Color color)
        {
            var go = new GameObject("Say");
            go.transform.SetParent(parent, false);
            go.transform.position = at;
            var t = go.AddComponent<TextMeshPro>();
            t.text = text; t.fontSize = 3.6f; t.alignment = TextAlignmentOptions.Center; t.color = color;
            t.outlineWidth = 0.3f; t.outlineColor = new Color32(0, 0, 0, 220);
            t.rectTransform.sizeDelta = new Vector2(8f, 1f);
            go.AddComponent<Billboard>();
            var f = go.AddComponent<FloatingText>(); f._t = t; f._vel = new Vector3(0f, 0.6f, 0f); f._life = 2f;
        }

        public static void Spawn(WorldView w, in Net.NetEvent e)
        {
            if (ClientApp.Instance != null && !ClientApp.Instance.Prefs.DamageNumbers) return;   // the player turned them off (T40)
            if (Time.time > _budgetReset) { _budget = 12; _budgetReset = Time.time + 0.5f; }
            // Damage-over-time ticks (status ids) are shown by the status effect, not as a stream of "1"s.
            bool dot = e.Kind == EvType.Damage && w.Content.Status(e.Def) != null;
            if (dot || e.F1 < 2f || _budget-- <= 0) return;
            var go = new GameObject("Num");
            go.transform.SetParent(w.Root, false);
            bool boss = Actor.IsEnemy(e.A);
            go.transform.position = Net.NetConvert.ToWorld(e.P, boss ? 4.2f : 2.2f) + new Vector3(Random.Range(-0.4f, 0.4f), 0f, 0f);
            var t = go.AddComponent<TextMeshPro>();
            bool heal = e.Kind == EvType.Heal;
            // The affinity matrix (T25, AC-E5): a strong hit is big, gold and says so; a weak one is small and faded.
            bool strong = !heal && (e.Code & Damage.Strong) != 0, weak = !heal && (e.Code & Damage.Weak) != 0;
            t.text = (heal ? "+" : "") + Mathf.RoundToInt(e.F1) + (strong ? $"\n<size=50%>{Ui.Strings.T("hit.strong")}</size>" : weak ? $"\n<size=60%>{Ui.Strings.T("hit.weak")}</size>" : "");
            t.fontSize = (boss ? 3.4f : 4f) * (strong ? 1.5f : weak ? 0.75f : 1f);
            t.alignment = TextAlignmentOptions.Center;
            t.color = heal ? new Color(0.5f, 1f, 0.6f) : strong ? new Color(1f, 0.8f, 0.2f) : weak ? new Color(0.7f, 0.7f, 0.72f, 0.75f)
                    : boss ? new Color(1f, 0.92f, 0.75f) : new Color(1f, 0.35f, 0.35f);
            if (strong) t.fontStyle = FontStyles.Bold;
            t.outlineWidth = 0.3f; t.outlineColor = new Color32(0, 0, 0, 220);
            t.rectTransform.sizeDelta = new Vector2(4f, 2f);
            go.AddComponent<Billboard>();
            var f = go.AddComponent<FloatingText>(); f._t = t; f._vel = new Vector3(0f, 1.6f, 0f); f._alpha = t.color.a;
        }

        void Update()
        {
            _age += Time.deltaTime;
            transform.position += _vel * Time.deltaTime;
            var c = _t.color; c.a = _alpha * Mathf.Clamp01((_life - _age) / (_life * 0.6f)); _t.color = c;
            if (_age > _life) Destroy(gameObject);
        }
    }

    /// The arena wind (the Storm Monolith's signature): pale streaks drift across the arena with the wind, as many as it is
    /// strong. No danger signature: the wind only moves you.
    public sealed class WindStreaks
    {
        readonly List<(Transform t, Vector3 at, float age, float life)> _streaks = new();
        Vector3 _dir = Vector3.forward; float _speed, _spawn;

        public void Set(Vector3 dir, float speed) { if (dir.sqrMagnitude > 1e-4f) _dir = dir.normalized; _speed = speed; }

        public void Update(Transform root, float dt)
        {
            _spawn += dt * _speed * 6f;   // ~5 streaks a second at 0.8 m/s
            while (_spawn >= 1f)
            {
                _spawn -= 1f;
                var r = Vfx.StripRenderer("Wind", root, Vfx.Mat("M_Line"));
                Vfx.SetColor(r, new Color(0.85f, 0.95f, 1f) * 0.45f);
                var side = Vector3.Cross(Vector3.up, _dir);
                var at = -_dir * 11f + side * Random.Range(-10f, 10f) + Vector3.up * Random.Range(0.3f, 2.5f);
                _streaks.Add((r.transform, at, 0f, Random.Range(1.2f, 2f)));
            }
            for (int i = _streaks.Count - 1; i >= 0; i--)
            {
                var (t, at, age, life) = _streaks[i];
                age += dt;
                if (t == null || age > life) { if (t != null) Object.Destroy(t.gameObject); _streaks.RemoveAt(i); continue; }
                var head = at + _dir * (age * (6f + _speed * 6f));
                Vfx.Strip(t, head - _dir * (1.2f + _speed), head, 0.05f);
                _streaks[i] = (t, at, age, life);
            }
        }
    }

    /// The shared boss counters (SPEC-v2 §4.3). The danger signature (DangerEdge, T95) only where a counter hurts or moves
    /// you (the Shove bands); the mirror and the prism are boss states and read in pale silver-blue. Times are render times.
    public static class CounterMarks
    {
        public static readonly Color Guard = new(0.7f, 0.9f, 1f);

        /// A Shove's ground mark: the band edge (from CombatSim.ShoveBand, so the edge is the rule) with chevrons for
        /// the slide and a fill from `start` that completes when it fires (T100). A pull hits everyone outside the ring: no fill, chevrons outside.
        public static GameObject Shove(Transform parent, EmitterDef em, Vector3 boss, float body, float arena, float start, float until, float end, Color hostile)
        {
            var (inner, outer) = CombatSim.ShoveBand(em, body);
            bool pull = em.Push < 0f;
            float edge = pull ? inner : Mathf.Min(outer, arena);
            var go = new GameObject(pull ? "VortexMark" : "ShoveMark");
            go.transform.SetParent(parent, false);
            go.transform.position = boss;
            DangerEdge.Mark(Vfx.Ground("BandEdge", Vfx.Ring, Vfx.Mat("M_DecalAdd"), go.transform, edge, 0.04f), hostile * 1.4f);
            if (!pull)
            {
                var fill = Vfx.Ground("Fill", Vfx.Disc, Vfx.Mat("M_Decal"), go.transform, 0.01f, 0.035f);
                Vfx.SetColor(fill, FillOverTime.Colour(hostile));
                go.AddComponent<FillOverTime>().Init(fill, edge, start, until);
            }
            if (em.Push != 0f)
            {
                var arrows = new GameObject("Chevrons").transform;
                arrows.SetParent(go.transform, false);
                for (int i = 0; i < 8; i++) Chevron(arrows, boss, i * Mathf.PI / 4f, pull ? edge + 1.3f : edge - 1.1f, pull ? -1f : 1f, hostile);
                if (pull) arrows.gameObject.AddComponent<SpinY>().Speed = 45f;
            }
            go.AddComponent<CounterLife>().Init(until, end, false);
            return go;
        }

        /// A "V" on the ground at distance r pointing outward (sign 1) or inward (-1).
        static void Chevron(Transform parent, Vector3 boss, float angle, float r, float sign, Color hostile)
        {
            var d = new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle));
            var t = new Vector3(d.z, 0f, -d.x);
            Vector3 lift = Vector3.up * 0.05f;
            Vector3 tip = boss + d * (r + sign * 0.35f) + lift, back = boss + d * (r - sign * 0.35f) + lift;
            foreach (float side in new[] { -1f, 1f })
            {
                var s = Vfx.StripRenderer("Chevron", parent, Vfx.Mat("M_Line"));
                Vfx.Strip(s.transform, back + t * (side * 0.45f), tip, 0.14f);
                DangerEdge.Mark(s, hostile * 1.2f);
            }
        }

        /// The moment a Shove fires (render time `at`): a ring sweeps from `from` to `to` metres.
        public static GameObject Shock(Transform parent, Vector3 boss, float from, float to, float at, Color hostile)
        {
            var r = Vfx.Ground("Shock", Vfx.Ring, Vfx.Mat("M_DecalAdd"), parent, 0.01f, 0.06f);
            r.transform.position = boss + Vector3.up * 0.06f;
            DangerEdge.Mark(r, hostile * 2f);
            r.gameObject.AddComponent<RingSweep>().Init(from, to, at);
            return r.gameObject;
        }

        /// Yansıtma Aynası: six tall glass panes in a slowly turning hexagon around the guardian, on a silver ring,
        /// while player projectiles bounce off it.
        public static GameObject Mirror(Transform parent, Vector3 boss, float body, float until, float end)
        {
            var go = new GameObject("MirrorCage");
            go.transform.SetParent(parent, false);
            go.transform.position = boss;
            float r = body + 0.8f, side = 2f * r * Mathf.Tan(Mathf.PI / 6f);
            for (int i = 0; i < 6; i++)
            {
                float a = (i + 0.5f) * Mathf.PI / 3f;
                var pane = Vfx.StripRenderer("Pane", go.transform, Vfx.Mat("M_Line"));
                pane.transform.localPosition = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * r + Vector3.up * 2.4f;
                pane.transform.localRotation = Quaternion.LookRotation(new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)), Vector3.up);
                pane.transform.localScale = new Vector3(side * 0.95f, 4.6f, 1f);
                Vfx.SetColor(pane, Guard * 0.45f);
            }
            Vfx.SetColor(Vfx.Ground("MirrorRing", Vfx.Ring, Vfx.Mat("M_DecalAdd"), go.transform, r, 0.05f), Guard * 1.6f);
            go.AddComponent<SpinY>().Speed = 25f;
            go.AddComponent<CounterLife>().Init(until, end, true);
            return go;
        }

        /// Işın Prizması: three glass prisms circle the guardian; player beams stop at it.
        public static GameObject Prism(Transform parent, Vector3 boss, float body, float until, float end)
        {
            var go = new GameObject("PrismCrystals");
            go.transform.SetParent(parent, false);
            go.transform.position = boss + Vector3.up * 2.4f;
            var mb = new MeshBuilder();
            Shapes.Crystal(mb, Vector3.zero, 0.5f, 2.2f, Color.white, Quaternion.identity, 3);
            var mesh = mb.Build("Prism");
            for (int i = 0; i < 3; i++)
            {
                float a = i * Mathf.PI * 2f / 3f;
                var p = Shapes.Spawn("Prism", mesh, Vfx.Mat("M_SpellCore"), go.transform, false);
                p.transform.localPosition = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * (body + 1f) - Vector3.up * 1.1f;
                var block = new MaterialPropertyBlock();
                block.SetColor("_BaseColor", Color.Lerp(Guard, Color.white, 0.5f)); block.SetColor("_EmissionColor", Guard * 4f);
                p.GetComponent<MeshRenderer>().SetPropertyBlock(block);
                Vfx.Glow(p.transform, Guard, 2.6f, 1f);
            }
            go.AddComponent<SpinY>().Speed = 70f;
            go.AddComponent<CounterLife>().Init(until, end, true);
            return go;
        }
    }

    public sealed class SpinY : MonoBehaviour
    {
        public float Speed = 45f;
        void Update() => transform.Rotate(0f, Speed * Time.deltaTime, 0f, Space.World);
    }

    /// Lives until render time `end`; with `grow` it scales in from 30 % over the telegraph (until `until`).
    public sealed class CounterLife : MonoBehaviour
    {
        float _until, _end, _start = -1f; bool _grow; Vector3 _scale;
        public void Init(float until, float end, bool grow) { _until = until; _end = end; _grow = grow; _scale = transform.localScale; }
        void Update()
        {
            var w = ClientApp.Instance?.World; if (w == null) return;
            float now = w.RenderTime;
            if (_start < 0f) _start = now;
            if (now > _end) { Destroy(gameObject); return; }
            if (_grow) transform.localScale = _scale * Mathf.Lerp(0.3f, 1f, Mathf.Clamp01((now - _start) / Mathf.Max(0.05f, _until - _start)));
        }
    }

    /// One sweep of a ring from `from` to `to` metres over 0.3 s, starting at render time `at`.
    public sealed class RingSweep : MonoBehaviour
    {
        float _from, _to, _at; MeshRenderer _r;
        public void Init(float from, float to, float at) { _from = from; _to = to; _at = at; _r = GetComponent<MeshRenderer>(); _r.enabled = false; }
        void Update()
        {
            var w = ClientApp.Instance?.World; if (w == null) return;
            float k = (w.RenderTime - _at) / 0.3f;
            if (k < 0f) return;
            if (k > 1f) { Destroy(gameObject); return; }
            _r.enabled = true;
            float r = Mathf.Lerp(_from, _to, 1f - (1f - k) * (1f - k));
            transform.localScale = new Vector3(r, 1f, r);
        }
    }
}
