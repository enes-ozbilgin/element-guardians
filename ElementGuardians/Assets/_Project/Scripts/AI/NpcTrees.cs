using EG.AI.BehaviorTree;
using EG.Core;

namespace EG.AI
{
    /// The melee, ranged and charger trees (SPEC-v3 §4.3): a fresh target › the leash › a lost target › the attack it
    /// has begun or can begin › the chase (ranged: keep the distance). Selector and Sequence have memory, so a begun
    /// attack or walk home runs to its end before anything else is checked, as the v2 FSM did. Every change of what
    /// the NPC does takes its own tick (the FSM's), so each hold lasts at least one tick.
    public static class NpcTrees
    {
        public static Node<NpcBrain> Build(EnemyDef def) => new Selector<NpcBrain>(def.Archetype.ToString().ToLowerInvariant(),
            new Sequence<NpcBrain>("look", new Condition<NpcBrain>("no target", n => n.Target < 0), Look()),
            new Sequence<NpcBrain>("leash",
                new Condition<NpcBrain>("past leash", n => n.PastLeash),
                new Action<NpcBrain>("let go", n => n.LetGo()),
                new Tag(NpcState.Return, new Sequence<NpcBrain>("walk back", new Wait<NpcBrain>("turn", 1), new Action<NpcBrain>("walk home", n => n.WalkHome())))),
            new Sequence<NpcBrain>("lost", new Condition<NpcBrain>("target down", n => n.TargetDown), Look()),
            def.Archetype == Archetype.Charger ? Charge(def) : Strike(def),
            new Action<NpcBrain>("chase", n => n.Chase()));

        static Node<NpcBrain> Look() => new Action<NpcBrain>("nearest player", n => n.Look());

        /// Melee swing (down the strike its windup locked, SPEC-v4 §5.1) or ranged shot (aimed on release).
        static Node<NpcBrain> Strike(EnemyDef def) => new Sequence<NpcBrain>("attack",
            new Condition<NpcBrain>("in range", n => n.Ready),
            new Action<NpcBrain>("announce", n => n.Announce()),
            Hold(NpcState.Windup, def.Windup),
            new Action<NpcBrain>(def.Archetype == Archetype.Melee ? "swing" : "shoot", n => n.Release()),
            Hold(NpcState.Recovery, def.Recovery));

        static Node<NpcBrain> Charge(EnemyDef def) => new Sequence<NpcBrain>("attack",
            new Condition<NpcBrain>("in range", n => n.Ready),
            new Action<NpcBrain>("announce", n => n.Announce()),
            Hold(NpcState.Windup, def.Windup),
            new Action<NpcBrain>("brace", n => n.Brace()),
            new Tag(NpcState.Attack, new Sequence<NpcBrain>("charge", new Wait<NpcBrain>("set", 1), new Action<NpcBrain>("run", n => n.Charge()))),
            new Selector<NpcBrain>("after",
                new Sequence<NpcBrain>("stun", new Condition<NpcBrain>("blocked", n => n.Blocked), Hold(NpcState.Stunned, def.Stun)),
                Hold(NpcState.Recovery, def.Recovery)));

        static Node<NpcBrain> Hold(NpcState state, float seconds) => new Tag(state, new Wait<NpcBrain>("wait", System.Math.Max(1u, Ticks.From(seconds))));

        /// Labels the NPC's State while its branch runs.
        sealed class Tag : Decorator<NpcBrain>
        {
            readonly NpcState _state;
            public Tag(NpcState state, Node<NpcBrain> child) : base(state.ToString(), child) => _state = state;

            protected override Status Decorate(NpcBrain n)
            {
                var s = RunChild(n);
                if (s == Status.Running) n.Doing = _state;
                return s;
            }
        }
    }
}
