using System.Collections.Generic;
using System.Text;
using ISL.Speech;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ISL.UI
{
    /// <summary>
    /// Presentation only. Reads the pipeline's events and paints them; the mic
    /// button is the one place it writes back, and even that just forwards to
    /// <see cref="SpeechInput.Toggle"/>. No pipeline logic lives here.
    ///
    /// The gloss strip is the part that earns its keep. Users cannot verify a sign
    /// they do not know, so showing the gloss sequence with the current sign
    /// highlighted is what makes a wrong translation legible as wrong - otherwise
    /// the avatar just moves and there is no way to tell a mistranslation from an
    /// unfamiliar sign.
    /// </summary>
    public sealed class IslHudController : MonoBehaviour
    {
        [Header("Pipeline")]
        public SpeechInput Speech;
        public IslTranslatorController Translator;

        [Header("Mic button")]
        public Button MicButton;
        [Tooltip("Optional English/Hindi/Kannada selector. Created beside the mic when omitted.")]
        public Button LanguageButton;
        public Button SpeechModeButton;
        [Tooltip("Graphic tinted to show listening state. Defaults to the button's own image.")]
        public Graphic MicGraphic;
        [Tooltip("Optional radial/bar Image driven by input level. Set its Image Type to Filled.")]
        public Image MicLevelFill;
        [Tooltip("Interrupts the avatar mid-sentence. Created in the bottom-right corner when omitted.")]
        public Button StopButton;

        [Header("Labels")]
        [Tooltip("Live transcript - updates as the user speaks.")]
        public TMP_Text TranscriptLabel;
        [Tooltip("ISL gloss sequence, with the sign currently playing highlighted.")]
        public TMP_Text GlossLabel;
        [Tooltip("Short status / error line.")]
        public TMP_Text StatusLabel;

        [Header("Colours")]
        public Color IdleColor = new Color(0.16f, 0.16f, 0.18f, 0.85f);
        public Color ListeningColor = new Color(0.85f, 0.22f, 0.28f, 0.95f);
        public Color ActiveGlossColor = new Color(1f, 0.78f, 0.25f);
        public Color PendingGlossColor = new Color(1f, 1f, 1f, 0.45f);

        [Header("Behaviour")]
        [Tooltip("How fast the level meter follows the mic, to stop it strobing.")]
        [Range(1f, 30f)] public float LevelSmoothing = 12f;

        [Tooltip("Pin the caption panel to the top of the screen, clear of the mic and language buttons.")]
        public bool CaptionsAtTop = true;
        [Tooltip("Gap above the caption panel, in canvas units, on top of the device safe area.")]
        public float CaptionTopMargin = 70f;

        [Tooltip("Fade the bottom controls out while the avatar signs, so its hands stay visible.")]
        public bool HideControlsWhileSigning = true;
        [Range(1f, 30f)] public float ControlsFadeSpeed = 10f;

        readonly List<string> _gloss = new List<string>();
        readonly List<CanvasGroup> _controls = new List<CanvasGroup>();
        bool _signing;
        readonly StringBuilder _sb = new StringBuilder();

        /// <summary>Index into <see cref="_gloss"/> of the sign currently playing, or -1.</summary>
        int _activeIndex = -1;

        float _level;
        float _levelTarget;

        void Reset()
        {
            Speech = FindAnyObjectByType<SpeechInput>();
            Translator = FindAnyObjectByType<IslTranslatorController>();
        }

        void Awake()
        {
            if (Speech == null) Speech = FindAnyObjectByType<SpeechInput>();
            if (Translator == null) Translator = FindAnyObjectByType<IslTranslatorController>();
            if (MicGraphic == null && MicButton != null) MicGraphic = MicButton.targetGraphic;
            if (LanguageButton == null && MicButton != null) LanguageButton = CreateLanguageButton();
            if (SpeechModeButton == null && MicButton != null)
                SpeechModeButton = CreateLanguageButton("Speech Mode Button", 184f);
            ShrinkToFit(GlossLabel, 20f);
            ShrinkToFit(TranscriptLabel, 18f);

            if (StopButton == null && MicButton != null) StopButton = CreateStopButton();
            if (StopButton != null) StopButton.gameObject.SetActive(false);

            // Everything clustered at the bottom-centre sits right where the avatar's
            // hands are, so it all steps aside while a sentence is being signed.
            AddControl(MicButton);
            AddControl(MicLevelFill);
            AddControl(LanguageButton);
            AddControl(SpeechModeButton);
        }

        /// <summary>
        /// On a portrait phone a four-word gloss wraps to a second line that the box
        /// is too short for, and Truncate drops it silently - the avatar signs a word
        /// the strip never shows. Shrink the text to fit instead, and if even the
        /// minimum size overflows, end in an ellipsis so the cut is at least visible.
        /// </summary>
        static void ShrinkToFit(TMP_Text label, float minSize)
        {
            if (label == null) return;
            label.fontSizeMax = label.fontSize;
            label.fontSizeMin = Mathf.Min(minSize, label.fontSize);
            label.enableAutoSizing = true;
            label.overflowMode = TextOverflowModes.Ellipsis;
        }

        void AddControl(Component control)
        {
            if (control == null) return;
            var group = control.GetComponent<CanvasGroup>();
            if (group == null) group = control.gameObject.AddComponent<CanvasGroup>();
            _controls.Add(group);
        }

        void OnEnable()
        {
            if (MicButton != null) MicButton.onClick.AddListener(OnMicClicked);
            if (LanguageButton != null) LanguageButton.onClick.AddListener(OnLanguageClicked);
            if (SpeechModeButton != null) SpeechModeButton.onClick.AddListener(OnSpeechModeClicked);
            if (StopButton != null) StopButton.onClick.AddListener(OnStopClicked);

            if (Speech != null)
            {
                Speech.OnListeningStarted += HandleListeningStarted;
                Speech.OnPartialResult    += HandlePartial;
                Speech.OnError            += HandleError;
                Speech.OnLevelChanged     += HandleLevel;
                Speech.OnListeningStopped += HandleListeningStopped;
            }

            if (Translator != null)
            {
                Translator.OnTranscript    += HandleTranscript;
                Translator.OnGlossReady    += HandleGlossReady;
                Translator.OnSignStarted   += HandleSignStarted;
                Translator.OnUnresolved    += HandleUnresolved;
                Translator.OnSignsDeferred += HandleSignsDeferred;
                Translator.OnTranslationError += HandleTranslationError;
                Translator.OnSigningStarted  += HandleSigningStarted;
                Translator.OnSigningFinished += HandleSigningFinished;
            }

            SetSigning(Translator != null && Translator.IsSigning, instant: true);
            SetIdleVisuals();
            RefreshLanguageLabel();
        }

        // Status is set here, not in OnEnable: OnEnable runs immediately after this
        // object's own Awake, which may be before SpeechInput has built its
        // recogniser - reading IsAvailable that early reports a false negative.
        // Start is guaranteed to run after every Awake in the scene.
        void Start()
        {
            SetStatus(DefaultStatus());
            if (CaptionsAtTop) PinCaptionsToTop();
            if (GetComponent<ISL.Testing.IslTestPanel>() == null)
                gameObject.AddComponent<ISL.Testing.IslTestPanel>();
        }

        void OnDisable()
        {
            if (MicButton != null) MicButton.onClick.RemoveListener(OnMicClicked);
            if (LanguageButton != null) LanguageButton.onClick.RemoveListener(OnLanguageClicked);
            if (SpeechModeButton != null) SpeechModeButton.onClick.RemoveListener(OnSpeechModeClicked);
            if (StopButton != null) StopButton.onClick.RemoveListener(OnStopClicked);

            if (Speech != null)
            {
                Speech.OnListeningStarted -= HandleListeningStarted;
                Speech.OnPartialResult    -= HandlePartial;
                Speech.OnError            -= HandleError;
                Speech.OnLevelChanged     -= HandleLevel;
                Speech.OnListeningStopped -= HandleListeningStopped;
            }

            if (Translator != null)
            {
                Translator.OnTranscript    -= HandleTranscript;
                Translator.OnGlossReady    -= HandleGlossReady;
                Translator.OnSignStarted   -= HandleSignStarted;
                Translator.OnUnresolved    -= HandleUnresolved;
                Translator.OnSignsDeferred -= HandleSignsDeferred;
                Translator.OnTranslationError -= HandleTranslationError;
                Translator.OnSigningStarted  -= HandleSigningStarted;
                Translator.OnSigningFinished -= HandleSigningFinished;
            }
        }

        void Update()
        {
            FadeControls(ControlsFadeSpeed * Time.deltaTime);

            if (MicLevelFill == null) return;

            // Decay toward zero so the meter falls naturally between rms callbacks,
            // which arrive far slower than frame rate.
            _levelTarget = Mathf.MoveTowards(_levelTarget, 0f, Time.deltaTime * 1.5f);
            _level = Mathf.Lerp(_level, _levelTarget, Time.deltaTime * LevelSmoothing);
            MicLevelFill.fillAmount = _level;
        }

        void OnMicClicked()
        {
            if (Speech == null) return;
            Speech.Toggle();
        }

        void OnLanguageClicked()
        {
            if (Speech == null || Speech.IsListening) return;
            Speech.Language = SpeechLanguages.Next(Speech.Language);
            Speech.PrepareLanguageModel();
            RefreshLanguageLabel();
            SetStatus(SpeechLanguages.Name(Speech.Language) + " selected - language models may need Wi-Fi setup");
        }

        void OnSpeechModeClicked()
        {
            if (Speech == null || Speech.IsListening) return;
            Speech.PreferOffline = !Speech.PreferOffline;
            Speech.PrepareLanguageModel();
            RefreshLanguageLabel();
            SetStatus(Speech.PreferOffline ? "On-device speech selected; language pack required"
                : "System speech selected - may use internet. Translation remains on-device.");
        }

        void RefreshLanguageLabel()
        {
            var label = LanguageButton != null ? LanguageButton.GetComponentInChildren<TMP_Text>() : null;
            if (label != null) label.text = "Speech: " + SpeechLanguages.Name(Speech != null ? Speech.Language : null);
            var mode = SpeechModeButton != null ? SpeechModeButton.GetComponentInChildren<TMP_Text>() : null;
            if (mode != null) mode.text = Speech != null && !Speech.PreferOffline ? "Mode: System" : "Mode: Offline";
        }

        void HandleTranslationError(string message) => SetStatus(message);

        void OnStopClicked()
        {
            if (Translator == null) return;
            Translator.StopSigning();
            SetStatus("Stopped");
        }

        // ---- Signing state ----

        void HandleSigningStarted() => SetSigning(true);
        void HandleSigningFinished() => SetSigning(false);

        void SetSigning(bool signing, bool instant = false)
        {
            _signing = signing;
            if (StopButton != null) StopButton.gameObject.SetActive(signing);

            bool hide = signing && HideControlsWhileSigning;
            foreach (var group in _controls)
            {
                if (group == null) continue;
                // Stop taps landing on an invisible mic straight away, not once the fade ends.
                group.interactable = !hide;
                group.blocksRaycasts = !hide;
            }
            if (instant) FadeControls(1f);
        }

        void FadeControls(float step)
        {
            float target = _signing && HideControlsWhileSigning ? 0f : 1f;
            foreach (var group in _controls)
                if (group != null) group.alpha = Mathf.MoveTowards(group.alpha, target, step);
        }

        /// <summary>
        /// Move the caption panel from above the mic to the top of the screen. Done at
        /// runtime so it respects the device's notch / status bar via the safe area.
        /// </summary>
        void PinCaptionsToTop()
        {
            var label = GlossLabel != null ? GlossLabel : TranscriptLabel;
            var panel = label != null ? label.rectTransform.parent as RectTransform : null;
            if (panel == null || panel == transform) return;

            var canvas = panel.GetComponentInParent<Canvas>();
            float scale = canvas != null ? canvas.rootCanvas.scaleFactor : 1f;
            float safeTop = (Screen.height - Screen.safeArea.yMax) / Mathf.Max(0.01f, scale);

            panel.anchorMin = new Vector2(panel.anchorMin.x, 1f);
            panel.anchorMax = new Vector2(panel.anchorMax.x, 1f);
            panel.pivot = new Vector2(panel.pivot.x, 1f);
            panel.anchoredPosition = new Vector2(panel.anchoredPosition.x, -(CaptionTopMargin + safeTop));
        }

        Button CreateLanguageButton(string objectName = "Speech Language Button", float offset = 112f)
        {
            var micRect = MicButton.GetComponent<RectTransform>();
            return CreateButton(objectName, micRect.anchorMin, micRect.anchorMax, micRect.pivot,
                micRect.anchoredPosition + new Vector2(0f, offset), new Vector2(220f, 64f),
                new Color(0.12f, 0.20f, 0.28f, 0.92f));
        }

        // Bottom-right corner: off to the side of the avatar, so pressing it does not
        // put a thumb over the hands the user is trying to read.
        Button CreateStopButton()
        {
            var button = CreateButton("Stop Signing Button", new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(1f, 0f), new Vector2(-32f, 48f), new Vector2(180f, 72f),
                new Color(0.80f, 0.20f, 0.24f, 0.95f));
            var label = button.GetComponentInChildren<TMP_Text>();
            label.text = "Stop";
            label.fontSize = 30f;
            return button;
        }

        Button CreateButton(string objectName, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot,
            Vector2 position, Vector2 size, Color color)
        {
            var buttonObject = new GameObject(objectName, typeof(RectTransform), typeof(Image), typeof(Button));
            buttonObject.transform.SetParent(MicButton.transform.parent, false);
            var rect = (RectTransform)buttonObject.transform;
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.pivot = pivot;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            var image = buttonObject.GetComponent<Image>();
            image.color = color;
            var button = buttonObject.GetComponent<Button>();
            button.targetGraphic = image;

            var textObject = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            textObject.transform.SetParent(buttonObject.transform, false);
            var textRect = (RectTransform)textObject.transform;
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(6f, 4f);
            textRect.offsetMax = new Vector2(-6f, -4f);
            var text = textObject.GetComponent<TextMeshProUGUI>();
            text.alignment = TextAlignmentOptions.Center;
            text.fontSize = 26f;
            text.color = Color.white;
            text.raycastTarget = false;
            return button;
        }

        // ---- Speech stage ----

        void HandleListeningStarted()
        {
            _activeIndex = -1;
            _gloss.Clear();
            if (GlossLabel != null) GlossLabel.text = string.Empty;
            if (TranscriptLabel != null) TranscriptLabel.text = string.Empty;

            SetStatus("Listening…");
            if (MicGraphic != null) MicGraphic.color = ListeningColor;
        }

        void HandlePartial(string text)
        {
            if (TranscriptLabel != null) TranscriptLabel.text = text;
        }

        void HandleLevel(float level) => _levelTarget = Mathf.Max(_levelTarget, level);

        void HandleError(SpeechError error)
        {
            var language = SpeechLanguages.Name(Speech != null ? Speech.Language : null);
            SetStatus(error == SpeechError.LanguageUnsupported
                ? language + (Speech != null && Speech.PreferOffline
                    ? " not supported offline. Try System mode (may use internet)."
                    : " not supported by the system speech service. Install/update its language support.")
                : error == SpeechError.LanguageModelMissing
                    ? language + " speech pack missing. Connect to Wi-Fi, install the language pack and retry."
                    : SpeechInput.Describe(error));
        }

        void HandleListeningStopped()
        {
            SetIdleVisuals();
            // Only reset the status when nothing more informative replaced it -
            // an error message set moments ago should survive the session ending.
            if (StatusLabel != null && StatusLabel.text == "Listening…") SetStatus("Translating…");
        }

        // ---- Pipeline stages ----

        void HandleTranscript(string text)
        {
            if (TranscriptLabel != null) TranscriptLabel.text = text;
        }

        void HandleGlossReady(IReadOnlyList<string> gloss)
        {
            _gloss.Clear();
            _gloss.AddRange(gloss);
            _activeIndex = -1;
            RenderGloss();
            SetStatus(_gloss.Count == 0 ? "Nothing to sign" : string.Empty);
        }

        void HandleSignStarted(string gloss)
        {
            // Advance a cursor rather than searching the whole list: a repeated word
            // ("I go, you go") would otherwise always highlight the first match.
            // Fingerspelled letters are not in _gloss at all, so a miss leaves the
            // highlight where it is instead of clearing it.
            for (int i = _activeIndex + 1; i < _gloss.Count; i++)
            {
                if (!string.Equals(_gloss[i], gloss, System.StringComparison.OrdinalIgnoreCase)) continue;
                _activeIndex = i;
                RenderGloss();
                return;
            }
        }

        void HandleSignsDeferred() =>
            SetStatus("Point at a surface and tap to place the avatar");

        void HandleUnresolved(IReadOnlyList<string> unresolved)
        {
            if (unresolved.Count == 0) return;
            SetStatus("No sign for: " + string.Join(", ", unresolved));
        }

        // ---- Rendering ----

        void RenderGloss()
        {
            if (GlossLabel == null) return;

            _sb.Clear();
            for (int i = 0; i < _gloss.Count; i++)
            {
                if (i > 0) _sb.Append("  ");
                var color = i == _activeIndex ? ActiveGlossColor : PendingGlossColor;
                _sb.Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(color)).Append('>')
                   .Append(_gloss[i])
                   .Append("</color>");
            }
            GlossLabel.text = _sb.ToString();
        }

        void SetIdleVisuals()
        {
            if (MicGraphic != null) MicGraphic.color = IdleColor;
            _levelTarget = 0f;
        }

        void SetStatus(string text)
        {
            if (StatusLabel != null) StatusLabel.text = text;
        }

        string DefaultStatus()
        {
            if (Speech == null) return "Speech input not wired";
            if (!Speech.IsAvailable) return "Speech recognition not available";
            return Speech.IsMock ? "Editor mock - tap to replay test phrase" : "Tap the mic and speak";
        }
    }
}
