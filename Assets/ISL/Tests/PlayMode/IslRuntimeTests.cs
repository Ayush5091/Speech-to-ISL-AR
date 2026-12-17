using System.Collections;
using System.IO;
using System.Linq;
using ISL.Testing;
using ISL.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace ISL.Tests
{
    public sealed class IslRuntimeTests
    {
        GameObject _host, _avatar;
        SignLexicon _lexicon;
        AnimationClip _clip;
        string _exportedReport;

        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            if (_host != null) Object.Destroy(_host);
            if (_avatar != null) Object.Destroy(_avatar);
            if (_lexicon != null) Object.Destroy(_lexicon);
            if (_clip != null) Object.Destroy(_clip);
            if (_exportedReport != null && File.Exists(_exportedReport)) File.Delete(_exportedReport);
            yield return null;
        }

        [UnityTest]
        public IEnumerator HudButtonRunsTestsAndCanBeReopenedAndExported()
        {
            _host = new GameObject("Test HUD", typeof(RectTransform));
            _host.AddComponent<IslHudController>();
            yield return null;
            yield return null;
            var panel = _host.GetComponent<IslTestPanel>();
            Assert.That(panel, Is.Not.Null);
            Assert.That(panel.IsOpen, Is.False);
            var canvas = Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None)
                .Single(c => c.name == "ISL Testing Canvas");
            var buttons = canvas.GetComponentsInChildren<Button>(true);
            buttons.Single(b => b.name == "Tests").onClick.Invoke();
            Assert.That(panel.IsOpen, Is.True);
            float deadline = Time.realtimeSinceStartup + 15;
            while (panel.IsRunning && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(panel.IsRunning, Is.False, "The test runner did not finish within 15 seconds.");
            Assert.That(panel.LastReport.results.Count, Is.GreaterThan(IslTestSuite.CreateCases().Count));
            Assert.That(panel.LastReport.results.Where(r => r.category.StartsWith("Unit")).All(r => r.status == "PASS"), Is.True);
            Assert.That(panel.LastReport.results.Any(r => r.id == "SCN-01" && r.status == "FAIL"), Is.True,
                "An unwired fixture must report its missing dependencies honestly.");
            buttons.Single(b => b.name == "Close").onClick.Invoke();
            Assert.That(panel.IsOpen, Is.False);
            buttons.Single(b => b.name == "Tests").onClick.Invoke();
            Assert.That(panel.IsOpen, Is.True);
            Assert.That(panel.IsRunning, Is.False, "Reopening should retain the completed report.");
            _exportedReport = panel.ExportReport();
            Assert.That(_exportedReport, Is.Not.Null);
            var restored = JsonUtility.FromJson<IslTestReport>(File.ReadAllText(_exportedReport));
            Assert.That(restored.results.Count, Is.EqualTo(panel.LastReport.results.Count));

            buttons.Single(b => b.name == "Run tests").onClick.Invoke();
            Assert.That(panel.IsRunning, Is.True);
            _host.SetActive(false);
            Assert.That(panel.IsRunning, Is.False);
            Assert.That(panel.LastReport, Is.Null, "Interrupted reports must not look complete.");
            Assert.That(canvas.gameObject.activeSelf, Is.False);
            _host.SetActive(true);
            yield return null;
            Assert.That(canvas.gameObject.activeSelf, Is.True);
        }

        [UnityTest]
        public IEnumerator TranslationEmitsGlossAndDefersPlaybackUntilAvatarIsActive()
        {
            _avatar = new GameObject("Inactive test avatar");
            _avatar.SetActive(false);
            var player = _avatar.AddComponent<SignSequencePlayer>();
            _lexicon = ScriptableObject.CreateInstance<SignLexicon>();
            _clip = new AnimationClip();
            foreach (string gloss in new[] { "I", "HOME", "GO" })
                _lexicon.Words.Add(new SignLexicon.Entry { Gloss = gloss, Clip = _clip });
            _host = new GameObject("Test translator");
            _host.SetActive(false);
            var translator = _host.AddComponent<IslTranslatorController>();
            translator.Player = player;
            translator.Lexicon = _lexicon;
            translator.LogPipelineTrace = false;
            int glossEvents = 0, deferredEvents = 0;
            translator.OnGlossReady += _ => glossEvents++;
            translator.OnSignsDeferred += () => deferredEvents++;
            _host.SetActive(true);
            translator.Translate("I am going home");
            CollectionAssert.AreEqual(new[] { "I", "HOME", "GO" }, translator.LastGloss);
            Assert.That(glossEvents, Is.EqualTo(1));
            Assert.That(deferredEvents, Is.EqualTo(1));
            Assert.That(player.IsPlaying, Is.False);
            yield return null;
        }
    }
}
