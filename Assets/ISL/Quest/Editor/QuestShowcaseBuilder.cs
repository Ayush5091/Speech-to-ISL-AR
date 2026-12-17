using System;
using System.IO;
using System.Linq;
using System.Xml;
using ISL.Speech;
using Meta.XR;
using Unity.InferenceEngine;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;

namespace ISL.Quest.Editor
{
    public static class QuestShowcaseBuilder
    {
        public const string ScenePath="Assets/Scenes/QuestShowcase.unity";
        internal const string BuildKey="ISL.Quest.Building";
        const string PhoneSettings="Logs/Quest/phone-settings.json";
        [Serializable] sealed class AndroidSettings
        {
            public string[] loaders;
            public int minSdk,architectures,backend,orientation;
            public bool defaultGraphics;
            public GraphicsDeviceType[] graphics;
        }
        static double nextCheck;
        [InitializeOnLoadMethod]
        static void WatchRequests() => EditorApplication.update += CheckRequest;
        static void CheckRequest()
        {
            if(EditorApplication.timeSinceStartup<nextCheck) return;
            nextCheck=EditorApplication.timeSinceStartup+2;
            if(EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlaying || BuildPipeline.isBuildingPlayer || SessionState.GetBool(BuildKey,false) || SessionState.GetBool("ISL.Tests.ActiveRun",false)) return;
            const string request="Logs/Quest/scene.request";
            if(!File.Exists(request)) return;
            var action=File.ReadAllText(request).Trim(); File.Delete(request);
            try {
                if(action=="Build") BuildQuest();
                else if(action=="Validate") ValidateScene();
                else CreateScene();
                File.WriteAllText("Logs/Quest/scene.txt",action+" completed: "+ScenePath);
            }
            catch(Exception error) { File.WriteAllText("Logs/Quest/scene.txt",error.ToString()); Debug.LogException(error); }
        }

