using System;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using CommonUsages = UnityEngine.XR.CommonUsages;

namespace ISL
{
    /// <summary>Controller calibration and placement, independent of camera detection.</summary>
    public sealed class QuestShowcase : MonoBehaviour
    {
        public Transform Head;
        public GameObject Avatar;
        public IslTranslatorController Translator;
        public float PersonHeight = 1.7f;
        public float SideClearance = 0.85f;
        public float AutomaticSideClearance = .65f;
        public bool PlaceOnRight = true;
        public bool FollowDetectedPerson;
        [NonSerialized] public bool PlaceOnSpeech;
        public bool HasRecentPerson => candidateSeen && Time.unscaledTime - candidateTime < 2f;
        public bool HasPlacement { get; private set; }
        public string Status { get; private set; } = "Point at the person's feet; press right trigger to place the avatar beside them.";
        public event Action<string> StatusChanged;
        public event Action DetectionToggleRequested;
        public event Action MicrophoneRequested;
        public event Action RecenterRequested;
        Vector3 personFeet, target;
        Vector3 initialScale;
        float modelHeight;
        float lowestLocal;
        bool previousTrigger, previousPrimary, previousSecondary, previousLeftPrimary, previousLeftSecondary;
        Animator animator;
        Transform leftFoot, rightFoot;
        float lastDetection;
        bool candidateSeen;
        float candidateTime, candidateHeight;
        Vector3 candidateFeet;
        InputActionMap controllerActions;
        static InputActionAsset controllerAsset;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
        static void LoadControllerBindings()
        {
            // Load the imported action asset before XR attaches action sets at startup.
            // OnEnable only enables these existing bindings; it must not invent them later.
            controllerAsset = Resources.Load<InputActionAsset>("ISLQuestControls");
        }

        void OnEnable()
        {
            if (controllerActions == null)
            {
                if (controllerAsset == null) LoadControllerBindings();
                if (controllerAsset == null) { Debug.LogError("[ISL] Quest controller bindings asset missing."); return; }
                controllerActions = controllerAsset.FindActionMap("ISLQuestControls", true);
            }
            controllerActions.Enable();
        }
        void OnDisable() => controllerActions?.Disable();
        void OnDestroy() => controllerActions?.Disable();

        void Start()
        {
            if (Head == null && Camera.main != null) Head = Camera.main.transform;
            // This scene responds to speech; never inherit sample autoplay from a prefab.
            if (Translator != null) Translator.PlayOnStart = false;
            if (Avatar == null) { SetStatus("Avatar missing"); return; }
            initialScale = Avatar.transform.localScale;
            Avatar.SetActive(true);
            animator = Avatar.GetComponent<Animator>();
            if (animator != null && animator.isHuman)
            {
                leftFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                rightFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
            }
            var renderers = Avatar.GetComponentsInChildren<SkinnedMeshRenderer>();
            Bounds bounds = new Bounds(); bool found = false;
            foreach (var renderer in renderers)
            {
                if (!renderer.enabled) continue;
                if (!found) { bounds = renderer.bounds; found = true; }
                else bounds.Encapsulate(renderer.bounds);
            }
            modelHeight = found ? bounds.size.y : 1.7f;
            lowestLocal = found ? bounds.min.y - Avatar.transform.position.y : 0;
            Avatar.SetActive(false);
            var systems = new System.Collections.Generic.List<XRInputSubsystem>();
            SubsystemManager.GetSubsystems(systems);
            foreach (var system in systems) system.TrySetTrackingOriginMode(TrackingOriginModeFlags.Floor);
        }

