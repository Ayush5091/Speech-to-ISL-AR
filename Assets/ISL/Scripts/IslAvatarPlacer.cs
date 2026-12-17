using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace ISL
{
    /// <summary>
    /// Stage 5 placement: finds a real-world surface, anchors the signing avatar to it,
    /// and keeps it facing the user like a live interpreter.
    ///
    /// The avatar stays hidden until a surface is confirmed - showing an unplaced avatar
    /// floating in empty space before tracking converges is a common AR demo failure.
    /// </summary>
    public sealed class IslAvatarPlacer : MonoBehaviour
    {
        [Header("Scene refs")]
        public GameObject AvatarRoot;
        public ARRaycastManager RaycastManager;
        public ARPlaneManager PlaneManager;
        public ARAnchorManager AnchorManager;
        public Camera ArCamera;

        [Header("Placement")]
        [Tooltip("Place on the first detected plane instead of waiting for a tap.")]
        public bool AutoPlaceOnFirstPlane = true;

        [Tooltip("If auto-placing, put the avatar this far in front of the user.")]
        [Range(0.8f, 5f)] public float PreferredDistance = 2.0f;

        [Tooltip("Allow tapping to move the avatar after it has been placed.")]
        public bool AllowRepositionByTap = true;

        [Header("Presentation")]
        [Tooltip("Real-world height in metres. ISL signing space reads best near life size.")]
        [Range(0.5f, 2.5f)] public float TargetHeightMeters = 1.7f;

        [Tooltip("Keep the avatar turned toward the user as they walk around it.")]
        public bool FaceUserContinuously = true;

        [Range(0.5f, 10f)] public float TurnSpeed = 3f;

        [Tooltip("Stop drawing detected planes once the avatar is anchored.")]
        public bool HidePlanesAfterPlacement = true;

        public bool IsPlaced { get; private set; }
        public event Action OnPlaced;

        ARAnchor _anchor;
        GameObject _fallbackHolder;
        bool _placementInFlight;
        readonly List<ARRaycastHit> _hits = new List<ARRaycastHit>();

        void Reset()
        {
            RaycastManager = FindAnyObjectByType<ARRaycastManager>();
            PlaneManager = FindAnyObjectByType<ARPlaneManager>();
            AnchorManager = FindAnyObjectByType<ARAnchorManager>();
            ArCamera = Camera.main;
        }

        void Awake()
        {
            if (RaycastManager == null) RaycastManager = FindAnyObjectByType<ARRaycastManager>();
            if (PlaneManager == null) PlaneManager = FindAnyObjectByType<ARPlaneManager>();
            if (AnchorManager == null) AnchorManager = FindAnyObjectByType<ARAnchorManager>();
            if (ArCamera == null) ArCamera = Camera.main;

            if (AvatarRoot != null) AvatarRoot.SetActive(false);
        }

        void Update()
        {
            if (!IsPlaced && AutoPlaceOnFirstPlane && TryAutoPlace()) return;

            if (TryGetTap(out var screenPos))
            {
                if (!IsPlaced || AllowRepositionByTap) TryPlaceAtScreenPoint(screenPos);
            }

            if (IsPlaced && FaceUserContinuously) FaceUser();
        }

        /// <summary>
        /// Keep the soles on the anchor plane after the Animator has posed the skeleton.
        ///
        /// Needed because the source model carries a baked root offset: the character sits
        /// about 0.75m below its own transform origin, so a correctly placed anchor still
        /// renders the avatar sunk into the floor once a clip drives the rig. Running in
        /// LateUpdate means we correct the final pose, whatever clip produced it.
        /// </summary>
        void LateUpdate()
        {
            if (IsPlaced) SeatFeetOnSurface();
        }

        // ---- input ----

        bool TryGetTap(out Vector2 screenPos)
        {
            screenPos = default;

            var touch = Touchscreen.current;
            if (touch != null && touch.primaryTouch.press.wasPressedThisFrame)
                screenPos = touch.primaryTouch.position.ReadValue();
            else
            {
                var mouse = Mouse.current;               // editor / XR Simulation
                if (mouse != null && mouse.leftButton.wasPressedThisFrame)
                    screenPos = mouse.position.ReadValue();
                else return false;
            }

            // Do not place through the UI overlay.
            if (EventSystem.current != null &&
                EventSystem.current.IsPointerOverGameObject()) return false;

            return true;
        }

        // ---- placement ----

        /// <summary>Drop the avatar in front of the user as soon as any plane is usable.</summary>
        bool TryAutoPlace()
        {
            if (RaycastManager == null || ArCamera == null) return false;

            // Aim slightly below the view centre so we hit the floor ahead, not the far wall.
            var probe = new Vector2(Screen.width * 0.5f, Screen.height * 0.35f);
            if (!RaycastManager.Raycast(probe, _hits, TrackableType.PlaneWithinPolygon)) return false;

            Place(ChooseHit(_hits));
            return true;
        }

        void TryPlaceAtScreenPoint(Vector2 screenPos)
        {
            if (RaycastManager == null) return;
            if (!RaycastManager.Raycast(screenPos, _hits, TrackableType.PlaneWithinPolygon)) return;
            Place(ChooseHit(_hits));
        }

        /// <summary>
        /// Prefer a horizontal plane near the user's preferred conversational distance.
        /// Hits come back sorted by distance, so the first horizontal hit past a sane
        /// minimum is usually the floor rather than the user's own desk edge.
        /// </summary>
        ARRaycastHit ChooseHit(List<ARRaycastHit> hits)
        {
            foreach (var h in hits)
            {
                var plane = PlaneManager != null ? PlaneManager.GetPlane(h.trackableId) : null;
                bool horizontal = plane == null ||
                                  plane.alignment == PlaneAlignment.HorizontalUp ||
                                  plane.alignment == PlaneAlignment.HorizontalDown;
                if (horizontal && h.distance >= 0.5f) return h;
            }
            return hits[0];
        }

        void Place(ARRaycastHit hit) => PlaceAtPose(hit.pose);

        /// <summary>
        /// Anchor the avatar at an explicit world pose. Used by the raycast paths, and
        /// callable directly to restore a previously saved placement or to place from UI.
        /// </summary>
        public async void PlaceAtPose(Pose pose)
        {
            if (AvatarRoot == null || _placementInFlight) return;
            _placementInFlight = true;
            try { await PlaceAtPoseInternal(pose); }
            finally { _placementInFlight = false; }
        }

        async Awaitable PlaceAtPoseInternal(Pose pose)
        {
            var position = pose.position;

            // Pull the avatar toward the preferred distance along the ground, so it is not
            // standing on the user's toes when the nearest plane point is very close.
            if (ArCamera != null)
            {
                var camGround = new Vector3(ArCamera.transform.position.x, position.y, ArCamera.transform.position.z);
                var away = position - camGround;
                if (away.sqrMagnitude > 0.0001f)
                {
                    float d = away.magnitude;
                    if (d < PreferredDistance * 0.6f)
                        position = camGround + away.normalized * (PreferredDistance * 0.6f);
                }
            }

            ReleaseAnchor();

            // Anchor first, then parent the avatar to it, so ARCore keeps the avatar
            // locked to the surface as its understanding of the world is refined.
            //
            // AR Foundation 6 requires TryAddAnchorAsync: adding an ARAnchor component at
            // runtime silently fails to register with the anchor subsystem, leaving a
            // GameObject that looks anchored but drifts as tracking is refined.
            Transform anchorTransform = null;
            if (AnchorManager != null && AnchorManager.subsystem != null)
            {
                var res = await AnchorManager.TryAddAnchorAsync(new Pose(position, Quaternion.identity));
                if (res.status.IsSuccess() && res.value != null)
                {
                    _anchor = res.value;
                    _anchor.gameObject.name = "ISL_Anchor";
                    anchorTransform = _anchor.transform;
                }
            }

            if (anchorTransform == null)
            {
                // No anchor subsystem (XR Simulation, or anchors unsupported): still place
                // the avatar so the app stays usable, but it is not world-locked.
                Debug.LogWarning("[ISL] Anchor subsystem unavailable - placing without a tracked anchor.");
                _fallbackHolder = new GameObject("ISL_Anchor_Untracked");
                _fallbackHolder.transform.SetPositionAndRotation(position, Quaternion.identity);
                anchorTransform = _fallbackHolder.transform;
            }

            AvatarRoot.transform.SetParent(anchorTransform, worldPositionStays: false);
            AvatarRoot.transform.localPosition = Vector3.zero;
            AvatarRoot.SetActive(true);

            // Measure only after the Animator has evaluated once. Before its first update
            // the bones sit at bind pose and the skinned bounds are stale, so scaling and
            // foot-seating computed here would both be wrong.
            await Awaitable.NextFrameAsync();
            if (AvatarRoot == null) return;

            ApplyRealWorldScale();
            FaceUser(instant: true);

            if (!IsPlaced)
            {
                IsPlaced = true;
                if (HidePlanesAfterPlacement) SetPlanesVisible(false);
                OnPlaced?.Invoke();
            }
            Debug.Log("[ISL] Avatar anchored at " + position.ToString("F2"));
        }

        void ReleaseAnchor()
        {
            if (_anchor == null && _fallbackHolder == null) return;
            if (AvatarRoot != null) AvatarRoot.transform.SetParent(null, worldPositionStays: true);

            if (_anchor != null)
            {
                if (AnchorManager != null) AnchorManager.TryRemoveAnchor(_anchor);
                else Destroy(_anchor.gameObject);
                _anchor = null;
            }
            if (_fallbackHolder != null) { Destroy(_fallbackHolder); _fallbackHolder = null; }
        }

        /// <summary>
        /// Renderers that actually follow the skeleton. Model files often ship a second,
        /// unbound copy of the mesh; including it in a bounds calculation inflates the
        /// result badly, because the frozen copy sits at a different height.
        /// </summary>
        static List<Renderer> GetAnimatedRenderers(GameObject root)
        {
            var bound = new List<Renderer>();
            var all = new List<Renderer>();
            foreach (var r in root.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled) continue;
                all.Add(r);
                if (r is SkinnedMeshRenderer smr && smr.bones != null && smr.bones.Length > 0)
                    bound.Add(r);
            }
            return bound.Count > 0 ? bound : all;
        }

        /// <summary>Rescale so the avatar's rendered height matches TargetHeightMeters.</summary>
        void ApplyRealWorldScale()
        {
            var rends = GetAnimatedRenderers(AvatarRoot);
            if (rends.Count == 0) return;

            AvatarRoot.transform.localScale = Vector3.one;
            Physics.SyncTransforms();

            var b = rends[0].bounds;
            for (int i = 1; i < rends.Count; i++) b.Encapsulate(rends[i].bounds);
            if (b.size.y <= 0.001f) return;

            float k = TargetHeightMeters / b.size.y;
            AvatarRoot.transform.localScale = Vector3.one * k;

            SeatFeetOnSurface();
        }

        /// <summary>
        /// Drop the avatar so its soles rest on the anchor plane.
        ///
        /// Uses skeleton bones rather than renderer bounds: SkinnedMeshRenderer bounds are
        /// still bind-pose values on the frame the avatar is activated, because the Animator
        /// has not evaluated yet. Seating off those bounds buries the avatar in the floor.
        /// Bone transforms are correct immediately.
        /// </summary>
        void SeatFeetOnSurface()
        {
            var anim = AvatarRoot.GetComponent<Animator>();
            if (anim == null || !anim.isHuman) return;

            float soleY = float.MaxValue;
            foreach (var bone in new[] { HumanBodyBones.LeftToes, HumanBodyBones.RightToes,
                                         HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot })
            {
                var t = anim.GetBoneTransform(bone);
                if (t != null) soleY = Mathf.Min(soleY, t.position.y);
            }
            if (soleY == float.MaxValue) return;

            // Ankle/toe joints sit slightly above the sole; allow for that at current scale.
            float ankleToSole = 0.04f * (AvatarRoot.transform.lossyScale.y / 1f);

            float surfaceY = AvatarRoot.transform.parent != null
                ? AvatarRoot.transform.parent.position.y
                : AvatarRoot.transform.position.y;

            float correction = surfaceY - (soleY - ankleToSole);
            AvatarRoot.transform.position += Vector3.up * correction;
        }

        void FaceUser(bool instant = false)
        {
            if (ArCamera == null || AvatarRoot == null) return;

            var toUser = ArCamera.transform.position - AvatarRoot.transform.position;
            toUser.y = 0f;                                   // yaw only - never tip the avatar
            if (toUser.sqrMagnitude < 0.0004f) return;

            var target = Quaternion.LookRotation(toUser.normalized, Vector3.up);
            AvatarRoot.transform.rotation = instant
                ? target
                : Quaternion.Slerp(AvatarRoot.transform.rotation, target, Time.deltaTime * TurnSpeed);
        }

        void SetPlanesVisible(bool visible)
        {
            if (PlaneManager == null) return;
            foreach (var plane in PlaneManager.trackables)
                plane.gameObject.SetActive(visible);
            PlaneManager.enabled = visible;
        }

        /// <summary>Clear the placement so the user can re-scan and place again.</summary>
        public void ResetPlacement()
        {
            ReleaseAnchor();
            if (AvatarRoot != null) AvatarRoot.SetActive(false);
            IsPlaced = false;
            if (PlaneManager != null) { PlaneManager.enabled = true; SetPlanesVisible(true); }
        }
    }
}
