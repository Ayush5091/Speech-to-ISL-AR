using System;
using UnityEngine;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

namespace ISL.Speech
{
    /// <summary>
    /// Scene-facing wrapper around <see cref="ISpeechRecognizer"/>.
    ///
    /// Owns three things the recognisers deliberately do not: which implementation
    /// to construct for the running platform, the RECORD_AUDIO runtime permission,
    /// and the per-frame Pump that moves callbacks onto the Unity main thread.
    ///
    /// Permission is requested on first tap rather than at startup. An unexplained
    /// mic prompt on launch is the single most common reason users deny it, and a
    /// denial is sticky - Android stops showing the dialog after two refusals.
    /// </summary>
    public sealed class SpeechInput : MonoBehaviour
    {
        [Header("Recognition")]
        [Tooltip("Speech language: en-IN (English), hi-IN (Hindi), kn-IN (Kannada).")]
        public string Language = "en-IN";

        [Tooltip("Use the actual on-device speech recognizer (Android 12+). Disable explicitly to use system speech, which may use internet.")]
        public bool PreferOffline = true;

        [Header("Editor testing")]
        [Tooltip("Phrase the mock recogniser 'hears' in the editor. Ignored on device.")]
        public string MockPhrase = "I am going home";

        /// <summary>Mic is hot - the user should start speaking now.</summary>
        public event Action OnListeningStarted;

        /// <summary>Live, revisable transcript.</summary>
        public event Action<string> OnPartialResult;

        /// <summary>Settled transcript. This is what feeds the ISL pipeline.</summary>
        public event Action<string> OnFinalResult;

        public event Action<SpeechError> OnError;

        /// <summary>0-1 input level, for a mic meter.</summary>
        public event Action<float> OnLevelChanged;

        /// <summary>Session ended for any reason.</summary>
        public event Action OnListeningStopped;

        ISpeechRecognizer _recognizer;
        bool _embeddedEnglish;

#if UNITY_ANDROID && !UNITY_EDITOR
        /// <summary>Resume the session once the user answers the permission prompt.</summary>
        bool _startWhenPermissionGranted;
#endif

        public bool IsListening => _recognizer != null && _recognizer.IsListening;

        /// <summary>False when the device has no usable recognition service.</summary>
        public bool IsAvailable => _recognizer != null && _recognizer.IsAvailable;

        /// <summary>True when running against the editor mock rather than real STT.</summary>
        public bool IsMock { get; private set; }

        void Awake()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            _recognizer = new AndroidSpeechRecognizer { PreferOffline = PreferOffline };
#else
            _recognizer = new MockSpeechRecognizer(() => MockPhrase);
            IsMock = true;
#endif
            _recognizer.Language = Language;
            ConnectRecognizer();
        }
        void ConnectRecognizer()
        {
            _recognizer.OnReadyForSpeech += HandleReady;
            _recognizer.OnPartialResult  += HandlePartial;
            _recognizer.OnFinalResult    += HandleFinal;
            _recognizer.OnError          += HandleError;
            _recognizer.OnLevelChanged   += HandleLevel;
            _recognizer.OnStopped        += HandleStopped;
        }

        void Update() => _recognizer?.Pump();

        void OnDestroy()
        {
            DisposeRecognizer();
        }
        void DisposeRecognizer()
        {
            if (_recognizer == null) return;

            _recognizer.OnReadyForSpeech -= HandleReady;
            _recognizer.OnPartialResult  -= HandlePartial;
            _recognizer.OnFinalResult    -= HandleFinal;
            _recognizer.OnError          -= HandleError;
            _recognizer.OnLevelChanged   -= HandleLevel;
            _recognizer.OnStopped        -= HandleStopped;

            _recognizer.Dispose();
            _recognizer = null;
        }

        // Releasing the mic while backgrounded is not optional: Android hands audio
        // focus to whatever comes forward, and a recogniser left open returns
        // ERROR_RECOGNIZER_BUSY on the next session instead of recovering.
        void OnApplicationPause(bool paused)
        {
            if (paused && IsListening) _recognizer.Cancel();
        }

        /// <summary>Start a session, or end the current one. Wire this to the mic button.</summary>
        public void Toggle()
        {
            if (IsListening) _recognizer.StopListening();
            else StartListening();
        }

