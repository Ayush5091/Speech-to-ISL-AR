using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace ISL
{
    /// <summary>
    /// Keeps the signing avatar locked in front of the camera, instead of anchoring it
    /// to a detected surface (see <see cref="IslAvatarPlacer"/> for that mode - the two
    /// are mutually exclusive, enable exactly one).
    ///
    /// The trade-off is deliberate. A world-anchored avatar is the more convincing AR
    /// illusion, but it costs the user a floor-scan before anything can be signed, and
    /// it lets the interpreter slide out of frame the instant they turn their head. For
    /// a communication tool, the signs have to be legible at all times, so the avatar is
    /// treated as a heads-up interpreter that travels with the view.
    ///
    /// Framing targets the SIGNING SPACE - top of head down to the hips - rather than
    /// the full body. Scaling a whole 1.7m figure to fit a phone screen leaves the hands
    /// too small to read, and the legs carry no linguistic information in ISL.
    /// </summary>
    public sealed class IslAvatarViewAnchor : MonoBehaviour
    {
        [Header("Scene refs")]
        public GameObject AvatarRoot;
        public Camera ArCamera;

        [Header("Placement")]
        [Tooltip("Metres in front of the camera. Apparent size is held constant, so this " +
                 "changes depth/parallax feel rather than how big the avatar looks.")]
        [Range(0.5f, 5f)] public float Distance = 1.8f;

        [Tooltip("Track the camera's pitch so the avatar stays centred when looking up or " +
                 "down. Off = holds a fixed world height and follows yaw only.")]
        public bool FollowPitch = true;

        [Tooltip("Nudge the framing up (+) or down (-), as a fraction of screen height.")]
        [Range(-0.5f, 0.5f)] public float ScreenOffset = 0f;

        [Header("Framing")]
        [Tooltip("Fraction of the screen height the signing space should fill.")]
        [Range(0.2f, 1f)] public float ViewportFill = 0.72f;

        [Header("Motion")]
        [Tooltip("How fast the avatar catches up to the view. 0 = rigidly locked to the " +
                 "screen; lower values feel like a companion keeping pace.")]
        [Range(0f, 20f)] public float FollowSharpness = 6f;

        [Header("Visibility")]
        [Tooltip("Stay hidden until a sentence is actually ready to sign, and hide again " +
                 "whenever the mic reopens.")]
        public bool HideUntilSigning = true;

        [Tooltip("Seconds for the appear pop. 0 = snap in.")]
        [Range(0f, 0.6f)] public float AppearDuration = 0.18f;

        [Tooltip("Scale the avatar grows from as it appears.")]
        [Range(0.5f, 1f)] public float AppearFromScale = 0.86f;

        /// <summary>True once the first pose has been measured and framing is valid.</summary>
        public bool IsReady { get; private set; }

        // Body proportions, measured once at unit scale in bind pose. These are stable
        // across poses, unlike the body's POSITION - see CurrentMidWorld.
        float _unitSpan = 1f;
        float _unitSkullAboveHead;

        Animator _anim;
        Transform _hips, _head;

        Renderer[] _renderers = System.Array.Empty<Renderer>();
        bool _visible = true;
        float _appear = 1f;          // 0 = fully hidden, 1 = fully present

        // Watched so visibility can track the conversation. Held as fields purely to
        // unsubscribe cleanly.
        Speech.SpeechInput _speech;
        SignSequencePlayer _player;

        void Reset()
        {
            ArCamera = Camera.main;
            var player = FindAnyObjectByType<SignSequencePlayer>(FindObjectsInactive.Include);
            if (player != null) AvatarRoot = player.gameObject;
        }

        IEnumerator Start()
        {
            if (ArCamera == null) ArCamera = Camera.main;
            if (AvatarRoot == null)
            {
                var player = FindAnyObjectByType<SignSequencePlayer>(FindObjectsInactive.Include);
                if (player != null) AvatarRoot = player.gameObject;
            }
            if (AvatarRoot == null || ArCamera == null)
            {
                Debug.LogError("[ISL] IslAvatarViewAnchor needs AvatarRoot and ArCamera.", this);
                yield break;
            }

            // No surface to wait for in this mode. The GameObject stays active for good;
            // visibility is handled per-renderer so the Animator and the Playables graph
            // keep running even while hidden - the avatar is then already in the right
            // pose the instant it appears, instead of popping in mid-blend.
            AvatarRoot.transform.SetParent(null, worldPositionStays: true);
            AvatarRoot.SetActive(true);

            // Measure only after the Animator has evaluated once. Before its first update
            // the skeleton is at bind pose and the skinned bounds are stale, so the
            // proportions computed here would be wrong.
            yield return null;
            Measure();
            IsReady = true;

            // Snap to frame on the first update rather than gliding in from the origin.
            ApplyPose(instant: true);

            _renderers = AvatarRoot.GetComponentsInChildren<Renderer>(true);
            HookConversation();
            if (HideUntilSigning) SetVisible(false, instant: true);
        }

        /// <summary>
        /// Tie visibility to the conversation. Scene-composition wiring rather than
        /// pipeline logic: the anchor already owns whether and where the avatar shows up,
        /// so keeping the rule here avoids a fourth component that exists only to relay
        /// two events.
        /// </summary>
        void HookConversation()
        {
            if (!HideUntilSigning) return;

            _speech = FindAnyObjectByType<Speech.SpeechInput>();
            _player = AvatarRoot.GetComponent<SignSequencePlayer>();
            if (_player == null) _player = FindAnyObjectByType<SignSequencePlayer>(FindObjectsInactive.Include);

            // Hide as soon as the mic opens: while the user is still talking there is
            // nothing to sign, and an idle avatar standing there reads as a freeze.
            if (_speech != null) _speech.OnListeningStarted += HandleListening;

            // Appear on the first actual sign, not on the transcript. A sentence whose
            // words are all unresolved never plays, and popping in an avatar that then
            // does nothing is worse than staying hidden.
            if (_player != null) _player.OnSignStarted += HandleSignStarted;
        }

        void OnDestroy()
        {
            if (_speech != null) _speech.OnListeningStarted -= HandleListening;
            if (_player != null) _player.OnSignStarted -= HandleSignStarted;
        }

        void HandleListening() => SetVisible(false);
        void HandleSignStarted(string gloss) => SetVisible(true);

        /// <summary>
        /// Show or hide the avatar. Uses forceRenderingOff rather than disabling the
        /// renderers, so <see cref="TryGetAnimatedBounds"/> - which filters on
        /// Renderer.enabled - keeps working while the avatar is hidden.
        /// </summary>
        public void SetVisible(bool visible, bool instant = false)
        {
            _visible = visible;
            if (instant || AppearDuration <= 0f) _appear = visible ? 1f : 0f;
            ApplyRendererVisibility();
        }

        void ApplyRendererVisibility()
        {
            bool draw = _appear > 0.001f;
            for (int i = 0; i < _renderers.Length; i++)
                if (_renderers[i] != null) _renderers[i].forceRenderingOff = !draw;
        }

        // LateUpdate, not Update: Unity evaluates animation between the two, so by now the
        // skeleton holds this frame's pose and moving the root cannot lag it by a frame.
        void LateUpdate()
        {
            if (!IsReady) return;

            float target = _visible ? 1f : 0f;
            _appear = AppearDuration <= 0f
                ? target
                : Mathf.MoveTowards(_appear, target, Time.deltaTime / AppearDuration);
            ApplyRendererVisibility();

            ApplyPose(instant: FollowSharpness <= 0f);
        }

        /// <summary>Re-measure the signing space. Call after swapping the avatar model.</summary>
        [ContextMenu("Reframe")]
        public void Measure()
        {
            if (AvatarRoot == null) return;

            AvatarRoot.transform.localScale = Vector3.one;
            Physics.SyncTransforms();

            _anim = AvatarRoot.GetComponent<Animator>();
            _hips = (_anim != null && _anim.isHuman) ? _anim.GetBoneTransform(HumanBodyBones.Hips) : null;
            _head = (_anim != null && _anim.isHuman) ? _anim.GetBoneTransform(HumanBodyBones.Head) : null;

            if (!TryGetAnimatedBounds(out var bounds))
            {
                Debug.LogWarning("[ISL] No renderers to frame against.", this);
                return;
            }

            if (_hips == null || _head == null)
            {
                // Non-humanoid fallback: frame the upper half of the renderer bounds.
                _unitSpan = Mathf.Max(0.05f, bounds.size.y * 0.5f);
                _unitSkullAboveHead = 0f;
                return;
            }

            // Skull cap: how far the top of the head (hair included, which no bone
            // captures) sits above the Head bone. Measured in bind pose specifically -
            // that is the one pose where the hands are down and cannot contaminate
            // bounds.max.y, which during signing routinely rises above the head.
            _unitSkullAboveHead = Mathf.Max(0f, bounds.max.y - _head.position.y);

            // Head-to-hips is a body proportion, so it stays valid across poses and can
            // safely be cached as the reference for scale.
            _unitSpan = Mathf.Max(0.05f, (_head.position.y + _unitSkullAboveHead) - _hips.position.y);
        }

        /// <summary>
        /// The centre of the signing space, in world space, for the CURRENT pose.
        ///
        /// Recomputed every frame rather than cached, because the sign clips carry a
        /// large baked root offset - the same quirk <see cref="IslAvatarPlacer"/> notes,
        /// where the character sits well below its own transform origin. A midpoint
        /// captured in bind pose is roughly a metre out once a clip drives the rig, and
        /// the framing ends up pointing at the avatar's legs.
        ///
        /// Bones only, never renderer bounds: raised hands would otherwise drag the
        /// framing up and down on every sign.
        /// </summary>
        Vector3 CurrentMidWorld()
        {
            var t = AvatarRoot.transform;
            if (_hips == null || _head == null)
                return TryGetAnimatedBounds(out var b) ? b.center : t.position;

            float scale = t.lossyScale.y;
            float topY = _head.position.y + _unitSkullAboveHead * scale;
            return new Vector3(_hips.position.x, (topY + _hips.position.y) * 0.5f, _hips.position.z);
        }

        void ApplyPose(bool instant)
        {
            var cam = ArCamera.transform;

            var fwd = cam.forward;
            if (!FollowPitch)
            {
                fwd.y = 0f;
                if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            }
            fwd.Normalize();

            // Visible height at this distance. Because it scales linearly with Distance,
            // the resulting scale does too - so the avatar occupies the same slice of
            // screen whether it sits at 1m or 4m, and Distance only buys parallax.
            float viewHeight = 2f * Distance * Mathf.Tan(ArCamera.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float scale = (viewHeight * ViewportFill) / _unitSpan;

            var focus = cam.position + fwd * Distance + cam.up * (ScreenOffset * viewHeight);

            // Face the camera but stay upright - never inherit the camera's pitch or roll,
            // which would tip the avatar over as the user angles the phone.
            var toCam = cam.position - focus;
            toCam.y = 0f;
            var rot = toCam.sqrMagnitude > 1e-4f
                ? Quaternion.LookRotation(toCam.normalized, Vector3.up)
                : AvatarRoot.transform.rotation;

            var t = AvatarRoot.transform;

            // Exponential smoothing: framerate-independent, unlike a raw Lerp factor.
            float k = instant ? 1f : 1f - Mathf.Exp(-FollowSharpness * Time.deltaTime);

            // Rotation and scale first. The root-to-midpoint offset depends on both, and
            // Unity recomputes child world positions on access, so the bones read below
            // already reflect what is set here.
            t.rotation = instant ? rot : Quaternion.Slerp(t.rotation, rot, k);

            // Grow in slightly as the avatar appears. Never reaches zero, so the transform
            // stays non-degenerate while hidden and the bone maths below stays valid.
            float eased = _appear * _appear * (3f - 2f * _appear);          // smoothstep
            t.localScale = Vector3.one * scale * Mathf.Lerp(AppearFromScale, 1f, eased);

            // Solve for the position instead of predicting it: measure where the signing
            // midpoint actually lands and translate by the error. The offset is rigid
            // with respect to position, so this is exact in one step - and it cannot be
            // thrown off by the clips' baked root offset the way a cached offset was.
            var delta = CurrentMidWorld() - t.position;
            var target = focus - delta;
            t.position = instant ? target : Vector3.Lerp(t.position, target, k);
        }

        /// <summary>
        /// Bounds of the renderers that actually follow the skeleton.
        ///
        /// Only active renderers are considered, which matters here: the source model
        /// ships a second copy of every mesh, and including a frozen duplicate would
        /// inflate the measured height badly.
        /// </summary>
        bool TryGetAnimatedBounds(out Bounds bounds)
        {
            var bound = new List<Renderer>();
            var all = new List<Renderer>();
            foreach (var r in AvatarRoot.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled) continue;
                all.Add(r);
                if (r is SkinnedMeshRenderer smr && smr.bones != null && smr.bones.Length > 0)
                    bound.Add(r);
            }

            var use = bound.Count > 0 ? bound : all;
            if (use.Count == 0) { bounds = default; return false; }

            bounds = use[0].bounds;
            for (int i = 1; i < use.Count; i++) bounds.Encapsulate(use[i].bounds);
            return true;
        }
    }
}
