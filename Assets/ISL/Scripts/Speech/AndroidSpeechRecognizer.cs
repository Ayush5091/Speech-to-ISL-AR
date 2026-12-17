#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections.Concurrent;
using UnityEngine;

namespace ISL.Speech
{
    /// <summary>
    /// Wraps android.speech.SpeechRecognizer over JNI.
    ///
    /// Chosen over a cloud STT service because it needs no API key, costs nothing
    /// per minute. Offline mode explicitly uses Android's on-device service where
    /// supported; System mode may use network speech. Chosen over RecognizerIntent because that launches a
    /// fullscreen Google dialog, which would cover the AR camera feed on every
    /// utterance and break the illusion that the avatar is in the room.
    ///
    /// Two threading rules drive the whole shape of this class:
    ///
    ///   1. SpeechRecognizer may only be constructed and called from the Android UI
    ///      thread. Unity's main thread is NOT that thread, so every call out is
    ///      wrapped in runOnUiThread.
    ///   2. RecognitionListener callbacks arrive back on the Android UI thread.
    ///      Touching a Unity object from there is undefined behaviour, so callbacks
    ///      only enqueue; Pump() replays them on the Unity main thread.
    ///
    /// Nothing here raises an event synchronously from a Java callback.
    /// </summary>
    public sealed class AndroidSpeechRecognizer : ISpeechRecognizer
    {
        // android.speech.RecognizerIntent / SpeechRecognizer string constants.
        // Hard-coded rather than read via JNI: they are frozen public API, and
        // fetching each one costs a field lookup on a class we would otherwise
        // never need to load.
        const string ActionRecognizeSpeech  = "android.speech.action.RECOGNIZE_SPEECH";
        const string ExtraLanguageModel     = "android.speech.extra.LANGUAGE_MODEL";
        const string LanguageModelFreeForm  = "free_form";
        const string ExtraLanguage          = "android.speech.extra.LANGUAGE";
        const string ExtraLanguagePreference= "android.speech.extra.LANGUAGE_PREFERENCE";
        const string ExtraPartialResults    = "android.speech.extra.PARTIAL_RESULTS";
        const string ExtraMaxResults        = "android.speech.extra.MAX_RESULTS";
        const string ExtraPreferOffline     = "android.speech.extra.PREFER_OFFLINE";
        const string ExtraCallingPackage    = "calling_package";
        const string ResultsRecognition     = "results_recognition";

        // RmsChanged reports roughly -2..10 dB. Mapped to 0-1 for the UI meter.
        const float RmsFloor = -2f;
        const float RmsCeil  = 10f;

        readonly ConcurrentQueue<Action> _main = new ConcurrentQueue<Action>();

        AndroidJavaObject _activity;
        AndroidJavaObject _recognizer;
        AndroidJavaObject _intent;
        RecognitionListenerProxy _listener;

        string _packageName;
        bool _available;
        bool _disposed;
        bool _recognizerOffline;

        /// <summary>Set once we know a session is live, cleared on the terminal callback.</summary>
        volatile bool _listening;

        /// <summary>Guards against a second terminal event within one session.</summary>
        bool _terminated = true;

        public bool IsAvailable => _available;
        public bool IsListening => _listening;
        public string Language { get; set; } = "en-IN";

        /// <summary>
        /// Use the actual on-device service on API 31+. No silent network fallback.
        /// The requested language still needs support and a downloaded speech pack.
        /// </summary>
        public bool PreferOffline { get; set; } = true;

        public event Action OnReadyForSpeech;
        public event Action<string> OnPartialResult;
        public event Action<string> OnFinalResult;
        public event Action<SpeechError> OnError;
        public event Action<float> OnLevelChanged;
        public event Action OnStopped;

        public AndroidSpeechRecognizer()
        {
            using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                _activity = player.GetStatic<AndroidJavaObject>("currentActivity");

            _packageName = _activity.Call<string>("getPackageName");

            // isRecognitionAvailable returns false on Android 11+ unless the app
            // declares a <queries> entry for android.speech.RecognitionService.
            // See Assets/Plugins/Android/ISLSpeech.androidlib/AndroidManifest.xml -
            // without it this check fails on every modern device.
            using (var srClass = new AndroidJavaClass("android.speech.SpeechRecognizer"))
                _available = srClass.CallStatic<bool>("isRecognitionAvailable", _activity);

            if (!_available)
                Debug.LogWarning("[ISL] No speech recognition service is visible to this app. " +
                                 "Check the <queries> block in the .androidlib manifest.");
        }

