using EG.Core;
using EG.Net;
using UnityEngine;

namespace EG.Client
{
    /// What the music plays: the menu, each biome's level, the boss, the end of a battle.
    public enum MusicState { Menu, Highland, Forest, Desert, Tundra, Volcano, Boss, Victory, Defeat }

    /// T71 (AC-S1, AC-S2, AC-S3): the game's sound. Two groups under the master (AudioListener.volume, GameSettings.Master):
    /// music and effects, each its settings slider. Sounds and tracks are files under Resources/Audio (T72, T73); a missing
    /// one is silence. (No AudioMixer asset: one cannot be authored from an editor script with Unity's public API; the two
    /// groups' levels do the same here.)
    public static class Audio
    {
        public enum Group { Music, Effects }
        public const float CrossfadeTime = 1.5f;
        /// The settings' sliders (GameSettings.ApplyAudio), 0..1.
        public static float MusicVolume = 0.8f, EffectsVolume = 1f;

        /// A sound's level in its group: at 0 the group is silent.
        public static float Level(Group g, float level) => level * (g == Group.Music ? MusicVolume : EffectsVolume);

        /// The music for the game's state: the menu out of a game and in its lobby; a level's biome while it is walked; the
        /// boss once its arena is sealed (the v1 arena: from the start); victory or defeat on the results.
        public static MusicState MusicFor(bool inGame, MatchState state, string biome, bool arena, Outcome result)
        {
            if (!inGame) return MusicState.Menu;
            if (state == MatchState.Results) return result == Outcome.Victory ? MusicState.Victory : MusicState.Defeat;
            if (state != MatchState.Countdown && state != MatchState.InBattle) return MusicState.Menu;
            if (arena || biome == null) return MusicState.Boss;
            return System.Enum.TryParse(biome, out MusicState s) ? s : MusicState.Boss;
        }

        /// The track's file under Resources/Audio/Music.
        public static string TrackOf(MusicState s) => s.ToString().ToLowerInvariant();

        /// T72: a track loops, but for the results' two: pieces with an ending, played once.
        public static bool Loops(MusicState s) => s != MusicState.Victory && s != MusicState.Defeat;

        /// The outgoing and incoming tracks' levels `elapsed` seconds into a change.
        public static (float from, float to) Crossfade(float elapsed)
        {
            float k = Mathf.Clamp01(elapsed / CrossfadeTime);
            return (1f - k, k);
        }

        public static AudioClip Clip(string dir, string key) => Resources.Load<AudioClip>($"Audio/{dir}/{key}");
    }

    /// Plays the music the game's state asks for (GameUi sets Want each frame), crossfading over 1.5 s between two sources.
    public sealed class MusicPlayer : MonoBehaviour
    {
        AudioSource _from, _to;
        MusicState? _playing;
        float _since = Audio.CrossfadeTime;

        void Awake()
        {
            _from = gameObject.AddComponent<AudioSource>();
            _to = gameObject.AddComponent<AudioSource>();
            foreach (var s in new[] { _from, _to }) { s.playOnAwake = false; s.spatialBlend = 0f; }
        }

        public void Want(MusicState state)
        {
            if (_playing == state) return;
            _playing = state;
            (_from, _to) = (_to, _from);
            _to.clip = Audio.Clip("Music", Audio.TrackOf(state));   // a track with no file is silence
            _to.loop = Audio.Loops(state);
            if (_to.clip != null) _to.Play(); else _to.Stop();
            EventLog.Begin("music", 0).Add("track", Audio.TrackOf(state)).Add("file", _to.clip != null).Add("loop", _to.loop).End();
            _since = 0f;
        }

        void Update()
        {
            _since += Time.unscaledDeltaTime;
            var (from, to) = Audio.Crossfade(_since);
            _from.volume = Audio.Level(Audio.Group.Music, from);
            _to.volume = Audio.Level(Audio.Group.Music, to);
            if (from <= 0f && _from.isPlaying) _from.Stop();
        }
    }
}
