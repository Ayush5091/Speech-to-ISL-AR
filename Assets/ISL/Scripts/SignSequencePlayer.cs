using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace ISL
{
    /// <summary>
    /// Plays an arbitrary runtime sequence of sign clips on a humanoid Animator.
    ///
    /// Uses the Playables API rather than an Animator Controller on purpose: the
    /// vocabulary is data, and an AnimatorController would need a state per gloss,
    /// authored ahead of time, with no way to add states at runtime. Here the clip
    /// list is decided per sentence.
    ///
    /// Signs are recorded in isolation, so consecutive clips are cross-faded to
    /// approximate co-articulation and avoid a visible snap between handshapes.
    /// </summary>
    [RequireComponent(typeof(Animator))]
    public sealed class SignSequencePlayer : MonoBehaviour
    {
        [Tooltip("Seconds of overlap between consecutive signs.")]
        [Range(0f, 0.5f)] public float BlendDuration = 0.18f;

        [Tooltip("Playback rate multiplier. >1 signs faster.")]
        [Range(0.25f, 3f)] public float Speed = 1f;

        [Tooltip("Extra pause held after each sign, so signs read as separate units.")]
        [Range(0f, 0.5f)] public float InterSignPause = 0.06f;

        [Header("Rest pose")]
        [Tooltip("Standing/idle clip. The avatar holds this before and after signing. " +
                 "Leave empty to freeze on the final sign instead.")]
        public AnimationClip RestClip;

        [Tooltip("Beat held on the final sign before returning to rest, so the last " +
                 "handshape is readable rather than snatched away.")]
        [Range(0f, 2f)] public float RestHoldDelay = 0.45f;

        [Tooltip("Seconds to ease back into the rest pose.")]
        [Range(0.05f, 1f)] public float RestBlendDuration = 0.35f;

        public bool IsPlaying { get; private set; }

        /// <summary>Fires as each sign begins, with its gloss. Use to drive on-screen captions.</summary>
        public event Action<string> OnSignStarted;
        /// <summary>The avatar starts moving. Paired with <see cref="OnSequenceComplete"/>.</summary>
        public event Action OnSequenceStarted;
        /// <summary>Back at rest - after a full sentence or an <see cref="Interrupt"/>.</summary>
        public event Action OnSequenceComplete;

        /// <summary>
        /// A sentence arrived while the avatar was not yet placed, and is being held.
        /// Surface this in the UI - otherwise the app looks like it ignored the user.
        /// </summary>
        public event Action OnSequenceDeferred;

        Animator _animator;
        PlayableGraph _graph;
        AnimationMixerPlayable _mixer;
        readonly AnimationClipPlayable[] _slots = new AnimationClipPlayable[2];
        readonly bool[] _slotValid = new bool[2];
        int _active;
        Coroutine _routine;

        /// <summary>Sentence received before the avatar was placed. Only the latest is kept.</summary>
        IReadOnlyList<SignStep> _pending;

        void Awake()
        {
            _animator = GetComponent<Animator>();

            _graph = PlayableGraph.Create("ISL_SignGraph");
            _graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);

            _mixer = AnimationMixerPlayable.Create(_graph, 2);
            var output = AnimationPlayableOutput.Create(_graph, "ISL_Output", _animator);
            output.SetSourcePlayable(_mixer);
            _graph.Play();

            // Stand from the very first frame. With no input at weight 1 the mixer
            // leaves the skeleton at bind pose - a stiff A-pose with the arms out,
            // which reads as a broken avatar rather than a person waiting to sign.
            if (RestClip != null) SnapToRest();
        }

        void OnDestroy()
        {
            if (_graph.IsValid()) _graph.Destroy();
        }

        // Flushes a sentence that arrived before AR placement made the avatar visible.
        // Awake is guaranteed to have run by now, so the graph exists.
        void OnEnable()
        {
            if (_pending == null) return;
            var steps = _pending;
            _pending = null;
            Play(steps);
        }

        // A coroutine dies silently with its object. Without this, anything waiting
        // for OnSequenceComplete (the HUD hiding its buttons) would wait forever.
        void OnDisable()
        {
            if (!IsPlaying) return;
            _routine = null;
            IsPlaying = false;
            OnSequenceComplete?.Invoke();
        }

        public void Play(IReadOnlyList<SignStep> steps)
        {
            Stop();
            if (steps == null || steps.Count == 0) { OnSequenceComplete?.Invoke(); return; }

            // The avatar stays hidden until AR placement succeeds, and starting a
            // coroutine on an inactive object throws. Hold the sentence instead of
            // dropping it: on first run the natural order is to speak and then place,
            // and losing that first sentence reads as the app ignoring the user.
            if (!isActiveAndEnabled)
            {
                _pending = steps;
                OnSequenceDeferred?.Invoke();
                return;
            }

            _routine = StartCoroutine(Run(steps));
        }

        public void Stop()
        {
            if (_routine != null) { StopCoroutine(_routine); _routine = null; }
            IsPlaying = false;
        }

        /// <summary>
        /// Cut the sentence short at the user's request. Unlike <see cref="Stop"/>, which
        /// is the hand-over between sentences, this eases back to standing and reports
        /// completion, so the avatar does not freeze mid-handshape.
        /// </summary>
        public void Interrupt()
        {
            _pending = null;
            if (!IsPlaying) return;
            if (_routine != null) { StopCoroutine(_routine); _routine = null; }
            _routine = StartCoroutine(InterruptRoutine());
        }

        IEnumerator InterruptRoutine()
        {
            if (RestClip != null) yield return FadeToRest();
            IsPlaying = false;
            _routine = null;
            OnSequenceComplete?.Invoke();
        }

        IEnumerator Run(IReadOnlyList<SignStep> steps)
        {
            IsPlaying = true;
            OnSequenceStarted?.Invoke();

            for (int i = 0; i < steps.Count; i++)
            {
                var step = steps[i];
                if (step.Clip == null) continue;

                int incoming = 1 - _active;
                ReleaseSlot(incoming);

                var playable = AnimationClipPlayable.Create(_graph, step.Clip);
                playable.SetApplyFootIK(false);
                playable.SetSpeed(Speed);
                _slots[incoming] = playable;
                _slotValid[incoming] = true;

                _graph.Connect(playable, 0, _mixer, incoming);

                OnSignStarted?.Invoke(step.Gloss);

                // With a rest clip resident there is a real pose to leave, so the first
                // sign eases out of standing over the full blend. Without one there is
                // nothing to fade from, and a long fade would just look like a delay.
                float blend = (i == 0 && RestClip == null)
                    ? Mathf.Min(BlendDuration, 0.08f)
                    : BlendDuration;
                float t = 0f;
                while (t < blend)
                {
                    t += Time.deltaTime;
                    float w = Mathf.Clamp01(t / blend);
                    _mixer.SetInputWeight(incoming, w);
                    _mixer.SetInputWeight(_active, 1f - w);
                    yield return null;
                }
                _mixer.SetInputWeight(incoming, 1f);
                _mixer.SetInputWeight(_active, 0f);

                ReleaseSlot(_active);
                _active = incoming;

                // Hold the remainder of the clip, minus the window the NEXT sign will
                // spend blending in - otherwise every sign runs long by one blend.
                float duration = step.Clip.length / Mathf.Max(0.01f, Speed);
                float nextBlend = (i < steps.Count - 1) ? BlendDuration : 0f;
                float hold = Mathf.Max(0f, duration - blend - nextBlend) + InterSignPause;
                if (hold > 0f) yield return new WaitForSeconds(hold);
            }

            // Something must always drive the skeleton: fading the mixer to zero leaves
            // the pose undefined and corrupts the skinned bounds. So rather than fading
            // out, hand over to the rest clip - which also stops the avatar freezing
            // forever on the last handshape once a sentence ends.
            if (RestClip != null)
            {
                if (RestHoldDelay > 0f) yield return new WaitForSeconds(RestHoldDelay);
                yield return FadeToRest();
            }
            else
            {
                _mixer.SetInputWeight(_active, 1f);
            }

            IsPlaying = false;
            _routine = null;
            OnSequenceComplete?.Invoke();
        }

        /// <summary>Put the rest clip on immediately, with no blend. Used at startup.</summary>
        void SnapToRest()
        {
            ReleaseSlot(_active);
            var p = AnimationClipPlayable.Create(_graph, RestClip);
            p.SetApplyFootIK(false);
            p.SetSpeed(Speed);
            _slots[_active] = p;
            _slotValid[_active] = true;
            _graph.Connect(p, 0, _mixer, _active);
            _mixer.SetInputWeight(_active, 1f);
            _mixer.SetInputWeight(1 - _active, 0f);
        }

        /// <summary>Ease from whatever is showing back into the standing pose.</summary>
        IEnumerator FadeToRest()
        {
            int incoming = 1 - _active;
            ReleaseSlot(incoming);

            var p = AnimationClipPlayable.Create(_graph, RestClip);
            p.SetApplyFootIK(false);
            p.SetSpeed(Speed);
            _slots[incoming] = p;
            _slotValid[incoming] = true;
            _graph.Connect(p, 0, _mixer, incoming);

            float blend = Mathf.Max(0.01f, RestBlendDuration);
            float t = 0f;
            while (t < blend)
            {
                t += Time.deltaTime;
                float w = Mathf.Clamp01(t / blend);
                _mixer.SetInputWeight(incoming, w);
                _mixer.SetInputWeight(_active, 1f - w);
                yield return null;
            }
            _mixer.SetInputWeight(incoming, 1f);
            _mixer.SetInputWeight(_active, 0f);

            ReleaseSlot(_active);
            _active = incoming;
        }

        void ReleaseSlot(int index)
        {
            if (!_slotValid[index]) return;
            if (_slots[index].IsValid())
            {
                _graph.Disconnect(_mixer, index);
                _slots[index].Destroy();
            }
            _slotValid[index] = false;
            _mixer.SetInputWeight(index, 0f);
        }

        /// <summary>Total wall-clock time a sequence will take, accounting for blend overlap.</summary>
        public float EstimateDuration(IReadOnlyList<SignStep> steps)
        {
            if (steps == null || steps.Count == 0) return 0f;
            float total = 0f;
            foreach (var s in steps)
                if (s.Clip != null) total += s.Clip.length / Mathf.Max(0.01f, Speed) + InterSignPause;
            total -= BlendDuration * Mathf.Max(0, steps.Count - 1);
            return Mathf.Max(0f, total);
        }
    }
}
