using ISL.Speech;
using NUnit.Framework;

namespace ISL.Tests
{
    public class MultilingualSpeechTests
    {
        [TestCase("en-IN", "hi-IN")]
        [TestCase("hi-IN", "kn-IN")]
        [TestCase("kn-IN", "en-IN")]
        public void LanguageSelectionCyclesThroughAllThree(string current, string next) =>
            Assert.That(SpeechLanguages.Next(current), Is.EqualTo(next));

        [TestCase("hi-IN", "Hindi")]
        [TestCase("kn-IN", "Kannada")]
        public void IndianLanguagesHaveTranslationRouting(string tag, string name)
        {
            Assert.That(SpeechLanguages.CanTranslate(tag), Is.True);
            Assert.That(SpeechLanguages.Name(tag), Is.EqualTo(name));
        }

        [TestCase(11, SpeechError.ServiceDisconnected)]
        [TestCase(12, SpeechError.LanguageUnsupported)]
        [TestCase(13, SpeechError.LanguageModelMissing)]
        [TestCase(9, SpeechError.PermissionDenied)]
        public void AndroidErrorsAreNotCollapsedIntoUnavailable(int code, SpeechError expected)
        {
            Assert.That(SpeechLanguages.AndroidError(code), Is.EqualTo(expected));
            Assert.That(SpeechInput.Describe(expected), Is.Not.EqualTo("Speech recognition not available"));
        }

        [Test]
        public void EnglishTranslationRemainsPassthrough()
        {
            string result = null;
            new HindiMlKitTranslationService().ToEnglish("hello", "en-IN", value => result = value,
                error => Assert.Fail(error));
            Assert.That(result, Is.EqualTo("hello"));
        }

        [Test]
        public void UnsupportedTranslationDoesNotReachEnglishGlossPipeline()
        {
            string error = null;
            new HindiMlKitTranslationService().ToEnglish("bonjour", "fr-FR", value => Assert.Fail(value),
                value => error = value);
            Assert.That(error, Does.Contain("Hindi and Kannada"));
        }
    }
}
