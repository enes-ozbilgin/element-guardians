using System;
using System.Collections.Generic;
using System.IO;
using EG.Client;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Level = EG.Client.GameSettings.Level;
using Act = EG.Client.Controls.Act;

namespace EG.Tests
{
    /// T40 (AC-U3): the settings file. What is saved comes back; a broken file gives the defaults; a value out of range is
    /// pulled back in; the PlayerPrefs of earlier versions are moved over once. How the window, the frame rate, the
    /// quality presets and the sound come out of the settings.
    public class SettingsTests
    {
        string _dir, _path;

        [SetUp] public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "eg-settings-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            _path = Path.Combine(_dir, "settings.json");
        }

        [TearDown] public void TearDown() => Directory.Delete(_dir, true);

        /// The PlayerPrefs of an earlier version, as GameSettings.Load reads them (null: no such key).
        static Func<string, string> Old(Dictionary<string, string> keys) => key => keys.TryGetValue(key, out var v) ? v : null;

        static string Json(GameSettings s) => JsonUtility.ToJson(s);

        [Test] public void WhatIsSavedComesBack()
        {
            var s = GameSettings.Load(_path, Old(new()));
            s.Width = 1280; s.Height = 720; s.Windowed = true; s.VSync = true; s.FpsCap = 144; s.Quality = Level.Low;
            s.Master = 0.5f; s.Music = 0.25f; s.Effects = 0f; s.MuteUnfocused = false; s.Lang = "en";
            s.ScreenShake = false; s.DamageNumbers = false; s.NetOverlay = true; s.PlayerName = "Enes_01"; s.Recent = new[] { "10.0.0.5:7770" };
            s.Save();
            Assert.AreEqual(Json(s), Json(GameSettings.Load(_path, Old(new() { ["eg.name"] = "Baska_2" }))));
        }

        [TestCase("{ this is not json")] [TestCase("")] [TestCase("[1, 2]")] [TestCase("null")]
        public void ABrokenFileGivesTheDefaults(string text)
        {
            File.WriteAllText(_path, text);
            var s = GameSettings.Load(_path, Old(new() { ["eg.name"] = "Enes_01" }));   // there is a file: the old keys are not read
            StringAssert.IsMatch(@"\Aoyuncu\d{4}\z", s.PlayerName);
            var defaults = new GameSettings { PlayerName = s.PlayerName };
            Assert.AreEqual(Json(defaults), Json(s));
        }

        [Test] public void ValuesOutOfRangeArePulledIn()
        {
            File.WriteAllText(_path, "{\"Width\":100,\"Height\":50,\"FpsCap\":1000,\"Quality\":7,\"Master\":3.5,\"Music\":-1,\"Effects\":0.5," +
                                     "\"Lang\":\"de\",\"Recent\":[\"a:1\",\"\",\"b:2\",\"c:3\",\"d:4\"]}");
            var s = GameSettings.Load(_path, null);
            Assert.AreEqual((0, 0), (s.Width, s.Height), "too small a window: the desktop's");
            Assert.AreEqual(144, s.FpsCap, "the nearest cap offered");
            Assert.AreEqual(Level.High, s.Quality);
            Assert.AreEqual((1f, 0f, 0.5f), (s.Master, s.Music, s.Effects));
            Assert.AreEqual("tr", s.Lang);
            CollectionAssert.AreEqual(new[] { "a:1", "b:2", "c:3" }, s.Recent, "three at most, none empty");
            File.WriteAllText(_path, "{\"FpsCap\":59,\"Quality\":-2}");
            s = GameSettings.Load(_path, null);
            Assert.AreEqual((60, Level.Low), (s.FpsCap, s.Quality));
        }

        [Test] public void TheOldPlayerPrefsAreMovedOverOnce()
        {
            var s = GameSettings.Load(_path, Old(new() { ["eg.name"] = "Enes_01", ["eg.shake"] = "0", ["eg.recent"] = "10.0.0.5:7770;10.0.0.9:7771" }));
            Assert.AreEqual("Enes_01", s.PlayerName);
            Assert.IsFalse(s.ScreenShake);
            CollectionAssert.AreEqual(new[] { "10.0.0.5:7770", "10.0.0.9:7771" }, s.Recent);
            Assert.IsTrue(File.Exists(_path), "written at once");
            var again = GameSettings.Load(_path, Old(new() { ["eg.name"] = "Baska_2", ["eg.shake"] = "1" }));
            Assert.AreEqual(("Enes_01", false), (again.PlayerName, again.ScreenShake), "once: after that the file is what counts");
        }

        /// T87 (AC-U13, SPEC-v4 B14): the network layer (F3) is off until the player turns it on, on a first start too.
        [Test] public void TheNetworkLayerIsOffUntilTurnedOn()
        {
            Assert.IsFalse(new GameSettings().NetOverlay);
            Assert.IsFalse(GameSettings.Load(_path, null).NetOverlay, "a first start: no file yet");
        }

