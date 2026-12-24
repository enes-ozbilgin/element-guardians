using System.Linq;
using EG.Client;
using EG.Core;
using EG.Net;
using NUnit.Framework;

namespace EG.Tests
{
    /// T71 (AC-S1, AC-S2, AC-S3): the game's sound. Every event that sounds has its sound in the table (v2's, the market's,
    /// the inventory's, a level gained), each with its level and how far its pitch wanders; every state of the game has its
    /// music track, crossfaded over 1.5 s; a group's slider at 0 silences that group entirely, and only it. The synthesised
    /// tones are gone (they sounded bad, 2026-11-28): sounds play from files (T72, T73) or not at all.
    public class AudioTests
    {
        static NetEvent Ev(EvType kind, int a = 0, byte code = 0) => new() { Type = (byte)kind, A = a, Code = code };

        [Test] public void EveryEventThatSoundsHasItsSound()
        {
            var keys = new[]
            {
                Sfx.KeyOf(Ev(EvType.Cast), Element.Fire), Sfx.KeyOf(Ev(EvType.Cast), Element.Water), Sfx.KeyOf(Ev(EvType.Cast), Element.Earth),
                Sfx.KeyOf(Ev(EvType.Cast), Element.Air), Sfx.KeyOf(Ev(EvType.Clash), Element.None), Sfx.KeyOf(Ev(EvType.Dash), Element.None),
                Sfx.KeyOf(Ev(EvType.Damage, a: Actor.Boss), Element.None), Sfx.KeyOf(Ev(EvType.Damage, a: 0), Element.None),
                Sfx.KeyOf(Ev(EvType.BossAttack, code: (byte)AttackStage.Telegraph), Element.None),
                Sfx.KeyOf(Ev(EvType.BossAttack, code: (byte)AttackStage.Active), Element.None),
                Sfx.KeyOf(Ev(EvType.Phase), Element.None), Sfx.KeyOf(Ev(EvType.Death), Element.None),
                Sfx.KeyOf(Ev(EvType.Result, code: (byte)Outcome.Victory), Element.None), Sfx.KeyOf(Ev(EvType.Result, code: (byte)Outcome.Defeat), Element.None),
                Sfx.KeyOf(Ev(EvType.LevelUp), Element.None), Sfx.KeyOf(Ev(EvType.ChestOpened), Element.None),
                Sfx.KeyOf(Ev(EvType.PropBroken), Element.None), Sfx.KeyOf(Ev(EvType.Revive), Element.None),
            };
            foreach (var k in keys) Assert.IsTrue(k != null && Sfx.Table.ContainsKey(k), $"'{k}' in the table");
            Assert.AreEqual(4, keys.Take(4).Distinct().Count(), "each element casts its own sound");
            foreach (var k in new[] { "ui", "buy", "equip" }) Assert.IsTrue(Sfx.Table.ContainsKey(k), $"{k}: the menus, the market, the inventory");
            foreach (var (key, (level, pitch)) in Sfx.Table.Select(p => (p.Key, p.Value)))
            {
                Assert.That(level, Is.InRange(0.05f, 1f), key);
                Assert.That(pitch, Is.InRange(0.01f, 0.2f), $"{key}: its pitch wanders a little");
            }
            Assert.IsNull(Sfx.KeyOf(Ev(EvType.ProjSpawn), Element.Fire), "not every event sounds");
        }

        [TestCase(false, MatchState.InBattle, "Forest", false, Outcome.None, MusicState.Menu)]
        [TestCase(true, MatchState.Lobby, null, false, Outcome.None, MusicState.Menu)]
        [TestCase(true, MatchState.InBattle, "Forest", false, Outcome.None, MusicState.Forest)]
        [TestCase(true, MatchState.Countdown, "Volcano", false, Outcome.None, MusicState.Volcano)]
        [TestCase(true, MatchState.InBattle, "Forest", true, Outcome.None, MusicState.Boss)]
        [TestCase(true, MatchState.InBattle, null, false, Outcome.None, MusicState.Boss)]   // the v1 arena: a boss from the start
        [TestCase(true, MatchState.Results, "Desert", true, Outcome.Victory, MusicState.Victory)]
        [TestCase(true, MatchState.Results, "Desert", true, Outcome.Defeat, MusicState.Defeat)]
        public void EachStateOfTheGameHasItsMusic(bool inGame, MatchState state, string biome, bool arena, Outcome result, MusicState want)
            => Assert.AreEqual(want, Audio.MusicFor(inGame, state, biome, arena, result));

        [Test] public void EveryTrackIsNamedAndTheyCrossfadeOverASecondAndAHalf()
        {
            var states = System.Enum.GetValues(typeof(MusicState)).Cast<MusicState>().ToList();
            Assert.AreEqual(9, states.Count, "the menu, five biomes, the boss, victory, defeat");
            Assert.AreEqual(states.Count, states.Select(Audio.TrackOf).Where(t => !string.IsNullOrEmpty(t)).Distinct().Count(), "a track each");
            Assert.AreEqual((1f, 0f), Audio.Crossfade(0f));
            Assert.AreEqual((0.5f, 0.5f), Audio.Crossfade(0.75f));
            Assert.AreEqual((0f, 1f), Audio.Crossfade(1.5f));
        }

