using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using EG.AI;
using EG.Core;
using EG.Data;
using NUnit.Framework;

namespace EG.Tests
{
    /// T11 (AC-B3): whole levels replayed through the sim, hashed and held to the hashes today's code gave.
    /// The AI moves out of EG.Core (T12–T15) and onto behaviour trees (T16–T19); none of that may change a tick.
    /// Two runs a level: two LevelBots (walk, fight, then shoot the boss), and one LevelBot with an AllyBrain.
    /// A changed hash means behaviour changed: find out why before recording a new one (plan §6).
    public class GoldenReplayTests
    {
        public static readonly int[] Seeds = { 1, 2, 3 };
        public static readonly string[] Kinds = { "bots", "ally" };
        const int MaxTicks = 600 * SimConstants.TickRate;

        // Recorded 2026-11-17 at f346c85; bosses 1–4 (Highland–Tundra) re-recorded 2026-11-18 when they moved to the Bt tree (T19);
        // every ally run re-recorded 2026-11-18 when the AI player learned every pattern's danger (T21);
        // all 30 re-recorded 2026-11-21 when the affinity matrix and the NPC and boss elements shipped (T24),
        // and again when damage events began to mark strong and weak hits in Code (T25; same lengths and outcomes).
        // The six Volcano runs re-recorded 2026-11-24 when the Magma Titan moved from LinUCB to the trained model (T32).
        // The three Volcano ally runs again the same day, for the model retrained on T33's data (novices, scripted players).
        // All 30 re-recorded 2026-11-26 when the market house took the altar's place beside the path, with collision (T51):
        // the same outcomes but Desert/1/bots (now a victory) and Volcano/1/ally (now a defeat, the boss at 8 %); AC-B6 20/20.
        // All 30 re-recorded 2026-11-27 (T57): ContentDataTests' hash check had left the Fire bolt (101) a point stronger for
        // every later test, so the hashes above were of a game with that bolt (TheHashCheckLeavesTheAssetsAsItFoundThem);
        // the Highland's six also for its detail layers (mid decor with collision along the corridor's edges). The same
        // outcomes but Desert/1/bots (a defeat again, the boss at 15 %); AC-B6 20/20.
        // The three Volcano ally runs re-recorded 2026-11-28 for the Volcano's detail layers (T68: its mid decor collides, 13
        // circles and 7 walls more, nothing else in its map changed): the same lengths and outcomes, the bots' runs unchanged.
        // All 30 re-recorded 2026-12-07 (T91): an encounter's group appears when a player comes within the map's SpawnDistance
        // (26 m) of its centre, no longer 8 m, and waits off screen. Desert/1/bots and Volcano/1–2/ally became victories;
        // the other outcomes stayed. Each NPC woke when a player came within its own Aggro range (until T92).
        // All 30 re-recorded 2026-12-07 (T92): an NPC that finds a target wakes the untargeted NPCs of its encounter onto it,
        // and one hurt from beyond its Aggro turns on its attacker. Volcano/3/ally became a victory, the other outcomes stayed;
        // the ally runs of Tundra and Volcano take 58–98 s longer (whole groups fight at once).
        // All 30 re-recorded 2026-12-08 (T97): a melee NPC's swing and a charger's charge land on the strike its windup locked
        // (a melee NPC lunges 1.5 m as it swings), and the AI player reads that strike as a danger. Volcano/2–3/ally became
        // defeats (the boss at 8 % and 0.6 %), the other outcomes stayed; the two LevelBots, who do not dodge, fall 8–72 s
        // sooner on the Forest, Tundra and Volcano, and the Tundra ally runs end 33–41 s sooner. AC-B6 20/20.
        // All 30 re-recorded 2026-12-10 (T99): a swing's and a charge's windup and a boss's own area attack's telegraph take
        // the time the ground they mark gives (SPEC-v4 §5.2): a Brute 0.45 s, an elite 0.48 s, a Ram 0.55 s (from 0.6, 0.6,
        // 0.8), the bosses' circles, spike lines, clusters and wind cone 0.93–1.39 s. Volcano/2/ally became a victory, the
        // other outcomes stayed; the Tundra's two LevelBots, who do not dodge, now fall to its Rams' quicker charges on the
        // walk (61 s, the arena never sealed; with the Rams at 0.8 s they reach it), and Forest/1/bots lasts 24 s longer.
        // Forest/1–3/ally re-recorded 2026-12-10 (T101): a move that heals or shields the boss waits 10 s between two uses
        // (the Root Guardian's saplings and grove call, the Sun Sphinx's burrow). The outcomes stayed (600 s, the boss at
        // full); in the Desert's runs the Sphinx never picked a burrow the cooldown rules out, and the other bosses decide as before (AC-BK4).
        // The six Volcano runs re-recorded 2026-12-10 (T102): the Magma Titan walks between its attacks (2.5 m/s toward the
        // living player with the most threat, stopping 5 m from it). Volcano/1–2/ally became defeats (the boss at 7 % and 9 %)
        // and the three ally runs end 82–139 s sooner; the bots' runs still fall at 82 s. The other bosses keep their place
        // and their 24 runs are unchanged.
        // 27 re-recorded 2026-12-10 (T103): a boss attack's event now says where the boss stands (F1, F2), for the clients
        // to draw its marks from. Only the events' content changed: every outcome, time and hit point is as before, and the
        // Tundra's three bots runs, which never reach the boss, keep their hashes.
        // The three Volcano ally runs re-recorded 2026-12-10 (T106): the Magma Titan's model retrained on the walking boss
        // (the same command, features, network, arms, reward and loss). The outcomes stayed (defeats, the boss at 13 %, 12 %
        // and 11 %) and the runs last 10-34 s longer; the three bots runs keep their hashes.
        // 15 re-recorded 2026-12-12 (T112): the Root Guardian (1.5 m/s) and the Frost Giant (2 m/s) walk between their attacks
        // toward the player with the most threat, stopping 5 m from it, and the Sun Sphinx's burrow comes up 3 m from its
        // target, its burst marked there as it goes under. Desert/1-3/bots became defeats (the LevelBots, who never dodge,
        // stand in the burst; the boss at 47 %, 14 % and 18 %); the ally runs keep their outcomes (the Desert's and the
        // Tundra's victories, 8 s sooner to 19 s later; the Forest's 600 s, the boss within 9 HP of full) and the Forest's bots
        // fall 6-10 s sooner. The Tundra's three bots runs, which never reach the boss, and the Highland's and the Volcano's
        // twelve keep their hashes.
        static readonly Dictionary<string, ulong> Golden = new()
        {
            ["Highland/1/bots"] = 0x86DF8938B5DBE2ECUL,   // 80 s, Defeat
            ["Highland/1/ally"] = 0x77686D16983997CCUL,   // 133 s, Victory
            ["Highland/2/bots"] = 0x7C1013E646B70AB3UL,   // 92 s, Defeat
            ["Highland/2/ally"] = 0x2B28C7D89F3BAF8DUL,   // 130 s, Victory
            ["Highland/3/bots"] = 0x5572C1CB289F3E34UL,   // 92 s, Defeat
            ["Highland/3/ally"] = 0x71E935A5FA489895UL,   // 150 s, Victory
            ["Forest/1/bots"] = 0x4169CF454B52E0AAUL,   // 93 s, Defeat
            ["Forest/1/ally"] = 0xAFD62505AFE19CE1UL,   // 600 s, None
            ["Forest/2/bots"] = 0xD8346CB498AC233AUL,   // 82 s, Defeat
            ["Forest/2/ally"] = 0x6F91FACB05824795UL,   // 600 s, None
            ["Forest/3/bots"] = 0x8BB3B38978C868DDUL,   // 82 s, Defeat
            ["Forest/3/ally"] = 0x132D73D89800F006UL,   // 600 s, None
            ["Desert/1/bots"] = 0x6ABF37AC60182F97UL,   // 138 s, Defeat
            ["Desert/1/ally"] = 0xC52DEE64EE441773UL,   // 193 s, Victory
            ["Desert/2/bots"] = 0xE1A0E341DDB9C9BAUL,   // 149 s, Defeat
            ["Desert/2/ally"] = 0x66883B1A6C1082C1UL,   // 178 s, Victory
            ["Desert/3/bots"] = 0xF6F27302DA3FC895UL,   // 143 s, Defeat
            ["Desert/3/ally"] = 0x18C612943559D5CCUL,   // 181 s, Victory
            ["Tundra/1/bots"] = 0x6406FD66CC6D185CUL,   // 61 s, Defeat
            ["Tundra/1/ally"] = 0x7911996443857035UL,   // 286 s, Victory
            ["Tundra/2/bots"] = 0x703D8F1CE4DA9CEAUL,   // 61 s, Defeat
            ["Tundra/2/ally"] = 0x89D9AA31131F47F0UL,   // 309 s, Victory
            ["Tundra/3/bots"] = 0x5B8CACE2DD101089UL,   // 61 s, Defeat
            ["Tundra/3/ally"] = 0x9D71E9F13ED1EB2CUL,   // 290 s, Victory
            ["Volcano/1/bots"] = 0x8F55B873D7BBD679UL,   // 82 s, Defeat
            ["Volcano/1/ally"] = 0x2A185FFFE3B993A2UL,   // 250 s, Defeat
            ["Volcano/2/bots"] = 0xA0B5D16BC482436BUL,   // 82 s, Defeat
            ["Volcano/2/ally"] = 0xA79BA66FB098A80DUL,   // 254 s, Defeat
            ["Volcano/3/bots"] = 0x4A1185A6A641A1B4UL,   // 82 s, Defeat
            ["Volcano/3/ally"] = 0xC80D81F1094BBA11UL,   // 284 s, Defeat
        };

