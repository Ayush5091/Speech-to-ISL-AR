using System.Collections;
using ISL.Speech;
using ISL.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace ISL.Tests
{
    public class MultilingualHudTests
    {
        [UnityTest]
        public IEnumerator LanguageAndModeControlsCycleWithoutDuplicateListeners()
        {
            var root = new GameObject("Multilingual HUD test", typeof(RectTransform));
            root.SetActive(false);
            var speech = root.AddComponent<SpeechInput>();
            var mic = new GameObject("Mic", typeof(RectTransform), typeof(Image), typeof(Button));
            mic.transform.SetParent(root.transform, false);
            var hud = root.AddComponent<IslHudController>();
            hud.Speech = speech;
            hud.MicButton = mic.GetComponent<Button>();
            try
            {
                root.SetActive(true);
                Assert.That(hud.LanguageButton, Is.Not.Null);
                Assert.That(hud.SpeechModeButton, Is.Not.Null);
                hud.LanguageButton.onClick.Invoke();
                Assert.That(speech.Language, Is.EqualTo("hi-IN"));
                hud.LanguageButton.onClick.Invoke();
                Assert.That(speech.Language, Is.EqualTo("kn-IN"));
                hud.LanguageButton.onClick.Invoke();
                Assert.That(speech.Language, Is.EqualTo("en-IN"));
                hud.SpeechModeButton.onClick.Invoke();
                Assert.That(speech.PreferOffline, Is.False);
                hud.SpeechModeButton.onClick.Invoke();
                Assert.That(speech.PreferOffline, Is.True);
                hud.enabled = false;
                hud.enabled = true;
                hud.LanguageButton.onClick.Invoke();
                Assert.That(speech.Language, Is.EqualTo("hi-IN"));
            }
            finally { Object.Destroy(root); }
            yield return null;
        }
    }
}
