using System.Collections.Generic;
using System.IO;
using System.Linq;
using EG.Data;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EG.EditorTools
{
    /// Scene -> MapAsset (SPEC-v2 §6.1, plan §3.7). The server plays on the baked shapes only, so obstacles come only from
    /// sphere and capsule colliders: their footprints are exactly the circles and round-ended walls the sim uses (AC-M2).
    public static class MapBaker
    {
        const float Flat = 0.01f;   // |axis.y| below this: lying flat; above 1 - this: standing

        [MenuItem("EG/Bake Map (open scene)")]
        static void BakeOpenScene()
        {
            var scene = SceneManager.GetActiveScene();
            var path = $"Assets/_Project/Data/Maps/{scene.name}.asset";
            var map = AssetDatabase.LoadAssetAtPath<MapAsset>(path);
            if (map == null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                map = ScriptableObject.CreateInstance<MapAsset>();
                map.Key = "map." + scene.name.ToLowerInvariant();
                AssetDatabase.CreateAsset(map, path);
            }
            var errors = Bake(map, scene.GetRootGameObjects());
            map.Scene = scene.name;
            EditorUtility.SetDirty(map);
            var registry = ContentRegistry.Load();
            if (registry != null && !registry.Maps.Contains(map)) { registry.Maps.Add(map); EditorUtility.SetDirty(registry); }
            AssetDatabase.SaveAssets();
            foreach (var e in errors) Debug.LogError($"MapBaker: {e}", map);
            if (errors.Count == 0) Debug.Log($"MapBaker: baked {path} (set its Id once)", map);
        }

        /// Fills `map` (all but Id and Key) from the markers under `roots`. Returns what is wrong; empty = ready to ship.
        public static List<string> Bake(MapAsset map, params GameObject[] roots)
        {
            var errors = new List<string>();
            var markers = roots.SelectMany(r => r.GetComponentsInChildren<MapMarker>(true)).ToList();
            var circles = new List<Vector3>(); var walls = new List<WallData>();
            var waypoints = new List<MapMarker>(); var spawns = new List<Vector2>(); var zones = new List<ZoneData>();
            var props = new List<PropPlace>(); var chests = new List<ChestPlace>();
            int boundaries = 0;
            map.Boundary = map.MainPath = System.Array.Empty<Vector2>();
            map.ArenaCenter = map.Altar = map.Gate = Vector2.zero; map.ArenaRadius = 0f; map.Shop = null;

            foreach (var m in markers)
            {
                var at = XZ(m.transform.position);
                switch (m.Kind)
                {
                    case MarkerKind.Boundary: boundaries++; map.Boundary = Children(m); break;
                    case MarkerKind.MainPath: map.MainPath = Children(m); break;
                    case MarkerKind.Obstacle: AddObstacles(m, circles, walls, errors); break;
                    case MarkerKind.Arena:
                        if (at.magnitude > 0.01f) errors.Add($"{PathOf(m.transform)}: the arena must sit at the world origin (it is at {at})");
                        map.ArenaCenter = at; map.ArenaRadius = m.Radius;
                        break;
                    case MarkerKind.Spawn: spawns.Add(at); break;
                    case MarkerKind.Waypoint: waypoints.Add(m); break;
                    case MarkerKind.Zone:
                        if (m.Enemies.Any(e => e == null)) errors.Add($"{PathOf(m.transform)}: an empty slot in the zone's enemies");
                        zones.Add(new ZoneData { Kind = m.Zone, Center = at, Radius = m.Radius, Enemies = m.Enemies.Where(e => e != null).Select(e => e.Def.Id).ToArray() });
                        break;
                    case MarkerKind.Prop:
                        if (m.Prop == null) errors.Add($"{PathOf(m.transform)}: prop marker without a PropAsset");
                        else props.Add(new PropPlace { Prop = m.Prop, Pos = at });
                        break;
                    case MarkerKind.Chest:
                        if (m.Chest == null) errors.Add($"{PathOf(m.transform)}: chest marker without a ChestAsset");
                        else chests.Add(new ChestPlace { Chest = m.Chest, Pos = at });
                        break;
                    case MarkerKind.Altar:
                        if (m.Shop == null) errors.Add($"{PathOf(m.transform)}: altar marker without a ShopAsset");
                        map.Altar = at; map.Shop = m.Shop;
                        break;
                    case MarkerKind.Gate: map.Gate = at; break;
                }
            }

            var links = new HashSet<Vector2Int>();
            foreach (var w in waypoints)
                foreach (var other in w.Links)
                {
                    int a = waypoints.IndexOf(w), b = other != null ? waypoints.IndexOf(other) : -1;
                    if (b < 0) errors.Add($"{PathOf(w.transform)}: links to something that is not a waypoint");
                    else if (a != b) links.Add(new Vector2Int(Mathf.Min(a, b), Mathf.Max(a, b)));
                }
            if (boundaries != 1) errors.Add($"needs exactly one Boundary marker, found {boundaries}");
            else if (map.Boundary.Length < 3) errors.Add("the Boundary marker needs 3+ child points");
            if (waypoints.Count > EG.Core.MapDef.MaxWaypoints) errors.Add($"{waypoints.Count} waypoints, at most {EG.Core.MapDef.MaxWaypoints}");
            if (chests.Count >= MapAsset.ChestsPerMap) errors.Add($"{chests.Count} chests, at most {MapAsset.ChestsPerMap - 1}");
            foreach (var f in roots.SelectMany(r => r.GetComponentsInChildren<MeshFilter>(true)))
                if (f.sharedMesh != null && IsBoxy(f.sharedMesh)) errors.Add($"{PathOf(f.transform)}: '{f.sharedMesh.name}' is an axis-aligned box mesh (AC-V9)");

            map.Circles = circles.ToArray(); map.Walls = walls.ToArray();
            map.Waypoints = waypoints.Select(w => XZ(w.transform.position)).ToArray(); map.Links = links.ToArray();
            map.Spawns = spawns.ToArray(); map.Zones = zones.ToArray(); map.Props = props.ToArray(); map.Chests = chests.ToArray();
            return errors;
        }

        static void AddObstacles(MapMarker m, List<Vector3> circles, List<WallData> walls, List<string> errors)
        {
            foreach (var col in m.GetComponentsInChildren<Collider>(true))
            {
                var t = col.transform;
                var s = t.lossyScale; s = new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
                if (col is SphereCollider sphere)
                {
                    var c = t.TransformPoint(sphere.center);
                    circles.Add(new Vector3(c.x, c.z, sphere.radius * Mathf.Max(s.x, s.y, s.z)));   // PhysX takes the largest scale
                }
                else if (col is CapsuleCollider capsule)
                {
                    int axis = capsule.direction;
                    float r = capsule.radius * Mathf.Max(s[(axis + 1) % 3], s[(axis + 2) % 3]);
                    float half = Mathf.Max(capsule.height * s[axis] * 0.5f - r, 0f);   // the straight part, either side of the centre
                    var c = t.TransformPoint(capsule.center);
                    var dir = (t.rotation * (axis == 0 ? Vector3.right : axis == 1 ? Vector3.up : Vector3.forward)).normalized;
                    if (half < 1e-4f || Mathf.Abs(dir.y) > 1f - Flat) circles.Add(new Vector3(c.x, c.z, r));   // standing: a circle
                    else if (Mathf.Abs(dir.y) < Flat) walls.Add(new WallData { A = XZ(c - dir * half), B = XZ(c + dir * half), Thickness = 2f * r });
                    else errors.Add($"{PathOf(t)}: tilted capsule, stand it up or lay it flat");
                }
                else errors.Add($"{PathOf(t)}: {col.GetType().Name} cannot be baked, use a sphere or capsule collider");
            }
        }

        /// AC-V9: a mesh with >= 90 % of its area on faces that look along its own axes, on two axes or more, is a box.
        /// A flat ground (one axis only) is not.
        public static bool IsBoxy(Mesh mesh)
        {
            var v = mesh.vertices; var tri = mesh.triangles;
            var onAxis = new float[3]; float total = 0f;
            for (int i = 0; i + 2 < tri.Length; i += 3)
            {
                var n = Vector3.Cross(v[tri[i + 1]] - v[tri[i]], v[tri[i + 2]] - v[tri[i]]);
                float twice = n.magnitude;
                if (twice <= 1e-12f) continue;
                total += twice;
                for (int a = 0; a < 3; a++) if (Mathf.Abs(n[a]) / twice > 0.9998f) onAxis[a] += twice;   // within ~1 degree
            }
            return total > 0f && onAxis.Sum() >= 0.9f * total && onAxis.Count(x => x > 0.05f * total) >= 2;
        }

        static Vector2 XZ(Vector3 p) => new(p.x, p.z);

        static Vector2[] Children(MapMarker m) => m.transform.Cast<Transform>().Select(t => XZ(t.position)).ToArray();

        static string PathOf(Transform t) => t.parent == null ? t.name : PathOf(t.parent) + "/" + t.name;
    }
}