        void Update()
        {
            if (Head == null || Avatar == null) return;
            var right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            var left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            right.TryGetFeatureValue(CommonUsages.triggerButton, out bool trigger);
            right.TryGetFeatureValue(CommonUsages.primaryButton, out bool primary);
            right.TryGetFeatureValue(CommonUsages.secondaryButton, out bool secondary);
            left.TryGetFeatureValue(CommonUsages.primaryButton, out bool leftPrimary);
            left.TryGetFeatureValue(CommonUsages.secondaryButton, out bool leftSecondary);
            right.TryGetFeatureValue(CommonUsages.gripButton, out bool grip);
            // OpenXR exposes triggerPressed + analogue trigger; the legacy bool
            // feature is not consistently present on every Touch controller layout.
            right.TryGetFeatureValue(CommonUsages.trigger, out float triggerAxis);
            trigger |= triggerAxis >= .55f || InputPressed(UnityEngine.InputSystem.XR.XRController.rightHand, "triggerPressed", "trigger");
            primary |= InputPressed(UnityEngine.InputSystem.XR.XRController.rightHand, "primaryButton");
            secondary |= InputPressed(UnityEngine.InputSystem.XR.XRController.rightHand, "secondaryButton");
            leftPrimary |= InputPressed(UnityEngine.InputSystem.XR.XRController.leftHand, "primaryButton");
            leftSecondary |= InputPressed(UnityEngine.InputSystem.XR.XRController.leftHand, "secondaryButton");
            grip = IsRightGripHeld();
            if (trigger && !previousTrigger) PlaceFromController();
            if (primary && !previousPrimary) MicrophoneRequested?.Invoke();
            if (secondary && !previousSecondary) Translator?.StopSigning();
            if (leftPrimary && !previousLeftPrimary) DetectionToggleRequested?.Invoke();
            if (leftSecondary && !previousLeftSecondary) RecenterRequested?.Invoke();
            if (!grip) MoveAvatar(RightStick(), Time.unscaledDeltaTime);
            previousTrigger = trigger; previousPrimary = primary;
            previousSecondary = secondary; previousLeftPrimary = leftPrimary;
            previousLeftSecondary = leftSecondary;
            if (Keyboard.current != null && Keyboard.current.pKey.wasPressedThisFrame) PlaceAhead();
            if (HasPlacement)
            {
                Avatar.transform.position = Vector3.Lerp(Avatar.transform.position, target, 1f - Mathf.Exp(-5f * Time.unscaledDeltaTime));
                var facing = Head.position - Avatar.transform.position; facing.y = 0;
                if (facing.sqrMagnitude > .01f)
                    Avatar.transform.rotation = Quaternion.Slerp(Avatar.transform.rotation, Quaternion.LookRotation(facing), 1f - Mathf.Exp(-4f * Time.unscaledDeltaTime));
                if (FollowDetectedPerson && lastDetection > 0 && Time.unscaledTime - lastDetection > 2f)
                { lastDetection = 0; SetStatus("Person lost; holding last placement. Select again or use controller placement."); }
            }
        }

        void LateUpdate()
        {
            if (!HasPlacement || leftFoot == null || rightFoot == null) return;
            // Imported rig has an offset; keep its foot bones at the selected floor.
            float feet = Mathf.Min(leftFoot.position.y, rightFoot.position.y);
            Avatar.transform.position += Vector3.up * (target.y + .07f - feet);
        }

