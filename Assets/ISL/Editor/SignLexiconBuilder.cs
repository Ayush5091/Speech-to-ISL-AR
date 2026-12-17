using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ISL.EditorTools
{
    /// <summary>
    /// Populates a <see cref="SignLexicon"/> from imported AnimationClips by name.
    ///
    /// Hand-wiring the lexicon is fine at five signs and unmanageable at fifty - and
    /// the failure mode is silent, because a mis-typed gloss produces no error, just
    /// a word that never signs. Deriving the mapping from clip names makes the
    /// Blender action name the single source of truth: rename an action, re-export,
    /// rebuild, done.
    ///
    /// Naming convention:
    ///   ISL_EAT      -> word   "EAT"
    ///   ISL_LTR_A    -> letter "A"
    ///
    /// The separate letter prefix exists to resolve a genuine ambiguity: "I" is both
    /// a pronoun with its own sign and a letter of the alphabet. Length alone cannot
    /// tell them apart, so the prefix decides.
    /// </summary>
    public sealed class SignLexiconBuilder : EditorWindow
    {
        const string DefaultFolder = "Assets/ISL/Animations";

        SignLexicon _lexicon;
        string _folder = DefaultFolder;
        string _wordPrefix = "ISL_";
        string _letterPrefix = "ISL_LTR_";
        bool _pruneMissing = true;

        /// <summary>
        /// Clips that live in the same FBX but are not signs. Without this, the rest
        /// pose would be scanned in as a word gloss "REST" and the pipeline would
        /// happily "sign" it whenever someone said the word rest.
        /// </summary>
        static readonly string[] NotSigns = { "ISL_REST" };

        Vector2 _scroll;
        ScanResult _scan;

        [MenuItem("Tools/ISL/Sign Lexicon Builder")]
        static void Open() =>
            GetWindow<SignLexiconBuilder>(true, "Sign Lexicon Builder").minSize = new Vector2(460, 420);

        void OnEnable()
        {
            if (_lexicon != null) return;
            var guid = AssetDatabase.FindAssets("t:" + nameof(SignLexicon)).FirstOrDefault();
            if (guid != null)
                _lexicon = AssetDatabase.LoadAssetAtPath<SignLexicon>(AssetDatabase.GUIDToAssetPath(guid));
        }

        void OnGUI()
        {
            EditorGUILayout.Space(4);
            _lexicon = (SignLexicon)EditorGUILayout.ObjectField("Lexicon", _lexicon, typeof(SignLexicon), false);

            using (new EditorGUILayout.HorizontalScope())
            {
                _folder = EditorGUILayout.TextField("Search folder", _folder);
                if (GUILayout.Button("…", GUILayout.Width(26)))
                {
                    var picked = EditorUtility.OpenFolderPanel("Clips folder", _folder, "");
                    if (!string.IsNullOrEmpty(picked) && picked.StartsWith(Application.dataPath))
                        _folder = "Assets" + picked.Substring(Application.dataPath.Length);
                }
            }

            _wordPrefix = EditorGUILayout.TextField("Word prefix", _wordPrefix);
            _letterPrefix = EditorGUILayout.TextField("Letter prefix", _letterPrefix);
            _pruneMissing = EditorGUILayout.Toggle(
                new GUIContent("Prune stale entries",
                    "Drop existing entries whose gloss no longer has a matching clip."),
                _pruneMissing);

            EditorGUILayout.Space(6);
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(_lexicon == null))
                {
                    if (GUILayout.Button("Scan", GUILayout.Height(24))) _scan = Scan();
                    using (new EditorGUI.DisabledScope(_scan == null))
                        if (GUILayout.Button("Apply", GUILayout.Height(24))) Apply();
                }
            }

            if (_lexicon == null)
                EditorGUILayout.HelpBox("Assign a SignLexicon asset.", MessageType.Info);

            EditorGUILayout.Space(6);
            if (_scan != null) DrawReport();
        }

        void DrawReport()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);

            EditorGUILayout.LabelField($"Words  ({_scan.Words.Count})", EditorStyles.boldLabel);
            foreach (var e in _scan.Words)
                EditorGUILayout.LabelField("    " + e.Gloss, e.Clip.name);

            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField($"Letters  ({_scan.Letters.Count} of 26)", EditorStyles.boldLabel);
            foreach (var e in _scan.Letters)
                EditorGUILayout.LabelField("    " + e.Gloss, e.Clip.name);

            if (_scan.MissingLetters.Length > 0)
                EditorGUILayout.HelpBox(
                    "Alphabet incomplete - missing " + new string(_scan.MissingLetters) +
                    ".\nSignLexicon.Resolve only fingerspells a word when EVERY one of its " +
                    "letters has a clip, so any word containing one of these is still dropped.",
                    MessageType.Warning);

            if (_scan.Duplicates.Count > 0)
                EditorGUILayout.HelpBox(
                    "Duplicate glosses (last one wins):\n  " + string.Join("\n  ", _scan.Duplicates),
                    MessageType.Warning);

            if (_scan.Removed.Count > 0)
                EditorGUILayout.HelpBox(
                    (_pruneMissing ? "Will be removed" : "Stale, but kept (pruning off)") +
                    ":\n  " + string.Join("\n  ", _scan.Removed),
                    MessageType.Warning);

            if (_scan.Skipped.Count > 0)
                EditorGUILayout.HelpBox(
                    $"Ignored {_scan.Skipped.Count} clip(s) not matching either prefix:\n  " +
                    string.Join("\n  ", _scan.Skipped.Take(12)),
                    MessageType.None);

            EditorGUILayout.EndScrollView();
        }

        // ---- Scanning ----

        sealed class ScanResult
        {
            public readonly List<SignLexicon.Entry> Words = new List<SignLexicon.Entry>();
            public readonly List<SignLexicon.Entry> Letters = new List<SignLexicon.Entry>();
            public readonly List<string> Skipped = new List<string>();
            public readonly List<string> Duplicates = new List<string>();
            public readonly List<string> Removed = new List<string>();
            public char[] MissingLetters = new char[0];
        }

        ScanResult Scan()
        {
            var result = new ScanResult();
            var words = new Dictionary<string, AnimationClip>();
            var letters = new Dictionary<string, AnimationClip>();

            foreach (var clip in FindClips(_folder))
            {
                var name = clip.name.Trim();

                if (NotSigns.Contains(name, System.StringComparer.OrdinalIgnoreCase))
                    continue;

                string gloss;
                Dictionary<string, AnimationClip> bucket;

                // Letter prefix is tested first: it normally *starts with* the word
                // prefix ("ISL_LTR_" vs "ISL_"), so the looser rule would shadow it.
                if (!string.IsNullOrEmpty(_letterPrefix) &&
                    name.StartsWith(_letterPrefix, System.StringComparison.OrdinalIgnoreCase))
                {
                    gloss = name.Substring(_letterPrefix.Length);
                    bucket = letters;
                }
                else if (!string.IsNullOrEmpty(_wordPrefix) &&
                         name.StartsWith(_wordPrefix, System.StringComparison.OrdinalIgnoreCase))
                {
                    gloss = name.Substring(_wordPrefix.Length);
                    bucket = words;
                }
                else
                {
                    result.Skipped.Add(name);
                    continue;
                }

                gloss = gloss.Trim('_', ' ').ToUpperInvariant();
                if (gloss.Length == 0) { result.Skipped.Add(name); continue; }

                // SignLexicon indexes letters by Gloss[0], so a multi-character
                // "letter" would silently register under its first character only.
                if (bucket == letters && gloss.Length > 1)
                {
                    result.Skipped.Add(name + "  (letter gloss must be 1 character)");
                    continue;
                }

                if (bucket.ContainsKey(gloss))
                    result.Duplicates.Add($"{gloss}: {bucket[gloss].name} / {clip.name}");
                bucket[gloss] = clip;
            }

            result.Words.AddRange(words.OrderBy(kv => kv.Key)
                .Select(kv => new SignLexicon.Entry { Gloss = kv.Key, Clip = kv.Value }));
            result.Letters.AddRange(letters.OrderBy(kv => kv.Key)
                .Select(kv => new SignLexicon.Entry { Gloss = kv.Key, Clip = kv.Value }));

            var have = new HashSet<char>(letters.Keys.Select(k => k[0]));
            result.MissingLetters = Enumerable.Range('A', 26).Select(i => (char)i)
                                              .Where(c => !have.Contains(c)).ToArray();

            if (_lexicon != null)
            {
                foreach (var e in _lexicon.Words)
                    if (!string.IsNullOrEmpty(e.Gloss) && !words.ContainsKey(e.Gloss.ToUpperInvariant()))
                        result.Removed.Add("word " + e.Gloss);
                foreach (var e in _lexicon.Letters)
                    if (!string.IsNullOrEmpty(e.Gloss) && !letters.ContainsKey(e.Gloss.ToUpperInvariant()))
                        result.Removed.Add("letter " + e.Gloss);
            }

            return result;
        }

        /// <summary>
        /// Collects clips in <paramref name="folder"/>, including those nested inside
        /// model files. Sub-assets of an FBX share the model's GUID, so a plain
        /// FindAssets("t:AnimationClip") returns the FBX once rather than each take -
        /// every candidate path has to be expanded with LoadAllAssetsAtPath.
        /// </summary>
        static IEnumerable<AnimationClip> FindClips(string folder)
        {
            if (string.IsNullOrEmpty(folder) || !AssetDatabase.IsValidFolder(folder))
                return System.Array.Empty<AnimationClip>();

            var scope = new[] { folder };
            var paths = AssetDatabase.FindAssets("t:AnimationClip", scope)
                .Concat(AssetDatabase.FindAssets("t:Model", scope))
                .Select(AssetDatabase.GUIDToAssetPath)
                .Distinct();

            var found = new List<AnimationClip>();
            var seen = new HashSet<AnimationClip>();
            foreach (var path in paths)
                foreach (var obj in AssetDatabase.LoadAllAssetsAtPath(path))
                {
                    // Unity keeps a hidden __preview__ duplicate beside each imported
                    // take; including it would double every entry.
                    if (!(obj is AnimationClip clip)) continue;
                    if (clip.name.StartsWith("__preview__")) continue;
                    if (seen.Add(clip)) found.Add(clip);
                }
            return found;
        }

        // ---- Applying ----

        void Apply()
        {
            if (_lexicon == null || _scan == null) return;

            Undo.RecordObject(_lexicon, "Rebuild Sign Lexicon");

            if (_pruneMissing)
            {
                _lexicon.Words = new List<SignLexicon.Entry>(_scan.Words);
                _lexicon.Letters = new List<SignLexicon.Entry>(_scan.Letters);
            }
            else
            {
                _lexicon.Words = Merge(_lexicon.Words, _scan.Words);
                _lexicon.Letters = Merge(_lexicon.Letters, _scan.Letters);
            }

            _lexicon.InvalidateIndex();
            EditorUtility.SetDirty(_lexicon);
            AssetDatabase.SaveAssets();

            Debug.Log($"[ISL] Lexicon rebuilt: {_lexicon.Words.Count} words, " +
                      $"{_lexicon.Letters.Count}/26 letters.", _lexicon);
            _scan = Scan();
        }

        /// <summary>Scanned entries win on gloss collision; unmatched originals survive.</summary>
        static List<SignLexicon.Entry> Merge(List<SignLexicon.Entry> existing,
                                             List<SignLexicon.Entry> scanned)
        {
            var byGloss = new Dictionary<string, SignLexicon.Entry>(
                System.StringComparer.OrdinalIgnoreCase);
            foreach (var e in existing)
                if (!string.IsNullOrEmpty(e.Gloss)) byGloss[e.Gloss] = e;
            foreach (var e in scanned) byGloss[e.Gloss] = e;
            return byGloss.Values.OrderBy(e => e.Gloss).ToList();
        }
    }
}
