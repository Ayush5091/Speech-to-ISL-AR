using NUnit.Framework;
using UnityEngine;

namespace ISL.Tests
{
    public class QuestPlacementGeometryTests
    {
        [TestCase(0f, 2f, 0f)]
        [TestCase(1f, 2.5f, 3f)]
        public void UsesFeetOnFloorToRecoverPersonRange(float x, float z, float floor)
        {
            var viewer = new Vector3(0, floor + 1.65f, 0);
            var expected = new Vector3(x, floor, z);
            var bottom = new Ray(viewer, expected - viewer);
            var top = new Ray(viewer, expected + Vector3.up * 1.75f - viewer);
            Assert.That(QuestPlacementGeometry.TryGroundedPerson(top, bottom, viewer, floor,
                out var feet, out float height), Is.True);
            Assert.That(Vector3.Distance(feet, expected), Is.LessThan(.001f));
            Assert.That(height, Is.EqualTo(1.75f).Within(.001f));
        }

        [Test]
        public void RejectsHorizonAndDistantFloorIntersections()
        {
            var viewer = new Vector3(0, 1.65f, 0);
            Assert.That(QuestPlacementGeometry.TryGroundedPerson(new Ray(viewer, Vector3.forward),
                new Ray(viewer, new Vector3(0,-.01f,1)), viewer, 0, out _, out _), Is.False);
            var feet = new Vector3(0,0,5);
            Assert.That(QuestPlacementGeometry.TryGroundedPerson(new Ray(viewer, feet + Vector3.up * 1.7f - viewer),
                new Ray(viewer, feet - viewer), viewer, 0, out _, out _), Is.False);
        }
    }
}