        // ---- Calls out: always hop to the Android UI thread ----

        void OnUiThread(Action action)
        {
            if (_activity == null) return;
            _activity.Call("runOnUiThread", new AndroidJavaRunnable(() =>
            {
                try { action(); }
                catch (Exception e)
                {
                    // A throw here would cross back into Java and abort the app,
                    // so failures are reported as an error event instead.
                    Debug.LogException(e);
                    Enqueue(() => RaiseError(SpeechError.Unknown));
                }
            }));
        }

        public void StartListening()
        {
            if (_disposed || !_available || _listening) return;

            _terminated = false;
            _listening = true;
            OnUiThread(() =>
            {
                if (!EnsureRecognizer())
                {
                    Enqueue(() => RaiseError(SpeechError.OfflineUnavailable));
                    return;
                }
                BuildIntent();
                _recognizer.Call("startListening", _intent);
            });
        }

        public void StopListening()
        {
            if (_disposed || !_listening) return;
            OnUiThread(() => _recognizer?.Call("stopListening"));
        }

        public void Cancel()
        {
            if (_disposed || !_listening) return;
            OnUiThread(() => _recognizer?.Call("cancel"));
            Enqueue(RaiseStopped);
        }

        bool EnsureRecognizer()
        {
            if (_recognizer != null && _recognizerOffline == PreferOffline) return true;
            if (_recognizer != null)
            {
                _recognizer.Call("destroy");
                _recognizer.Dispose();
                _recognizer = null;
            }

            using (var srClass = new AndroidJavaClass("android.speech.SpeechRecognizer"))
            {
                if (PreferOffline)
                {
                    using (var version = new AndroidJavaClass("android.os.Build$VERSION"))
                        if (version.GetStatic<int>("SDK_INT") < 31) return false;
                    if (!srClass.CallStatic<bool>("isOnDeviceRecognitionAvailable", _activity)) return false;
                }
                _recognizer = srClass.CallStatic<AndroidJavaObject>(
                    PreferOffline ? "createOnDeviceSpeechRecognizer" : "createSpeechRecognizer", _activity);
                _recognizerOffline = PreferOffline;
            }

            _listener = new RecognitionListenerProxy(this);
            _recognizer.Call("setRecognitionListener", _listener);
            return true;
        }

        // API 33 lets the selected recognition service download its own language pack.
        // This is independent of the ML Kit translation model. Never silently go online.
        public void RequestLanguageModel()
        {
            if (_disposed || _listening) return;
            OnUiThread(() =>
            {
                using (var version = new AndroidJavaClass("android.os.Build$VERSION"))
                    if (version.GetStatic<int>("SDK_INT") < 33) return;
                if (!EnsureRecognizer()) return;
                BuildIntent();
                _recognizer.Call("triggerModelDownload", _intent);
            });
        }

        void BuildIntent()
        {
            _intent?.Dispose();
            _intent = new AndroidJavaObject("android.content.Intent", ActionRecognizeSpeech);

            PutString(ExtraLanguageModel, LanguageModelFreeForm);
            PutString(ExtraLanguage, Language);
            PutString(ExtraLanguagePreference, Language);

            // Some OEM recognizers reject a session with no calling package.
            PutString(ExtraCallingPackage, _packageName);

            _intent.Call<AndroidJavaObject>("putExtra", ExtraPartialResults, true);
            _intent.Call<AndroidJavaObject>("putExtra", ExtraMaxResults, 1);

            if (PreferOffline)
                _intent.Call<AndroidJavaObject>("putExtra", ExtraPreferOffline, true);
        }

        void PutString(string key, string value) =>
            _intent.Call<AndroidJavaObject>("putExtra", key, value);

        // ---- Calls in: enqueue only, never raise directly ----

        void Enqueue(Action action) => _main.Enqueue(action);

        public void Pump()
        {
            while (_main.TryDequeue(out var action))
            {
                try { action(); }
                catch (Exception e) { Debug.LogException(e); }
            }
        }

        // Raise helpers live on the outer class because a nested type may not invoke
        // an enclosing type's field-like event directly (CS0070) - the proxy calls
        // these instead. They also enforce that exactly one terminal event
        // (error-then-stopped, or result-then-stopped) escapes per session:
        // cancel() makes some OEM recognizers fire ERROR_CLIENT *and* return, which
        // would otherwise deliver OnStopped twice.

        void RaiseReady() => OnReadyForSpeech?.Invoke();

