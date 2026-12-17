using System.IO;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using UnityEngine;

namespace ISL.EditorTools
{
    public static class QuestPackageInstaller
    {
        static AddAndRemoveRequest request;
        static double deadline;
        static double nextCheck;
        [InitializeOnLoadMethod]
        static void WatchRequests() => EditorApplication.update += CheckRequest;
        static void CheckRequest()
        {
            if(EditorApplication.timeSinceStartup<nextCheck) return;
            nextCheck=EditorApplication.timeSinceStartup+1;
            if(EditorApplication.isCompiling || EditorApplication.isUpdating || request!=null) return;
            if(!File.Exists("Logs/Quest/install.request")) return;
            File.Delete("Logs/Quest/install.request"); Install();
        }
        [MenuItem("Tools/ISL/Quest/Install Quest Packages")]
        public static void Install()
        {
            Directory.CreateDirectory("Logs/Quest");
            request = Client.AddAndRemove(new[] {
                "com.unity.xr.meta-openxr@2.1.0", "com.meta.xr.mrutilitykit@85.0.0"
            });
            deadline = EditorApplication.timeSinceStartup + 600;
            EditorApplication.update += Poll;
        }
        static void Poll()
        {
            if (!request.IsCompleted && EditorApplication.timeSinceStartup < deadline) return;
            EditorApplication.update -= Poll;
            bool ok = request.IsCompleted && request.Status == StatusCode.Success;
            File.WriteAllText("Logs/Quest/packages.txt", ok ? "Installed Quest packages" : request.Error?.message ?? "Package install timeout");
            request=null;
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }
    }
}
