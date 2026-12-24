using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using EG.AI;
using EG.AI.Learning;
using EG.Core;
using EG.Net;
using UnityEditor;
using UnityEngine;

namespace EG.EditorTools
{
    /// The final boss's training data (T29, AC-ML6, plan §3.8). Boss-only CampaignSim fights against the Magma Titan,
    /// which picks uniformly among the arms the fairness rules allow, so the rewards carry no selection bias. Every fight
    /// samples a play style (both players lead in it), an element pair and, for each player, who plays: the AI player (a
    /// behaviour tree, with a reaction time and whether it knows to hold fire into the boss's mirror and prism) or a
    /// scripted novice (ScriptedPlayer: circles and fires on timers, never steps out of danger, like the process bots);
    /// and whether the player brings a campaign profile. The beam style is held out of training whole (AC-ML4). A profile is what the same seat did in the previous fight of
    /// that style (zero without one, as for a player with no campaign behind them, and for the style's first fight).
    /// One JSON line per rewarded decision. The same seed writes the same file.
    /// Batch: -executeMethod EG.EditorTools.MlData.Generate -ml-seed 1 -ml-rows 100000 -ml-out ../Build/ML/data
    /// (Tools/ml/pipeline.py runs it).
    public static class MlData
    {
        public const string Boss = "boss.magma_titan";
        public const PlayStyle HeldOut = PlayStyle.Beam;
        /// Reaction times in ticks, the dodging skills a fight samples from: at once, as the 1 s telegraph ends, late.
        /// (Measured on the Magma Titan, level-1 pair, 40 s: up to 28 ticks no damage, 32: 62 damage, 36: wiped out.)
        public static readonly int[] Reactions = { 0, 30, 34 };
        static readonly Element[] Playable = { Element.Fire, Element.Water, Element.Earth, Element.Air };
        static readonly PlayStyle[] Styles = (PlayStyle[])Enum.GetValues(typeof(PlayStyle));

        /// One line of the file. Field names are the file's.
        [Serializable]
        public sealed class Row
        {
            public int seed, episode, decision, phase, arm;
            public float[] x; public bool[] mask; public float reward;
            public string style; public string[] elements; public int[] reaction; public bool heldout;
            public bool[] novice, profiled, scripted;
        }

        /// How one fight is played.
        public sealed class Episode
        {
            public int Index, SimSeed; public PlayStyle Style; public Element[] Elements; public int[] Reaction;
            public bool[] Novice, Profiled, Scripted;
            public float[] Orbit;
            public bool IsHeldOut => Style == HeldOut;
        }

        public static Episode Sample(int seed, int index)
        {
            var rng = new System.Random(unchecked(seed * 7919 + index * 104729));
            return new Episode
            {
                Index = index, SimSeed = rng.Next(1, int.MaxValue), Style = Styles[rng.Next(Styles.Length)],
                Elements = new[] { Playable[rng.Next(4)], Playable[rng.Next(4)] },
                Reaction = new[] { Reactions[rng.Next(Reactions.Length)], Reactions[rng.Next(Reactions.Length)] },
                Novice = new[] { rng.Next(2) == 0, rng.Next(2) == 0 },
                Profiled = new[] { rng.Next(2) == 0, rng.Next(2) == 0 },
                Scripted = new[] { rng.Next(2) == 0, rng.Next(2) == 0 },
                Orbit = new[] { (float)(rng.NextDouble() * 2 * Math.PI), (float)(rng.NextDouble() * 2 * Math.PI) },
            };
        }

        /// The Magma Titan's level.
        public static MapDef Arena(Content c) => new Campaign(c).Levels.First(m => c.BossOf(m.Boss).Key == Boss);

