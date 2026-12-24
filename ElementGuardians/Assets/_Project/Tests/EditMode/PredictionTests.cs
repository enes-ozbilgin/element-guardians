using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using EG.Client;
using EG.Core;
using EG.Net;
using NUnit.Framework;
using static EG.Tests.TestContent;

namespace EG.Tests
{
    /// T75 (AC-F3): the client's prediction (T76) walks its own character with Movement.StepWorld, the function the sim's
    /// Walk calls, at the speed the snapshot gives. Fed the same moves, the two paths are the same to the bit, into a rock,
    /// a wall, the level's edge, the boss's body and the arena's rim. Where the path cannot be foreseen (a push, ice, the
    /// arena wind), the snapshot says so and the client follows the server instead.
    public class PredictionTests
    {
        /// Puts player 0 `gap` metres in front of an obstacle (n: away from it) and walks it into it for a second, stepping a
        /// copy beside the sim with StepWorld. Returns how far short of a free walk the sim's player stopped.
        static float WalkInto(CombatSim sim, Vector2 at, Vector2 n, string what)
        {
            var p = sim.Players[0];
            p.Pos = at; p.Vel = Vector2.Zero;
            var copy = at;
            for (int t = 0; t < SimConstants.TickRate; t++)
            {
                Hold(sim, 0, 0, at - n * 20f, 0, -n);
                var move = -n * sim.WalkSpeed(p);
                copy = Movement.StepWorld(copy, move, SimConstants.Dt, sim.C.Player.Radius, false, sim.C.Arena, sim.Map, sim.BattleStarted,
                    sim.Boss.Pos, sim.BossRules.BodyRadius, sim.Props, sim.Walls);
                Assert.IsFalse(sim.Unpredictable(p), what);
                sim.Step();
                Assert.AreEqual(p.Pos, copy, $"{what}, tick {t}: the same to the bit");
            }
            return sim.WalkSpeed(p) - Vector2.Distance(at, p.Pos);
        }

        static Vector2 Mid(Vector2 a, Vector2 b) => (a + b) * 0.5f;
        static Vector2 Normal(Vector2 a, Vector2 b) { var e = Vector2.Normalize(b - a); return new Vector2(-e.Y, e.X); }

        [Test] public void OnALevelTheSimWalksStepWorldsPath()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            var map = LevelMapTests.Map("Highland");
            var sim = new CombatSim(c, new[] { Element.Fire, Element.Water }, 7, 100, map: map);
            sim.Enemies.RemoveAll(e => e != sim.Boss);   // nobody else pushes, slows or hits
            float r = c.Player.Radius;

            var rock = sim.Props.First(x => !x.Dead);
            var away = new Vector2(1f, 0f);
            Assert.Greater(WalkInto(sim, rock.Pos + away * (rock.Radius + r + 0.5f), away, "a rock"), 0.3f, "the rock stopped it");

            var wall = map.Walls[0];
            var n = Normal(wall.A, wall.B);
            Assert.Greater(WalkInto(sim, Mid(wall.A, wall.B) + n * (wall.Thickness * 0.5f + r + 0.5f), n, "a wall"), 0.3f, "the wall stopped it");

            var b = map.Boundary;
            var inward = Normal(b[0], b[1]);
            if (!Geo.InsidePolygon(b, Mid(b[0], b[1]) + inward)) inward = -inward;
            Assert.Greater(WalkInto(sim, Mid(b[0], b[1]) + inward * (r + 0.5f), inward, "the level's edge"), 0.3f, "the edge stopped it");
        }

        [Test] public void InTheArenaTheSimWalksStepWorldsPath()
        {
            var sim = Sim();
            float r = sim.C.Player.Radius, body = sim.BossRules.BodyRadius;
            var n = new Vector2(0f, -1f);
            Assert.Greater(WalkInto(sim, sim.Boss.Pos + n * (body + r + 0.5f), n, "the boss's body"), 0.3f, "the body stopped it");
            var rim = sim.C.Arena.Radius;
            Assert.Greater(WalkInto(sim, -n * (rim - r - 0.5f), n, "the arena's rim"), 0.3f, "the rim stopped it");   // at the top, walking up
        }

        [Test] public void TheSnapshotSaysHowFastAndWhenNotToPredict()
        {
            var sim = Sim();
            var p = sim.Players[0];
            Assert.AreEqual(p.Role.Speed * p.Stats.Speed, sim.WalkSpeed(p), 1e-5f, "nothing slows it");
            Assert.IsFalse(sim.Unpredictable(p));
            p.DisplaceStart = sim.Tick; p.DisplaceEnd = sim.Tick + 10;
            Assert.IsTrue(sim.Unpredictable(p), "pushed");

            var icy = Build();
            foreach (var ph in icy.Boss.Phases) ph.Ice = 3f;
            var onIce = Sim(content: icy);
            Assert.IsTrue(onIce.Unpredictable(onIce.Players[0]), "on ice");

            var windy = Build();
            windy.Boss.WindPeriod = 4f;
            foreach (var ph in windy.Boss.Phases) ph.Wind = 1.5f;
            var inWind = Sim(content: windy);
            inWind.Step();
            Assert.IsTrue(inWind.Unpredictable(inWind.Players[0]), "in the arena wind");

            var fallen = Sim();
            fallen.Players[0].Alive = false;
            Assert.IsTrue(fallen.Unpredictable(fallen.Players[0]), "fallen (T76): it comes back where the server says");
        }