        /// T72 (AC-S1): every state's track is there (Resources/Audio/Music, made by ArtSource/audio/make_music.py), stereo at
        /// 44.1 kHz. The menu's, the levels' and the boss's loop; the results' two are pieces with an ending and play once.
        [Test] public void EveryStateHasItsTrackAndOnlyTheResultsPlayOnce()
        {
            foreach (MusicState s in System.Enum.GetValues(typeof(MusicState)))
            {
                var clip = Audio.Clip("Music", Audio.TrackOf(s));
                Assert.IsNotNull(clip, $"{s}: Resources/Audio/Music/{Audio.TrackOf(s)}");
                Assert.AreEqual((2, 44100), (clip.channels, clip.frequency), s.ToString());
                Assert.Greater(clip.length, 25f, $"{s}: a track, not a jingle");
                Assert.AreEqual(s != MusicState.Victory && s != MusicState.Defeat, Audio.Loops(s), $"{s} loops");
            }
        }

        /// T72: the music streams from disk as Vorbis at its own sample rate (decoded into memory, the nine tracks would take
        /// some 150 MB). Scripts/Editor/AudioImport.cs sets it on every import.
        [Test] public void TheMusicStreamsAsVorbis()
        {
            var paths = UnityEditor.AssetDatabase.FindAssets("t:AudioClip", new[] { "Assets/_Project/Resources/Audio/Music" })
                .Select(UnityEditor.AssetDatabase.GUIDToAssetPath).ToList();
            Assert.AreEqual(9, paths.Count, "a track for each state");
            foreach (var p in paths)
            {
                var s = ((UnityEditor.AudioImporter)UnityEditor.AssetImporter.GetAtPath(p)).defaultSampleSettings;
                Assert.AreEqual(UnityEngine.AudioClipLoadType.Streaming, s.loadType, p);
                Assert.AreEqual(UnityEngine.AudioCompressionFormat.Vorbis, s.compressionFormat, p);
                Assert.AreEqual(UnityEditor.AudioSampleRateSetting.PreserveSampleRate, s.sampleRateSetting, p);
            }
        }

        /// T73 (AC-S3): every sound in Sfx.Table has its file (Resources/Audio/Sfx, made by ArtSource/audio/make_sfx.py): mono at
        /// 44.1 kHz, at most 2 s, a cast at most 0.9 s (heard several times a second). Short and played often, they are
        /// decoded into memory on load rather than streamed (Scripts/Editor/AudioImport.cs).
        [Test] public void EverySoundHasItsShortMonoFileDecodedOnLoad()
        {
            foreach (var key in Sfx.Table.Keys)
            {
                var clip = Audio.Clip("Sfx", key);
                Assert.IsNotNull(clip, $"Resources/Audio/Sfx/{key}");
                Assert.AreEqual((1, 44100), (clip.channels, clip.frequency), key);
                Assert.That(clip.length, Is.InRange(0.05f, (key.StartsWith("cast_") ? 0.9f : 2f) + 0.01f), key);
                var path = UnityEditor.AssetDatabase.GetAssetPath(clip);
                var s = ((UnityEditor.AudioImporter)UnityEditor.AssetImporter.GetAtPath(path)).defaultSampleSettings;
                Assert.AreEqual(UnityEngine.AudioClipLoadType.DecompressOnLoad, s.loadType, path);
                Assert.AreEqual(UnityEngine.AudioCompressionFormat.Vorbis, s.compressionFormat, path);
            }
            var files = UnityEditor.AssetDatabase.FindAssets("t:AudioClip", new[] { "Assets/_Project/Resources/Audio/Sfx" });
            Assert.AreEqual(Sfx.Table.Count, files.Length, "a file for each sound, and no other");
        }

        /// T73, our listening (2026-11-30): the effects must not be loud enough to tire. Every file's loudest moment is
        /// about as loud as the music's average (make_sfx.py, make_music.py), so the table plays each effect at most at 0.4
        /// (-8 dB) and the ones heard several times a second (casts, hits, the dash, the menus' clicks) at most at 0.25 (-12 dB).
        [Test] public void TheEffectsSitUnderTheMusic()
        {
            var often = new[] { "cast_fire", "cast_water", "cast_earth", "cast_air", "hit_enemy", "hit_player", "dash", "ui" };
            foreach (var (key, (level, _)) in Sfx.Table.Select(p => (p.Key, p.Value)))
                Assert.That(level, Is.AtMost(often.Contains(key) ? 0.25f : 0.4f), key);
        }

        [Test] public void ASliderAtZeroSilencesItsGroupAndOnlyIt()
        {
            var (music, effects) = (Audio.MusicVolume, Audio.EffectsVolume);
            try
            {
                (Audio.MusicVolume, Audio.EffectsVolume) = (0f, 1f);
                Assert.AreEqual(0f, Audio.Level(Audio.Group.Music, 1f), "music silent");
                Assert.AreEqual(0.7f, Audio.Level(Audio.Group.Effects, 0.7f), 1e-5f, "effects as they were");
                (Audio.MusicVolume, Audio.EffectsVolume) = (1f, 0f);
                Assert.AreEqual(0f, Audio.Level(Audio.Group.Effects, 1f), "effects silent");
                Assert.AreEqual(1f, Audio.Level(Audio.Group.Music, 1f), "music as it was");
                var s = new GameSettings { Music = 0f, Effects = 0.4f };
                s.ApplyAudio();
                Assert.AreEqual((0f, 0.4f), (Audio.MusicVolume, Audio.EffectsVolume), "the settings' sliders drive the groups");
            }
            finally { (Audio.MusicVolume, Audio.EffectsVolume) = (music, effects); }
        }
    }
}