        /// Fights until at least `rows` lines are written; returns how many fights and lines it took.
        public static (int fights, int rows) Write(TextWriter w, int seed, int rows, float maxSeconds = 600f)
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            var map = Arena(c);
            c.BossOf(map.Boss).Policy = BossPolicy.Random;   // a copy: the asset stays as it is
            var last = new Dictionary<PlayStyle, float[][]>();
            int written = 0, e = 0;
            for (; written < rows; e++)
            {
                var ep = Sample(seed, e);
                last.TryGetValue(ep.Style, out var profile);
                var characters = new CharacterState[2]; var brains = new IPlayerBrain[2];
                for (int i = 0; i < 2; i++)
                {
                    characters[i] = CharacterState.Fresh(c);
                    if (ep.Profiled[i] && profile?[i] != null) characters[i].FoldProfile(profile[i]);
                    brains[i] = ep.Scripted[i] ? new ScriptedPlayer(i, ep.Style, ep.Orbit[i])
                        : new AllyBrain(i) { Leader = true, Style = ep.Style, ReactionTicks = ep.Reaction[i], FeedsCounters = ep.Novice[i] };
                }
                var r = CampaignSim.Boss(c, map, ep.Elements, ep.SimSeed, ep.Style, characters, maxSeconds, brains);
                last[ep.Style] = new[] { r.Sim.Brain.BattleBehaviour(0), r.Sim.Brain.BattleBehaviour(1) };
                for (int k = 0; k < r.Decisions.Count; k++, written++)
                {
                    var d = r.Decisions[k];
                    w.Write(JsonUtility.ToJson(new Row
                    {
                        seed = seed, episode = e, decision = k, phase = Phase(d.Features), arm = d.Arm,
                        x = d.Features, mask = d.Allowed, reward = d.Reward,
                        style = ep.Style.ToString(), elements = ep.Elements.Select(el => el.ToString()).ToArray(), reaction = ep.Reaction,
                        heldout = ep.IsHeldOut, novice = ep.Novice, profiled = ep.Profiled, scripted = ep.Scripted,
                    }));
                    w.Write('\n');
                }
            }
            return (e, written);
        }

        static int Phase(float[] x)
        {
            int at = Features.Players * Features.PerPlayer + 2;
            for (int p = 0; p < Features.Phases; p++) if (x[at + p] > 0.5f) return p + 1;
            return 1;
        }

        // ---------- T33/T34: the final boss on the arena test bed against the process bots' way of playing ----------

        /// The process scenarios (Tools/smoke.py ml-melee|ml-ranged|ml-switch|ml-heldout) in the bare sim.
        public enum Scenario { Melee, Ranged, Switch, Beam }
        /// SPEC-v3 §6.2: shares over each run's first 20 decisions; AC-ML3: 8 after the switch.
        public const int Window = 20, AfterSwitch = 8;
        public const int SwitchAfterTicks = 75 * SimConstants.TickRate;   // BotDriver's -bot-switch-after default
        public const ushort Quake = 1021;
        static readonly ushort[] FarCounters = { 1022, 1023, 1024 };   // vortex, mirror, prism
        static readonly Element[] EarthWater = { Element.Earth, Element.Water }, FireAir = { Element.Fire, Element.Air };
        /// The four ways the boss can pick (AC-ML5's sim-level comparison).
        public static readonly BossPolicy[] Methods = { BossPolicy.Model, BossPolicy.Bt, BossPolicy.LinUcb, BossPolicy.Random };

        public static bool IsFar(ushort a) => Array.IndexOf(FarCounters, a) >= 0;