        [Test] public void AFirstStartWithNothingGetsANameOfItsOwnAndKeepsIt()
        {
            var s = GameSettings.Load(_path, Old(new()));
            StringAssert.IsMatch(@"\Aoyuncu\d{4}\z", s.PlayerName);
            Assert.AreEqual(s.PlayerName, GameSettings.Load(_path, null).PlayerName);
        }

        [Test] public void TheWindowIsTheDesktopsUntilOneIsChosenAndAlwaysFitsTheScreen()
        {
            var s = new GameSettings();
            Assert.AreEqual((2560, 1440, FullScreenMode.FullScreenWindow), s.Window(2560, 1440), "first start: the desktop, in a full-screen window");
            s.Width = 1280; s.Height = 720; s.Windowed = true;
            Assert.AreEqual((1280, 720, FullScreenMode.Windowed), s.Window(2560, 1440));
            s.Width = 3840; s.Height = 2160;
            Assert.AreEqual((1920, 1080, FullScreenMode.Windowed), s.Window(1920, 1200), "chosen on a bigger screen: scaled down to fit, same shape");
        }

        [Test] public void TheFrameRateIsVSyncOrACapOrFree()
        {
            var s = new GameSettings { VSync = false, FpsCap = 144 };
            Assert.AreEqual((0, 144), s.FrameRate());
            s.FpsCap = 0;
            Assert.AreEqual((0, -1), s.FrameRate(), "no cap");
            s.VSync = true;
            Assert.AreEqual((1, -1), s.FrameRate(), "the screen sets the pace");
        }

        [Test] public void LowerQualityTurnsThingsDownStepByStep()
        {
            var (low, mid, high) = (GameSettings.Preset(Level.Low), GameSettings.Preset(Level.Medium), GameSettings.Preset(Level.High));
            Assert.That(low.shadowDistance <= mid.shadowDistance && mid.shadowDistance <= high.shadowDistance, "shadows");
            Assert.That(low.shadowResolution <= mid.shadowResolution && mid.shadowResolution <= high.shadowResolution, "shadow map");
            Assert.That(low.renderScale <= mid.renderScale && mid.renderScale <= high.renderScale, "render scale");
            Assert.That(low.aa <= mid.aa && mid.aa <= high.aa, "anti-aliasing");
            Assert.That((!low.ao || mid.ao) && (!mid.ao || high.ao), "ambient occlusion");
            Assert.AreEqual((0f, false, 0), (low.shadowDistance, low.post, low.aa), "low: no shadows, no post-processing, no anti-aliasing");
            Assert.AreEqual((false, false), (low.ao, low.post), "T58: low draws no ambient occlusion and no bloom (no post-processing at all)");
            Assert.Less(low.renderScale, 1f);
            Assert.AreEqual((60f, 2048, 1f, true, 2, true), high, "high: the render asset (one shadow cascade, T58), SMAA, ambient occlusion");
        }

        /// T58: at Medium and High the shadows reach every ground point in view at full strength. URP fades the sun's shadow
        /// over the last `cascadeBorder` of the shadow distance, counted from the camera, and the game camera stands 40 m
        /// back: the top corners of a 21:9 screen are 53 m away (T40's 50 m faded the top of the screen, Medium's 35 m drew
        /// next to none). One cascade: the whole view is 33-53 m away, nearer cascades would only cover the air.
        [Test] public void ShadowsReachTheWholeView()
        {
            var asset = UnityEditor.AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/PC_RPAsset.asset");
            var cam = CameraRig.Create();
            try
            {
                cam.aspect = 21f / 9f;   // the widest screen in common use
                float far = 0f;
                foreach (var corner in new[] { new Vector3(0f, 0f), new Vector3(1f, 0f), new Vector3(0f, 1f), new Vector3(1f, 1f) })
                {
                    var ray = cam.ViewportPointToRay(corner);
                    far = Mathf.Max(far, Vector3.Distance(cam.transform.position, ray.GetPoint(-ray.origin.y / ray.direction.y)));
                }
                Assert.Greater(far, 50f, "the measure itself: the top corners lie past T40's shadow distance");
                foreach (var level in new[] { Level.Medium, Level.High })
                    Assert.GreaterOrEqual(GameSettings.Preset(level).shadowDistance * (1f - asset.cascadeBorder), far, $"{level}: the shadows fade only past the farthest ground in view");
                Assert.AreEqual(1, asset.shadowCascadeCount);
            }
            finally { UnityEngine.Object.DestroyImmediate(cam.gameObject); }
        }

