using EG.Core;
using UnityEngine;

namespace EG.Client
{
    /// T59 (SPEC-v3 §9.3, AC-V4): what an NPC is doing, as its model shows it.
    public enum NpcMotion : byte { Idle, Walk, Windup, Attack, Hit, Death, Rise }

    /// The pose of an NPC model `t` seconds into a motion: where it sits off the point it stands on (m, in its own frame:
    /// x right, y up, z forward), how it leans (degrees about its own x, y, z) and how it is stretched. The models stay
    /// rigid (SPEC-v3 §9.3): the whole model moves, about its feet. A pure function: the animator and the tests read it.
    /// The brute is heavy and leans its weight into a slam; the seer is a crystal that hovers and swells; the ram nods,
    /// crouches and runs with its head down.
    public static class NpcPose
    {
        /// A strike (melee, ranged) is over in StrikeSeconds; the charger's lasts its whole run (NpcAnimator.Init).
        public const float StrikeSeconds = 0.35f, HitSeconds = 0.25f, DeathSeconds = 0.9f, RiseSeconds = 0.6f;

        public readonly struct Pose
        {
            public readonly Vector3 Offset, Euler, Scale;
            public Pose(Vector3 offset, Vector3 euler, Vector3 scale) { Offset = offset; Euler = euler; Scale = scale; }
            public static readonly Pose Rest = new(Vector3.zero, Vector3.zero, Vector3.one);
            /// This pose with `more` on it (a flinch during a windup): offsets and leans add, stretches multiply.
            public Pose With(Pose more) => new(Offset + more.Offset, Euler + more.Euler, Vector3.Scale(Scale, more.Scale));
            public Matrix4x4 Matrix => Matrix4x4.TRS(Offset, Quaternion.Euler(Euler), Scale);
        }

