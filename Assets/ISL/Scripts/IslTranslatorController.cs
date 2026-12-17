using System;
using System.Collections;
using System.Collections.Generic;
using ISL.Speech;
using UnityEngine;

namespace ISL
{
    /// <summary>
    /// Drives the back half of the pipeline: English text -> gloss -> clips -> avatar.
    ///
    /// Stages 1-2 (speech recognition, translation) are network services and are fed in
    /// through <see cref="Translate"/>. Everything from here down runs on-device, so the
    /// avatar keeps signing even if connectivity drops mid-session.
    /// </summary>
    public sealed class IslTranslatorController : MonoBehaviour
    {
        [Header("Wiring")]
        public SignLexicon Lexicon;
        public SignSequencePlayer Player;

        [Tooltip("Stage 1. Optional - leave empty to drive the pipeline from text only.")]
        public SpeechInput Speech;

        [Header("Debug")]
        [Tooltip("Sentence used by TranslateSampleText(), for testing without a microphone.")]
        public string SampleText = "I am going home";
        public bool LogPipelineTrace = true;

        [Tooltip("Sign SampleText automatically on entering Play mode.")]
        public bool PlayOnStart;

        [Tooltip("Seconds to wait before the auto-play sentence, so the graph is warm.")]
        public float PlayOnStartDelay = 0.5f;

        /// <summary>Gloss currently being signed. Drive a caption label from this.</summary>
        public event Action<string> OnSignStarted;
        /// <summary>Full gloss sequence, emitted once per sentence.</summary>
        public event Action<IReadOnlyList<string>> OnGlossReady;
        /// <summary>Glosses with no sign and no fingerspelling coverage.</summary>
        public event Action<IReadOnlyList<string>> OnUnresolved;

        /// <summary>Raw recognised speech, before translation. Drive a transcript label from this.</summary>
        public event Action<string> OnTranscript;
        public event Action<string> OnTranslationError;

        /// <summary>Signs are ready but the avatar is not placed yet, so playback is held.</summary>
        public event Action OnSignsDeferred;

        /// <summary>The avatar has started moving / has returned to rest.</summary>
        public event Action OnSigningStarted;
        public event Action OnSigningFinished;

        public bool IsSigning => Player != null && Player.IsPlaying;

        readonly IslTextProcessor _nlp = new IslTextProcessor();

        /// <summary>
        /// Stage 2. Defaults to passthrough, which is correct for the English-only
        /// build; assign another implementation in code to add spoken languages.
        /// </summary>
        public ITranslationService TranslationService { get; set; }

        public IReadOnlyList<string> LastGloss { get; private set; } = Array.Empty<string>();

        void Awake()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            TranslationService = new HindiMlKitTranslationService();
#else
            TranslationService = new PassthroughTranslationService();
#endif
            // Include inactive objects: the avatar is hidden until AR placement, so a
            // plain FindAnyObjectByType finds nothing on a cold start.
            if (Player == null) Player = FindAnyObjectByType<SignSequencePlayer>(FindObjectsInactive.Include);
            if (Player != null)
            {
                Player.OnSignStarted += g => OnSignStarted?.Invoke(g);
                Player.OnSequenceDeferred += () => OnSignsDeferred?.Invoke();
                Player.OnSequenceStarted += () => OnSigningStarted?.Invoke();
                Player.OnSequenceComplete += () => OnSigningFinished?.Invoke();
            }

            if (Speech == null) Speech = FindAnyObjectByType<SpeechInput>();
            if (Speech != null) Speech.OnFinalResult += TranslateSpoken;
        }

        void OnDestroy()
        {
            if (Speech != null) Speech.OnFinalResult -= TranslateSpoken;
        }

        /// <summary>
        /// Entry point for Stage 1 output. Runs the transcript through the translation
        /// stage before handing it to the English-only gloss pipeline.
        /// </summary>
        public void TranslateSpoken(string spokenText)
        {
            if (string.IsNullOrWhiteSpace(spokenText)) return;
            OnTranscript?.Invoke(spokenText);

            var sourceLanguage = Speech != null ? Speech.Language : "en-IN";
            var service = TranslationService ?? new PassthroughTranslationService();

            service.ToEnglish(
                spokenText,
                sourceLanguage,
                Translate,
                error =>
                {
                    Debug.LogWarning("[ISL] Translation failed: " + error);
                    OnTranslationError?.Invoke(error);
                });
        }

        IEnumerator Start()
        {
            if (!PlayOnStart) yield break;
            yield return new WaitForSeconds(PlayOnStartDelay);
            TranslateSampleText();
        }

        /// <summary>Entry point for Stage 3-5. Pass English text from the translation stage.</summary>
        public void Translate(string englishText)
        {
            if (string.IsNullOrWhiteSpace(englishText)) return;
            if (Lexicon == null || Player == null)
            {
                Debug.LogError("[ISL] Lexicon or Player not assigned.", this);
                return;
            }

            List<string> gloss;
            if (LogPipelineTrace)
            {
                gloss = _nlp.ToGloss(englishText, out var trace);
                Debug.Log("[ISL]\n" + trace);
            }
            else gloss = _nlp.ToGloss(englishText);

            LastGloss = gloss;
            OnGlossReady?.Invoke(gloss);

            var steps = Lexicon.Resolve(gloss, out var unresolved);
            if (unresolved.Count > 0)
            {
                Debug.LogWarning("[ISL] No sign or fingerspelling for: " + string.Join(", ", unresolved));
                OnUnresolved?.Invoke(unresolved);
            }

            if (steps.Count == 0)
            {
                Debug.LogWarning("[ISL] Nothing signable in \"" + englishText + "\".");
                return;
            }

            Debug.Log("[ISL] Signing " + steps.Count + " units, ~"
                      + Player.EstimateDuration(steps).ToString("F1") + "s");
            Player.Play(steps);
        }

        /// <summary>Cut the current sentence short; the avatar eases back to rest.</summary>
        public void StopSigning()
        {
            if (Player != null) Player.Interrupt();
        }

        [ContextMenu("Translate Sample Text")]
        public void TranslateSampleText() => Translate(SampleText);
    }
}