        [MenuItem("Tools/ISL/Quest/Validate Showcase Scene")]
        public static void ValidateScene()
        {
            var scene=EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Additive);
            try
            {
                var showcase=scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<QuestShowcase>(true)).Single();
                var detector=showcase.GetComponent<QuestPersonDetector>();
                bool valid=showcase.Head!=null && showcase.Avatar!=null && showcase.Translator!=null &&
                    showcase.Translator.Lexicon!=null && showcase.Translator.Player!=null && detector!=null &&
                    detector.Model!=null && detector.CameraAccess!=null && detector.Depth!=null;
                var animator=showcase.Avatar.GetComponent<Animator>();
                valid &= animator!=null && animator.avatar!=null && animator.avatar.isHuman && animator.avatar.isValid;
                if(!valid) throw new InvalidOperationException("Quest scene validation found missing dependencies.");
                File.WriteAllText("Logs/Quest/validation.txt","PASS: scene references, model, valid humanoid, word signs="+
                    showcase.Translator.Lexicon.Words.Count+", alphabet="+showcase.Translator.Lexicon.Letters.Count);
                Debug.Log("[ISL Quest] Scene validation passed");
            }
            finally { EditorSceneManager.CloseScene(scene,true); }
        }
        [MenuItem("Tools/ISL/Quest/Create Showcase Scene")]
        public static void CreateScene()
        {
            if(File.Exists(ScenePath)) { Debug.Log("Quest scene already exists; preserving it."); return; }
            var previous=SceneManager.GetActiveScene();
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);
            SceneManager.SetActiveScene(scene);
            try
            {
                string rigPath=AssetDatabase.FindAssets("OVRCameraRig t:Prefab",new[]{"Packages/com.meta.xr.sdk.core"})
                    .Select(AssetDatabase.GUIDToAssetPath).First(p=>p.EndsWith("/OVRCameraRig.prefab",StringComparison.Ordinal));
                var rig=(GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(rigPath),scene);
                var cameraRig=rig.GetComponent<OVRCameraRig>();
                var manager=rig.GetComponent<OVRManager>() ?? rig.AddComponent<OVRManager>();
                manager.trackingOriginType=OVRManager.TrackingOrigin.FloorLevel;
                manager.isInsightPassthroughEnabled=true;
                var passthrough=rig.AddComponent<OVRPassthroughLayer>();
                passthrough.overlayType=OVROverlay.OverlayType.Underlay;
                var camera=cameraRig.centerEyeAnchor.GetComponent<Camera>();
                camera.clearFlags=CameraClearFlags.SolidColor; camera.backgroundColor=Color.clear;
                camera.nearClipPlane=.1f; camera.farClipPlane=30; camera.tag="MainCamera";
                var light=new GameObject("Interpreter light").AddComponent<Light>();
                light.type=LightType.Directional; light.intensity=1.1f; light.transform.rotation=Quaternion.Euler(45,-30,0);
                RenderSettings.ambientMode=AmbientMode.Flat; RenderSettings.ambientLight=new Color(.55f,.55f,.6f);
                var avatar=(GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/ISL/Prefabs/ISL_Avatar.prefab"),scene);
                avatar.SetActive(false);
                foreach(var renderer in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true)) renderer.updateWhenOffscreen=true;
                var player=avatar.GetComponent<SignSequencePlayer>() ?? avatar.AddComponent<SignSequencePlayer>();
                var pipeline=new GameObject("Quest ISL pipeline");
                var speech=pipeline.AddComponent<SpeechInput>();
                var translator=avatar.GetComponent<IslTranslatorController>() ?? pipeline.AddComponent<IslTranslatorController>();
                translator.Speech=speech; translator.Player=player;
                translator.Lexicon=AssetDatabase.LoadAssetAtPath<SignLexicon>("Assets/ISL/Data/SignLexicon.asset");
                var demo=pipeline.AddComponent<QuestShowcase>();
                demo.Head=camera.transform; demo.Avatar=avatar; demo.Translator=translator;
                var hud=pipeline.AddComponent<QuestShowcaseHud>(); hud.Showcase=demo; hud.Speech=speech;
                var cameraObject=new GameObject("Person camera"); cameraObject.SetActive(false);
                var cameraAccess=cameraObject.AddComponent<PassthroughCameraAccess>();
                cameraAccess.CameraPosition=PassthroughCameraAccess.CameraPositionType.Left;
                cameraAccess.RequestedResolution=new Vector2Int(1280,960); cameraAccess.enabled=false;
                cameraObject.SetActive(true);
                var depth=new GameObject("Person depth").AddComponent<EnvironmentRaycastManager>();
                var detector=pipeline.AddComponent<QuestPersonDetector>();
                detector.Showcase=demo; detector.CameraAccess=cameraAccess; detector.Depth=depth;
                detector.Model=AssetDatabase.LoadAssetAtPath<ModelAsset>("Assets/ISL/Quest/Models/person-yolov9.sentis");
                if(detector.Model==null || translator.Lexicon==null) throw new InvalidOperationException("Missing model or lexicon asset");
                EditorSceneManager.SaveScene(scene,ScenePath);
                Debug.Log("[ISL Quest] Created "+ScenePath);
            }
            finally
            {
                EditorSceneManager.CloseScene(scene,true);
                if(previous.IsValid()) SceneManager.SetActiveScene(previous);
            }
        }

        [MenuItem("Tools/ISL/Quest/Configure Android for Quest")]
        public static void ConfigureQuest()
        {
            var settings=XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(BuildTargetGroup.Android);
            if(settings==null || settings.Manager==null) throw new InvalidOperationException("Android XR settings are missing. Open XR Plug-in Management for Android first.");
            if(!File.Exists(PhoneSettings))
            {
                Directory.CreateDirectory("Logs/Quest");
                File.WriteAllText(PhoneSettings,JsonUtility.ToJson(new AndroidSettings {
                    loaders=settings.Manager.activeLoaders.Select(l=>l.GetType().FullName).ToArray(),
                    minSdk=(int)PlayerSettings.Android.minSdkVersion,architectures=(int)PlayerSettings.Android.targetArchitectures,
                    backend=(int)PlayerSettings.GetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Android),orientation=(int)PlayerSettings.defaultInterfaceOrientation,
                    defaultGraphics=PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.Android),graphics=PlayerSettings.GetGraphicsAPIs(BuildTarget.Android)
                },true));
            }
            foreach(var loader in settings.Manager.activeLoaders.ToArray()) settings.Manager.TryRemoveLoader(loader);
            if(!XRPackageMetadataStore.AssignLoader(settings.Manager,typeof(OpenXRLoader).FullName,BuildTargetGroup.Android))
                throw new InvalidOperationException("Unable to enable the OpenXR loader.");
            settings.InitManagerOnStart=true;
            var openxr=OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android);
            openxr.renderMode=OpenXRSettings.RenderMode.SinglePassInstanced;
            var metaConfig=OVRProjectConfig.CachedProjectConfig;
            metaConfig.insightPassthroughSupport=OVRProjectConfig.FeatureSupport.Required;
            metaConfig.isPassthroughCameraAccessEnabled=true;
            metaConfig.sceneSupport=OVRProjectConfig.FeatureSupport.Supported;
            metaConfig.targetDeviceTypes.Clear(); metaConfig.targetDeviceTypes.Add(OVRProjectConfig.DeviceType.Quest3); metaConfig.targetDeviceTypes.Add(OVRProjectConfig.DeviceType.Quest3S);
            EditorUtility.SetDirty(metaConfig);
            foreach(var feature in openxr.GetFeatures<UnityEngine.XR.OpenXR.Features.OpenXRFeature>())
            {
                var name=feature.GetType().FullName;
                if(name.Contains("OculusTouchControllerProfile") || name.Contains("MetaQuestFeature") || name.Contains("MetaXRFeature") ||
                    name.EndsWith(".Meta.AROcclusionFeature",StringComparison.Ordinal) || name.EndsWith(".Meta.ARSessionFeature",StringComparison.Ordinal))
                { feature.enabled=true; EditorUtility.SetDirty(feature); }
            }
            PlayerSettings.Android.targetArchitectures=AndroidArchitecture.ARM64;
            PlayerSettings.SetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Android,ScriptingImplementation.IL2CPP);
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android,false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android,new[]{GraphicsDeviceType.Vulkan});
            PlayerSettings.Android.minSdkVersion=AndroidSdkVersions.AndroidApiLevel32;
            PlayerSettings.defaultInterfaceOrientation=UIOrientation.LandscapeLeft;
            EditorUtility.SetDirty(settings); EditorUtility.SetDirty(settings.Manager); EditorUtility.SetDirty(openxr);
            AssetDatabase.SaveAssets();
            Debug.Log("[ISL Quest] Android is configured for Quest/OpenXR. Use Restore Phone XR before building the phone scene.");
        }

        [MenuItem("Tools/ISL/Quest/Restore Phone XR")]
        public static void RestorePhone()
        {
            var settings=XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(BuildTargetGroup.Android);
            foreach(var loader in settings.Manager.activeLoaders.ToArray()) settings.Manager.TryRemoveLoader(loader);
            if(File.Exists(PhoneSettings))
            {
                var saved=JsonUtility.FromJson<AndroidSettings>(File.ReadAllText(PhoneSettings));
                foreach(var loader in saved.loaders) XRPackageMetadataStore.AssignLoader(settings.Manager,loader,BuildTargetGroup.Android);
                PlayerSettings.Android.minSdkVersion=(AndroidSdkVersions)saved.minSdk;
                PlayerSettings.Android.targetArchitectures=(AndroidArchitecture)saved.architectures;
                PlayerSettings.defaultInterfaceOrientation=(UIOrientation)saved.orientation;
                PlayerSettings.SetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Android,(ScriptingImplementation)saved.backend);
                PlayerSettings.SetGraphicsAPIs(BuildTarget.Android,saved.graphics);
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android,saved.defaultGraphics);
            }
            else XRPackageMetadataStore.AssignLoader(settings.Manager,"UnityEngine.XR.ARCore.ARCoreLoader",BuildTargetGroup.Android);
            var openxr=OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android);
            if(openxr!=null)
                foreach(var feature in openxr.GetFeatures<UnityEngine.XR.OpenXR.Features.OpenXRFeature>())
                { feature.enabled=false; EditorUtility.SetDirty(feature); }
            var metaConfig=OVRProjectConfig.CachedProjectConfig;
            metaConfig.insightPassthroughSupport=OVRProjectConfig.FeatureSupport.None;
            metaConfig.isPassthroughCameraAccessEnabled=false;
            metaConfig.sceneSupport=OVRProjectConfig.FeatureSupport.None;
            EditorUtility.SetDirty(metaConfig);
            EditorUtility.SetDirty(settings.Manager); AssetDatabase.SaveAssets();
        }

        [MenuItem("Tools/ISL/Quest/Build Showcase APK")]
        public static void BuildQuest()
        {
            Directory.CreateDirectory("Builds/Quest"); CreateScene(); ConfigureQuest();
            File.WriteAllText("Builds/Quest/build-result.txt","Running");
            BuildReport report;
            SessionState.SetBool(BuildKey,true);
            try { report=BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                    scenes=new[]{ScenePath},target=BuildTarget.Android,locationPathName="Builds/Quest/ISL_Quest_Showcase.apk",options=BuildOptions.Development
                }); }
            finally { SessionState.SetBool(BuildKey,false); }
            var details=report.summary.result+"; errors="+report.summary.totalErrors+"; bytes="+report.summary.totalSize;
            foreach(var step in report.steps)
                foreach(var message in step.messages)
                    if(message.type==LogType.Error || message.type==LogType.Exception) details+="\n"+step.name+": "+message.content;
            File.WriteAllText("Builds/Quest/build-result.txt",details);
            if(report.summary.result!=BuildResult.Succeeded) throw new InvalidOperationException("Quest build failed; see Build report.");
        }
    }

    public sealed class QuestManifest : UnityEditor.Android.IPostGenerateGradleAndroidProject
    {
        public int callbackOrder=>10000;
        public void OnPostGenerateGradleAndroidProject(string path)
        {
            if(!SessionState.GetBool(QuestShowcaseBuilder.BuildKey,false)) return;
            var file=Path.Combine(path,"src/main/AndroidManifest.xml");
            var xml=new XmlDocument(); xml.Load(file);
            const string android="http://schemas.android.com/apk/res/android";
            var root=xml.DocumentElement;
            foreach(XmlElement element in root.SelectNodes("uses-feature"))
                if(element.GetAttribute("name",android).StartsWith("com.google.ar.core") || element.GetAttribute("name",android)=="android.hardware.camera.ar") root.RemoveChild(element);
            var app=(XmlElement)root.SelectSingleNode("application");
            foreach(XmlElement element in app.SelectNodes("meta-data"))
                if(element.GetAttribute("name",android)=="com.google.ar.core") app.RemoveChild(element);
            foreach(string permission in new[]{"android.permission.RECORD_AUDIO","horizonos.permission.HEADSET_CAMERA","com.oculus.permission.USE_SCENE"})
            {
                if(root.ChildNodes.Cast<XmlNode>().OfType<XmlElement>().Any(e=>e.Name=="uses-permission" && e.GetAttribute("name",android)==permission)) continue;
                var p=xml.CreateElement("uses-permission"); p.SetAttribute("name",android,permission); root.AppendChild(p);
            }
            var feature=root.ChildNodes.Cast<XmlNode>().OfType<XmlElement>().FirstOrDefault(e=>e.Name=="uses-feature" && e.GetAttribute("name",android)=="com.oculus.feature.PASSTHROUGH");
            if(feature==null) { feature=xml.CreateElement("uses-feature"); feature.SetAttribute("name",android,"com.oculus.feature.PASSTHROUGH"); root.AppendChild(feature); }
            feature.SetAttribute("required",android,"true");
            xml.Save(file);
        }
    }
}
