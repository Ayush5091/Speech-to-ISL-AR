#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.TestTools;

namespace ISL.Tests
{
    public sealed class CommonWordPlaybackTests
    {
        [UnityTest]
        public IEnumerator CommonWordClipsAnimateBothHandsOnTheProductionAvatar()
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/ISL/Models/Avatar_ISL.fbx");
            var instance = Object.Instantiate(model);
            var graph = PlayableGraph.Create("Common word retarget validation");
            try
            {
                yield return null;
                var animator = instance.GetComponentInChildren<Animator>();
                Assert.That(animator, Is.Not.Null);
                Assert.That(animator.avatar.isValid && animator.avatar.isHuman, Is.True);
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                var left = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                var right = animator.GetBoneTransform(HumanBodyBones.RightHand);
                graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var output = AnimationPlayableOutput.Create(graph, "Avatar", animator);
                var root = instance.transform.position;
                var lexicon = AssetDatabase.LoadAssetAtPath<SignLexicon>("Assets/ISL/Data/SignLexicon.asset");
                foreach (var entry in lexicon.Words.Where(e => AssetDatabase.GetAssetPath(e.Clip).Contains("/CommonWords/")))
                {
                    var playable = AnimationClipPlayable.Create(graph, entry.Clip);
                    playable.SetApplyFootIK(false);
                    output.SetSourcePlayable(playable);
                    graph.Play();
                    playable.SetTime(0);
                    graph.Evaluate(0);
                    var startLeft = left.position;
                    var startRight = right.position;
                    float movement = 0;
                    for (int sample = 1; sample < 10; sample++)
                    {
                        playable.SetTime(entry.Clip.length * sample / 10);
                        graph.Evaluate(0);
                        movement = Mathf.Max(movement, Vector3.Distance(startLeft, left.position), Vector3.Distance(startRight, right.position));
                        Assert.That(Vector3.Distance(root, instance.transform.position), Is.LessThan(.001f), entry.Gloss + " moved the AR root");
                        Assert.That(float.IsNaN(left.position.x) || float.IsNaN(right.position.x), Is.False, entry.Gloss);
                    }
                    Assert.That(movement, Is.GreaterThan(.02f), entry.Gloss + " did not animate the avatar's hands");
                    playable.Destroy();
                    yield return null;
                }
            }
            finally
            {
                if (graph.IsValid()) graph.Destroy();
                Object.Destroy(instance);
            }
            yield return null;
        }
    }
}
#endif
