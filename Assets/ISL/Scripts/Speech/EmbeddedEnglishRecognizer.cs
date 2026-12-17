#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections.Concurrent;
using UnityEngine;

namespace ISL.Speech
{
    /// <summary>English-only embedded Vosk backend; native callbacks are pumped on Unity's thread.</summary>
    public sealed class EmbeddedEnglishRecognizer : ISpeechRecognizer
    {
        readonly ConcurrentQueue<Action> events = new ConcurrentQueue<Action>();
        AndroidJavaObject bridge;
        readonly Listener listener;
        bool disposed;
        public bool IsAvailable => !disposed && bridge != null;
        public bool IsListening { get; private set; }
        public string Language { get; set; } = "en-IN";
        public event Action OnReadyForSpeech;
        public event Action<string> OnPartialResult;
        public event Action<string> OnFinalResult;
        public event Action<SpeechError> OnError;
        public event Action<float> OnLevelChanged;
        public event Action OnStopped;
        public EmbeddedEnglishRecognizer()
        {
            listener = new Listener(this);
            using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                bridge = new AndroidJavaObject("com.isl.speech.OfflineEnglishRecognizer", activity, listener);
        }
        public void StartListening()
        {
            if (!IsAvailable || IsListening) return;
            if (!Language.StartsWith("en", StringComparison.OrdinalIgnoreCase)) { OnError?.Invoke(SpeechError.LanguageUnsupported); return; }
            IsListening = true; bridge.Call("start");
        }
        public void StopListening() { if (IsListening) bridge?.Call("stop"); }
        public void Cancel() { bridge?.Call("cancel"); IsListening = false; }
        public void Pump() { while (events.TryDequeue(out var action)) { if (!disposed) action(); } }
        public void Dispose() { disposed = true; bridge?.Call("dispose"); bridge?.Dispose(); bridge = null; IsListening = false; }
        [UnityEngine.Scripting.Preserve]
        sealed class Listener : AndroidJavaProxy
        {
            readonly EmbeddedEnglishRecognizer owner;
            public Listener(EmbeddedEnglishRecognizer value) : base("com.isl.speech.OfflineEnglishRecognizer$Listener") { owner = value; }
            public void onReady() => owner.events.Enqueue(() => owner.OnReadyForSpeech?.Invoke());
            public void onPartial(string text) => owner.events.Enqueue(() => owner.OnPartialResult?.Invoke(text));
            public void onFinal(string text) => owner.events.Enqueue(() => owner.OnFinalResult?.Invoke(text));
            public void onError(string message) => owner.events.Enqueue(() => { Debug.LogWarning("[ISL offline speech] " + message); owner.OnError?.Invoke(SpeechError.Audio); });
            public void onStopped() => owner.events.Enqueue(() => { owner.IsListening = false; owner.OnStopped?.Invoke(); });
        }
    }
}
#endif
