using System;

namespace ISL.Speech
{
    public static class SpeechLanguages
    {
        public static string Code(string tag) => (tag ?? "en").Split('-')[0].ToLowerInvariant();
        public static string Next(string tag) => Code(tag) == "en" ? "hi-IN" : Code(tag) == "hi" ? "kn-IN" : "en-IN";
        public static string Name(string tag) => Code(tag) == "hi" ? "Hindi" : Code(tag) == "kn" ? "Kannada" : "English";
        public static bool CanTranslate(string tag) => Code(tag) == "hi" || Code(tag) == "kn";

        public static SpeechError AndroidError(int code)
        {
            switch (code)
            {
                case 1: case 2: case 4: return SpeechError.Network;
                case 3: return SpeechError.Audio;
                case 6: return SpeechError.SpeechTimeout;
                case 7: return SpeechError.NoMatch;
                case 8: return SpeechError.Busy;
                case 9: return SpeechError.PermissionDenied;
                case 11: return SpeechError.ServiceDisconnected;
                case 12: return SpeechError.LanguageUnsupported;
                case 13: return SpeechError.LanguageModelMissing;
                default: return SpeechError.Unknown;
            }
        }
    }
}
