using System;
using System.Threading;
using UnityEngine;

namespace ISL
{
    /// <summary>Hindi/Kannada to English with downloaded on-device ML Kit models. Name retained for compatibility.</summary>
    public sealed class HindiMlKitTranslationService : ITranslationService
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        const string PluginClass = "com.isl.speech.HindiOfflineTranslator";
        readonly SynchronizationContext _unityContext = SynchronizationContext.Current;
#endif

        public bool RequiresTranslation(string languageTag) =>
            !string.IsNullOrEmpty(languageTag) && !languageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase);

        public void ToEnglish(string text, string sourceLanguage, Action<string> onSuccess, Action<string> onError)
        {
            if (string.IsNullOrWhiteSpace(text)) { onSuccess?.Invoke(string.Empty); return; }
            if (string.IsNullOrEmpty(sourceLanguage) || sourceLanguage.StartsWith("en", StringComparison.OrdinalIgnoreCase))
            {
                onSuccess?.Invoke(text);
                return;
            }
            if (!Speech.SpeechLanguages.CanTranslate(sourceLanguage))
            {
                onError?.Invoke("Only Hindi and Kannada to English translation are supported.");
                return;
            }

#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var plugin = new AndroidJavaClass(PluginClass))
                {
                    var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                    plugin.CallStatic("translate", activity, text, Speech.SpeechLanguages.Code(sourceLanguage), new CallbackProxy(_unityContext, onSuccess, onError));
                    activity.Dispose();
                }
            }
            catch (Exception e)
            {
                onError?.Invoke(Speech.SpeechLanguages.Name(sourceLanguage) + " translation is unavailable: " + e.Message);
            }
#else
            onError?.Invoke("Hindi and Kannada translation run in the Android app. In the Unity Editor, use English speech input.");
#endif
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        [UnityEngine.Scripting.Preserve]
        sealed class CallbackProxy : AndroidJavaProxy
        {
            readonly SynchronizationContext _context;
            readonly Action<string> _success;
            readonly Action<string> _error;

            public CallbackProxy(SynchronizationContext context, Action<string> success, Action<string> error)
                : base("com.isl.speech.HindiOfflineTranslator$Callback")
            {
                _context = context;
                _success = success;
                _error = error;
            }

            public void onSuccess(string value) => Dispatch(() => _success?.Invoke(value));
            public void onError(string message) => Dispatch(() => _error?.Invoke(message));

            void Dispatch(Action callback)
            {
                if (_context != null) _context.Post(_ => callback(), null);
                else callback();
            }
        }
#endif
    }
}