        public void StartListening()
        {
            SelectRecognizer();
            if (_recognizer == null || IsListening) return;

            if (!_recognizer.IsAvailable)
            {
                OnError?.Invoke(SpeechError.Unavailable);
                return;
            }

            if (!HasMicPermission())
            {
                RequestMicPermission();   // resumes this call once granted
                return;
            }

            _recognizer.Language = Language;
#if UNITY_ANDROID && !UNITY_EDITOR
            if (_recognizer is AndroidSpeechRecognizer android) android.PreferOffline = PreferOffline;
#endif
            _recognizer.StartListening();
        }

        /// <summary>Quest uses its bundled English model rather than relying on an installed Android speech service.</summary>
        public void EnableEmbeddedEnglishSpeech()
        {
            _embeddedEnglish = true;
            SelectRecognizer();
        }
        void SelectRecognizer()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!_embeddedEnglish || IsListening) return;
            bool useEmbedded = Language.StartsWith("en", StringComparison.OrdinalIgnoreCase);
            if (useEmbedded == (_recognizer is EmbeddedEnglishRecognizer)) return;
            DisposeRecognizer();
            _recognizer = useEmbedded ? (ISpeechRecognizer)new EmbeddedEnglishRecognizer() : new AndroidSpeechRecognizer { PreferOffline = PreferOffline };
            _recognizer.Language = Language;
            ConnectRecognizer();
#endif
        }

        public void PrepareLanguageModel()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!(_recognizer is AndroidSpeechRecognizer android) || IsListening) return;
            android.Language = Language;
            android.PreferOffline = PreferOffline;
            android.RequestLanguageModel();
#endif
        }

        /// <summary>Stop capturing but still deliver a result for what was heard.</summary>
        public void StopListening() => _recognizer?.StopListening();

        /// <summary>Abandon the session with no result.</summary>
        public void Cancel() => _recognizer?.Cancel();

        void HandleReady()            => OnListeningStarted?.Invoke();
        void HandlePartial(string t)  => OnPartialResult?.Invoke(t);
        void HandleFinal(string t)    => OnFinalResult?.Invoke(t);
        void HandleError(SpeechError e)
        {
            if (e == SpeechError.LanguageModelMissing) PrepareLanguageModel();
            OnError?.Invoke(e);
        }
        void HandleLevel(float l)     => OnLevelChanged?.Invoke(l);
        void HandleStopped()          => OnListeningStopped?.Invoke();

        // ---- Permission ----

        static bool HasMicPermission()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return Permission.HasUserAuthorizedPermission(Permission.Microphone);
#else
            return true;
#endif
        }

        void RequestMicPermission()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            _startWhenPermissionGranted = true;

            var callbacks = new PermissionCallbacks();
            callbacks.PermissionGranted += _ =>
            {
                if (!_startWhenPermissionGranted) return;
                _startWhenPermissionGranted = false;
                StartListening();
            };
            callbacks.PermissionDenied += _ =>
            {
                _startWhenPermissionGranted = false;
                OnError?.Invoke(SpeechError.PermissionDenied);
            };
            callbacks.PermissionDeniedAndDontAskAgain += _ =>
            {
                _startWhenPermissionGranted = false;
                OnError?.Invoke(SpeechError.PermissionDenied);
            };
            Permission.RequestUserPermission(Permission.Microphone, callbacks);
#endif
        }

        /// <summary>Human-readable text for an error, for the status line.</summary>
        public static string Describe(SpeechError error)
        {
            switch (error)
            {
                case SpeechError.NoMatch:          return "Didn't catch that - try again";
                case SpeechError.SpeechTimeout:    return "No speech heard";
                case SpeechError.Network:          return "Network unavailable";
                case SpeechError.Audio:            return "Microphone unavailable";
                case SpeechError.PermissionDenied: return "Microphone permission denied";
                case SpeechError.Busy:             return "Still finishing the last phrase";
                case SpeechError.Unavailable:      return "Speech recognition not available";
                case SpeechError.LanguageUnsupported: return "Selected speech language is not supported by this recognizer";
                case SpeechError.LanguageModelMissing: return "Speech language pack missing - connect to Wi-Fi and retry after download";
                case SpeechError.OfflineUnavailable: return "On-device speech unavailable - select System speech (may use internet)";
                case SpeechError.ServiceDisconnected: return "Speech service disconnected - tap the mic to retry";
                default:                           return "Speech recognition failed";
            }
        }
    }
}
