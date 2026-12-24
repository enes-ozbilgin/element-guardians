using System.Linq;
using EG.Client;
using EG.Core;
using EG.Data;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using V2 = System.Numerics.Vector2;

namespace EG.Tests
{
    /// T51 (SPEC-v3 §8.1): the market as the client dresses it. A level's house comes with its biome scene; the view puts the
    /// reach ring at the altar point and lights the sign. The arena test bed, which has no house, gets a small counter.
    public class MarketViewTests
    {
        GameObject _parent;
        [SetUp] public void SetUp() => _parent = new GameObject("World");
        [TearDown] public void TearDown() => Object.DestroyImmediate(_parent);

        [Test] public void TheArenaHasASmallCounterALevelOnlyTheRing()
        {
            var view = new MarketView(_parent.transform);
            view.Show(new V2(0f, -9f), level: false);
            Assert.IsTrue(view.Counter.activeSelf, "the arena test bed's counter");
            Assert.AreEqual(new Vector3(0f, 0f, -9f), view.Root.position);
            Assert.AreEqual(Shop.AltarReach, view.Ring.transform.localScale.x, 1e-4f, "the ring is where buying works");
            view.Show(new V2(-6f, -27f), level: true);
            Assert.IsFalse(view.Counter.activeSelf, "a level has its market house");
            Assert.AreEqual(new Vector3(-6f, 0f, -27f), view.Root.position);
            Assert.IsTrue(view.Ring.gameObject.activeInHierarchy);
        }

        [Test] public void TheSignGetsAWarmLightInFrontOfIt()
        {
            var market = Object.Instantiate(Resources.Load<GameObject>("Biomes/Highland/Market"), _parent.transform);
            var light = MarketView.LightSign(market.transform);
            var letters = market.GetComponentsInChildren<Renderer>().Where(r => r.name.StartsWith("Letter_")).ToList();
            var sign = letters.Aggregate(Vector3.zero, (s, r) => s + r.bounds.center) / letters.Count;
            Assert.AreEqual(LightType.Point, light.type);
            Assert.Greater(light.color.r, light.color.b, "warm");
            Assert.Less(light.transform.position.z, sign.z, "on the camera side of the sign");
            Assert.Less(Vector3.Distance(light.transform.position, sign), 2f);
        }
    }

    /// T33b (SPEC-v2 §13.3–13.4): the client draws a level's breakable props and chests where the server keeps them,
    /// swaps in the broken model and swings the lid open.
    public class PropViewTests
    {
        GameObject _parent;
        PropViews _views;

        [SetUp] public void SetUp() { _parent = new GameObject("World"); _views = new PropViews(_parent.transform); }
        [TearDown] public void TearDown() { Object.DestroyImmediate(_parent); }

        static PropAsset Rock => AssetDatabase.LoadAssetAtPath<PropAsset>("Assets/_Project/Data/Props/Highland_Rock.asset");
        static PropAsset Tree => AssetDatabase.LoadAssetAtPath<PropAsset>("Assets/_Project/Data/Props/Highland_Tree.asset");
        static ChestAsset Chest => AssetDatabase.LoadAssetAtPath<ChestAsset>("Assets/_Project/Data/Chests/Highland_Chest.asset");

        static MapAsset Map()
        {
            var m = ScriptableObject.CreateInstance<MapAsset>();
            m.Id = 3; m.Key = "map.test";
            m.Boundary = new[] { new Vector2(-20, -20), new Vector2(20, -20), new Vector2(20, 20), new Vector2(-20, 20) };
            m.Spawns = new[] { new Vector2(-1, -15), new Vector2(1, -15) };
            m.ArenaRadius = 11f;
            m.Props = new[] { new PropPlace { Prop = Rock, Pos = new Vector2(2, -13) }, new PropPlace { Prop = Tree, Pos = new Vector2(-4, -16) } };
            m.Chests = new[] { new ChestPlace { Chest = Chest, Pos = new Vector2(0, -18) }, new ChestPlace { Chest = Chest, Pos = new Vector2(6, -12) } };
            return m;
        }

