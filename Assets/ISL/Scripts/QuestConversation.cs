using ISL.Speech;
using UnityEngine;

namespace ISL
{
    /// <summary>Single-person, speech-driven product flow. Never auto-runs the editor mock.</summary>
    public sealed class QuestConversation : MonoBehaviour
    {
        public QuestShowcase Showcase;
        public SpeechInput Speech;
        public bool AutomaticEnabled { get; private set; }
        bool blocked, pending, paused;
        float nextListen;

        void Start()
        {
            Speech.EnableEmbeddedEnglishSpeech();
            Speech.OnPartialResult += OnSpeech;
            Speech.OnFinalResult += OnSpeech;
            Speech.OnListeningStopped += OnStopped;
            Speech.OnError += OnError;
            SetAutomatic(true);
        }

        public void SetAutomatic(bool enabled, bool cancelCapture = true)
        {
            AutomaticEnabled = enabled; blocked = false; pending = false;
            Showcase.PlaceOnSpeech = enabled;
            Showcase.FollowDetectedPerson = enabled;
            if (!enabled && cancelCapture) Speech.Cancel();
            Showcase.SetStatus(enabled
                ? "Face one person with their head and feet visible. They speak; the avatar appears beside them and signs. Y: controls."
                : "Automatic conversation paused. Y opens placement and language controls.");
        }

        void Update()
        {
            if (!AutomaticEnabled || blocked || paused || Speech.IsMock || pending || Speech.IsListening ||
                !Showcase.HasRecentPerson || Time.unscaledTime < nextListen ||
                (Showcase.Translator != null && Showcase.Translator.IsSigning)) return;
            // Pending also covers the asynchronous Android microphone permission dialog.
            pending = true;
            Speech.StartListening();
        }

        void OnSpeech(string words)
        {
            if (!AutomaticEnabled || paused || string.IsNullOrWhiteSpace(words)) return;
            if (Showcase.PlaceAtDetectedPerson()) Showcase.SetStatus("Interpreting speech into signs. Y: controls.");
        }
        void OnStopped() { pending = false; nextListen = Time.unscaledTime + 1f; }
        void OnError(SpeechError error)
        {
            pending = false;
            if (error == SpeechError.NoMatch || error == SpeechError.SpeechTimeout || error == SpeechError.Busy ||
                error == SpeechError.ServiceDisconnected)
            { nextListen = Time.unscaledTime + 2f; return; }
            blocked = true; // Never repeatedly prompt for permissions or silently change to cloud speech.
            Showcase.SetStatus(error == SpeechError.Unavailable
                ? "Live speech unavailable: this headset has no Android recognition service. A compatible speech engine is required."
                : SpeechInput.Describe(error) + ". Open controls, resolve it, then restart Auto conversation.");
        }
        void OnApplicationPause(bool value)
        {
            paused = value;
            if (value) { Speech?.Cancel(); pending = false; }
            else nextListen = Time.unscaledTime + 1f;
        }
        void OnDestroy()
        {
            if (Speech == null) return;
            Speech.OnPartialResult -= OnSpeech; Speech.OnFinalResult -= OnSpeech;
            Speech.OnListeningStopped -= OnStopped; Speech.OnError -= OnError;
        }
    }
}
