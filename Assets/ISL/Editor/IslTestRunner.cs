using System.IO;
using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

namespace ISL.EditorTools
{
    /// <summary>Convenient coursework runs with genuine NUnit XML artifacts.</summary>
    public static class IslTestRunner
    {
        static TestRunnerApi _api;
        static Results _callback;
        const string ActiveKey = "ISL.Tests.ActiveRun";
        static double _nextRequestCheck;

        [InitializeOnLoadMethod]
        static void Initialize()
        {
            _callback = new Results();
            TestRunnerApi.RegisterTestCallback(_callback);
            EditorApplication.update += CheckRequest;
        }

        // Optional local automation entry point; consumed only while the editor is idle.
        static void CheckRequest()
        {
            if (EditorApplication.timeSinceStartup < _nextRequestCheck) return;
            _nextRequestCheck = EditorApplication.timeSinceStartup + 1;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating ||
                EditorApplication.isPlayingOrWillChangePlaymode || SessionState.GetBool(ActiveKey, false)) return;
            const string request = "Logs/ISLTests/request.txt";
            if (!File.Exists(request)) return;
            var mode = File.ReadAllText(request).Trim();
            File.Delete(request);
            if (mode == "EditMode") RunEditMode();
            else if (mode == "PlayMode") RunPlayMode();
            else Debug.LogWarning("[ISL Tests] Request must be EditMode or PlayMode.");
        }

        [MenuItem("Tools/ISL/Tests/Run EditMode Tests")]
        public static void RunEditMode() => Run(TestMode.EditMode, "ISL.Tests.EditMode");

        [MenuItem("Tools/ISL/Tests/Run PlayMode Tests")]
        public static void RunPlayMode() => Run(TestMode.PlayMode, "ISL.Tests.PlayMode");

        static void Run(TestMode mode, string assembly)
        {
            if (SessionState.GetBool(ActiveKey, false))
            {
                Debug.LogWarning("[ISL Tests] A test run is already active.");
                return;
            }
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[ISL Tests] Exit Play Mode before starting framework tests.");
                return;
            }
            if (_api == null) _api = ScriptableObject.CreateInstance<TestRunnerApi>();
            SessionState.SetBool(ActiveKey, true);
            try
            {
                _api.Execute(new ExecutionSettings(new Filter { testMode = mode, assemblyNames = new[] { assembly } }));
            }
            catch
            {
                SessionState.SetBool(ActiveKey, false);
                throw;
            }
        }

        sealed class Results : ICallbacks
        {
            public void RunStarted(ITestAdaptor testsToRun) { }
            public void TestStarted(ITestAdaptor test) { }
            public void TestFinished(ITestResultAdaptor result) { }
            public void RunFinished(ITestResultAdaptor result)
            {
                if (!SessionState.GetBool(ActiveKey, false)) return;
                SessionState.SetBool(ActiveKey, false);
                var directory = Path.GetFullPath("Logs/ISLTests");
                Directory.CreateDirectory(directory);
                var path = Path.Combine(directory, "results-" + System.DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + ".xml");
                TestRunnerApi.SaveResultToFile(result, path);
                Debug.Log("[ISL Tests] " + result.PassCount + " passed, " + result.FailCount + " failed, " + result.SkipCount + " skipped. " + path);
            }
        }
    }
}
