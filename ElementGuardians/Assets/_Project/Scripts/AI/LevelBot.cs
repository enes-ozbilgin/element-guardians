using System;
using System.Collections.Generic;
using System.Numerics;
using EG.Core;

namespace EG.AI
{
    /// How a smoke bot walks a level (T36): A* to the chest nearest the spawn (shooting any prop that stands in its way,
    /// so a pocket's rock breaks), on past the Market Altar, into the arena ring, where it waits for the battle.
    /// An NPC in reach is fought from where the bot stands. Pure, so EditMode drives the same route through the sim.
    public sealed class LevelBot
    {
        public struct Step { public Vector2 Move; public Vector2? Shoot; public int OpenChest; }   // OpenChest: a chest key, 0 none

        readonly MapDef _map;
        readonly float _radius;
        readonly List<(Vector2 at, int chest, float reach)> _goals = new();
        int _goal;
        List<Vector2> _path;
        int _next;

        /// Paths planned so far (A*, a new list each): the only calls that allocate (AC-B5).
        public int Plans { get; private set; }

        public LevelBot(MapDef map, float playerRadius)
        {
            _map = map; _radius = playerRadius;
            var start = map.Spawns.Length > 0 ? map.Spawns[0] : Vector2.Zero;
            if (map.Chests.Length > 0)
            {
                var chest = map.Chests[0];
                foreach (var ch in map.Chests) if (Vector2.Distance(ch.Pos, start) < Vector2.Distance(chest.Pos, start)) chest = ch;
                _goals.Add((chest.Pos, chest.Key, CombatSim.ChestReach - 0.3f));
            }
            if (map.Shop != 0) _goals.Add((map.Altar, 0, Shop.AltarReach - 0.5f));
            _goals.Add((map.ArenaCenter, 0, map.ArenaRadius - 3f));
        }

        /// `props`: the breakables still standing. `opened`: whether a chest key is open. `enemy`: an NPC in reach, if any.
        public Step Next(Vector2 pos, IReadOnlyList<(Vector2 pos, float radius)> props, Func<int, bool> opened, Vector2? enemy)
        {
            if (enemy != null) return new Step { Shoot = enemy };
            while (_goal < _goals.Count - 1 && (_goals[_goal].chest != 0 ? opened(_goals[_goal].chest) : Vector2.Distance(pos, _goals[_goal].at) <= _goals[_goal].reach))
            {
                _goal++; _path = null;
            }
            var (at, chest, reach) = _goals[_goal];
            if (Vector2.Distance(pos, at) <= reach) return new Step { OpenChest = chest };   // at the chest, or in the ring waiting
            if (_path == null || Vector2.Distance(pos, _path[_next]) > 15f) Plan(pos, at);   // new goal, or thrown far off (respawn)
            if (_path.Count == 0) { _path = null; return default; }   // no route (should not happen: the graph is one piece)
            while (_next < _path.Count - 1 && Vector2.Distance(pos, _path[_next]) < 1f) _next++;
            var target = _path[_next];
            for (int i = 0; i < props.Count; i++)   // not foreach: through the interface it boxes an enumerator every call (AC-B5)
            {
                var (p, r) = props[i];
                if (Vector2.Distance(pos, p) < r + 5f && Geo.DistanceToSegment(pos, target, p) < r + _radius + 0.2f) return new Step { Shoot = p };
            }
            return new Step { Move = Vector2.Normalize(target - pos) };
        }

        void Plan(Vector2 pos, Vector2 at)
        {
            _path = _map.FindPath(pos, at);
            Plans++;
            _next = _path.Count >= 2 && Vector2.Distance(pos, _path[1]) < Vector2.Distance(_path[0], _path[1]) ? 1 : 0;   // the nearest waypoint may be behind
        }
    }
}
