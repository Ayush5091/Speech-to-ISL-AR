using System;

namespace ISL.Speech
{
    /// <summary>Why a recognition session ended without a usable transcript.</summary>
    public enum SpeechError
    {
        None,
        /// <summary>Audio was captured but matched no words.</summary>
        NoMatch,
        /// <summary>Silence - the user never started speaking.</summary>
        SpeechTimeout,
        Network,
        /// <summary>Microphone capture failed at the OS level.</summary>
        Audio,
        PermissionDenied,
        /// <summary>A previous session is still tearing down.</summary>
        Busy,
        /// <summary>No recognition service is installed or visible to this app.</summary>
        Unavailable,
        Unknown,
        LanguageUnsupported,
        LanguageModelMissing,
        OfflineUnavailable,
        ServiceDisconnected
    }

    /// <summary>
    /// Stage 1 of the pipeline: microphone in, transcript out.
    ///
    /// Abstracted behind an interface so the Android implementation and the editor
    /// mock are interchangeable. Without the mock the whole downstream pipeline -
    /// gloss, lexicon, playback - would only be testable on a physical device,
    /// which makes iterating on sign timing painfully slow.
    ///
    /// Implementations are plain classes, not MonoBehaviours: <see cref="SpeechInput"/>
    /// owns the lifetime and pumps them. Recognition callbacks arrive on a platform
    /// thread, so <see cref="Pump"/> is the only point at which events are raised -
    /// every event below is guaranteed to fire on the Unity main thread.
    /// </summary>
    public interface ISpeechRecognizer : IDisposable
    {
        /// <summary>False when no recognition service exists on the device.</summary>
        bool IsAvailable { get; }

        bool IsListening { get; }

        /// <summary>BCP-47 tag, e.g. "en-IN". Applies to the next session.</summary>
        string Language { get; set; }

        /// <summary>Microphone is hot. Cue the user to start speaking.</summary>
        event Action OnReadyForSpeech;

        /// <summary>Best guess so far. Fires repeatedly and may revise itself.</summary>
        event Action<string> OnPartialResult;

        /// <summary>Settled transcript. Fires at most once per session.</summary>
        event Action<string> OnFinalResult;

        event Action<SpeechError> OnError;

        /// <summary>Normalised 0-1 input level, for a mic meter.</summary>
        event Action<float> OnLevelChanged;

        /// <summary>Session ended, for any reason. Always fires last.</summary>
        event Action OnStopped;

        void StartListening();

        /// <summary>Stop capturing but still deliver a result for what was heard.</summary>
        void StopListening();

        /// <summary>Abandon the session with no result.</summary>
        void Cancel();

        /// <summary>
        /// Drain queued platform callbacks and raise the corresponding events.
        /// Must be called once per frame from the Unity main thread.
        /// </summary>
        void Pump();
    }
}
