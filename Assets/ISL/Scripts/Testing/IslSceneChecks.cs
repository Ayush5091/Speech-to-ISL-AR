using System;
using System.Collections.Generic;
using ISL.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.XR.ARFoundation;

namespace ISL.Testing
{
    /// <summary>Read-only snapshots. A readiness check is not proof of correct physical AR behavior.</summary>
    public static class IslSceneChecks
    {
        public static IEnumerable<IslTestResult> Capture(IslHudController hud)
        {
            var translator = hud != null ? hud.Translator : null;
            var lexicon = translator != null ? translator.Lexicon : null;
            var player = translator != null ? translator.Player : null;
            yield return Check("SCN-01", "Translator wiring", translator != null && lexicon != null && player != null,
                "HUD, translator, lexicon and player assigned", "Translator=" + (translator != null) + ", lexicon=" + (lexicon != null) + ", player=" + (player != null));

            yield return Check("SCN-02", "Touch UI wiring", hud != null && hud.MicButton != null && EventSystem.current != null,
                "Mic button and EventSystem present", "Mic=" + (hud != null && hud.MicButton != null) + ", EventSystem=" + (EventSystem.current != null));

            var animator = player != null ? player.GetComponent<Animator>() : null;
            bool rig = animator != null && animator.avatar != null && animator.avatar.isValid && animator.avatar.isHuman;
            yield return Check("SCN-03", "Humanoid avatar configuration", rig, "Valid humanoid avatar", rig ? "Valid humanoid avatar" : "Missing or invalid humanoid avatar");

            yield return new IslTestSuite.Case("INT-01", "Integration / assets", "Real vocabulary resolves a sample sentence", "I HOME GO|0 missing|valid clips", () =>
            {
                if (lexicon == null) return "No lexicon assigned";
                var gloss = new IslTextProcessor().ToGloss("I am going home");
                var steps = lexicon.Resolve(gloss, out var missing);
                bool clips = steps.Count > 0;
                foreach (var step in steps) clips &= step.Clip != null && step.Clip.length > 0f;
                return string.Join(" ", gloss) + "|" + missing.Count + " missing|" + (clips ? "valid clips" : "missing/empty clips");
            }).Run();

            yield return new IslTestSuite.Case("INT-02", "Integration / assets", "A-Z fingerspelling coverage", "26/26 valid letters", () =>
            {
                if (lexicon == null) return "No lexicon assigned";
                var letters = new HashSet<char>();
                foreach (var entry in lexicon.Letters)
                    if (!string.IsNullOrEmpty(entry.Gloss) && entry.Clip != null && entry.Clip.length > 0)
                    {
                        char letter = char.ToUpperInvariant(entry.Gloss[0]);
                        if (letter >= 'A' && letter <= 'Z') letters.Add(letter);
                    }
                return letters.Count + "/26 valid letters";
            }).Run();

            var camera = Camera.main;
            yield return Check("SCN-04", "AR camera configuration", camera != null && camera.isActiveAndEnabled && camera.GetComponent<ARCameraManager>() != null,
                "Active main camera with ARCameraManager", camera == null ? "No main camera" : camera.name + "; ARCameraManager=" + (camera.GetComponent<ARCameraManager>() != null));

            var session = UnityEngine.Object.FindAnyObjectByType<ARSession>();
            yield return Check("SCN-05", "AR session configuration", session != null && session.isActiveAndEnabled,
                "Active ARSession", session != null ? "Enabled=" + session.isActiveAndEnabled : "No ARSession");
            yield return Device("DEV-01", "AR tracking snapshot", "SessionTracking", ARSession.state.ToString(),
                ARSession.state == ARSessionState.SessionTracking ? "PASS" :
                ARSession.state == ARSessionState.Unsupported ? "FAIL" : "WAIT",
                "Editor simulation does not validate device tracking.");

            var speech = hud != null ? hud.Speech : null;
            yield return Check("SCN-06", "Speech component configuration", speech != null && speech.isActiveAndEnabled,
                "Active SpeechInput", speech == null ? "No SpeechInput" : "Enabled=" + speech.isActiveAndEnabled + "; language=" + speech.Language);
            yield return new IslTestResult
            {
                id = "DEV-02", category = "Device readiness", name = "Speech service availability", expected = "Real recognizer available",
                status = speech == null ? "FAIL" : speech.IsMock ? "SKIP" : speech.IsAvailable ? "PASS" : "FAIL",
                actual = speech == null ? "Missing SpeechInput" : speech.IsMock ? "Mock recognizer; microphone accuracy is not tested." : "Available=" + speech.IsAvailable
            };

            string cameraPermission = "SKIP", micPermission = "SKIP";
#if UNITY_ANDROID && !UNITY_EDITOR
            cameraPermission = UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Camera) ? "PASS" : "WAIT";
            micPermission = UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Microphone) ? "PASS" : "WAIT";
#endif
            yield return Permission("DEV-03", "Camera permission", cameraPermission);
            yield return Permission("DEV-04", "Microphone permission", micPermission);

            var viewAnchor = UnityEngine.Object.FindAnyObjectByType<IslAvatarViewAnchor>();
            var placer = UnityEngine.Object.FindAnyObjectByType<IslAvatarPlacer>();
            bool viewMode = viewAnchor != null && viewAnchor.isActiveAndEnabled;
            bool planeMode = placer != null && placer.isActiveAndEnabled;
            bool ready = viewMode ? viewAnchor.IsReady : planeMode && placer.IsPlaced;
            yield return new IslTestResult
            {
                id = "SCN-07", category = "Scene readiness", name = "Avatar placement mode", expected = "One active placement mode, ready",
                status = viewMode == planeMode ? "FAIL" : ready ? "PASS" : "WAIT",
                actual = "Camera-follow=" + viewMode + "; plane placement=" + planeMode + "; ready=" + ready
            };
        }

        static IslTestResult Check(string id, string name, bool pass, string expected, string actual) => new IslTestResult
        {
            id = id, category = "Scene readiness", name = name, status = pass ? "PASS" : "FAIL", expected = expected, actual = actual
        };

        static IslTestResult Device(string id, string name, string expected, string actual, string status, string editorReason) => new IslTestResult
        {
            id = id, category = "Device readiness", name = name, expected = expected,
            actual = Application.isEditor ? editorReason : actual, status = Application.isEditor ? "SKIP" : status
        };

        static IslTestResult Permission(string id, string name, string status) => new IslTestResult
        {
            id = id, category = "Device readiness", name = name, status = status, expected = "Permission granted",
            actual = status == "SKIP" ? "Android device only" : status == "PASS" ? "Permission granted" : "Not granted. Use the app's normal permission flow, then rerun."
        };
    }
}
