using System;
using System.Collections.Generic;
using ISL.Testing;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace ISL.Tests
{
    public sealed class IslBehaviorTests
    {
        public static IEnumerable<IslTestSuite.Case> Cases => IslTestSuite.CreateCases();

        [TestCaseSource(nameof(Cases))]
        public void SharedBehaviorMatchesExpected(IslTestSuite.Case test)
        {
            var result = test.Run();
            Assert.That(result.status, Is.EqualTo("PASS"), result.id + ": expected [" + result.expected + "] actual [" + result.actual + "]");
        }

        [Test]
        public void MismatchesAreReportedAsFailures()
        {
            var result = new IslTestSuite.Case("negative", "Test", "Mismatch", "expected", () => "different").Run();
            Assert.That(result.status, Is.EqualTo("FAIL"));
            Assert.That(result.actual, Is.EqualTo("different"));
        }

        [Test]
        public void ExceptionsAreVisibleInTheReport()
        {
            var result = new IslTestSuite.Case("exception", "Test", "Exception", "success", () => throw new InvalidOperationException("fixture failure")).Run();
            Assert.That(result.status, Is.EqualTo("FAIL"));
            StringAssert.Contains("fixture failure", result.actual);
        }

        [Test]
        public void ReportPreservesFailuresAndSkippedChecksInJson()
        {
            var report = new IslTestReport();
            report.results.Add(new IslTestResult { id = "failure", status = "FAIL", actual = "Missing clip" });
            report.results.Add(new IslTestResult { id = "device", status = "SKIP", actual = "Editor" });
            var restored = JsonUtility.FromJson<IslTestReport>(JsonUtility.ToJson(report));
            Assert.That(restored.results.Count, Is.EqualTo(2));
            Assert.That(restored.results[0].status, Is.EqualTo("FAIL"));
            Assert.That(restored.results[1].status, Is.EqualTo("SKIP"));
        }

        [Test]
        public void ProductionLexiconResolvesTheDemoSentence()
        {
            var lexicon = AssetDatabase.LoadAssetAtPath<SignLexicon>("Assets/ISL/Data/SignLexicon.asset");
            Assert.That(lexicon, Is.Not.Null);
            var steps = lexicon.Resolve(new IslTextProcessor().ToGloss("I am going home"), out var missing);
            Assert.That(missing, Is.Empty);
            Assert.That(steps, Is.Not.Empty);
            foreach (var step in steps)
            {
                Assert.That(step.Clip, Is.Not.Null, step.Gloss);
                Assert.That(step.Clip.length, Is.GreaterThan(0), step.Gloss);
            }
        }
    }
}
