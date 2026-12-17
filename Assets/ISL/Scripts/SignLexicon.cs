using System;
using System.Collections.Generic;
using UnityEngine;

namespace ISL
{
    /// <summary>One resolved unit of playback: a gloss and the clip that signs it.</summary>
    public struct SignStep
    {
        public string Gloss;
        public AnimationClip Clip;
        public bool Fingerspelled;
    }

    /// <summary>
    /// Gloss-to-animation database with an A-Z fingerspelling fallback.
    ///
    /// Backed by a ScriptableObject rather than SQLite. The lookup surface is
    /// TryGet/Resolve, so a SQLite-backed implementation can replace this without
    /// touching the player or controller. At this vocabulary size a serialised asset
    /// is faster and avoids shipping a native sqlite3 binary per ABI.
    ///
    /// Note: ISL fingerspelling is TWO-HANDED, unlike ASL. Letter clips must be
    /// authored with both arms posed.
    /// </summary>
    [CreateAssetMenu(fileName = "SignLexicon", menuName = "ISL/Sign Lexicon")]
    public sealed class SignLexicon : ScriptableObject
    {
        [Serializable]
        public struct Entry
        {
            public string Gloss;
            public AnimationClip Clip;
        }

        [Tooltip("Word-level signs. Gloss is matched case-insensitively.")]
        public List<Entry> Words = new List<Entry>();

        [Tooltip("A-Z handshapes used when a gloss has no word-level sign.")]
        public List<Entry> Letters = new List<Entry>();

        Dictionary<string, AnimationClip> _words;
        Dictionary<char, AnimationClip> _letters;

        /// <summary>
        /// Discard the cached lookup so later edits to Words/Letters take effect.
        ///
        /// Needed because the index is built once and memoised. Entering play mode
        /// normally reloads the asset from disk, but with Enter Play Mode Options
        /// domain reload disabled the stale dictionary would survive - as it would
        /// after an editor tool rewrites the lists in place.
        /// </summary>
        public void InvalidateIndex() => _words = null;

        void OnValidate() => InvalidateIndex();

        void BuildIndex()
        {
            _words = new Dictionary<string, AnimationClip>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in Words)
                if (!string.IsNullOrEmpty(e.Gloss) && e.Clip != null)
                    _words[e.Gloss] = e.Clip;

            _letters = new Dictionary<char, AnimationClip>();
            foreach (var e in Letters)
                if (!string.IsNullOrEmpty(e.Gloss) && e.Clip != null)
                    _letters[char.ToUpperInvariant(e.Gloss[0])] = e.Clip;
        }

        public bool TryGet(string gloss, out AnimationClip clip)
        {
            if (_words == null) BuildIndex();
            return _words.TryGetValue(gloss ?? string.Empty, out clip);
        }

        /// <summary>
        /// Turn a gloss sequence into a playback queue. Any gloss with no word-level
        /// sign is expanded into its letters so signing never stalls mid-sentence.
        /// Glosses with neither a word sign nor complete letter coverage are dropped
        /// and reported via <paramref name="unresolved"/>.
        /// </summary>
        public List<SignStep> Resolve(IEnumerable<string> glosses, out List<string> unresolved)
        {
            if (_words == null) BuildIndex();

            var steps = new List<SignStep>();
            unresolved = new List<string>();

            foreach (var gloss in glosses)
            {
                if (string.IsNullOrWhiteSpace(gloss)) continue;

                if (_words.TryGetValue(gloss, out var clip))
                {
                    steps.Add(new SignStep { Gloss = gloss, Clip = clip, Fingerspelled = false });
                    continue;
                }

                var spelled = new List<SignStep>();
                bool complete = _letters.Count > 0;
                foreach (var ch in gloss)
                {
                    if (!char.IsLetter(ch)) continue;
                    if (_letters.TryGetValue(char.ToUpperInvariant(ch), out var letterClip))
                        spelled.Add(new SignStep
                        {
                            Gloss = char.ToUpperInvariant(ch).ToString(),
                            Clip = letterClip,
                            Fingerspelled = true
                        });
                    else { complete = false; break; }
                }

                if (complete && spelled.Count > 0) steps.AddRange(spelled);
                else unresolved.Add(gloss);
            }

            return steps;
        }
    }
}
