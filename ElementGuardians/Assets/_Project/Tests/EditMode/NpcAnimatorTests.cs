using System;
using System.Collections.Generic;
using EG.Client;
using EG.Core;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace EG.Tests
{
    /// T59 (SPEC-v3 §9.3, AC-V4): an NPC's six motions on the Highland kit's models. The models stay rigid; the motion is
    /// the whole model's pose, driven by what the server already sends (no new message).
    public class NpcAnimatorTests
    {
        static readonly Archetype[] Archetypes = { Archetype.Melee, Archetype.Ranged, Archetype.Charger };
        static GameObject Model(Archetype a) => Resources.Load<GameObject>("Biomes/Highland/" + a switch { Archetype.Melee => "Npc_Brute", Archetype.Ranged => "Npc_Seer", _ => "Npc_Ram" });

        /// Every vertex of every part, in the model's own frame.
        static List<Vector3> Vertices(GameObject model)
        {
            var all = new List<Vector3>();
            foreach (var mf in model.GetComponentsInChildren<MeshFilter>())
            {
                var toModel = model.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                foreach (var v in mf.sharedMesh.vertices) all.Add(toModel.MultiplyPoint3x4(v));
            }
            return all;
        }

        /// How far the vertex that moves most lies between two poses (m).
        static float Apart(List<Vector3> vertices, NpcPose.Pose a, NpcPose.Pose b)
        {
            var (ma, mb) = (a.Matrix, b.Matrix);
            float most = 0f;
            foreach (var v in vertices) most = Mathf.Max(most, (ma.MultiplyPoint3x4(v) - mb.MultiplyPoint3x4(v)).magnitude);
            return most;
        }

        /// AC-V4: in each archetype each of the six motions moves the model measurably off its rest pose within its first
        /// second (5 cm: three pixels at 1080p; idle's breathing 2 cm), and each but idle moves it off idle as well.
        [Test] public void EveryMotionMovesTheModel([ValueSource(nameof(Archetypes))] Archetype a)
        {
            var vertices = Vertices(Model(a));
            Assert.Greater(vertices.Count, 50, "the kit's model");
            foreach (NpcMotion m in Enum.GetValues(typeof(NpcMotion)))
            {
                float offRest = 0f, offIdle = 0f;
                for (float t = 0f; t <= 1f; t += 0.02f)
                {
                    var pose = NpcPose.Evaluate(a, m, t);
                    offRest = Mathf.Max(offRest, Apart(vertices, pose, NpcPose.Pose.Rest));
                    offIdle = Mathf.Max(offIdle, Apart(vertices, pose, NpcPose.Evaluate(a, NpcMotion.Idle, t)));
                }
                TestContext.WriteLine($"{a} {m}: {offRest * 100f:0} cm off rest, {offIdle * 100f:0} cm off idle");
                Assert.GreaterOrEqual(offRest, m == NpcMotion.Idle ? 0.02f : 0.05f, $"{a} {m}: off the rest pose");
                if (m != NpcMotion.Idle) Assert.GreaterOrEqual(offIdle, 0.05f, $"{a} {m}: off idle");
            }
        }

        /// A flinch and a strike are over in their time; the dead stay down.
        [Test] public void FlinchAndStrikeSettleTheDeadStayDown([ValueSource(nameof(Archetypes))] Archetype a)
        {
            var vertices = Vertices(Model(a));
            Assert.Less(Apart(vertices, NpcPose.Evaluate(a, NpcMotion.Hit, NpcPose.HitSeconds), NpcPose.Pose.Rest), 0.005f, "the flinch is over");
            if (a != Archetype.Charger)   // the charger's strike is its whole run: it holds the charge
                Assert.Less(Apart(vertices, NpcPose.Evaluate(a, NpcMotion.Attack, NpcPose.StrikeSeconds), NpcPose.Pose.Rest), 0.005f, "the strike is over");
            var down = NpcPose.Evaluate(a, NpcMotion.Death, NpcPose.DeathSeconds);
            Assert.AreEqual(down.Matrix, NpcPose.Evaluate(a, NpcMotion.Death, NpcPose.DeathSeconds + 5f).Matrix, "nothing moves after the end");
            Assert.Less(down.Matrix.MultiplyPoint3x4(Vector3.up * 1f).y, 0.5f, "fallen, sunk or gone: what stood a metre up is low");
        }

        /// The animator: idle or walking from how the root moves, the windup and the strike from NpcWindup, a flinch on a
        /// hit, and on death it falls apart in its time instead of vanishing (the element gem goes at once).
        [Test] public void TheAnimatorFollowsTheServerAndFallsApartOnDeath()
        {
            var root = new GameObject("Enemy1");
            try
            {
                var body = Object.Instantiate(Model(Archetype.Melee), root.transform);
                var gem = new GameObject("ElementMark"); gem.transform.SetParent(root.transform, false);
                var anim = root.AddComponent<NpcAnimator>();
                anim.Init(new EnemyDef { Archetype = Archetype.Melee, Windup = 0.6f }, body.transform);
                Run(anim, 0.5f);
                Assert.AreEqual(NpcMotion.Idle, anim.Motion, "standing");
                for (int i = 0; i < 30; i++) { root.transform.position += Vector3.forward * 0.1f; anim.Step(1f / 30f); }   // 3 m/s
                Assert.AreEqual(NpcMotion.Walk, anim.Motion, "walking");

                anim.Windup(Vector3.right, 0.6f);
                Run(anim, 0.4f);
                Assert.AreEqual(NpcMotion.Windup, anim.Motion);
                Assert.Less(Vector3.Angle(root.transform.forward, Vector3.right), 15f, "it turns to where it aims");
                Run(anim, 0.3f);
                Assert.AreEqual(NpcMotion.Attack, anim.Motion, "the windup's end is the strike");
                Run(anim, 0.5f);
                Assert.AreEqual(NpcMotion.Idle, anim.Motion, "then it stands again");

                anim.Hit();
                anim.Step(1f / 30f);
                Assert.Greater(Quaternion.Angle(body.transform.localRotation, Quaternion.identity), 5f, "a hit shows");

                anim.Die();
                Assert.IsFalse(gem.activeSelf, "the gem goes at once");
                Assert.IsTrue(Run(anim, NpcPose.DeathSeconds - 0.1f), "falling apart, still there");
                Assert.AreEqual(NpcMotion.Death, anim.Motion);
                Assert.IsFalse(Run(anim, 0.2f), "then gone");
            }
            finally { Object.DestroyImmediate(root); }
        }

        /// T93 (SPEC-v4 §3.1): the rise starts with the whole model under the ground and ends at rest in RiseSeconds.
        [Test] public void TheRiseStartsUnderTheGroundAndEndsAtRest([ValueSource(nameof(Archetypes))] Archetype a)
        {
            var vertices = Vertices(Model(a));
            var start = NpcPose.Evaluate(a, NpcMotion.Rise, 0f).Matrix;
            float top = float.MinValue;
            foreach (var v in vertices) top = Mathf.Max(top, start.MultiplyPoint3x4(v).y);
            Assert.Less(top, 0.05f, "at first it is all under the ground");
            Assert.Less(Apart(vertices, NpcPose.Evaluate(a, NpcMotion.Rise, NpcPose.RiseSeconds), NpcPose.Pose.Rest), 0.005f, "risen, at rest");
            Assert.AreEqual(0.6f, NpcPose.RiseSeconds, "the spec's ≤ 0.6 s");
        }

        /// The animator rises over a ring for RiseSeconds, then stands; the ring is gone with the rise.
        [Test] public void TheAnimatorRisesOverARingThenStands()
        {
            var root = new GameObject("Enemy1");
            try
            {
                var body = Object.Instantiate(Model(Archetype.Ranged), root.transform);
                var anim = root.AddComponent<NpcAnimator>();
                anim.Init(new EnemyDef { Archetype = Archetype.Ranged }, body.transform);
                anim.Rise(summoned: true);
                Assert.AreEqual(NpcMotion.Rise, anim.Motion);
                Assert.Less(body.transform.localPosition.y, -1f, "under the ground from its first frame");
                Assert.IsTrue(anim.Ringed, "a ring on the ground");
                Run(anim, NpcPose.RiseSeconds - 0.1f);
                Assert.AreEqual(NpcMotion.Rise, anim.Motion, "still rising");
                Run(anim, 0.15f);
                Assert.AreEqual(NpcMotion.Idle, anim.Motion, "then it stands");
                Assert.IsFalse(anim.Ringed, "and the ring is gone");
                Assert.Less(Mathf.Abs(body.transform.localPosition.y), 0.1f, "on its feet");
            }
            finally
            {
                Object.DestroyImmediate(root);
                foreach (var t in Object.FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None)) if (t.name == "Burst") Object.DestroyImmediate(t.gameObject);
            }
        }

        /// Who rises (T93): one that appears on screen after the level's first tick. Not one a recap puts back, not one
        /// that loads with the level, not one off screen; one whose head alone shows does.
        [Test] public void OnlyOneThatAppearsInSightRises()
        {
            var cam = CameraRig.Create();
            try
            {
                cam.aspect = 16f / 9f;
                var player = new Vector3(3f, 0f, -40f);
                cam.transform.position = player - cam.transform.forward * CameraRig.Distance;
                var near = player + new Vector3(2f, 0f, 3f);
                Assert.IsTrue(NpcAnimator.RisesInView(cam, near, 2f, recap: false, withTheLevel: false), "in sight");
                Assert.IsFalse(NpcAnimator.RisesInView(cam, near, 2f, recap: true, withTheLevel: false), "a recap's: no effect");
                Assert.IsFalse(NpcAnimator.RisesInView(cam, near, 2f, recap: false, withTheLevel: true), "loaded with the level");
                Assert.IsFalse(NpcAnimator.RisesInView(cam, player + new Vector3(0f, 0f, 26f), 2f, false, false), "26 m ahead: off screen");
                Assert.IsFalse(NpcAnimator.RisesInView(cam, player + new Vector3(20f, 0f, 0f), 2f, false, false), "20 m aside: off screen");
                float edge = CameraRig.OrthoSize / Mathf.Sin(CameraRig.Pitch * Mathf.Deg2Rad);   // where the ground leaves the bottom edge, behind
                var behind = player - new Vector3(0f, 0f, edge + 1.5f);
                Assert.IsFalse(NpcAnimator.RisesInView(cam, behind, 0f, false, false), "its feet under the bottom edge");
                Assert.IsTrue(NpcAnimator.RisesInView(cam, behind, 2f, false, false), "but its head shows");
            }
            finally { Object.DestroyImmediate(cam.gameObject); }
        }

        /// `seconds` of 30 fps frames; false once the animator says the NPC is gone.
        static bool Run(NpcAnimator anim, float seconds)
        {
            for (float t = 0f; t < seconds; t += 1f / 30f)
                if (!anim.Step(1f / 30f)) return false;
            return true;
        }
    }
}