        public bool TryControllerRay(out Ray ray)
        {
            var controller = UnityEngine.InputSystem.XR.XRController.rightHand;
            var aimPosition = controller?.TryGetChildControl<Vector3Control>("pointerPosition");
            var aimRotation = controller?.TryGetChildControl<QuaternionControl>("pointerRotation");
            var tracking = controller?.TryGetChildControl<ButtonControl>("isTracked");
            if (aimPosition != null && aimRotation != null && tracking != null && tracking.isPressed)
            {
                var space = Head != null ? Head.parent : null;
                var aimOrigin = aimPosition.ReadValue(); var direction = aimRotation.ReadValue() * Vector3.forward;
                ray = new Ray(space != null ? space.TransformPoint(aimOrigin) : aimOrigin,
                    space != null ? space.TransformDirection(direction) : direction);
                return true;
            }
            var device = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            if (device.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) && tracked &&
                device.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 position) &&
                device.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion rotation))
            {
                // Device poses are relative to the tracking space containing the headset camera.
                var space = Head.parent;
                ray = new Ray(space != null ? space.TransformPoint(position) : position,
                    space != null ? space.TransformDirection(rotation * Vector3.forward) : rotation * Vector3.forward);
                return true;
            }
            ray = Head != null ? new Ray(Head.position, Head.forward) : new Ray(Vector3.zero, Vector3.forward); return false;
        }
        static bool InputPressed(UnityEngine.InputSystem.InputDevice device, string button, string axis = null)
        {
            return device?.TryGetChildControl<ButtonControl>(button)?.isPressed == true ||
                (axis != null && (device?.TryGetChildControl<AxisControl>(axis)?.ReadValue() ?? 0) >= .55f);
        }
        public bool IsRightGripHeld()
        {
            var right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            right.TryGetFeatureValue(CommonUsages.gripButton, out bool pressed);
            right.TryGetFeatureValue(CommonUsages.grip, out float value);
            return pressed || value >= .65f || InputPressed(UnityEngine.InputSystem.XR.XRController.rightHand, "gripPressed", "grip");
        }
        public Vector2 RightStick()
        {
            var control = UnityEngine.InputSystem.XR.XRController.rightHand?.TryGetChildControl<Vector2Control>("thumbstick");
            if (control != null) return control.ReadValue();
            InputDevices.GetDeviceAtXRNode(XRNode.RightHand).TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 stick);
            return stick;
        }

        /// <summary>Thumbstick movement in metres, relative to the viewer, without moving the camera.</summary>
        public void MoveAvatar(Vector2 stick, float seconds)
        {
            if (!HasPlacement || Head == null || stick.sqrMagnitude < .04f || seconds <= 0) return;
            var forward = Vector3.ProjectOnPlane(Head.forward, Vector3.up).normalized;
            if (forward.sqrMagnitude < .01f) return;
            FollowDetectedPerson = false;
            var offset = (forward * stick.y + Vector3.Cross(Vector3.up, forward) * stick.x) * (.8f * Mathf.Min(seconds, .1f));
            var next = personFeet + offset;
            if (Vector3.ProjectOnPlane(next - Head.position, Vector3.up).magnitude > 6f) return;
            PlaceBeside(next, PersonHeight);
        }

        public void PlaceFromController()
        {
            TryControllerRay(out Ray ray);
            var hud = GetComponent<QuestShowcaseHud>();
            if (hud != null && hud.TrySelectButton(ray)) return;
            if (IsRightGripHeld()) return; // Gripping may click UI, but must not relocate the avatar.
            if (Physics.Raycast(ray, out var uiHit, 8f) && uiHit.collider.GetComponent<QuestShowcaseButton>() is QuestShowcaseButton button)
            { button.Activate(); return; }
            // Floor is y=0 in the floor-level tracking space; this fallback uses manual calibration.
            float floor = Head.parent != null ? Head.parent.position.y : 0;
            if (!new Plane(Vector3.up, new Vector3(0, floor, 0)).Raycast(ray, out float distance) || distance > 6 || distance < .3f)
            { SetStatus("Aim down at the floor within 6 metres."); return; }
            FollowDetectedPerson = false;
            PlaceBeside(ray.GetPoint(distance), PersonHeight);
            SetStatus("Ready. A: listen; B: stop signing; Y: bring controls here. Right stick moves avatar.");
        }

        public void PlaceAhead()
        {
            var forward = Vector3.ProjectOnPlane(Head.forward, Vector3.up).normalized;
            var point = Head.position + forward * 2.2f;
            point.y = Head.parent != null ? Head.parent.position.y : 0;
            FollowDetectedPerson = false; PlaceBeside(point, PersonHeight);
            SetStatus("Avatar placed beside the selected floor position.");
        }

        public void PlaceBeside(Vector3 feet, float height)
        {
            if (!IsFinite(feet) || float.IsNaN(height) || float.IsInfinity(height) || modelHeight <= .01f) return;
            personFeet = feet; PersonHeight = Mathf.Clamp(height, .8f, 2.2f);
            var toPerson = Vector3.ProjectOnPlane(feet - Head.position, Vector3.up).normalized;
            if (toPerson.sqrMagnitude < .01f) toPerson = Vector3.forward;
            var right = Vector3.Cross(Vector3.up, toPerson);
            float clearance = PlaceOnSpeech ? Mathf.Clamp(AutomaticSideClearance, .55f, .8f) : SideClearance;
            target = feet + right * (PlaceOnRight ? clearance : -clearance);
            Avatar.transform.localScale = initialScale * (PersonHeight / modelHeight);
            if (!HasPlacement) Avatar.transform.position = target - Vector3.up * lowestLocal * (PersonHeight / modelHeight);
            HasPlacement = true; Avatar.SetActive(true);
        }
        public void AcceptDetection(Vector3 feet, float height)
        {
            if (!FollowDetectedPerson) return;
            if (!IsFinite(feet) || float.IsNaN(height) || float.IsInfinity(height) || height < .8f || height > 2.2f) return;
            if (HasPlacement && Vector3.Distance(feet, personFeet) > 1.5f && Time.unscaledTime - lastDetection < 2f) return;
            candidateSeen = true; candidateTime = Time.unscaledTime; candidateFeet = feet; candidateHeight = height;
            if (PlaceOnSpeech && !HasPlacement) return;
            PlaceBeside(feet, HasPlacement ? Mathf.Lerp(PersonHeight,height,.2f) : height); lastDetection = Time.unscaledTime;
            if (!PlaceOnSpeech) SetStatus("Person detected; estimated height " + PersonHeight.ToString("F2") + " m. X: lock position.");
        }
        public bool PlaceAtDetectedPerson()
        {
            if (!HasRecentPerson) return false;
            PlaceBeside(candidateFeet, candidateHeight);
            lastDetection = Time.unscaledTime;
            return HasPlacement;
        }
        public void SetHeight(float value) { if (HasPlacement) PlaceBeside(personFeet, value); else PersonHeight = Mathf.Clamp(value,.8f,2.2f); }
        public void SwapSide() { PlaceOnRight = !PlaceOnRight; if (HasPlacement) PlaceBeside(personFeet, PersonHeight); }
        public void PlaySample() { if (!HasPlacement) PlaceAhead(); Translator?.Translate("Hello. I want water. Thank you."); }
        public void SetStatus(string message) { Status = message; StatusChanged?.Invoke(message); }
        static bool IsFinite(Vector3 p) => !float.IsNaN(p.x) && !float.IsNaN(p.y) && !float.IsNaN(p.z) && !float.IsInfinity(p.x) && !float.IsInfinity(p.y) && !float.IsInfinity(p.z);
    }

    public sealed class QuestShowcaseButton : MonoBehaviour
    {
        public Action Click;
        public void Activate() => Click?.Invoke();
    }
}
