using System;
using UnityEngine;

namespace ISL.Speech
{
    /// <summary>
    /// Stand-in recogniser for the editor and any platform without native STT.
    ///
    /// Replays a canned phrase word by word on the same event contract as the real
    /// recogniser, including the partial-results stream. That matters more than it
    /// sounds: sign timing, caption behaviour and the blend between consecutive
    /// clips are the things that actually need iteration, and without this every
    /// one of those tweaks would cost an APK build and a device deploy.
    ///
    /// Timings are wall-clock (unscaled), so pausing or slowing the game does not
    /// desynchronise a session that is meant to model a human speaking.
    /// </summary>
    public sealed class MockSpeechRecognizer : ISpeechRecognizer
    {
        readonly Func<string> _phraseSource;

        string[] _words = Array.Empty<string>();
        int _spoken;
        float _nextWordAt;
        float _finalAt;
        bool _readyRaised;

        /// <summary>Delay between the mic going hot and the first word.</summary>
        public float LeadIn { get; set; } = 0.35f;

        /// <summary>Seconds per simulated word.</summary>
        public float WordInterval { get; set; } = 0.28f;

        /// <summary>Pause after the last word before the transcript settles.</summary>
        public float SettleDelay { get; set; } = 0.4f;

        public bool IsAvailable => true;
        public bool IsListening { get; private set; }
        public string Language { get; set; } = "en-IN";

        public event Action OnReadyForSpeech;
        public event Action<string> OnPartialResult;
        public event Action<string> OnFinalResult;
        public event Action<SpeechError> OnError;
        public event Action<float> OnLevelChanged;
        public event Action OnStopped;

        /// <param name="phraseSource">
        /// Evaluated at the start of each session, so the inspector field it reads
        /// can be edited between takes without rebuilding the recogniser.
        /// </param>
        public MockSpeechRecognizer(Func<string> phraseSource) =>
            _phraseSource = phraseSource ?? (() => string.Empty);

        public void StartListening()
        {
            if (IsListening) return;

            var phrase = _phraseSource() ?? string.Empty;
            _words = phrase.Split(new[] { ' ', '\t', '\n' }, StringSplitOptions.RemoveEmptyEntries);

            if (_words.Length == 0)
            {
                // Mirrors the real recogniser hearing nothing at all.
                IsListening = false;
                OnError?.Invoke(SpeechError.NoMatch);
                OnStopped?.Invoke();
                return;
            }

            IsListening = true;
            _spoken = 0;
            _readyRaised = false;
            _nextWordAt = Now + LeadIn;
            _finalAt = float.MaxValue;
        }

        public void StopListening()
        {
            // Settle immediately with whatever has been "heard" so far.
            if (IsListening) _finalAt = Now;
        }

        public void Cancel()
        {
            if (!IsListening) return;
            IsListening = false;
            OnStopped?.Invoke();
        }

        public void Pump()
        {
            if (!IsListening) return;

            if (!_readyRaised)
            {
                _readyRaised = true;
                OnReadyForSpeech?.Invoke();
            }

            // A gentle idle waver so a mic meter bound to this looks alive.
            OnLevelChanged?.Invoke(0.25f + 0.2f * Mathf.Abs(Mathf.Sin(Now * 6f)));

            if (_spoken < _words.Length && Now >= _nextWordAt)
            {
                _spoken++;
                _nextWordAt = Now + WordInterval;
                OnPartialResult?.Invoke(string.Join(" ", _words, 0, _spoken));

                if (_spoken == _words.Length) _finalAt = Now + SettleDelay;
            }

            if (Now >= _finalAt)
            {
                IsListening = false;
                OnFinalResult?.Invoke(string.Join(" ", _words, 0, _spoken));
                OnStopped?.Invoke();
            }
        }

        static float Now => Time.unscaledTime;

        public void Dispose() => IsListening = false;
    }
}
