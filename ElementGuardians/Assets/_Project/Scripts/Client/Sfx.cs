using System.Collections.Generic;
using EG.Core;
using EG.Net;
using UnityEngine;

namespace EG.Client
{
    /// Sound effects (T71): an event's sound from the table, played from its file under Resources/Audio/Sfx/<key> (T73: ArtSource/audio/make_sfx.py), its
    /// level and pitch wandering a little from one play to the next. A sound with no file yet is silent. The tones the game
    /// once synthesised in code are gone: they sounded bad (the user, 2026-11-28).
    public static class Sfx
    {
        /// Every sound, by key: its level (before the effects slider) and how far its pitch wanders (±). The effects stay well
        /// under the music, the frequent ones most (the user, 2026-11-30: "çok sesli olmasın, rahatsız edebilir").
        public static readonly Dictionary<string, (float level, float pitch)> Table = new()
        {
            ["cast_fire"] = (0.22f, 0.08f), ["cast_water"] = (0.22f, 0.08f), ["cast_earth"] = (0.22f, 0.08f), ["cast_air"] = (0.22f, 0.08f),
            ["clash"] = (0.3f, 0.06f), ["dash"] = (0.15f, 0.1f), ["hit_enemy"] = (0.2f, 0.12f), ["hit_player"] = (0.25f, 0.08f),
            ["telegraph"] = (0.3f, 0.03f), ["boss_attack"] = (0.32f, 0.05f), ["phase"] = (0.4f, 0.02f), ["death"] = (0.3f, 0.08f),
            ["victory"] = (0.35f, 0.01f), ["defeat"] = (0.35f, 0.01f), ["level_up"] = (0.35f, 0.02f), ["chest"] = (0.35f, 0.04f),
            ["break"] = (0.3f, 0.1f), ["revive"] = (0.35f, 0.03f), ["ui"] = (0.15f, 0.04f), ["buy"] = (0.35f, 0.04f), ["equip"] = (0.3f, 0.06f),
        };

        static readonly Dictionary<string, AudioClip> Clips = new();
        static readonly AudioSource[] Sources = new AudioSource[8];
        static int _next;
        static float _lastDamage;

        /// The sound an event makes (a cast: its element's), or null.
        public static string KeyOf(in NetEvent e, Element element) => e.Kind switch
        {
            EvType.Cast => element switch { Element.Fire => "cast_fire", Element.Water => "cast_water", Element.Earth => "cast_earth", _ => "cast_air" },
            EvType.Clash => "clash",
            EvType.Dash => "dash",
            EvType.Damage => Actor.IsEnemy(e.A) ? "hit_enemy" : "hit_player",
            EvType.BossAttack when e.Code == (byte)AttackStage.Telegraph => "telegraph",
            EvType.BossAttack when e.Code == (byte)AttackStage.Active => "boss_attack",
            EvType.Phase => "phase",
            EvType.Death => "death",
            EvType.Result => e.Code == (byte)Outcome.Victory ? "victory" : "defeat",
            EvType.LevelUp => "level_up",
            EvType.ChestOpened => "chest",
            EvType.PropBroken => "break",
            EvType.Revive => "revive",
            _ => null,
        };

        public static void Play(in NetEvent e)
        {
            if (e.Kind == EvType.Damage) { if (Time.time - _lastDamage < 0.12f) return; _lastDamage = Time.time; }
            var key = KeyOf(e, e.Kind == EvType.Cast ? ClientApp.Instance?.World?.Content.Spell(e.Def)?.Element ?? Element.Air : Element.None);
            if (key != null) Shot(key);
        }

        /// The own cast's sound, played at the press (T77): the server's event for it then stays silent.
        public static void Cast(Element element) => Shot(KeyOf(new NetEvent { Type = (byte)EvType.Cast }, element));
        public static void Ui() => Shot("ui");
        public static void Buy() => Shot("buy");
        public static void Equip() => Shot("equip");

        static void Shot(string key)
        {
            if (!Clips.TryGetValue(key, out var clip))
            {
                Clips[key] = clip = Audio.Clip("Sfx", key);
                EventLog.Begin("sfx", 0).Add("key", key).Add("file", clip != null).End();   // once per sound: the runs see it
            }
            if (clip == null) return;
            var (level, wander) = Table[key];
            var source = Source();
            source.pitch = 1f + Random.Range(-wander, wander);
            source.PlayOneShot(clip, Audio.Level(Audio.Group.Effects, level * (1f + Random.Range(-wander, wander) * 0.5f)));
        }

        /// One of a few sources in turn, so each play keeps its own pitch.
        static AudioSource Source()
        {
            _next = (_next + 1) % Sources.Length;
            if (Sources[_next] != null) return Sources[_next];
            var go = new GameObject("Sfx");
            Object.DontDestroyOnLoad(go);
            var s = Sources[_next] = go.AddComponent<AudioSource>();
            s.spatialBlend = 0f;
            return s;
        }
    }
}
