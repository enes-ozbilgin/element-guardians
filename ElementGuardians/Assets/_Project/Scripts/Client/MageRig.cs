using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using EG.Data;

namespace EG.Client
{
    /// Small Playables mixer: idle/move locomotion blend plus one-shot overlays (cast, hit, dash) and death.
    public sealed class MageAnimator : System.IDisposable
    {
        enum Slot { Idle, Move, Cast, Dash, Hit, Death, Count }

        PlayableGraph _graph;
        AnimationMixerPlayable _mixer;
        readonly AnimationClipPlayable[] _clips = new AnimationClipPlayable[(int)Slot.Count];
        readonly float[] _weights = new float[(int)Slot.Count];
        Slot _oneShot = Slot.Count; float _oneShotEnd;
        bool _dead;
        public bool Valid { get; }

        public MageAnimator(Animator animator, MageRig rig)
        {
            if (animator == null || rig == null || rig.Idle == null) return;
            _graph = PlayableGraph.Create("Mage");
            _graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
            _mixer = AnimationMixerPlayable.Create(_graph, (int)Slot.Count);
            var clips = new[] { rig.Idle, rig.Move, rig.Cast, rig.Dash, rig.Hit, rig.Death };
            for (int i = 0; i < clips.Length; i++)
            {
                var clip = clips[i] != null ? clips[i] : rig.Idle;
                _clips[i] = AnimationClipPlayable.Create(_graph, clip);
                _graph.Connect(_clips[i], 0, _mixer, i);
            }
            var output = AnimationPlayableOutput.Create(_graph, "Anim", animator);
            output.SetSourcePlayable(_mixer);
            _weights[(int)Slot.Idle] = 1f;
            _graph.Play();
            Valid = true;
        }

        public void Trigger(string what)
        {
            if (!Valid || _dead) return;
            var slot = what switch { "cast" => Slot.Cast, "dash" => Slot.Dash, "hit" => Slot.Hit, _ => Slot.Count };
            if (slot == Slot.Count) return;
            if (slot == Slot.Hit && _oneShot == Slot.Cast && Time.time < _oneShotEnd - 0.1f) return;   // don't cancel a cast for a flinch
            _oneShot = slot;
            _clips[(int)slot].SetTime(0);
            _oneShotEnd = Time.time + (float)_clips[(int)slot].GetAnimationClip().length;
        }

        public void Die()
        {
            if (!Valid || _dead) return;
            _dead = true;
            _clips[(int)Slot.Death].SetTime(0);
        }

        public void Revive() { _dead = false; }

        public void Update(float speed01)
        {
            if (!Valid) return;
            float dt = Time.deltaTime, k = 1f - Mathf.Exp(-dt * 12f);
            var target = new float[(int)Slot.Count];
            if (_dead) target[(int)Slot.Death] = 1f;
            else
            {
                bool shot = _oneShot != Slot.Count && Time.time < _oneShotEnd;
                float overlay = shot ? 1f : 0f;
                target[(int)Slot.Idle] = (1f - speed01) * (1f - overlay);
                target[(int)Slot.Move] = speed01 * (1f - overlay);
                if (shot) target[(int)_oneShot] = 1f;
                else _oneShot = Slot.Count;
            }
            float sum = 0f;
            for (int i = 0; i < _weights.Length; i++) { _weights[i] = Mathf.Lerp(_weights[i], target[i], k); sum += _weights[i]; }
            for (int i = 0; i < _weights.Length; i++) _mixer.SetInputWeight(i, sum > 0f ? _weights[i] / sum : 0f);
            if (_dead)
            {
                var death = _clips[(int)Slot.Death];
                if (death.GetTime() >= death.GetAnimationClip().length) death.SetTime(death.GetAnimationClip().length - 0.01f);
            }
        }

        public void Dispose() { if (_graph.IsValid()) _graph.Destroy(); }
    }
}
