using System.Linq;
using EG.Client;
using EG.Core;
using EG.Data;
using NUnit.Framework;
using UnityEngine;
using V2 = System.Numerics.Vector2;

namespace EG.Tests
{
    /// T70 (SPEC-v3 §9.4): the main menu's backdrop, the Highland behind the pages. Its scene comes up on the idle menu, stays
    /// while a game the menu started gets going, goes once that game is joined (before the level can load the same scene)
    /// and comes back on the menu; a game the command line starts never shows it. Two mages wait on a stretch of the
    /// Highland's path, far from the arena; the camera glides slowly over them.
    public class MenuBackdropTests
    {
        [TestCase(true, true, false, true)]     // the menu, nothing asked: it comes up
        [TestCase(true, false, false, false)]   // a game the command line started (-auto, -bot): never
        [TestCase(true, false, true, true)]     // a game the menu started is getting going: it stays
        [TestCase(false, false, true, false)]   // the game is joined: it goes
        [TestCase(false, true, false, false)]
        public void ItComesWithTheIdleMenuAndGoesWithTheGame(bool menu, bool idle, bool up, bool wanted)
            => Assert.AreEqual(wanted, MenuBackdrop.Wanted(menu, idle, up));

        [Test] public void ItLooksAtTheHighlandsPathFarFromTheArena()
        {
            var map = LevelMapTests.Map(MenuBackdrop.Biome);
            var spot = new V2(MenuBackdrop.Spot.x, MenuBackdrop.Spot.z);
            Assert.IsTrue(Geo.InsidePolygon(map.Boundary, spot), "on the level's walkable ground");
            Assert.Greater(spot.Length(), 40f, "the arena (round the origin) out of view");
            Assert.AreEqual("Biome_Highland", MenuBackdrop.SceneOf(ContentRegistry.Load()), "the Highland level's own scene");
        }

        [Test] public void TwoMagesWaitThereFacingTheCamera()
        {
            var parent = new GameObject("Backdrop").transform;
            try
            {
                var mages = MenuBackdrop.Mages(parent);
                Assert.AreEqual(2, mages.Length);
                CollectionAssert.AreEquivalent(new[] { "Mage_Fire", "Mage_Water" }, mages.Select(m => m.name));
                var toCamera = -(Quaternion.Euler(CameraRig.Pitch, 0f, 0f) * Vector3.forward);
                var flat = new Vector3(toCamera.x, 0f, toCamera.z).normalized;
                foreach (var m in mages)
                {
                    Assert.IsNotNull(m.GetComponent<MageRig>()?.Idle, $"{m.name} waits (its idle)");
                    Assert.Less(Vector3.Distance(m.transform.position, MenuBackdrop.Spot), 10f, $"{m.name} at the spot");
                    Assert.Greater(Vector3.Dot(m.transform.forward, flat), 0.5f, $"{m.name} faces the camera");
                }
            }
            finally { Object.DestroyImmediate(parent.gameObject); }
        }

        [Test] public void TheCameraGlidesSlowlyOverIt()
        {
            float most = 0f, fastest = 0f;
            for (float t = 0f; t < 120f; t += 0.1f)
            {
                var at = CameraRig.MenuTarget(MenuBackdrop.Spot, t);
                most = Mathf.Max(most, Vector3.Distance(at, MenuBackdrop.Spot + CameraRig.LookAt));
                fastest = Mathf.Max(fastest, (CameraRig.MenuTarget(MenuBackdrop.Spot, t + 0.1f) - at).magnitude / 0.1f);
            }
            Assert.Greater(most, 1f, "it glides");
            Assert.LessOrEqual(fastest, 0.5f, "m/s: slowly");
            Assert.AreEqual(CameraRig.LookAt + CameraRig.Drift(5f), CameraRig.MenuTarget(null, 5f), "no backdrop: over the arena, as before");
        }
    }
}
