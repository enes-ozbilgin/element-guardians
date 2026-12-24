using System;
using System.Text;

namespace EG.AI.BehaviorTree
{
    public enum Status : byte { Success, Failure, Running }

    /// What a tree reads and writes while it runs (SPEC-v3 §4.2): its own values plus the sim tick.
    public interface IBlackboard
    {
        uint Now { get; }
    }

    /// A behaviour tree node (plan §3.4). The tree is ticked once per server tick; nodes allocate only when built.
    public abstract class Node<T> where T : IBlackboard
    {
        public readonly string Name;
        protected Node(string name) => Name = name;

        public abstract Status Tick(T bb);
        /// Forget a branch that was left running (an abort): the next tick starts it afresh.
        public virtual void Reset() { }

        /// The tree as indented text, one node per line (docs/bt/, the dev overlay).
        public string Describe() { var sb = new StringBuilder(); Describe(sb, 0); return sb.ToString(); }

        internal virtual void Describe(StringBuilder sb, int depth)
        {
            var type = GetType().Name;
            int arity = type.IndexOf('`');   // Selector`1 -> Selector; a non-generic node keeps its name
            sb.Append(' ', depth * 2).Append(type, 0, arity < 0 ? type.Length : arity).Append(' ').Append(Name);
            var extra = Detail;
            if (extra != null) sb.Append(" (").Append(extra).Append(')');
            sb.Append('\n');
        }

        protected virtual string Detail => null;

        /// The branch the last tick went down, "root > … > leaf" (event log, dev overlay).
        public string ActivePath() { var sb = new StringBuilder(Name); for (var n = Next; n != null; n = n.Next) sb.Append(" > ").Append(n.Name); return sb.ToString(); }

        /// The child the last tick went through, null for a leaf or a child that did not run.
        internal virtual Node<T> Next => null;
    }

    public sealed class Condition<T> : Node<T> where T : IBlackboard
    {
        readonly Func<T, bool> _test;
        public Condition(string name, Func<T, bool> test) : base(name) => _test = test;
        public override Status Tick(T bb) => _test(bb) ? Status.Success : Status.Failure;
    }

    public sealed class Action<T> : Node<T> where T : IBlackboard
    {
        readonly Func<T, Status> _run;
        public Action(string name, Func<T, Status> run) : base(name) => _run = run;
        public override Status Tick(T bb) => _run(bb);
    }

    /// Running for `ticks` ticks, then Success on the next one.
    public sealed class Wait<T> : Node<T> where T : IBlackboard
    {
        readonly uint _ticks;
        uint _start; bool _waiting;
        public Wait(string name, uint ticks) : base(name) => _ticks = ticks;
        protected override string Detail => _ticks + " ticks";

        public override Status Tick(T bb)
        {
            if (!_waiting) { _waiting = true; _start = bb.Now; }
            if (bb.Now - _start < _ticks) return Status.Running;
            _waiting = false;
            return Status.Success;
        }

        public override void Reset() => _waiting = false;
    }

    /// One child, its result passed on or changed.
    public abstract class Decorator<T> : Node<T> where T : IBlackboard
    {
        protected readonly Node<T> Child;
        bool _ran;
        protected Decorator(string name, Node<T> child) : base(name) => Child = child;

        protected Status RunChild(T bb) { _ran = true; return Child.Tick(bb); }
        public override Status Tick(T bb) { _ran = false; return Decorate(bb); }
        protected abstract Status Decorate(T bb);
        public override void Reset() => Child.Reset();
        internal override Node<T> Next => _ran ? Child : null;

        internal override void Describe(StringBuilder sb, int depth) { base.Describe(sb, depth); Child.Describe(sb, depth + 1); }
    }

    /// Failure for `ticks` ticks after the child succeeds; the cooldown outlives an abort.
    public sealed class Cooldown<T> : Decorator<T> where T : IBlackboard
    {
        readonly uint _ticks;
        uint _ready;
        public Cooldown(string name, uint ticks, Node<T> child) : base(name, child) => _ticks = ticks;
        protected override string Detail => _ticks + " ticks";

        protected override Status Decorate(T bb)
        {
            if (bb.Now < _ready) return Status.Failure;
            var s = RunChild(bb);
            if (s == Status.Success) _ready = bb.Now + _ticks;
            return s;
        }
    }

    /// Success ↔ Failure; Running stays Running.
    public sealed class Inverter<T> : Decorator<T> where T : IBlackboard
    {
        public Inverter(string name, Node<T> child) : base(name, child) { }
        protected override Status Decorate(T bb) => RunChild(bb) switch
        {
            Status.Success => Status.Failure,
            Status.Failure => Status.Success,
            _ => Status.Running,
        };
    }

    /// `result` whatever the child returns, except Running, which stays Running.
    public sealed class Always<T> : Decorator<T> where T : IBlackboard
    {
        readonly Status _result;
        public Always(string name, Node<T> child, Status result = Status.Success) : base(name, child) => _result = result;
        protected override string Detail => _result.ToString();
        protected override Status Decorate(T bb) => RunChild(bb) == Status.Running ? Status.Running : _result;
    }
}