        public static Pose Evaluate(Archetype a, NpcMotion m, float t)
        {
            float Wave(float hz) => Mathf.Sin(t * hz * 2f * Mathf.PI);
            switch (m)
            {
                case NpcMotion.Idle:   // breathing; the seer hovers
                    if (a == Archetype.Ranged) return new(new Vector3(0f, 0.07f * Wave(0.4f), 0f), new Vector3(0f, 8f * Wave(0.15f), 2f * Wave(0.3f)), Vector3.one);
                    float breath = Wave(0.5f);
                    return new(Vector3.zero, new Vector3(a == Archetype.Charger ? 3f * Wave(0.6f) : 0f, 0f, 1.5f * Wave(0.25f)),
                               new Vector3(1f - 0.015f * breath, 1f + 0.03f * breath, 1f - 0.015f * breath));
                case NpcMotion.Walk:
                    return a switch
                    {
                        Archetype.Melee => new(new Vector3(0f, 0.08f * Mathf.Abs(Wave(1.8f)), 0f), new Vector3(6f, 0f, 7f * Wave(1.8f)), Vector3.one),   // a heavy waddle
                        Archetype.Ranged => new(new Vector3(0f, 0.06f * Wave(1.2f), 0f), new Vector3(10f, 0f, 5f * Wave(0.6f)), Vector3.one),          // gliding, leaning in
                        _ => new(new Vector3(0f, 0.06f * Mathf.Abs(Wave(2.4f)), 0f), new Vector3(5f + 6f * Wave(2.4f), 0f, 0f), Vector3.one),           // a trot, nodding
                    };
                case NpcMotion.Windup:   // gathers in 0.4 s, then holds, trembling
                {
                    float k = Mathf.SmoothStep(0f, 1f, t / 0.4f), shake = Wave(12f) * k;
                    return a switch
                    {
                        Archetype.Melee => new(new Vector3(0f, 0.05f * k, -0.1f * k), new Vector3(-16f * k, 0f, 2f * shake), new Vector3(1f + 0.05f * k, 1f + 0.06f * k, 1f + 0.05f * k)),   // rears back
                        Archetype.Ranged => new(new Vector3(0f, 0.3f * k, 0f), new Vector3(-6f * k, 6f * shake, 0f), Vector3.one * (1f + 0.12f * k)),                                     // rises and swells
                        _ => new(new Vector3(0f, -0.06f * k, -0.08f * k), new Vector3(12f * k, 0f, 2.5f * shake), new Vector3(1f + 0.04f * k, 1f - 0.08f * k, 1f + 0.06f * k)),           // crouches, head down
                    };
                }
                case NpcMotion.Attack:
                {
                    if (a == Archetype.Charger)   // the run, head down, galloping
                        return new(new Vector3(0f, -0.04f + 0.06f * Mathf.Abs(Wave(4f)), 0f), new Vector3(14f + 4f * Wave(4f), 0f, 0f), new Vector3(1f, 0.95f, 1.1f));
                    float p = Mathf.Clamp01(t / StrikeSeconds), hit = p < 0.2f ? p / 0.2f : 1f - Mathf.SmoothStep(0f, 1f, (p - 0.2f) / 0.8f);   // fast in, slow out
                    return a == Archetype.Melee
                        ? new(new Vector3(0f, 0f, 0.35f * hit), new Vector3(22f * hit, 0f, 0f), new Vector3(1f + 0.04f * hit, 1f - 0.08f * hit, 1f + 0.04f * hit))   // slams forward
                        : new(new Vector3(0f, 0.05f * hit, -0.2f * hit), new Vector3(-12f * hit, 0f, 0f), Vector3.one * (1f + 0.15f * hit));                        // the shot's kick
                }
                case NpcMotion.Hit:   // a flinch away from the blow, shaking, over in HitSeconds
                {
                    float k = 1f - Mathf.SmoothStep(0f, 1f, t / HitSeconds);
                    return new(new Vector3(0f, 0f, -0.1f * k), new Vector3(-12f * k, 0f, 6f * Mathf.Sin(t * 18f * 2f * Mathf.PI) * k), new Vector3(1f + 0.04f * k, 1f - 0.08f * k, 1f + 0.04f * k));
                }
                case NpcMotion.Rise:   // up out of the ground in RiseSeconds, unwinding a turn's eighth, then at rest (T93)
                {
                    float k = 1f - Mathf.SmoothStep(0f, 1f, t / RiseSeconds);
                    return new(new Vector3(0f, -1.6f * k, 0f), new Vector3(0f, 45f * k, 0f), Vector3.one * (1f - 0.3f * k));
                }
                default:   // Death: it falls apart in DeathSeconds, then holds
                {
                    float p = Mathf.Clamp01(t / DeathSeconds), fall = p * p;
                    return a switch
                    {
                        Archetype.Melee => new(new Vector3(0f, -0.6f * fall, -0.2f * p), new Vector3(-85f * fall, 0f, 10f * p), Vector3.one * (1f - 0.45f * p)),   // topples back and sinks
                        Archetype.Ranged => new(new Vector3(0f, 0.2f * Mathf.Sin(p * Mathf.PI), 0f), new Vector3(0f, 540f * fall, 0f),
                                                Vector3.one * (p < 0.25f ? 1f + 0.6f * p : 1.15f * (1f - (p - 0.25f) / 0.75f))),                                // swells, spins, shatters away
                        _ => new(new Vector3(0f, -0.45f * fall, 0f), new Vector3(0f, 0f, 88f * fall), Vector3.one * (1f - 0.4f * p)),                           // falls on its side and sinks
                    };
                }
            }
        }
    }

    /// Drives an NPC model's pose (T59): Idle or Walk from how fast WorldView moves the NPC's root, Windup and Attack from
    /// the server's NpcWindup, a flinch on each hit, and on death it falls apart in NpcPose.DeathSeconds instead of
    /// vanishing. The model is the `body` child of the root; the pose is the body's local transform, so WorldView's glide
    /// and the pose never write the same transform. Nothing new comes from the server (AC-V4).
    public sealed class NpcAnimator : MonoBehaviour
    {
        static readonly Color Dust = new(0.7f, 0.65f, 0.6f);

        Archetype _type;
        Transform _body;
        float _strike, _windup, _time, _hit = float.MaxValue, _speed, _rose;
        MeshRenderer _ring;
        Color _ringColor;
        Vector3 _last, _aim;

        public NpcMotion Motion { get; private set; }

        /// `def` null: a scripted dummy, drawn as a brute.
        public void Init(EnemyDef def, Transform body)
        {
            _type = def?.Archetype ?? Archetype.Melee;
            _strike = _type == Archetype.Charger ? def.ChargeDistance / def.ChargeSpeed : NpcPose.StrikeSeconds;   // the charge, run in full
            _body = body;
            _last = transform.position;
        }

        /// NpcWindup: it turns to `aim` and gathers itself; the strike follows in `seconds`.
        public void Windup(Vector3 aim, float seconds)
        {
            if (Motion == NpcMotion.Death) return;
            Set(NpcMotion.Windup);
            (_aim, _windup) = (aim, seconds);
        }

        public void Hit() { if (Motion != NpcMotion.Death) _hit = 0f; }

