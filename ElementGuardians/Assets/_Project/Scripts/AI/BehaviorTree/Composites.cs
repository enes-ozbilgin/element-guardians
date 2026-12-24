using System.Text;

namespace EG.AI.BehaviorTree
{
    /// Children ticked in order (plan §3.4).
    public abstract class Composite<T> : Node<T> where T : IBlackboard
    {
        protected readonly Node<T>[] Children;
        /// The child that decided the last tick's result.
        protected int Active = -1;
        /// The child left Running, -1 for none.
        protected int Running = -1;

        protected Composite(string name, Node<T>[] children) : base(name) => Children = children;

        public override void Reset() { if (Running >= 0) Children[Running].Reset(); Running = -1; }
        internal override Node<T> Next => Active >= 0 ? Children[Active] : null;

        internal override void Describe(StringBuilder sb, int depth)
        {
            base.Describe(sb, depth);
            foreach (var c in Children) c.Describe(sb, depth + 1);
        }

        /// With memory: resume at the running child; stop at the first child that returns `stop` or Running.
        protected Status Run(T bb, Status stop, Status otherwise)
        {
            for (int i = Running < 0 ? 0 : Running; i < Children.Length; i++)
            {
                Active = i;
                var s = Children[i].Tick(bb);
                if (s == Status.Running) { Running = i; return s; }
                if (s == stop) { Running = -1; return s; }
            }
            Running = -1;
            return otherwise;
        }
    }

    /// The first child that does not fail; with memory (a running child resumes without re-checking earlier ones).
    public sealed class Selector<T> : Composite<T> where T : IBlackboard
    {
        public Selector(string name, params Node<T>[] children) : base(name, children) { }
        public override Status Tick(T bb) => Run(bb, Status.Success, Status.Failure);
    }

    /// Every child in turn until one fails; with memory.
    public sealed class Sequence<T> : Composite<T> where T : IBlackboard
    {
        public Sequence(string name, params Node<T>[] children) : base(name, children) { }
        public override Status Tick(T bb) => Run(bb, Status.Failure, Status.Success);
    }

    /// A selector re-checked from the first child every tick: a higher child that no longer fails aborts the running one.
    public sealed class ReactiveSelector<T> : Composite<T> where T : IBlackboard
    {
        public ReactiveSelector(string name, params Node<T>[] children) : base(name, children) { }

        public override Status Tick(T bb)
        {
            for (int i = 0; i < Children.Length; i++)
            {
                Active = i;
                var s = Children[i].Tick(bb);
                if (s == Status.Failure) continue;
                if (Running > i) Children[Running].Reset();
                Running = s == Status.Running ? i : -1;
                return s;
            }
            Running = -1;
            return Status.Failure;
        }
    }
}