        // ---------- T76: the client's prediction against a server ----------

        /// A server run as MatchServer runs it (an IntentGate, an IntentQueue, one intent a tick, a PlayerSnap and the events
        /// a tick) and one client's Prediction, `up` ticks from it on the way there and `down` on the way back. Each Tick the
        /// client sends and predicts one intent, and draws its character just before and just after hearing the server.
        sealed class Rig
        {
            public readonly CombatSim Sim;
            public readonly Prediction Client;
            public readonly Dictionary<uint, Vector2> Predicted = new(), Applied = new();   // per intent: the client's first guess, the server's pose after it
            public readonly List<SimEvent> ServerEvents = new();
            public uint Seq, Warm;        // the last intent sent; the last of the warm-up (until then the client had no pose to start from)
            public float Now, DrawJump;   // the client's clock; the most that hearing the server moved the drawn character at once
            public int Corrections;       // snapshots that moved where the latest intent puts the character
            public readonly List<string> Log = new();
            Vector2 _heardAt;             // the server's pose as last heard: what the client draws while it follows the server
            public bool LoseNext;         // the next intent never reaches the server
            public bool DelayNext;        // the next intent reaches it a tick late (jitter)
            readonly IntentGate _gate = new();
            readonly IntentQueue _queue = new();
            readonly List<(int at, InputIntent intent)> _up = new();
            readonly List<(int at, PlayerSnap snap, uint tick, NetEvent[] events, Vector2 boss)> _down = new();
            readonly int _upTicks, _downTicks;
            int _t;
            byte _dashes; Vector2 _dashDir;   // as InputSender: the last press, and its way (T126)

            public Rig(CombatSim sim, int up, int down)
            {
                Sim = sim; _upTicks = up; _downTicks = down; _heardAt = sim.Players[0].Pos;
                Client = new Prediction(sim.C) { BossRadius = sim.BossRules.BodyRadius };
                Client.SetLevel(sim.Map);
                while (_t < up + down + 3) Tick(Vector2.Zero, sim.Players[0].Pos + new Vector2(0f, 5f));   // standing, until the client has heard the server
                Warm = Seq;
                Client.ClearEvidence(); DrawJump = 0f; Corrections = 0; Log.Clear();
            }

            /// Where the client draws its character now; the server's pose as last heard stands in for the snapshot clock's
            /// (only drawn while the server is followed).
            public Vector2 Drawn => Client.Draw(_heardAt, Now);

            public void Tick(Vector2 move, Vector2 aim, byte dashes = 0)
            {
                var intent = new InputIntent { Seq = ++Seq, ClientTick = Sim.Tick, Move = move, Aim = aim, DashPresses = dashes, DashDir = _dashDir };
                if (dashes != _dashes) intent.DashDir = _dashDir = Client.DashDirOf(intent);
                _dashes = dashes;
                Client.Predict(intent, Now);
                Predicted[Seq] = Client.Current;
                if (!LoseNext) _up.Add((_t + _upTicks + (DelayNext ? 1 : 0), intent));
                LoseNext = DelayNext = false;
                foreach (var (_, sent) in _up.Where(x => x.at <= _t).ToList())
                {
                    var i = sent;
                    if (_gate.Check(ref i, Sim.Tick) == Reject.None) _queue.Push(i);
                }
                _up.RemoveAll(x => x.at <= _t);
                if (_queue.TryTake(out var take)) Sim.SetInput(0, take);
                else if (_queue.Ack != 0) Sim.Hold(0);   // its intent is late: the player waits for it
                Sim.Step();
                Sim.Enemies.RemoveAll(e => e != Sim.Boss);   // nobody else pushes, slows or hits
                ServerEvents.AddRange(Sim.Events);
                if (_queue.Ack != 0) Applied[_queue.Ack] = Sim.Players[0].Pos;
                _down.Add((_t + _downTicks, PlayerSnap.Of(Sim, 0, _queue.Ack), Sim.Tick, Sim.Events.Select(e => NetEvent.From(e, 0)).ToArray(), Sim.Boss.Pos));
                var heard = _down.Where(x => x.at <= _t).ToList();
                if (heard.Count > 0)
                {
                    var before = Drawn;
                    foreach (var (_, snap, tick, events, boss) in heard)
                    {
                        foreach (var e in events) Client.OnEvent(e);
                        Client.BossPos = boss;   // the boss's snapshot (Id 0) comes with the players' (WorldView.OnEnemies)
                        var guess = Client.Current;
                        Client.OnSnapshot(snap, tick, Now);
                        if (Vector2.Distance(guess, Client.Current) > 1e-3f) { Corrections++; Log.Add($"t{_t} ack{snap.Ack} dl{snap.DashLeft} {Vector2.Distance(guess, Client.Current):0.000}"); }
                    }
                    DrawJump = MathF.Max(DrawJump, Vector2.Distance(before, Drawn));
                    var last = heard[heard.Count - 1].snap.Pos;
                    _heardAt = new Vector2(last.x, last.y);
                }
                _down.RemoveAll(x => x.at <= _t);
                _t++; Now += SimConstants.Dt;
            }
        }