        void RaiseLevel(float level) => OnLevelChanged?.Invoke(level);

        void RaisePartial(string text) => OnPartialResult?.Invoke(text);

        void RaiseFinal(string text)
        {
            if (!BeginTerminal()) return;
            if (!string.IsNullOrWhiteSpace(text)) OnFinalResult?.Invoke(text);
            OnStopped?.Invoke();
        }

        void RaiseError(SpeechError error)
        {
            if (!BeginTerminal()) return;
            OnError?.Invoke(error);
            OnStopped?.Invoke();
        }

        void RaiseStopped()
        {
            if (!BeginTerminal()) return;
            OnStopped?.Invoke();
        }

        /// <summary>Claims the one terminal event this session is allowed to emit.</summary>
        bool BeginTerminal()
        {
            if (_terminated) return false;
            _terminated = true;
            _listening = false;
            return true;
        }

        /// <summary>Pull the top hypothesis out of a RESULTS_RECOGNITION bundle.</summary>
        static string ReadTopResult(AndroidJavaObject bundle)
        {
            if (bundle == null) return null;
            using (var list = bundle.Call<AndroidJavaObject>("getStringArrayList", ResultsRecognition))
            {
                if (list == null) return null;
                return list.Call<int>("size") == 0 ? null : list.Call<string>("get", 0);
            }
        }


        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _listening = false;

            // Capture before the lambda so a later field clear cannot race it.
            var recognizer = _recognizer;
            var intent = _intent;
            _recognizer = null;
            _intent = null;

            if (recognizer != null)
            {
                OnUiThread(() =>
                {
                    try { recognizer.Call("destroy"); } catch { /* already gone */ }
                    recognizer.Dispose();
                    intent?.Dispose();
                });
            }
            else intent?.Dispose();

            _activity?.Dispose();
            _activity = null;
            _listener = null;
        }

        /// <summary>
        /// Java-side android.speech.RecognitionListener.
        ///
        /// Every method is implemented even where the body is empty: AndroidJavaProxy
        /// resolves calls by name at invoke time, and an unimplemented callback throws
        /// back into Java rather than being ignored.
        ///
        /// [Preserve] is load-bearing, not decoration. Nothing in managed code ever
        /// calls these methods - Java does, by name, through reflection - so the IL2CPP
        /// managed linker sees them as dead and is free to strip them. Stripped, the app
        /// still builds and launches, and speech silently never returns a result.
        /// </summary>
        [UnityEngine.Scripting.Preserve]
        sealed class RecognitionListenerProxy : AndroidJavaProxy
        {
            readonly AndroidSpeechRecognizer _owner;

            public RecognitionListenerProxy(AndroidSpeechRecognizer owner)
                : base("android.speech.RecognitionListener") => _owner = owner;

            public void onReadyForSpeech(AndroidJavaObject parameters) =>
                _owner.Enqueue(_owner.RaiseReady);

            public void onBeginningOfSpeech() { }

            public void onRmsChanged(float rmsdB)
            {
                float level = Mathf.InverseLerp(RmsFloor, RmsCeil, rmsdB);
                _owner.Enqueue(() => _owner.RaiseLevel(level));
            }

            public void onBufferReceived(AndroidJavaObject buffer) { }

            // Capture has stopped, but the result has not arrived yet. Deliberately
            // not treated as the end of the session - onResults/onError still follow.
            public void onEndOfSpeech() { }

            public void onError(int error)
            {
                var mapped = SpeechLanguages.AndroidError(error);
                Debug.LogWarning("[ISL] Speech error " + error + ", language=" + _owner.Language +
                                 ", offline=" + _owner.PreferOffline);
                _owner.Enqueue(() => _owner.RaiseError(mapped));
            }

            public void onResults(AndroidJavaObject results)
            {
                var text = ReadTopResult(results);
                _owner.Enqueue(() => _owner.RaiseFinal(text));
            }

            public void onPartialResults(AndroidJavaObject partial)
            {
                var text = ReadTopResult(partial);
                if (string.IsNullOrWhiteSpace(text)) return;
                _owner.Enqueue(() => _owner.RaisePartial(text));
            }

            public void onEvent(int eventType, AndroidJavaObject parameters) { }

            // API 33 added segmented-session callbacks. They are only delivered when
            // the app opts in, but a device that calls them anyway would otherwise
            // throw NoSuchMethod back into Java and kill the session.
            public void onSegmentResults(AndroidJavaObject segment) { }
            public void onEndOfSegmentedSession() { }
        }
    }
}
#endif