        /// T58: without ambient occlusion (Medium, Low) the camera draws with PC_RPAsset's second renderer, the first one less
        /// its SSAO. Turning the feature off at run time would not do: a build keeps no SSAO-off shader variants while every
        /// renderer has SSAO (URP's ShaderBuildPreprocessor).
        [Test] public void WithoutAmbientOcclusionTheCameraDrawsTheSameRendererLessItsSsao()
        {
            var asset = UnityEditor.AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/PC_RPAsset.asset");
            Assert.AreEqual(2, asset.rendererDataList.Length, "0: with SSAO (High), 1: without (GameSettings.Apply picks by index)");
            var full = (UniversalRendererData)asset.rendererDataList[0];
            var lite = (UniversalRendererData)asset.rendererDataList[1];
            Assert.IsTrue(full.rendererFeatures.Exists(f => f is ScreenSpaceAmbientOcclusion && f.isActive), "High: SSAO");
            Assert.IsEmpty(lite.rendererFeatures, "Medium, Low: no SSAO, nor anything else");
            Assert.AreEqual((full.renderingMode, full.depthPrimingMode, full.copyDepthMode, full.postProcessData, full.opaqueLayerMask.value, full.transparentLayerMask.value, full.useNativeRenderPass, full.intermediateTextureMode, full.shadowTransparentReceive),
                            (lite.renderingMode, lite.depthPrimingMode, lite.copyDepthMode, lite.postProcessData, lite.opaqueLayerMask.value, lite.transparentLayerMask.value, lite.useNativeRenderPass, lite.intermediateTextureMode, lite.shadowTransparentReceive),
                            "otherwise the same renderer");
        }

        [Test] public void SoundGoesQuietOutOfFocusOnlyWhenAsked()
        {
            var s = new GameSettings { Master = 0.6f, MuteUnfocused = true };
            Assert.AreEqual((0.6f, 0f), (s.Listener(true), s.Listener(false)));
            s.MuteUnfocused = false;
            Assert.AreEqual(0.6f, s.Listener(false));
        }

        /// T42: the keys. What is bound is saved and comes back; a binding that cannot be read (an unknown key, an unknown
        /// action, a missing one) falls back to its default; the defaults are the keys the game always had.
        [Test] public void TheKeysAreSavedAndComeBack()
        {
            var s = GameSettings.Load(_path, null);
            Assert.AreEqual(UnityEngine.InputSystem.Key.Space, s.Controls[Act.Dash], "the defaults: the keys the game always had");
            Assert.AreEqual((UnityEngine.InputSystem.Key.W, UnityEngine.InputSystem.Key.E, UnityEngine.InputSystem.Key.Escape), (s.Controls[Act.Up], s.Controls[Act.SpellE], s.Controls[Act.Pause]));
            s.Bind(Act.Dash, UnityEngine.InputSystem.Key.LeftShift);
            s.Save();
            Assert.AreEqual(UnityEngine.InputSystem.Key.LeftShift, GameSettings.Load(_path, null).Controls[Act.Dash]);
            File.WriteAllText(_path, "{\"Keys\":[{\"Action\":\"Dash\",\"Key\":\"NoSuchKey\"},{\"Action\":\"Fly\",\"Key\":\"Q\"},{\"Action\":\"Stats\",\"Key\":\"K\"}]}");
            var odd = GameSettings.Load(_path, null);
            Assert.AreEqual((UnityEngine.InputSystem.Key.Space, UnityEngine.InputSystem.Key.K, UnityEngine.InputSystem.Key.R),
                (odd.Controls[Act.Dash], odd.Controls[Act.Stats], odd.Controls[Act.SpellR]), "unreadable and missing ones: their defaults");
            Assert.AreEqual(Enum.GetValues(typeof(Act)).Length, odd.Keys.Length, "every action once");
        }

        /// Two actions on one key get in each other's way, but the interact key may be a spell slot's: next to a chest the
        /// chest comes first (it always has: E).
        [Test] public void TwoActionsOnOneKeyAreAConflictButInteractMayShareASpellsKey()
        {
            var s = new GameSettings();
            CollectionAssert.IsEmpty(s.Controls.Conflicts(), "the defaults: E is the spell and the chest");
            s.Bind(Act.Dash, UnityEngine.InputSystem.Key.E);
            CollectionAssert.AreEquivalent(new[] { (Act.Dash, Act.Interact), (Act.Dash, Act.SpellE) }, s.Controls.Conflicts());
            s.Bind(Act.Interact, UnityEngine.InputSystem.Key.R);
            CollectionAssert.AreEquivalent(new[] { (Act.Dash, Act.SpellE) }, s.Controls.Conflicts());
        }

        /// The dev step `-keys set:Field=value` (KeyScript), which the settings scenario changes them with while the game runs.
        [Test] public void ASettingIsSetByNameAndPulledIn()
        {
            var s = new GameSettings();
            s.Set("Quality", "0");
            s.Set("Lang", "en");
            s.Set("Windowed", "true");
            s.Set("Master", "5");
            s.Set("NoSuchField", "1");
            Assert.AreEqual((Level.Low, "en", true, 1f), (s.Quality, s.Lang, s.Windowed, s.Master));
            // One half of a size at a time (found by the settings scenario: the first half was thrown away while the other was 0).
            s.Set("Width", "1280");
            s.Set("Height", "720");
            Assert.AreEqual((1280, 720), (s.Width, s.Height));
        }
    }
}