        [Test] public void ALevelPlaysOutAsRecorded([ValueSource(typeof(LevelMapTests), nameof(LevelMapTests.Biomes))] string biome,
                                                    [ValueSource(nameof(Seeds))] int seed, [ValueSource(nameof(Kinds))] string kind)
        {
            var first = Run(biome, seed, kind, out string summary);
            TestContext.WriteLine($"golden {biome}/{seed}/{kind} 0x{first:X16} {summary}");
            Assert.AreEqual(first, Run(biome, seed, kind, out _), "two runs, the same hash");
            Assert.IsTrue(Golden.TryGetValue($"{biome}/{seed}/{kind}", out var want), "not recorded");
            Assert.AreEqual(want, first, summary);
        }

        static ulong Run(string biome, int seed, string kind, out string summary)
        {
            var c = ContentRegistry.Load().Build();
            var map = LevelMapTests.Map(biome);
            var sim = new CombatSim(c, new[] { Element.Fire, Element.Water }, seed, 100,
                                    characters: new[] { LevelBotTests.Arrived(c, biome), LevelBotTests.Arrived(c, biome) }, map: map);
            var bots = sim.Players.Select(_ => new LevelBot(map, c.Player.Radius)).ToArray();
            var ally = kind == "ally" ? new AllyBrain(1) : null;
            var presses = new byte[bots.Length];
            var h = new Fnv();
            int t = 0;
            for (; t < MaxTicks && sim.Outcome == Outcome.None; t++)
            {
                LevelBotTests.Drive(sim, bots[0], 0, t, presses);
                if (ally != null) sim.SetInput(1, ally.Think(sim)); else LevelBotTests.Drive(sim, bots[1], 1, t, presses);
                sim.Step();
                foreach (var e in sim.Events)
                {
                    h.Add((int)e.Type); h.Add(e.Tick); h.Add(e.A); h.Add(e.B); h.Add(e.Id); h.Add(e.Id2); h.Add(e.Def);
                    h.Add(e.P); h.Add(e.V); h.Add(e.F1); h.Add(e.F2); h.Add(e.T1); h.Add(e.T2); h.Add(e.Code);
                }
            }
            h.Add(sim.Tick); h.Add((int)sim.Outcome); h.Add(sim.CheckpointsReached); h.Add(sim.BattleStarted ? 1 : 0);
            foreach (var p in sim.Players)
            {
                h.Add(p.Pos); h.Add(p.Hp); h.Add(p.Mana); h.Add(p.Alive ? 1 : 0); h.Add(p.DamageDealt); h.Add(p.HealingDone);
                h.Add(p.Character.Level); h.Add(p.Character.Xp); h.Add(p.Character.Gold);
            }
            foreach (var e in sim.Enemies) { h.Add(e.Id); h.Add(e.Pos); h.Add(e.Hp); h.Add(e.Phase); h.Add(e.Npc != null ? (int)e.Npc.State : -1); }
            foreach (var x in sim.Props) h.Add(x.Dead ? 1 : 0);
            foreach (var ch in sim.Chests) h.Add(ch.Opened ? 1 : 0);
            summary = $"{t / SimConstants.TickRate} s, {sim.Outcome}, battle={sim.BattleStarted}, boss {sim.Boss.Hp}/{sim.Boss.MaxHp}, hp {string.Join(",", sim.Players.Select(p => p.Hp))}";
            return h.Value;
        }

        /// FNV-1a over the bits of every value; floats by their bits, so a 1-ulp change shows.
        sealed class Fnv
        {
            public ulong Value = 14695981039346656037UL;
            public void Add(uint v) { for (int i = 0; i < 4; i++) { Value ^= (v >> (8 * i)) & 0xFF; Value *= 1099511628211UL; } }
            public void Add(int v) => Add((uint)v);
            public void Add(float v) => Add(BitConverter.SingleToInt32Bits(v));
            public void Add(Vector2 v) { Add(v.X); Add(v.Y); }
        }
    }
}
