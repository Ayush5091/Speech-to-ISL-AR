using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace ISL.Tests
{
    public sealed class CommonWordAnimationTests
    {
        [Test]
        public void AllCommonWordsResolveToHumanoidClipsUnderThreeSeconds()
        {
            var lexicon = AssetDatabase.LoadAssetAtPath<SignLexicon>("Assets/ISL/Data/SignLexicon.asset");
            Assert.That(lexicon, Is.Not.Null);
            var paths = Directory.GetFiles("Assets/ISL/Animations/CommonWords", "*.fbx");
            Assert.That(paths.Length, Is.EqualTo(38));
            foreach (var path in paths)
            {
                var gloss = Path.GetFileNameWithoutExtension(path).Substring(4);
                Assert.That(lexicon.TryGet(gloss, out var clip), Is.True, gloss);
                Assert.That(clip.humanMotion, Is.True, gloss);
                Assert.That(clip.length, Is.InRange(1f, 3.001f), gloss);
                Assert.That(AnimationUtility.GetCurveBindings(clip).Any(b => b.propertyName.Contains("Index")), Is.True, gloss + " finger animation");
                var steps = lexicon.Resolve(new[] { gloss }, out var missing);
                Assert.That(missing, Is.Empty, gloss);
                Assert.That(steps.Count, Is.EqualTo(1), gloss);
                Assert.That(steps[0].Fingerspelled, Is.False, gloss);
            }
            Assert.That(lexicon.Letters.Count, Is.EqualTo(26), "Alphabet clips must be preserved.");
        }

        [TestCase("Thank you")]
        [TestCase("THANK YOU!")]
        [TestCase("Thanks")]
        public void ThankYouUsesOneWordSign(string input)
        {
            var gloss = new IslTextProcessor().ToGloss(input);
            Assert.That(gloss, Is.EqualTo(new[] { "THANK_YOU" }));
            var lexicon = AssetDatabase.LoadAssetAtPath<SignLexicon>("Assets/ISL/Data/SignLexicon.asset");
            var steps = lexicon.Resolve(gloss, out var missing);
            Assert.That(missing, Is.Empty);
            Assert.That(steps.Count, Is.EqualTo(1));
            Assert.That(steps[0].Fingerspelled, Is.False);
        }
    }
}
