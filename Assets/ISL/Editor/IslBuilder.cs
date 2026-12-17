using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace ISL.EditorTools
{
    /// <summary>
    /// One-click Android build with a fixed output path.
    ///
    /// Exists as a menu item rather than a loose call because the editor's scripted
    /// command channel refuses anything that might open a dialog, and BuildPlayer is
    /// treated as interactive. Driving it through a menu item sidesteps that, and it
    /// doubles as the -executeMethod entry point for a batch-mode build.
    ///
    /// The build itself is queued on delayCall: BuildPlayer blocks for minutes on an
    /// IL2CPP/ARM64 build, and the caller needs to return immediately. Progress is
    /// reported by writing <see cref="MarkerName"/>, which an external watcher can poll.
    /// </summary>
    public static class IslBuilder
    {
        const string ApkName = "ISL_Translator.apk";
        const string MarkerName = "build_result.txt";

        static string BuildDir =>
            Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Builds");

        public static string ApkPath => Path.Combine(BuildDir, ApkName);
        public static string MarkerPath => Path.Combine(BuildDir, MarkerName);

        [MenuItem("Tools/ISL/Build APK")]
        public static void QueueBuild()
        {
            Directory.CreateDirectory(BuildDir);
            if (File.Exists(MarkerPath)) File.Delete(MarkerPath);
            File.WriteAllText(MarkerPath, "result=Running\n");

            EditorApplication.delayCall += () => Run();
            Debug.Log("[ISL] Build queued -> " + ApkPath);
        }

        /// <summary>Batch-mode entry point: Unity.exe -quit -batchmode -executeMethod ISL.EditorTools.IslBuilder.BuildFromCommandLine</summary>
        public static void BuildFromCommandLine()
        {
            Directory.CreateDirectory(BuildDir);
            Run();
        }

        static void Run()
        {
            var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
            if (scenes.Length == 0)
            {
                File.WriteAllText(MarkerPath, "result=Failed\nreason=no scenes enabled in Build Settings\n");
                return;
            }

            try
            {
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = scenes,
                    locationPathName = ApkPath,
                    target = BuildTarget.Android,
                    targetGroup = BuildTargetGroup.Android,
                    // Development build keeps managed stack traces readable in logcat.
                    // The Android speech path has never been exercised, so a stripped
                    // release trace would make any failure there far harder to place.
                    options = BuildOptions.Development,
                });

                var s = report.summary;
                var text = string.Format(
                    "result={0}\nerrors={1}\nwarnings={2}\nsizeBytes={3}\nseconds={4:F0}\noutput={5}\n",
                    s.result, s.totalErrors, s.totalWarnings, s.totalSize,
                    s.totalTime.TotalSeconds, s.outputPath);

                // Surface the first failing steps; the summary alone rarely says why.
                if (s.result != BuildResult.Succeeded)
                {
                    foreach (var step in report.steps)
                        foreach (var m in step.messages)
                            if (m.type == LogType.Error || m.type == LogType.Exception)
                                text += "ERR [" + step.name + "] " + m.content.Replace("\n", " ") + "\n";
                }

                File.WriteAllText(MarkerPath, text);
                Debug.Log("[ISL] Build " + s.result + " in " + s.totalTime.TotalSeconds.ToString("F0") + "s");
            }
            catch (Exception e)
            {
                File.WriteAllText(MarkerPath, "result=Exception\n" + e.GetType().Name + ": " + e.Message + "\n");
                Debug.LogException(e);
            }
        }
    }
}
