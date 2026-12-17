using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;

namespace ISL.Tests
{
    public class QuestPlacementTests
    {
        [UnityTest]
        public IEnumerator OpenXrAimAndAnalogTriggerSelectWithoutLegacyPhysics()
        {
            UnityEngine.InputSystem.InputSystem.RegisterLayout(@"{
                ""name"":""ISLTestAimController"", ""extend"":""OculusTouchController"", ""controls"":[
                {""name"":""thumbstick"",""layout"":""Stick""},
                {""name"":""pointerPosition"",""layout"":""Vector3""},
                {""name"":""pointerRotation"",""layout"":""Quaternion""},
                {""name"":""trigger"",""layout"":""Axis""}]} ");
            var device = UnityEngine.InputSystem.InputSystem.AddDevice("ISLTestAimController");
            UnityEngine.InputSystem.InputSystem.SetDeviceUsage(device, UnityEngine.InputSystem.CommonUsages.RightHand);
            var root = new GameObject("OpenXR panel fixture"); root.SetActive(false);
            var head = new GameObject("Head"); head.transform.SetParent(root.transform); head.transform.position = new Vector3(0,1.7f,0);
            var avatar = new GameObject("Avatar"); avatar.transform.SetParent(root.transform);
            var showcase = root.AddComponent<QuestShowcase>(); showcase.Head = head.transform; showcase.Avatar = avatar;
            var hud = root.AddComponent<QuestShowcaseHud>(); hud.Showcase = showcase;
            try
            {
                root.SetActive(true); yield return null; hud.RecenterPanel();
                QuestShowcaseButton height = null;
                foreach (var button in root.GetComponentsInChildren<QuestShowcaseButton>(true))
                { button.GetComponent<BoxCollider>().enabled = false; if (button.name == "Height +") height = button; }
                var origin = new Vector3(.1f,1.4f,.2f);
                using (UnityEngine.InputSystem.LowLevel.StateEvent.From(device, out var stateEvent))
                {
                    ((UnityEngine.InputSystem.Controls.ButtonControl)device["isTracked"]).WriteValueIntoEvent(1f, stateEvent);
                    ((UnityEngine.InputSystem.Controls.Vector3Control)device["pointerPosition"]).WriteValueIntoEvent(origin, stateEvent);
                    ((UnityEngine.InputSystem.Controls.QuaternionControl)device["pointerRotation"]).WriteValueIntoEvent(Quaternion.LookRotation(height.transform.position-origin), stateEvent);
                    ((UnityEngine.InputSystem.Controls.AxisControl)device["trigger"]).WriteValueIntoEvent(.9f, stateEvent);
                    UnityEngine.InputSystem.InputSystem.QueueEvent(stateEvent);
                }
                yield return null;
                Assert.That(showcase.PersonHeight, Is.EqualTo(1.75f).Within(.001f), "An OpenXR analogue trigger must select the aimed button");
            }
            finally
            {
                Object.Destroy(root);
                UnityEngine.InputSystem.InputSystem.RemoveDevice(device);
                UnityEngine.InputSystem.InputSystem.RemoveLayout("ISLTestAimController");
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator WorldControlsPlaceAndResizeThroughTheirColliders()
        {
            var root=new GameObject("Quest HUD fixture"); root.SetActive(false);
            var head=new GameObject("Head"); head.transform.SetParent(root.transform); head.transform.position=new Vector3(0,1.7f,0);
            var avatar=new GameObject("Avatar"); avatar.transform.SetParent(root.transform);
            var showcase=root.AddComponent<QuestShowcase>(); showcase.Head=head.transform; showcase.Avatar=avatar;
            var speech=root.AddComponent<ISL.Speech.SpeechInput>();
            var hud=root.AddComponent<QuestShowcaseHud>(); hud.Showcase=showcase; hud.Speech=speech;
            try
            {
                root.SetActive(true); yield return null;
                hud.RecenterPanel();
                var controls=root.GetComponentsInChildren<QuestShowcaseButton>(true);
                Assert.That(controls.Length,Is.EqualTo(12));
                QuestShowcaseButton place=null,height=null;
                foreach(var control in controls) { if(control.name=="Place ahead") place=control; if(control.name=="Height +") height=control; }
                Assert.That(place,Is.Not.Null); Assert.That(height,Is.Not.Null);
                place.Activate(); Assert.That(showcase.HasPlacement,Is.True);
                head.transform.rotation=Quaternion.LookRotation(height.transform.position-head.transform.position);
                // UI must work without a physics tick/collider sync, even after moving the panel.
                foreach (var control in controls) control.GetComponent<BoxCollider>().enabled = false;
                Assert.That(hud.TryGetButtonHit(new Ray(head.transform.position, head.transform.forward), out var hitButton, out _), Is.True);
                Assert.That(hitButton, Is.EqualTo(height));
                showcase.PlaceFromController();
                Assert.That(showcase.PersonHeight,Is.EqualTo(1.75f).Within(.001f));
            }
            finally { Object.Destroy(root); }
            yield return null;
        }

        [UnityTest]
        public IEnumerator PanelWaitsForHeadTrackingAndCanBeDraggedAndRecovered()
        {
            var root = new GameObject("Delayed tracking fixture"); root.SetActive(false);
            var head = new GameObject("Head"); head.transform.SetParent(root.transform);
            var avatar = new GameObject("Avatar"); avatar.transform.SetParent(root.transform);
            var showcase = root.AddComponent<QuestShowcase>(); showcase.Head = head.transform; showcase.Avatar = avatar;
            var hud = root.AddComponent<QuestShowcaseHud>(); hud.Showcase = showcase;
            try
            {
                root.SetActive(true); yield return null;
                Assert.That(hud.IsPanelPlaced, Is.False, "A zero startup pose must not anchor the panel on the floor");
                head.transform.position = new Vector3(0, 1.7f, 0); yield return null;
                Assert.That(hud.IsPanelPlaced, Is.True);
                Assert.That(hud.PanelTransform.position.y, Is.EqualTo(1.45f).Within(.001f));
                hud.RecenterPanel();
                var ray = new Ray(head.transform.position, Vector3.forward);
                hud.BeginPanelDrag(ray);
                hud.DragPanel(new Ray(head.transform.position + Vector3.right * .3f + Vector3.down * 2, Vector3.forward));
                Assert.That(hud.PanelTransform.position.x, Is.EqualTo(.3f).Within(.001f));
                Assert.That(hud.PanelTransform.position.y, Is.GreaterThanOrEqualTo(1.05f));
                hud.EndPanelDrag(); Assert.That(hud.IsDragging, Is.False);
                head.transform.rotation = Quaternion.LookRotation(Vector3.up);
                hud.RecenterPanel();
                Assert.That(float.IsNaN(hud.PanelTransform.rotation.x), Is.False);
                Assert.That(hud.PanelTransform.position.y, Is.EqualTo(1.45f).Within(.001f));
            }
            finally { Object.Destroy(root); }
            yield return null;
        }

        [UnityTest]
        public IEnumerator AutomaticConversationPlacesDetectedPersonOnSpeechWithoutSampleAutoplay()
        {
            var root = new GameObject("Automatic speech fixture"); root.SetActive(false);
            var head = new GameObject("Head"); head.transform.SetParent(root.transform); head.transform.position = new Vector3(0, 1.7f, 0);
            var avatar = new GameObject("Avatar"); avatar.transform.SetParent(root.transform);
            var showcase = root.AddComponent<QuestShowcase>(); showcase.Head = head.transform; showcase.Avatar = avatar;
            var speech = root.AddComponent<ISL.Speech.SpeechInput>(); speech.MockPhrase = "hello";
            var conversation = root.AddComponent<QuestConversation>(); conversation.Showcase = showcase; conversation.Speech = speech;
            try
            {
                root.SetActive(true); yield return null;
                showcase.AcceptDetection(new Vector3(0,0,2), 1.7f);
                Assert.That(showcase.HasRecentPerson, Is.True);
                Assert.That(showcase.HasPlacement, Is.False, "Seeing a person alone must not start signing");
                yield return null;
                Assert.That(speech.IsListening, Is.False, "Automatic product mode must never pretend the editor sample is live speech");
                // Explicit mock input tests the speech event contract, not recognition accuracy.
                speech.StartListening();
                float deadline = Time.realtimeSinceStartup + 1.5f;
                while (!showcase.HasPlacement && Time.realtimeSinceStartup < deadline) yield return null;
                Assert.That(showcase.HasPlacement, Is.True);
                Assert.That(avatar.activeSelf, Is.True);
                Assert.That(avatar.transform.position.x, Is.EqualTo(.65f).Within(.001f));
                conversation.SetAutomatic(false);
                Assert.That(showcase.FollowDetectedPerson, Is.False);
                Assert.That(speech.IsListening, Is.False);
            }
            finally { Object.Destroy(root); }
            yield return null;
        }

        [UnityTest]
        public IEnumerator PlacementUsesMetresAndRejectsInvalidDetection()
        {
            var root=new GameObject("Quest placement fixture");
            var head=new GameObject("Head"); head.transform.SetParent(root.transform); head.transform.position=new Vector3(0,1.7f,0);
            var avatar=new GameObject("Avatar"); avatar.transform.SetParent(root.transform);
            var showcase=root.AddComponent<QuestShowcase>(); showcase.Head=head.transform; showcase.Avatar=avatar;
            try
            {
                yield return null;
                showcase.PlaceBeside(new Vector3(float.NaN,0,2),1.7f);
                Assert.That(showcase.HasPlacement,Is.False);
                showcase.PlaceBeside(new Vector3(0,0,2),1.7f);
                Assert.That(showcase.HasPlacement,Is.True);
                Assert.That(avatar.activeSelf,Is.True);
                Assert.That(avatar.transform.position.x,Is.EqualTo(.85f).Within(.001f));
                Assert.That(avatar.transform.position.z,Is.EqualTo(2f).Within(.001f));
                showcase.SetHeight(20f);
                Assert.That(showcase.PersonHeight,Is.EqualTo(2.2f));
                Assert.That(avatar.transform.localScale.x,Is.EqualTo(2.2f/1.7f).Within(.001f));
                showcase.FollowDetectedPerson=false;
                showcase.AcceptDetection(new Vector3(4,0,4),1.1f);
                Assert.That(showcase.PersonHeight,Is.EqualTo(2.2f));
            }
            finally { Object.Destroy(root); }
            yield return null;
        }
    }
}