        static float LidTop(PropViews.ChestView c) => c.Lid.GetComponent<Renderer>().bounds.max.y;

        [Test] public void TheHighlandPropsCarryTheKitModels()
        {
            Assert.IsNotNull(Rock?.Model); Assert.IsNotNull(Rock.Broken); Assert.IsNotNull(Tree?.Model); Assert.IsNotNull(Tree.Broken);
            Assert.IsNotNull(Chest?.Model); Assert.IsNotNull(Chest.Model.transform.Find("Lid"));
        }

        [Test] public void ViewsStandWhereTheSimKeepsThem()
        {
            var map = Map();
            _views.Build(map);
            var c = TestContent.Build();
            c.Add(Rock.Def); c.Add(Tree.Def); c.Add(Chest.Def);
            var sim = new CombatSim(c, new[] { Element.Fire, Element.Water }, 7, 100, null, null, map.ToCore());
            Assert.AreEqual(2, sim.Props.Count); Assert.AreEqual(2, sim.Chests.Count);
            foreach (var p in sim.Props)
            {
                var at = _views.PropAt(p.Id).position;
                Assert.AreEqual(p.Pos.X, at.x, 1e-4f); Assert.AreEqual(p.Pos.Y, at.z, 1e-4f);
            }
            foreach (var ch in sim.Chests)
            {
                var at = _views.ChestFor(ch.Key).Root.position;
                Assert.AreEqual(ch.Pos.X, at.x, 1e-4f); Assert.AreEqual(ch.Pos.Y, at.z, 1e-4f);
            }
        }

        [Test] public void BreakingSwapsInTheBrokenModel()
        {
            _views.Build(Map());
            Assert.IsTrue(_views.Break(1));
            Assert.IsFalse(_views.Break(1), "once");
            Assert.IsFalse(_views.Break(99), "unknown ids are ignored");
            StringAssert.StartsWith("Rock_Broken", _views.PropAt(1).name);
            StringAssert.StartsWith("Tree", _views.PropAt(2).name);
            StringAssert.DoesNotStartWith("Tree_Broken", _views.PropAt(2).name);
            CollectionAssert.AreEqual(new[] { (new V2(-4, -16), Tree.Def.Radius) }, _views.Standing(), "only the tree still stands in the bot's way");
        }

        [Test] public void AChestLidSwingsUpAndStaysOpen()
        {
            var map = Map();
            _views.Build(map);
            var near = _views.NearestClosed(new Vector3(0f, 0f, -16.8f), CombatSim.ChestReach);
            Assert.IsNotNull(near);
            Assert.AreEqual(MapAsset.ChestKey(3, 0), near.Key);
            Assert.IsNull(_views.NearestClosed(new Vector3(0f, 0f, -15f), CombatSim.ChestReach), "3 m away: out of reach");
            float shut = LidTop(near);
            Assert.IsTrue(_views.Open(near.Key));
            _views.Update(1f);
            Assert.Greater(LidTop(near), shut + 0.3f, "the lid swings up and back");
            Assert.IsNull(_views.NearestClosed(new Vector3(0f, 0f, -16.8f), CombatSim.ChestReach), "an open chest offers nothing");

            _views.Build(map);   // a new sim (respawn): chests the saves already opened come up open, without a swing
            _views.SyncOpened(new[] { MapAsset.ChestKey(3, 1) });
            var second = _views.ChestFor(MapAsset.ChestKey(3, 1));
            Assert.IsTrue(second.Opened);
            Assert.Greater(LidTop(second), second.Root.position.y + 0.9f);
            Assert.IsNotNull(_views.NearestClosed(new Vector3(0f, 0f, -16.8f), CombatSim.ChestReach), "the other one is shut again");
        }
    }
}