        /// T93 (SPEC-v4 §3.1): it appeared in sight of this client. It rises out of the ground in NpcPose.RiseSeconds over
        /// a widening ring that fades: dust, or runes for a boss's call (`summoned`).
        public void Rise(bool summoned)
        {
            Set(NpcMotion.Rise);
            _rose = 0f;
            _ringColor = summoned ? ArenaView.RuneColor * 1.6f : Dust;
            _ring = Vfx.Ground("RiseRing", Vfx.Ring, Vfx.Mat("M_DecalAdd"), transform.parent, 1f, 0.04f);
            _ring.transform.position = new Vector3(transform.position.x, 0.04f, transform.position.z);
            Vfx.Burst(transform.position + Vector3.up * 0.2f, summoned ? _ringColor : Dust, 24, 2f, 0.22f, RiseSeconds);
            Step(0f);   // under the ground from its first frame
        }

        const float RiseSeconds = NpcPose.RiseSeconds;

        /// Whether an NPC appearing at `feet`, `height` tall, rises for this client (T93): not one put back by a recap
        /// (SPEC-v3 §3.3) nor one that loads with the level, and only if some of it is on `cam`'s screen.
        public static bool RisesInView(Camera cam, Vector3 feet, float height, bool recap, bool withTheLevel)
        {
            if (recap || withTheLevel || cam == null) return false;
            bool On(Vector3 p) { var v = cam.WorldToViewportPoint(p); return v.z > 0f && v.x > -0.05f && v.x < 1.05f && v.y > -0.05f && v.y < 1.05f; }   // 5 %: its body round the point
            return On(feet) || On(feet + Vector3.up * height);
        }

        /// It falls apart from here; what hangs on it (its element gem, a healing vine) goes at once.
        public void Die()
        {
            EndRing();
            Set(NpcMotion.Death);
            foreach (Transform child in transform)
                if (child != _body) child.gameObject.SetActive(false);
        }

        void LateUpdate()   // after WorldView has moved the root
        {
            if (Step(Time.deltaTime)) return;
            Vfx.Burst(transform.position + Vector3.up * 0.3f, Dust, 20, 2.5f, 0.25f, 0.6f);   // the last of it
            Destroy(gameObject);
        }

        /// Moves the motion on by `dt` and poses the body; false once the death is over.
        public bool Step(float dt)
        {
            _time += dt; _hit += dt; _rose += dt;
            if (dt > 0f) _speed = Mathf.Lerp(_speed, Vector3.Distance(transform.position, _last) / dt, 1f - Mathf.Exp(-dt * 10f));
            _last = transform.position;
            switch (Motion)
            {
                case NpcMotion.Windup when _time >= _windup: Set(NpcMotion.Attack); break;
                case NpcMotion.Attack when _time >= _strike: Set(NpcMotion.Idle); break;
                case NpcMotion.Death when _time >= NpcPose.DeathSeconds: return false;
                case NpcMotion.Rise when _time >= RiseSeconds: Set(NpcMotion.Idle); break;
                case NpcMotion.Idle when _speed > 0.6f: Set(NpcMotion.Walk); break;
                case NpcMotion.Walk when _speed < 0.3f: Set(NpcMotion.Idle); break;
            }
            if (Motion is NpcMotion.Windup or NpcMotion.Attack && _aim.sqrMagnitude > 1e-4f)
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(_aim), 1f - Mathf.Exp(-dt * 12f));
            var pose = NpcPose.Evaluate(_type, Motion, _time);
            if (_hit < NpcPose.HitSeconds && Motion != NpcMotion.Death) pose = pose.With(NpcPose.Evaluate(_type, NpcMotion.Hit, _hit));
            _body.SetLocalPositionAndRotation(pose.Offset, Quaternion.Euler(pose.Euler));
            _body.localScale = pose.Scale;
            if (_ring != null)
            {
                float p = Mathf.Clamp01(_rose / RiseSeconds), r = 0.6f + 0.9f * p;
                _ring.transform.localScale = new Vector3(r, 1f, r);
                Vfx.SetColor(_ring, _ringColor * (1f - p));
                if (p >= 1f) EndRing();
            }
            return true;
        }

        /// True while the rise's ring is on the ground.
        public bool Ringed => _ring != null;

        void EndRing()
        {
            if (_ring == null) return;
            if (Application.isPlaying) Destroy(_ring.gameObject); else DestroyImmediate(_ring.gameObject);
            _ring = null;
        }

        void OnDestroy() => EndRing();

        void Set(NpcMotion m) { Motion = m; _time = 0f; }
    }
}
