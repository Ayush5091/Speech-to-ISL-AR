using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ISL.EditorTools
{
    /// <summary>Humanoid import settings for the Blender-authored common-word clips.</summary>
    public sealed class CommonWordAnimationPostprocessor : AssetPostprocessor
    {
        const string Folder = "Assets/ISL/Animations/CommonWords/";

        void OnPreprocessModel()
        {
            if (!assetPath.StartsWith(Folder, StringComparison.Ordinal)) return;
            var importer = (ModelImporter)assetImporter;
            importer.importAnimation = true;
            importer.animationType = ModelImporterAnimationType.Human;
            // Blender's animation-only export has a different root object than
            // the original model. Build a Humanoid avatar from its bone names;
            // Unity then retargets the muscle curves onto the app's avatar.
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.sourceAvatar = null;
            importer.importCameras = false;
            importer.importLights = false;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.animationCompression = ModelImporterAnimationCompression.Off;
        }

        void OnPreprocessAnimation()
        {
            if (!assetPath.StartsWith(Folder, StringComparison.Ordinal)) return;
            var importer = (ModelImporter)assetImporter;
            var clips = importer.defaultClipAnimations;
            foreach (var clip in clips)
            {
                clip.name = Path.GetFileNameWithoutExtension(assetPath);
                clip.loopTime = false;
                clip.loopPose = false;
                clip.lockRootRotation = true;
                clip.lockRootHeightY = true;
                clip.lockRootPositionXZ = true;
                clip.keepOriginalOrientation = true;
                clip.keepOriginalPositionY = true;
                clip.keepOriginalPositionXZ = true;
            }
            importer.clipAnimations = clips;
        }
    }

    /// <summary>Merge this vocabulary into the existing lexicon without pruning any clips.</summary>
    public static class CommonWordAnimationImport
    {
        const string Folder = "Assets/ISL/Animations/CommonWords";
        const string RequestPath = "Tools/ISLAuthoring/UnityImport.request";
        const string ResultPath = "Tools/ISLAuthoring/Previews/unity_import_result.json";
        static double _nextCheck;

        [InitializeOnLoadMethod]
        static void Initialize() => EditorApplication.update += CheckRequest;

        static void CheckRequest()
        {
            if (EditorApplication.timeSinceStartup < _nextCheck) return;
            _nextCheck = EditorApplication.timeSinceStartup + 1;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating ||
                EditorApplication.isPlayingOrWillChangePlaymode || !File.Exists(RequestPath)) return;
            File.Delete(RequestPath);
            ImportAndMerge();
        }

        [MenuItem("Tools/ISL/Import Common Word Animations")]
        public static void ImportAndMerge()
        {
            var report = new ImportReport();
            try
            {
                var lexicon = AssetDatabase.LoadAssetAtPath<SignLexicon>("Assets/ISL/Data/SignLexicon.asset");
                if (lexicon == null) throw new InvalidOperationException("SignLexicon asset is missing.");
                var paths = Directory.GetFiles(Folder, "*.fbx").OrderBy(p => p).ToArray();
                if (paths.Length != 38) throw new InvalidOperationException("Expected 38 common-word FBX files; found " + paths.Length);
                var entries = new List<SignLexicon.Entry>();
                foreach (var path in paths)
                {
                    var normalizedPath = path.Replace('\\', '/');
                    AssetDatabase.ImportAsset(normalizedPath, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                    var clip = AssetDatabase.LoadAllAssetsAtPath(normalizedPath).OfType<AnimationClip>()
                        .Single(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal));
                    var gloss = Path.GetFileNameWithoutExtension(path).Substring(4).ToUpperInvariant();
                    if (!clip.humanMotion) throw new InvalidOperationException(gloss + " was not imported as a Humanoid clip.");
                    if (clip.length <= 0 || clip.length > 3.001f) throw new InvalidOperationException(gloss + " duration is " + clip.length);
                    if (!AnimationUtility.GetCurveBindings(clip).Any(b => b.propertyName.Contains("Index")))
                        throw new InvalidOperationException(gloss + " has no imported finger motion.");
                    entries.Add(new SignLexicon.Entry { Gloss = gloss, Clip = clip });
                    report.clips.Add(new ClipRecord { gloss = gloss, name = clip.name, seconds = clip.length, humanoid = clip.humanMotion });
                }
                Undo.RecordObject(lexicon, "Add common ISL word animations");
                foreach (var entry in entries)
                {
                    var index = lexicon.Words.FindIndex(e => string.Equals(e.Gloss, entry.Gloss, StringComparison.OrdinalIgnoreCase));
                    if (index >= 0) lexicon.Words[index] = entry;
                    else lexicon.Words.Add(entry);
                }
                lexicon.InvalidateIndex();
                EditorUtility.SetDirty(lexicon);
                AssetDatabase.SaveAssets();
                report.success = true;
                report.totalWords = lexicon.Words.Count;
                report.totalLetters = lexicon.Letters.Count;
                Debug.Log("[ISL Common Words] Imported " + entries.Count + " Humanoid clips under 3 seconds. Lexicon: " + report.totalWords + " words, " + report.totalLetters + " letters.");
            }
            catch (Exception e)
            {
                report.error = e.ToString();
                Debug.LogException(e);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(ResultPath));
            File.WriteAllText(ResultPath, JsonUtility.ToJson(report, true));
        }

        [Serializable] public sealed class ClipRecord
        {
            public string gloss;
            public string name;
            public float seconds;
            public bool humanoid;
        }
        [Serializable] public sealed class ImportReport
        {
            public bool success;
            public string error;
            public int totalWords;
            public int totalLetters;
            public List<ClipRecord> clips = new List<ClipRecord>();
        }
    }
}