        /// One trial: the boss's rewarded decisions in decision order and the damage both ways until the last one's reward.
        public sealed class Trial
        {
            public readonly List<(uint tick, ushort attack, float reward)> Decisions = new();
            public uint SwitchTick = uint.MaxValue;
            public int Matches;
            public float DamageToPlayers, DamageToBoss;
            public float Trade => DamageToBoss > 0f ? DamageToPlayers / DamageToBoss : 0f;
            public float Share(Func<ushort, bool> which) => Decisions.Count == 0 ? 0f : Decisions.Count(d => which(d.attack)) / (float)Decisions.Count;
            public float QuakeShare => Share(a => a == Quake);
            public float FarShare => Share(IsFar);
            public List<ushort> AfterTheSwitch => Decisions.Where(d => d.tick >= SwitchTick).Take(AfterSwitch).Select(d => d.attack).ToList();
            public string Text => string.Join(",", Decisions.Select(d => d.attack == Quake ? "Q" : d.attack == 1022 ? "V" : d.attack == 1023 ? "M" : d.attack == 1024 ? "P" : "o"));
        }

        /// The content as the arena test bed has it with -debug-boss boss.magma_titan.
        public static Content ArenaContent(out BossDef magma)
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            magma = c.Bosses.Values.Single(b => b.Key == Boss);
            c.Boss = magma;
            return c;
        }

        /// One process scenario in the sim: two ScriptedPlayers, matches back to back with the same boss brain (as the server
        /// keeps it), until `window` rewarded decisions (Switch: until AfterSwitch after the switch). Rewarded decisions only,
        /// as the process checker sees them. `model`: for BossPolicy.Model.
        public static Trial Play(int seed, BossPolicy policy, Scenario scenario, IRewardModel model, int window = Window)
        {
            var c = ArenaContent(out var magma);
            magma.Policy = policy;
            var brain = new BossBrain(c, magma, seed, policy == BossPolicy.Model ? model : null);
            var elements = scenario == Scenario.Beam ? FireAir : EarthWater;
            var characters = elements.Select(_ => CharacterState.Fresh(c)).ToArray();
            var style = scenario == Scenario.Ranged ? PlayStyle.Ranged : scenario == Scenario.Beam ? PlayStyle.Beam : PlayStyle.Melee;
            var bots = elements.Select((_, i) => new ScriptedPlayer(i, style, seed * 1.7f + i * 2.1f, scenario == Scenario.Switch ? SwitchAfterTicks : 0)).ToArray();
            var run = new Trial();
            uint tick = 100;
            Func<bool> done = scenario == Scenario.Switch
                ? () => run.Decisions.Count(d => d.tick >= run.SwitchTick) >= AfterSwitch
                : () => run.Decisions.Count >= window;
            while (!done() && run.Matches < 60)
            {
                var sim = new CombatSim(c, elements, 42 + seed * 1000 + run.Matches, tick, brain, characters);   // the server: base seed + match
                run.Matches++;
                while (sim.Outcome == Outcome.None && !done())
                {
                    for (int i = 0; i < bots.Length; i++) sim.SetInput(i, bots[i].Think(sim));
                    if (bots[0].SwitchedAt != 0) run.SwitchTick = bots[0].SwitchedAt;
                    sim.Step();
                    foreach (var e in sim.Events)
                    {
                        if (e.Type == EvType.Damage && e.B == Actor.Boss && e.A >= 0) run.DamageToPlayers += e.F1;
                        if (e.Type == EvType.Damage && e.A == Actor.Boss) run.DamageToBoss += e.F1;
                    }
                    foreach (var d in sim.Brain.Rewarded) run.Decisions.Add((d.Tick, d.Attack, d.Reward));
                }
                tick = sim.Tick + Ticks.From(MatchMachine.CountdownSeconds + 2f);   // results, a rematch, the countdown
            }
            run.Decisions.Sort((a, b) => a.tick.CompareTo(b.tick));
            return run;
        }

        /// One line of the sim-level comparison (T34). Field names are the file's.
        [Serializable]
        public sealed class EvalRow
        {
            public string scenario, policy, picks; public int seed, decisions, farAfter, quakeAfter; public float quake, far, dealt, taken;
        }

        /// Every scenario, every method, seeds 1..`seeds`: one JSON line each.
        public static void WriteEvaluation(TextWriter w, int seeds, IRewardModel model)
        {
            foreach (Scenario scenario in Enum.GetValues(typeof(Scenario)))
                foreach (var policy in Methods)
                    for (int seed = 1; seed <= seeds; seed++)
                    {
                        var t = Play(seed, policy, scenario, model);
                        var after = t.AfterTheSwitch;
                        w.Write(JsonUtility.ToJson(new EvalRow
                        {
                            scenario = scenario.ToString(), policy = policy.ToString(), seed = seed, decisions = t.Decisions.Count, picks = t.Text,
                            quake = t.QuakeShare, far = t.FarShare, dealt = t.DamageToPlayers, taken = t.DamageToBoss,
                            farAfter = after.Count(IsFar), quakeAfter = after.Count(a => a == Quake),
                        }));
                        w.Write('\n');
                    }
        }

        /// Batch entry (T34, Tools/ml/evaluate.py runs it): -ml-seeds 100 -ml-out ../Build/ML/eval writes sim.jsonl.
        public static void Evaluate()
        {
            try
            {
                int seeds = GameArgs.GetInt("-ml-seeds", 100);
                string dir = GameArgs.Get("-ml-out", "../Build/ML/eval");
                Directory.CreateDirectory(dir);
                var c = ArenaContent(out var magma);
                var clock = Stopwatch.StartNew();
                using (var model = EG.ML.InferenceRewardModel.ForArms(BossBrain.ArmsOf(c, magma).arms))
                using (var w = new StreamWriter(Path.Combine(dir, "sim.jsonl"), false, new UTF8Encoding(false)))
                    WriteEvaluation(w, seeds, model);
                UnityEngine.Debug.Log($"EG_MLEVAL wrote {dir}/sim.jsonl: {seeds} seeds in {clock.Elapsed.TotalSeconds:F1} s");
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogError("EG_MLEVAL failed: " + ex);
                EditorApplication.Exit(1);
            }
        }

        /// Batch entry: writes data_seed<N>.jsonl and meta_seed<N>.json (arms, feature layout, fights, seconds) into -ml-out.
        public static void Generate()
        {
            try
            {
                int seed = GameArgs.GetInt("-ml-seed", 1), rows = GameArgs.GetInt("-ml-rows", 100000);
                string dir = GameArgs.Get("-ml-out", "../Build/ML/data");
                Directory.CreateDirectory(dir);
                string data = Path.Combine(dir, $"data_seed{seed}.jsonl");
                var clock = Stopwatch.StartNew();
                (int fights, int written) n;
                using (var w = new StreamWriter(data, false, new UTF8Encoding(false))) n = Write(w, seed, rows);
                double seconds = clock.Elapsed.TotalSeconds;

                var c = EG.Data.ContentRegistry.Load().Build();
                var (arms, isCounter) = BossBrain.ArmsOf(c, c.BossOf(Arena(c).Boss));   // no brain: a Model boss would want its model
                var meta = new StringBuilder("{\n")
                    .Append($"  \"seed\": {seed}, \"rows\": {n.written}, \"fights\": {n.fights}, \"seconds\": {seconds.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)},\n")
                    .Append($"  \"featureVersion\": {Features.Version}, \"dim\": {Features.Dim}, \"heldOutStyle\": \"{HeldOut}\",\n")
                    .Append("  \"arms\": [").Append(string.Join(", ", arms.Select((id, a) => $"{{\"id\": {id}, \"key\": \"{c.Attack(id).Key}\", \"counter\": {(isCounter[a] ? "true" : "false")}}}"))).Append("]\n}\n");
                File.WriteAllText(Path.Combine(dir, $"meta_seed{seed}.json"), meta.ToString());
                UnityEngine.Debug.Log($"EG_MLDATA wrote {data}: {n.fights} fights, {n.written} rows in {seconds:F1} s");
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogError("EG_MLDATA failed: " + ex);
                EditorApplication.Exit(1);
            }
        }
    }
}
