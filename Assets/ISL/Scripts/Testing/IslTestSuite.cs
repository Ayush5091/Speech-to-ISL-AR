using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEngine;

namespace ISL.Testing
{
    [Serializable]
    public sealed class IslTestResult
    {
        public string id;
        public string category;
        public string name;
        public string status;
        public string expected;
        public string actual;
        public double milliseconds;
    }

    [Serializable]
    public sealed class IslTestReport
    {
        public string generatedUtc;
        public string unityVersion;
        public string platform;
        public string scene;
        public string runner = "In-app checks (shared cases also run in Unity Test Framework)";
        public string scope = "Software behavior and readiness only; not linguistic, speech accuracy, or visual sign validation.";
        public List<IslTestResult> results = new List<IslTestResult>();
    }

    /// <summary>Framework-independent assertions shared by the player and NUnit tests.</summary>
    public static class IslTestSuite
    {
        public sealed class Case
        {
            public readonly string Id, Category, Name, Expected;
            readonly Func<string> _observe;

            public Case(string id, string category, string name, string expected, Func<string> observe)
            {
                Id = id; Category = category; Name = name; Expected = expected; _observe = observe;
            }

            public IslTestResult Run()
            {
                var watch = Stopwatch.StartNew();
                var result = new IslTestResult { id = Id, category = Category, name = Name, expected = Expected };
                try
                {
                    result.actual = _observe();
                    result.status = string.Equals(Expected, result.actual, StringComparison.Ordinal) ? "PASS" : "FAIL";
                }
                catch (Exception exception)
                {
                    result.status = "FAIL";
                    result.actual = exception.GetType().Name + ": " + exception.Message;
                }
                result.milliseconds = watch.Elapsed.TotalMilliseconds;
                return result;
            }

            public override string ToString() => Id + " " + Name;
        }

        public static IReadOnlyList<Case> CreateCases()
        {
            return new List<Case>
            {
                Gloss("TXT-01", "Null input", null, ""),
                Gloss("TXT-02", "Whitespace input", "  \t\n", ""),
                Gloss("TXT-03", "Punctuation only", "!?...", ""),
                Gloss("TXT-04", "Case and punctuation", "I am GOING home!", "I HOME GO"),
                Gloss("TXT-05", "Subject-object-verb ordering", "I eat an apple", "I APPLE EAT"),
                Gloss("TXT-06", "Time marker comes first", "I go home tomorrow", "TOMORROW I HOME GO"),
                Gloss("TXT-07", "Negation comes last", "I do not eat apples", "I APPLE EAT NOT"),
                Gloss("TXT-08", "Question comes last", "Where are you going?", "YOU GO WHERE"),
                Gloss("TXT-09", "Plural noun normalization", "The children eat apples", "CHILD APPLE EAT"),
                Gloss("TXT-10", "Keep meaningful modals", "I can help you", "I YOU CAN HELP"),
                Gloss("TXT-11", "Remove function words", "the a an is are to", ""),
                new Case("TXT-12", "Unit / text", "Trace agrees with output", "I HOME GO|True", () =>
                {
                    var gloss = new IslTextProcessor().ToGloss("I am going home", out var trace);
                    return string.Join(" ", gloss) + "|" + trace.Contains("ISL:      I HOME GO");
                }),
                new Case("TRN-01", "Unit / translation", "English invokes success once", "1|0|hello", () => Translate("en-IN")),
                new Case("TRN-02", "Unit / translation", "Hindi locale is marked for translation", "True", () =>
                    new HindiMlKitTranslationService().RequiresTranslation("hi-IN").ToString()),
                new Case("TRN-03", "Unit / translation", "English locale skips translation", "False", () =>
                    new HindiMlKitTranslationService().RequiresTranslation("en-IN").ToString()),
                new Case("LEX-01", "Unit / lexicon", "Word lookup ignores case", "True", () => WithLexicon((lexicon, clip) =>
                    (lexicon.TryGet("home", out var found) && found == clip).ToString())),
                new Case("LEX-02", "Unit / lexicon", "Word sign takes priority over spelling", "HOME|False|0", () => WithLexicon((lexicon, clip) =>
                {
                    var steps = lexicon.Resolve(new[] { "HOME" }, out var missing);
                    return string.Join(" ", steps.Select(s => s.Gloss)) + "|" + steps[0].Fingerspelled + "|" + missing.Count;
                })),
                new Case("LEX-03", "Unit / lexicon", "Unknown word falls back to letters", "A B|True|0", () => WithLexicon((lexicon, clip) =>
                {
                    var steps = lexicon.Resolve(new[] { "ab" }, out var missing);
                    return string.Join(" ", steps.Select(s => s.Gloss)) + "|" + steps.All(s => s.Fingerspelled) + "|" + missing.Count;
                })),
                new Case("LEX-04", "Unit / lexicon", "Incomplete spelling never plays a partial word", "0|AZ", () => WithLexicon((lexicon, clip) =>
                {
                    var steps = lexicon.Resolve(new[] { "AZ" }, out var missing);
                    return steps.Count + "|" + string.Join(" ", missing);
                })),
                new Case("LEX-05", "Unit / lexicon", "Empty entries are ignored", "0|0", () => WithLexicon((lexicon, clip) =>
                {
                    var steps = lexicon.Resolve(new[] { null, "", " " }, out var missing);
                    return steps.Count + "|" + missing.Count;
                })),
                new Case("LEX-06", "Unit / lexicon", "Unsupported numbers are reported", "0|123", () => WithLexicon((lexicon, clip) =>
                {
                    var steps = lexicon.Resolve(new[] { "123" }, out var missing);
                    return steps.Count + "|" + string.Join(" ", missing);
                })),
                new Case("LEX-07", "Unit / lexicon", "Cache invalidation applies vocabulary changes", "False", () => WithLexicon((lexicon, clip) =>
                {
                    lexicon.TryGet("HOME", out _);
                    lexicon.Words.Clear();
                    lexicon.InvalidateIndex();
                    return lexicon.TryGet("HOME", out _).ToString();
                }))
            };
        }

        static Case Gloss(string id, string name, string input, string expected) =>
            new Case(id, "Unit / text", name, expected, () => string.Join(" ", new IslTextProcessor().ToGloss(input)));

        static string Translate(string language)
        {
            int success = 0, errors = 0;
            string output = "";
            new PassthroughTranslationService().ToEnglish("hello", language,
                text => { success++; output = text; }, error => errors++);
            return success + "|" + errors + "|" + output;
        }

        static string WithLexicon(Func<SignLexicon, AnimationClip, string> observe)
        {
            var lexicon = ScriptableObject.CreateInstance<SignLexicon>();
            var clip = new AnimationClip { name = "ISL isolated test fixture" };
            try
            {
                lexicon.Words.Add(new SignLexicon.Entry { Gloss = "HOME", Clip = clip });
                foreach (var letter in new[] { "A", "B" })
                    lexicon.Letters.Add(new SignLexicon.Entry { Gloss = letter, Clip = clip });
                return observe(lexicon, clip);
            }
            finally
            {
                if (Application.isPlaying) { UnityEngine.Object.Destroy(lexicon); UnityEngine.Object.Destroy(clip); }
                else { UnityEngine.Object.DestroyImmediate(lexicon); UnityEngine.Object.DestroyImmediate(clip); }
            }
        }
    }
}
