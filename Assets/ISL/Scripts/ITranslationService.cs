using System;

namespace ISL
{
    /// <summary>
    /// Stage 2: source language in, English out.
    ///
    /// A seam, not a feature. <see cref="IslTextProcessor"/> is English-only - its
    /// tagger, lemmatiser and reordering rules all assume English morphology - so
    /// supporting another spoken language means translating before the gloss stage,
    /// never adapting the gloss stage per language. Putting the boundary here keeps
    /// that true: an ML Kit or cloud translator drops in as one more implementation
    /// and nothing downstream changes.
    ///
    /// Deliberately callback-based rather than returning a value. On-device
    /// translation models load asynchronously and cloud translation is a network
    /// round-trip; a synchronous signature would have to be broken later.
    /// </summary>
    public interface ITranslationService
    {
        /// <summary>
        /// True when <paramref name="languageTag"/> needs a translation pass.
        /// Lets the caller skip the hop entirely for English input.
        /// </summary>
        bool RequiresTranslation(string languageTag);

        /// <summary>
        /// Translate to English. Exactly one of the two callbacks is invoked, on the
        /// Unity main thread. Implementations that are already synchronous may call
        /// back before returning.
        /// </summary>
        void ToEnglish(string text, string sourceLanguage, Action<string> onSuccess, Action<string> onError);
    }

    /// <summary>
    /// No-op translator for the English-only MVP: hands the text straight through.
    ///
    /// Also the correct implementation for any English locale permanently, so this
    /// stays in use even once real translation is added.
    /// </summary>
    public sealed class PassthroughTranslationService : ITranslationService
    {
        public bool RequiresTranslation(string languageTag) =>
            !string.IsNullOrEmpty(languageTag) &&
            !languageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase);

        public void ToEnglish(string text, string sourceLanguage, Action<string> onSuccess, Action<string> onError)
        {
            if (RequiresTranslation(sourceLanguage))
            {
                onError?.Invoke($"No translator installed for '{sourceLanguage}'.");
                return;
            }
            onSuccess?.Invoke(text);
        }
    }
}
