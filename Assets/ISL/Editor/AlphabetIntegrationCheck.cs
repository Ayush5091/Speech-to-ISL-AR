using System.Linq;
using ISL;
using UnityEditor;
using UnityEngine;

namespace ISL.EditorTools
{
    /// <summary>Checks that unknown words can resolve to alphabet clips.</summary>
    internal static class AlphabetIntegrationCheck
    {
        [MenuItem("Tools/ISL/Verify Alphabet Fallback")]
        static void VerifyMenu() => Verify();

        static bool Verify()
        {
            var lexicon = AssetDatabase.LoadAssetAtPath<SignLexicon>(
                "Assets/ISL/Data/SignLexicon.asset");
            if (lexicon == null)
            {
                Debug.LogError("[ISL Alphabet Check] SignLexicon asset is missing.");
                return false;
            }

            lexicon.InvalidateIndex();
            var steps = lexicon.Resolve(new[] { "DOG" }, out var unresolved);
            bool valid = unresolved.Count == 0 && steps.Count == 3 &&
                         steps[0].Gloss == "D" && steps[1].Gloss == "O" &&
                         steps[2].Gloss == "G" &&
                         steps.All(s => s.Fingerspelled && s.Clip != null);
            if (!valid)
            {
                Debug.LogError("[ISL Alphabet Check] DOG fallback failed: " +
                               string.Join(",", steps.Select(s => s.Gloss + ":" +
                                   (s.Clip != null ? s.Clip.name : "null"))) +
                               " unresolved=" + string.Join(",", unresolved));
                return false;
            }

            Debug.Log("[ISL Alphabet Check] DOG resolves to " +
                      string.Join(", ", steps.Select(s => s.Clip.name)));
            return true;
        }

    }
}