        /// T104 (SPEC-v4 §7.1, AC-BM6): the own character meets the boss's body where the last snapshot has the boss, not at
        /// its spawn. The Magma Titan walks up to the player; the player, a fifth of a second from the server, walks into it,
        /// round it and over the spot it left: every step where the server takes it, nothing to correct, nothing jumps.
        [Test] public void TheOwnCharacterMeetsTheWalkingBossWhereTheServerDoes()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            c.Boss = c.Bosses.Values.Single(b => b.Key == "boss.magma_titan");
            c.Boss.FirstAttackDelay = 1000f;   // no attack: nothing pushes, burns or slows the steps
            var sim = new CombatSim(c, new[] { Element.Earth, Element.Earth }, 1, 100);
            var me = sim.Players[0];
            sim.Players[1].Hp = 0; sim.Players[1].Pos = new Vector2(-9f, -4f);   // fallen, out of the way: the Titan comes to me
            var spawn = sim.Boss.Pos;
            me.Pos = new Vector2(1f, -8f);
            var rig = new Rig(sim, up: 3, down: 3);   // 200 ms there and back
            void Walk(float seconds, Func<Vector2> to)
            {
                for (int t = 0; t < seconds * SimConstants.TickRate; t++)
                {
                    var d = to() - me.Pos;
                    rig.Tick(d.Length() > 0.2f ? Vector2.Normalize(d) : Vector2.Zero, sim.Boss.Pos);
                }
            }
            Walk(2.5f, () => me.Pos);   // standing: the Titan walks up to its 5 m
            Assert.Greater(Vector2.Distance(sim.Boss.Pos, spawn), 3f, "the Titan left its spawn");
            Walk(1.5f, () => sim.Boss.Pos);   // into its body
            Assert.Less(Vector2.Distance(me.Pos, sim.Boss.Pos), sim.BossRules.BodyRadius + c.Player.Radius + 0.05f, "its body stopped me");
            Walk(2f, () => spawn + new Vector2(-4f, 0f));   // round it, to the west of where it stood
            Walk(2f, () => spawn + new Vector2(4f, 0f));    // and over that spot
            Assert.Greater(me.Pos.X, spawn.X + 2f, "over the spot the Titan left");
            Assert.GreaterOrEqual(rig.Client.Errors.Count, 100, "walking steps compared");
            Assert.AreEqual(0f, rig.Client.Errors.Max(), "every step where the server took it");
            Assert.AreEqual((0, 0f), (rig.Client.Jumps, rig.DrawJump));
        }

        static PlayerSnap Snap(Vector2 pos, uint ack, float speed) => new() { Pos = new UnityEngine.Vector2(pos.X, pos.Y), Ack = ack, Speed = speed };

        /// AC-F1, AC-F2, AC-F3: a fifth of a second from the server, the own character steps off the moment its intent is
        /// sent, and the server, when it gets them, puts every intent exactly where the client did: into a rock, a wall and
        /// the level's edge, through the client's own copy of the level (its props built from the map, as the sim builds them).
        [Test] public void OnALevelTheOwnCharacterMovesAtOnceAndTheServerAgrees()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            var map = LevelMapTests.Map("Highland");
            var sim = new CombatSim(c, new[] { Element.Fire, Element.Water }, 7, 100, map: map);
            float r = c.Player.Radius;
            // The first of each kind with a free spot half a metre in front of it: nothing overlaps there, and the first step
            // toward it is open (some lie along the level's edge, or behind another shape).
            bool free(Vector2 at, Vector2 away) => sim.Walk(at, Vector2.Zero, r) == at && sim.Walk(at, -away * 5f, r) != at;
            var rocks = sim.Props.SelectMany(x => new[] { new Vector2(1f, 0f), new Vector2(-1f, 0f), new Vector2(0f, 1f), new Vector2(0f, -1f) }
                .Select(d => (at: x.Pos + d * (x.Radius + r + 0.5f), away: d)));
            var walls = map.Walls.SelectMany(w => new[] { Normal(w.A, w.B), -Normal(w.A, w.B) }
                .Select(d => (at: Mid(w.A, w.B) + d * (w.Thickness * 0.5f + r + 0.5f), away: d)));
            var b = map.Boundary;
            var edges = Enumerable.Range(0, b.Length).Select(i => (a: b[i], z: b[(i + 1) % b.Length]))
                .SelectMany(e => new[] { Normal(e.a, e.z), -Normal(e.a, e.z) }.Select(d => (at: Mid(e.a, e.z) + d * (r + 0.5f), away: d)))
                .Where(x => Geo.InsidePolygon(b, x.at));
            foreach (var (spots, what) in new[] { (rocks, "a rock"), (walls, "a wall"), (edges, "the level's edge") })
            {
                var (at, away) = spots.First(x => free(x.at, x.away));
                sim.ReleaseInput(0);   // the last walk's intent stops, as when another hand takes a slot over
                sim.Players[0].Pos = at; sim.Players[0].Vel = Vector2.Zero;
                var rig = new Rig(sim, up: 3, down: 3);   // 200 ms there and back
                var aim = at - away * 20f;
                var start = sim.Players[0].Pos;   // `at` once the level's shapes have pushed it out of any overlap
                rig.Tick(-away, aim);
                Assert.AreEqual(start, sim.Players[0].Pos, $"{what}: the server has not heard yet");
                Assert.Greater(Vector2.Distance(rig.Drawn, start), 0.1f, $"{what}: but the character has stepped off");
                for (int t = 0; t < SimConstants.TickRate + 6; t++) rig.Tick(-away, aim);
                var sent = rig.Applied.Keys.Where(s => s > rig.Warm).ToList();
                Assert.GreaterOrEqual(sent.Count, SimConstants.TickRate, what);
                foreach (var s in sent) Assert.AreEqual(rig.Predicted[s], rig.Applied[s], $"{what}, intent {s}: where the client put it");
                Assert.Less(Vector2.Distance(start, sim.Players[0].Pos), sim.WalkSpeed(sim.Players[0]) - 0.3f, $"{what}: it stopped the character");
                Assert.GreaterOrEqual(rig.Client.Errors.Count, SimConstants.TickRate - 6, $"{what}: walking steps compared");
                Assert.AreEqual(0f, rig.Client.Errors.Max(), what);
                Assert.AreEqual((0, 0f), (rig.Client.Jumps, rig.DrawJump), what);
            }
        }

        /// Jitter: an intent comes a tick late. The server holds the character for that tick and walks the intent when it
        /// comes, the next one waiting its turn: every intent once, as the client walked it, nothing to correct. A lost intent
        /// is never walked: the client, which walked it, is corrected by that one step, and the correction moves nothing the
        /// moment it is heard. A pose far from where the server last was is a teleport (a respawn): taken at once, not a jump.
        [Test] public void ALateIntentCostsNothingALostOneAStepAndATeleportIsTakenAtOnce()
        {
            var sim = Sim();
            var rig = new Rig(sim, up: 2, down: 2);
            var east = new Vector2(1f, 0f); var north = new Vector2(0f, 1f); var aim = new Vector2(10f, -6f);
            float step = sim.WalkSpeed(sim.Players[0]) * SimConstants.Dt;
            for (int t = 0; t < 8; t++) rig.Tick(east, aim);
            rig.DelayNext = true;
            for (int t = 0; t < 8; t++) rig.Tick(east, aim);
            rig.DelayNext = true;
            for (int t = 0; t < 8; t++) rig.Tick(north, aim);   // late where it turns
            Assert.AreEqual(0f, rig.Client.Errors.Max(), "late: walked when it came");
            foreach (var s in rig.Applied.Keys.Where(s => s > rig.Warm)) Assert.AreEqual(rig.Predicted[s], rig.Applied[s], $"intent {s}");
            rig.LoseNext = true;
            for (int t = 0; t < 8; t++) rig.Tick(north, aim);
            var wrong = rig.Client.Errors.Where(e => e > 1e-4f).ToList();
            Assert.AreEqual(1, wrong.Count, "lost: the step the server never got");
            Assert.AreEqual(step, wrong[0], 1e-4f);
            Assert.AreEqual(0f, rig.DrawJump, 1e-5f, "a correction moves nothing the moment it is heard");
            Assert.AreEqual((0, 0), (rig.Client.Jumps, rig.Client.Teleports));

            sim.Players[0].Pos = sim.C.Arena.Spawns[1];   // over 2 m from where it walked to: a respawn
            for (int t = 0; t < 6; t++) rig.Tick(east, aim);
            Assert.AreEqual((1, 0), (rig.Client.Teleports, rig.Client.Jumps), "a teleport, no jump");
            Assert.Greater(rig.DrawJump, 2f, "the character went there at once");
        }

        /// Seen in campaign-4: a character falls (the server is followed), the party respawns far back in the countdown, the
        /// far pose is heard while the client is not predicting yet, and prediction picks up a frame later, with the drawing
        /// still where the character fell. It snaps across that gap: the server's pose jumped, so a teleport, not a jump.
        /// The ticks between are the countdown's, not steps: counted as steps (a dash's reach each) they allowed 62 m.
        [Test] public void ARespawnHeardBeforePredictionPicksUpIsATeleport()
        {
            var client = new Prediction(Build());
            var fell = new Vector2(-3f, -6f); var back = new Vector2(3f, 4f);   // 11.7 m apart
            float now = 0f;
            client.OnSnapshot(Snap(fell, ack: 0, speed: 5f), tick: 10, now);
            client.Predict(new InputIntent { Seq = 1, Aim = back }, now);
            client.Draw(fell, now);
            client.OnSnapshot(new PlayerSnap { Pos = new UnityEngine.Vector2(fell.X, fell.Y), Ack = 1, Unpredictable = true }, tick: 11, now);   // fallen
            client.Draw(fell, now += 0.016f);
            client.Reset();   // the countdown
            client.Draw(fell, now += 0.016f);
            client.OnSnapshot(Snap(back, ack: 1, speed: 5f), tick: 11 + 90, now += 0.016f);   // standing again, far back, 3 s of countdown later
            client.Draw(fell, now);   // not predicting yet: the snapshot clock still shows where it fell
            client.Predict(new InputIntent { Seq = 2, Aim = back + new Vector2(0f, 5f) }, now += 0.016f);   // the battle has started
            client.Draw(fell, now);
            Assert.IsTrue(client.Predicting);
            Assert.AreEqual((1, 0), (client.Teleports, client.Jumps), "a teleport, no jump");
        }

        /// A push (likewise ice, the arena wind, a fallen character): the server says the next steps cannot be foreseen, and
        /// the character is drawn where the server is; the switch there and back is smoothed. Once the push is over,
        /// prediction picks up from the server's pose and its intents land where the client puts them again.
        [Test] public void WhileTheServerSaysTheMoveCannotBeForeseenItIsFollowed()
        {
            var sim = Sim();
            var rig = new Rig(sim, up: 2, down: 2);
            var east = new Vector2(1f, 0f); var aim = new Vector2(10f, -6f);
            for (int t = 0; t < 6; t++) rig.Tick(east, aim);
            Assert.IsTrue(rig.Client.Predicting);
            var p = sim.Players[0];
            p.DisplaceVel = new Vector2(0f, 6f); p.DisplaceStart = sim.Tick; p.DisplaceEnd = sim.Tick + 10;   // pushed north for a third of a second
            bool followed = false; uint back = 0;
            for (int t = 0; t < 30; t++)
            {
                rig.Tick(east, aim);
                followed |= !rig.Client.Predicting;
                if (followed && back == 0 && rig.Client.Predicting) back = rig.Seq;
            }
            Assert.IsTrue(followed, "pushed: the server is followed");
            Assert.AreNotEqual(0u, back, "and prediction picks up again");
            Assert.AreEqual(0f, rig.DrawJump, 1e-5f, "neither switch moves the drawn character at once");
            Assert.AreEqual((2, 0), (rig.Client.Switches, rig.Client.Jumps));
            var after = rig.Applied.Keys.Where(s => s > back).ToList();
            Assert.Greater(after.Count, 10);
            foreach (var s in after) Assert.AreEqual(rig.Predicted[s], rig.Applied[s], $"intent {s}");
        }

        /// The dash too: four metres in a fifth of a second, predicted when the server will take it and not while it is
        /// still cooling down (3 s). An intent late mid-dash holds the dash a tick. Every intent lands where the client put
        /// it, the dashes' included.
        [Test] public void TheDashIsPredictedOnlyWhenTheServerWillTakeIt()
        {
            var sim = Sim();
            var rig = new Rig(sim, up: 2, down: 2);
            var aim = new Vector2(0f, 2f);   // at the boss
            byte presses = 0;
            for (int t = 0; t < 150; t++)
            {
                if (t == 5 || t == 40 || t == 100) presses++;   // the second comes 35 ticks after the first: still cooling down
                if (t == 7 || t == 102) rig.DelayNext = true;   // mid-dash, an intent late: the dash waits for it
                float a = t * 0.08f;
                rig.Tick(new Vector2(MathF.Cos(a), MathF.Sin(a)), aim, presses);
            }
            int dashes = rig.ServerEvents.Count(e => e.Type == EvType.Dash);
            int refused = rig.ServerEvents.Count(e => e.Type == EvType.Reject && e.Code == (byte)Reject.Cooldown);
            Assert.AreEqual((2, 1), (dashes, refused), "the server took the first and the third");
            var sent = rig.Applied.Keys.Where(s => s > rig.Warm).OrderBy(s => s).ToList();
            foreach (var s in sent) Assert.AreEqual(rig.Predicted[s], rig.Applied[s], $"intent {s}");
            float longest = sent.Skip(1).Max(s => Vector2.Distance(rig.Predicted[s], rig.Predicted[s - 1]));
            Assert.Greater(longest, 0.6f, "a dash step (20 m/s) was predicted");
            Assert.AreEqual(0f, rig.Client.Errors.DefaultIfEmpty().Max());
        }

        /// T79 (basic rtt200loss2 on the UNITY_SERVER build): an intent lost at a dash. The server's dash then runs a tick
        /// later than the client's (the press comes with the next intent, the way it was pressed, T126; mid-dash, the dash
        /// waits for its intent). The snapshot says how much of its dash is left, so the steps owed are walked again from the
        /// server's dash, not the client's: one correction per loss, no jump, and once the dash is over every intent lands
        /// where the client put it.
        [Test] public void AnIntentLostAtADashCostsOneCorrection()
        {
            var sim = Sim();
            var rig = new Rig(sim, up: 2, down: 2);
            var aim = new Vector2(0f, 2f);
            byte presses = 0;
            for (int t = 0; t < 150; t++)
            {
                if (t == 5 || t == 100) presses++;
                if (t == 5 || t == 103) rig.LoseNext = true;   // the press itself; an intent mid-dash
                float a = t * 0.3f;   // steering
                rig.Tick(new Vector2(MathF.Cos(a), MathF.Sin(a)), aim, presses);
            }
            Assert.AreEqual(2, rig.ServerEvents.Count(e => e.Type == EvType.Dash), "both dashes taken");
            Assert.AreEqual(0, rig.Client.Jumps, "no visible jump");
            Assert.AreEqual(2, rig.Corrections, "one correction per loss: " + string.Join(" | ", rig.Log));
            foreach (var s in rig.Applied.Keys.Where(s => s > rig.Seq - 30)) Assert.AreEqual(rig.Predicted[s], rig.Applied[s], $"intent {s}");
        }

        /// T126 (TEST_REPORT §7 item 12: cheats and basic --exe server at rtt200loss2, 5.69 and 5.53 m): the intent carrying
        /// a dash press is lost, and the next one, which brings the press to the server, goes another way: it stops (the
        /// bot: the server dashed at the boss), turns a right angle, or walks off from a press made standing. Every intent
        /// carries the way of the last press, so the server dashes the way the client did, a tick later: nothing jumps, and
        /// what the server corrects is the one step it never got.
        [TestCase(1f, 0f, 0f, 0f)]    // walking east, then stopping
        [TestCase(1f, 0f, 0f, -1f)]   // walking east, then turning south
        [TestCase(0f, 0f, 1f, 0f)]    // standing (the dash goes at the aim), then walking east
        public void ADashPressLostGoesTheWayTheClientDashed(float pressX, float pressY, float nextX, float nextY)
        {
            var sim = Sim();
            var rig = new Rig(sim, up: 3, down: 3);   // 200 ms there and back
            var aim = sim.Boss.Pos;
            var press = new Vector2(pressX, pressY);
            for (int t = 0; t < 10; t++) rig.Tick(press, aim);
            var way = press != Vector2.Zero ? Vector2.Normalize(press) : Vector2.Normalize(aim - sim.Players[0].Pos);   // standing: the server is where the client is
            rig.LoseNext = true;
            rig.Tick(press, aim, 1);
            for (int t = 0; t < 40; t++) rig.Tick(new Vector2(nextX, nextY), aim, 1);
            var dash = rig.ServerEvents.Single(e => e.Type == EvType.Dash);
            Assert.Less(Vector2.Distance(way, dash.V), 1e-5f, $"the server dashed {dash.V}, the client {way}");
            Assert.AreEqual(0, rig.Client.Jumps, "no visible jump: " + string.Join(" | ", rig.Log));
            Assert.Less(rig.DrawJump, Prediction.JumpDistance);
            Assert.LessOrEqual(rig.Client.MaxCorrection, sim.WalkSpeed(sim.Players[0]) * SimConstants.Dt + 1e-4f, "only the step the server never got");
        }

        /// Without a server: a snapshot older than the last one heard changes nothing; a rock broken (PropBroken) is walked
        /// through at the next replay; a correction under 2 m is folded into the drawing and nearly gone 100 ms later.
        [Test] public void OldNewsChangesNothingABrokenRockLetsThroughAndACorrectionFades()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            var rockDef = c.Props.Values.First();
            var map = new MapDef
            {
                Boundary = new[] { new Vector2(-50f, -50f), new Vector2(50f, -50f), new Vector2(50f, 50f), new Vector2(-50f, 50f) },
                Props = new[] { new Placement(rockDef.Id, new Vector2(10f, 20f)) },
            };
            var client = new Prediction(c);
            client.SetLevel(map);
            var start = new Vector2(10f - rockDef.Radius - c.Player.Radius - 1f, 20f);
            float front = 10f - rockDef.Radius - c.Player.Radius + 1e-3f;
            client.OnSnapshot(Snap(start, ack: 0, speed: 5f), tick: 10, now: 0f);
            const uint sent = 60;   // 10 m of walking: past any rock
            for (uint s = 1; s <= sent; s++) client.Predict(new InputIntent { Seq = s, Move = new Vector2(1f, 0f), Aim = new Vector2(30f, 20f) }, 0f);
            Assert.Less(client.Current.X, front, "the rock stops it");
            client.OnSnapshot(Snap(new Vector2(-40f, 0f), ack: 0, speed: 5f), tick: 9, now: 0f);
            Assert.Less(client.Current.X, front, "an older snapshot changes nothing");
            Assert.Greater(client.Current.X, start.X, "an older snapshot changes nothing");
            client.OnEvent(new NetEvent { Type = (byte)EvType.PropBroken, Id = 1 });
            client.OnSnapshot(Snap(start, ack: 0, speed: 5f), tick: 11, now: 0f);
            Assert.Greater(client.Current.X, 10f + rockDef.Radius, "broken: the same intents walk through where it stood");

            var guess = client.Current;
            var drawn = client.Draw(guess, 1f);   // long after the last intent was sent: drawn where it put the character
            client.OnSnapshot(Snap(guess - new Vector2(1f / 6f, 0f), ack: sent - 1, speed: 5f), tick: 12, now: 1f);   // the server walked there
            client.OnSnapshot(Snap(guess - new Vector2(1f, 0f), ack: sent, speed: 5f), tick: 13, now: 1f);   // and says 1 m short of the guess
            Assert.AreEqual(drawn, client.Draw(guess, 1f), "nothing moves the moment it is heard");
            var later = client.Draw(guess, 1f + Prediction.SmoothSeconds);
            Assert.Less(Vector2.Distance(later, client.Current), 0.05f, "100 ms later, nearly all of it is gone");
        }

        /// Seen in the first rtt200loss2 run: crossing z = 0, a correction differed from the guess by 1e-25 m in z alone. Its
        /// length squared is below what a float holds, so it came out 0 while the vector was not, the fade divided 0 by 0,
        /// and the character was drawn at NaN from then on. A correction that small is no correction.
        /// T79 (loop3 rtt200loss2): the battle ends while the character walks. Prediction stops and the drawing follows the
        /// snapshot clock's pose, which at 200 ms is some 3.5 m behind. The gap fades at walking speed while that pose catches
        /// up: no snap, no frame moves the character past JumpDistance, and it comes to rest where the server has it.
        [Test] public void AtTheBattlesEndTheDrawingWaitsForTheServerWithoutAJump()
        {
            var client = new Prediction(Build());
            client.OnSnapshot(Snap(Vector2.Zero, ack: 0, speed: 5f), tick: 10, now: 0f);
            float now = 0f;
            for (uint s = 1; s <= 24; s++)   // 0.8 s east, never acknowledged: 4 m ahead
            {
                now = s * SimConstants.Dt;
                client.Predict(new InputIntent { Seq = s, Move = new Vector2(1f, 0f), Aim = new Vector2(10f, 0f) }, now);
                client.Draw(Vector2.Zero, now);
            }
            var last = client.Draw(Vector2.Zero, now);
            client.Reset();   // Results: the server took 20 of the steps, its pose is drawn 0.1 s late from 0.5 m on
            var final = new Vector2(20 * 5f * SimConstants.Dt, 0f);
            float worst = 0f;
            for (float t = now + 1f / 60f; t < now + 1.5f; t += 1f / 60f)
            {
                var clock = new Vector2(MathF.Min(final.X, 0.5f + 5f * (t - now)), 0f);
                var drawn = client.Draw(clock, t);
                worst = MathF.Max(worst, Vector2.Distance(drawn, last));
                last = drawn;
            }
            Assert.Less(worst, Prediction.JumpDistance, "the most a frame moved the character");
            Assert.AreEqual((1, 0), (client.Switches, client.Jumps));
            Assert.AreEqual(final.X, last.X, 1e-3f, "at rest where the server has it");
        }

        /// T79 (melee-only, local): a push let go 2.4 m from where the character was drawn; that gap fades at walking speed.
        /// A small correction coming meanwhile is no jump: only what a correction adds is weighed against SnapDistance.
        [Test] public void ASmallCorrectionWhileASwitchFadesIsNoJump()
        {
            var client = new Prediction(Build());
            var stand = new InputIntent { Seq = 1, Aim = new Vector2(0f, 5f) };
            client.OnSnapshot(Snap(Vector2.Zero, ack: 0, speed: 5f), tick: 10, now: 0f);
            client.Predict(stand, 0f);
            client.Draw(Vector2.Zero, 0f);
            var pushed = Snap(Vector2.Zero, ack: 1, speed: 5f); pushed.Unpredictable = true;
            client.OnSnapshot(pushed, tick: 11, now: 0.02f);
            client.Draw(new Vector2(2.4f, 0f), 0.03f);   // followed: the server is 2.4 m east (no teleport: under 2 m and a dash's step)
            client.OnSnapshot(Snap(new Vector2(2.4f, 0f), ack: 1, speed: 5f), tick: 12, now: 0.05f);
            client.Predict(new InputIntent { Seq = 2, Aim = stand.Aim }, 0.06f);
            client.Draw(Vector2.Zero, 0.06f);   // predicted again: the gap left keeps fading
            client.OnSnapshot(Snap(new Vector2(2.5f, 0f), ack: 2, speed: 5f), tick: 13, now: 0.08f);   // 10 cm off
            for (float t = 0.09f; t < 1.5f; t += 1f / 60f) client.Draw(Vector2.Zero, t);
            Assert.AreEqual((0, 0, 2), (client.Jumps, client.Teleports, client.Switches));
            Assert.AreEqual(2.5f, client.Draw(Vector2.Zero, 1.5f).X, 1e-4f, "at rest where the server has it");
        }

        /// T79 (rejoin): a player coming back mid-level hears the battle a frame before its level reaches the prediction. A
        /// step walked with the arena's shape then (its rim 140 m from the level's arena) would come back as a 140 m jump: the
        /// own character is predicted only on the level the battle is in (-1: the arena).
        [Test] public void NothingIsPredictedUntilThePredictionHasTheBattlesLevel()
        {
            var client = new Prediction(Build());
            Assert.IsTrue(InputSender.MayPredict(-1, client), "the arena: from the start");
            Assert.IsFalse(InputSender.MayPredict(2, client), "the third level, not yet given");
            client.SetLevel(new MapDef { Boundary = new[] { new Vector2(-50f, -50f), new Vector2(50f, -50f), new Vector2(0f, 50f) } }, 2);
            Assert.IsTrue(InputSender.MayPredict(2, client));
            Assert.IsFalse(InputSender.MayPredict(1, client), "another level");
            client.SetLevel(null);
            Assert.IsTrue(InputSender.MayPredict(-1, client), "back to the arena (a countdown)");
        }

        [Test] public void AHairsBreadthNearZeroIsNoCorrection()
        {
            var client = new Prediction(Build());
            var at = new Vector2(5f, 0f);
            client.OnSnapshot(Snap(at, ack: 0, speed: 5f), tick: 10, now: 0f);
            client.Predict(new InputIntent { Seq = 1, Aim = new Vector2(5f, 5f) }, 0f);   // standing
            client.Draw(at, 0f);
            client.OnSnapshot(Snap(new Vector2(5f, 1e-25f), ack: 1, speed: 5f), tick: 11, now: 0f);
            for (float t = 0.016f; t < 0.2f; t += 0.016f)
            {
                var drawn = client.Draw(at, t);
                Assert.IsFalse(float.IsNaN(drawn.X) || float.IsNaN(drawn.Y), $"{t} s: {drawn}");
            }
        }

        /// T133 (1.2.1; found in 1.2.0): back on the main menu from a boss fight, a new game started
        /// and stood still where the last one had ended, both characters in the old boss arena, the steps going nowhere. Each
        /// game's server is a new process that counts its ticks from 0, and the snapshot clock and the prediction still held
        /// the last game's: every snapshot of the new game was older than the last one heard and was dropped, for as long as
        /// the last game had lasted. The main menu's frame (no match) lets the last game's ticks go.
        [Test] public void BackOnTheMenuTheLastGamesTicksGo()
        {
            var w = new UnityEngine.GameObject("World").AddComponent<WorldView>();
            var clock = new SnapshotClock();
            try
            {
                foreach (var (name, value) in new (string, object)[] { ("Clock", clock), ("Prediction", new Prediction(Build())), ("Props", new PropViews(w.transform)) })
                    typeof(WorldView).GetProperty(name).SetValue(w, value);
                var boss = new Vector2(0f, 2f); var start = new Vector2(-3.4f, -194f);   // where the last game ended, where the new one begins
                Hear(w, boss, 3000);         // the last game, 100 s in: at its boss
                MenuFrame.Invoke(w, null);   // the main menu: no match
                Hear(w, start, 160);         // the new game's own server, 5 s in
                clock.Advance(0f);
                Assert.IsTrue(clock.TryPose(0, out var drawn, out _));
                Assert.AreEqual((start, start), (new Vector2(drawn.x, drawn.y), w.Prediction.Current), "drawn and predicted where the new game has it");
            }
            finally { clock.Dispose(); UnityEngine.Object.DestroyImmediate(w.gameObject); }
        }

        static readonly System.Reflection.MethodInfo MenuFrame = typeof(WorldView).GetMethod("Update", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        static readonly System.Reflection.MethodInfo ClockHears = typeof(SnapshotClock).GetMethod("OnSnapshot", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        /// Ten snapshots from tick `from` with player 0 standing at `at`, heard by the snapshot clock and the prediction.
        static void Hear(WorldView w, Vector2 at, uint from)
        {
            for (uint t = from; t < from + 10; t++)
            {
                var snap = Snap(at, ack: 0, speed: 5f);
                ClockHears.Invoke(w.Clock, new object[] { new[] { snap }, t });
                w.Prediction.OnSnapshot(snap, t, 0f);
            }
        }
    }
}
