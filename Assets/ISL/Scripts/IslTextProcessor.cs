using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ISL
{
    public enum Pos
    {
        Unknown, Pronoun, Noun, Verb, Adjective, Adverb,
        Determiner, Auxiliary, Preposition, Conjunction,
        Negation, Question, Time, Number
    }

    public sealed class Token
    {
        public string Surface;
        public string Lemma;
        public Pos Pos;
        public override string ToString() => Lemma + "/" + Pos;
    }

    /// <summary>
    /// Converts English text into an ordered ISL gloss sequence, entirely on-device.
    ///
    /// Pipeline order matters: tagging runs on the FULL sentence before any words are
    /// dropped, because determiners and auxiliaries are the strongest context cues a
    /// tagger has. Stripping them first would degrade every tag that follows.
    ///
    ///   tokenize -> tag -> lemmatize -> drop function words -> reorder
    ///
    /// Target order is ISL's topic-comment structure, not a bare SOV swap:
    ///   TIME + SUBJECT + OBJECT/PLACE + VERB + NEGATION + QUESTION
    /// </summary>
    public sealed class IslTextProcessor
    {
        // ---- Closed-class lexicons. These are finite, so listing them is exact. ----

        static readonly HashSet<string> Pronouns = new HashSet<string>
        {
            "i","me","my","mine","myself","we","us","our","ours",
            "you","your","yours","he","him","his","she","her","hers",
            "it","its","they","them","their","theirs","this","that","these","those"
        };

        static readonly HashSet<string> Determiners = new HashSet<string>
        { "a","an","the","some","any","each","every","either","neither" };

        static readonly HashSet<string> Auxiliaries = new HashSet<string>
        {
            "is","am","are","was","were","be","been","being",
            "do","does","did","have","has","had",
            "will","would","shall","should","can","could","may","might","must"
        };

        static readonly HashSet<string> Prepositions = new HashSet<string>
        { "to","at","in","on","of","for","from","with","by","into","onto","about","over","under","near" };

        static readonly HashSet<string> Conjunctions = new HashSet<string>
        { "and","or","but","because","so","if","then","than","that" };

        static readonly HashSet<string> Negations = new HashSet<string>
        { "not","no","never","n't","cannot","dont","doesnt","didnt","wont","cant" };

        static readonly HashSet<string> QuestionWords = new HashSet<string>
        { "what","where","when","who","whom","whose","why","how","which" };

        // Time markers front-shift in ISL: they set the temporal frame for the clause.
        static readonly HashSet<string> TimeWords = new HashSet<string>
        {
            "today","tomorrow","yesterday","now","later","soon","tonight",
            "morning","afternoon","evening","night","daily","always","already"
        };

        // Verbs that a suffix rule alone cannot identify.
        static readonly HashSet<string> CommonVerbs = new HashSet<string>
        {
            "go","come","eat","drink","see","look","give","take","make","get","put",
            "want","need","like","love","know","think","say","tell","ask","help",
            "work","play","read","write","sleep","sit","stand","walk","run","meet",
            "buy","sell","open","close","stop","start","live","learn","teach","call"
        };

        static readonly Dictionary<string, string> IrregularLemmas = new Dictionary<string, string>
        {
            {"thankyou","thank_you"},{"thanks","thank_you"},
            {"am","be"},{"is","be"},{"are","be"},{"was","be"},{"were","be"},{"been","be"},
            {"went","go"},{"gone","go"},{"goes","go"},
            {"ate","eat"},{"eaten","eat"},{"eats","eat"},
            {"came","come"},{"comes","come"},
            {"saw","see"},{"seen","see"},{"sees","see"},
            {"gave","give"},{"given","give"},{"gives","give"},
            {"took","take"},{"taken","take"},{"takes","take"},
            {"made","make"},{"makes","make"},
            {"got","get"},{"gets","get"},
            {"said","say"},{"says","say"},
            {"told","tell"},{"tells","tell"},
            {"knew","know"},{"known","know"},{"knows","know"},
            {"thought","think"},{"thinks","think"},
            {"had","have"},{"has","have"},
            {"did","do"},{"does","do"},{"done","do"},
            {"men","man"},{"women","woman"},{"children","child"},{"people","person"},
            {"feet","foot"},{"teeth","tooth"},
            {"me","i"},{"my","i"},{"mine","i"},{"myself","i"},
            {"us","we"},{"our","we"},{"ours","we"},
            {"him","he"},{"his","he"},{"her","she"},{"hers","she"},
            {"them","they"},{"their","they"},{"theirs","they"},
            {"your","you"},{"yours","you"}
        };

        static readonly Regex TokenPattern = new Regex(@"[a-zA-Z]+(?:'[a-zA-Z]+)?|\d+", RegexOptions.Compiled);

        /// <summary>Full pipeline: English sentence in, ISL gloss list out.</summary>
        public List<string> ToGloss(string english)
        {
            var tokens = Tokenize(english);
            Tag(tokens);
            foreach (var t in tokens) t.Lemma = Lemmatize(t.Lemma, t.Pos);
            var content = DropFunctionWords(tokens);
            return Reorder(content).Select(t => t.Lemma.ToUpperInvariant()).ToList();
        }

        /// <summary>Same as ToGloss but also returns the intermediate stages, for debug UI.</summary>
        public List<string> ToGloss(string english, out string trace)
        {
            var tokens = Tokenize(english);
            Tag(tokens);
            var tagged = string.Join(" ", tokens.Select(t => t.ToString()));
            foreach (var t in tokens) t.Lemma = Lemmatize(t.Lemma, t.Pos);
            var lemmas = string.Join(" ", tokens.Select(t => t.Lemma));
            var content = DropFunctionWords(tokens);
            var kept = string.Join(" ", content.Select(t => t.Lemma));
            var ordered = Reorder(content);
            var gloss = ordered.Select(t => t.Lemma.ToUpperInvariant()).ToList();

            var sb = new StringBuilder();
            sb.AppendLine("input:    " + english);
            sb.AppendLine("tagged:   " + tagged);
            sb.AppendLine("lemmas:   " + lemmas);
            sb.AppendLine("content:  " + kept);
            sb.AppendLine("ISL:      " + string.Join(" ", gloss));
            trace = sb.ToString();
            return gloss;
        }

        // ---- Stage 1: tokenize ----
        List<Token> Tokenize(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return new List<Token>();
            // Keep the common greeting together so it resolves to one word sign.
            text = Regex.Replace(text, @"\bthank\s+you\b", "thankyou", RegexOptions.IgnoreCase);
            return TokenPattern.Matches(text.ToLowerInvariant())
                               .Cast<Match>()
                               .Select(m => new Token { Surface = m.Value, Lemma = m.Value })
                               .ToList();
        }

        // ---- Stage 2: tag the whole sentence, function words still present ----
        void Tag(List<Token> tokens)
        {
            for (int i = 0; i < tokens.Count; i++)
            {
                var w = tokens[i].Surface;

                if (w.EndsWith("n't")) { tokens[i].Pos = Pos.Negation; continue; }
                if (Negations.Contains(w)) { tokens[i].Pos = Pos.Negation; continue; }
                if (QuestionWords.Contains(w)) { tokens[i].Pos = Pos.Question; continue; }
                if (TimeWords.Contains(w)) { tokens[i].Pos = Pos.Time; continue; }
                if (Pronouns.Contains(w)) { tokens[i].Pos = Pos.Pronoun; continue; }
                if (Determiners.Contains(w)) { tokens[i].Pos = Pos.Determiner; continue; }
                if (Auxiliaries.Contains(w)) { tokens[i].Pos = Pos.Auxiliary; continue; }
                if (Prepositions.Contains(w)) { tokens[i].Pos = Pos.Preposition; continue; }
                if (Conjunctions.Contains(w)) { tokens[i].Pos = Pos.Conjunction; continue; }
                if (w.All(char.IsDigit)) { tokens[i].Pos = Pos.Number; continue; }

                var stem = StripVerbSuffix(w);
                if (CommonVerbs.Contains(w) || CommonVerbs.Contains(stem)) { tokens[i].Pos = Pos.Verb; continue; }

                // Context cue: a word right after an auxiliary is almost always a verb.
                if (i > 0 && tokens[i - 1].Pos == Pos.Auxiliary &&
                    (w.EndsWith("ing") || w.EndsWith("ed"))) { tokens[i].Pos = Pos.Verb; continue; }

                if (w.EndsWith("ly")) { tokens[i].Pos = Pos.Adverb; continue; }
                if (w.EndsWith("ing") || w.EndsWith("ed")) { tokens[i].Pos = Pos.Verb; continue; }
                if (w.EndsWith("ous") || w.EndsWith("ful") || w.EndsWith("ive") ||
                    w.EndsWith("able")) { tokens[i].Pos = Pos.Adjective; continue; }

                tokens[i].Pos = Pos.Noun;
            }
        }

        // ---- Stage 3: lemmatize ----
        string Lemmatize(string word, Pos pos)
        {
            if (IrregularLemmas.TryGetValue(word, out var irregular)) return irregular;
            if (pos == Pos.Verb) return StripVerbSuffix(word);
            if (pos == Pos.Noun && word.Length > 3)
            {
                if (word.EndsWith("ies")) return word.Substring(0, word.Length - 3) + "y";
                if (word.EndsWith("ses") || word.EndsWith("xes") || word.EndsWith("ches") ||
                    word.EndsWith("shes")) return word.Substring(0, word.Length - 2);
                if (word.EndsWith("s") && !word.EndsWith("ss")) return word.Substring(0, word.Length - 1);
            }
            return word;
        }

        static string StripVerbSuffix(string w)
        {
            if (w.Length > 4 && w.EndsWith("ing"))
            {
                var s = w.Substring(0, w.Length - 3);
                if (s.Length > 2 && s[s.Length - 1] == s[s.Length - 2]) s = s.Substring(0, s.Length - 1); // running -> run
                return s;
            }
            if (w.Length > 3 && w.EndsWith("ed"))
            {
                var s = w.Substring(0, w.Length - 2);
                if (s.Length > 2 && s[s.Length - 1] == s[s.Length - 2]) s = s.Substring(0, s.Length - 1);
                return s;
            }
            if (w.Length > 3 && w.EndsWith("es")) return w.Substring(0, w.Length - 2);
            if (w.Length > 2 && w.EndsWith("s") && !w.EndsWith("ss")) return w.Substring(0, w.Length - 1);
            return w;
        }

        // ---- Stage 4: drop what ISL does not sign ----
        static readonly Pos[] Droppable =
        { Pos.Determiner, Pos.Auxiliary, Pos.Preposition, Pos.Conjunction };

        List<Token> DropFunctionWords(List<Token> tokens)
        {
            var kept = new List<Token>();
            foreach (var t in tokens)
            {
                // A lone "be" carries no sign, but a modal like "can" is meaningful
                // and is preserved as its own gloss.
                if (t.Pos == Pos.Auxiliary && IsModal(t.Surface))
                {
                    t.Pos = Pos.Verb;
                    kept.Add(t);
                    continue;
                }
                if (Droppable.Contains(t.Pos)) continue;
                kept.Add(t);
            }
            return kept;
        }

        static bool IsModal(string w) =>
            w == "can" || w == "could" || w == "must" || w == "should" || w == "may" || w == "might";

        // ---- Stage 5: reorder into ISL topic-comment structure ----
        List<Token> Reorder(List<Token> content)
        {
            var time      = content.Where(t => t.Pos == Pos.Time).ToList();
            var question  = content.Where(t => t.Pos == Pos.Question).ToList();
            var negation  = content.Where(t => t.Pos == Pos.Negation).ToList();
            var verbs     = content.Where(t => t.Pos == Pos.Verb).ToList();

            var nominals = content.Where(t => t.Pos == Pos.Pronoun || t.Pos == Pos.Noun ||
                                              t.Pos == Pos.Number).ToList();
            var modifiers = content.Where(t => t.Pos == Pos.Adjective || t.Pos == Pos.Adverb).ToList();

            // Subject = first nominal appearing before the first verb. Without a
            // dependency parse this positional heuristic is what English word order gives us:
            // in SVO, the pre-verbal nominal is the subject.
            int firstVerbIdx = content.FindIndex(t => t.Pos == Pos.Verb);
            Token subject = null;
            if (nominals.Count > 0)
            {
                subject = firstVerbIdx < 0
                    ? nominals[0]
                    : nominals.FirstOrDefault(n => content.IndexOf(n) < firstVerbIdx) ?? nominals[0];
            }

            var objects = nominals.Where(n => n != subject).ToList();

            var ordered = new List<Token>();
            ordered.AddRange(time);                       // TIME frames the clause
            if (subject != null) ordered.Add(subject);    // SUBJECT
            ordered.AddRange(objects);                    // OBJECT / PLACE
            ordered.AddRange(modifiers);                  // modifiers follow what they describe
            ordered.AddRange(verbs);                      // VERB last - the SOV core
            ordered.AddRange(negation);                   // negation is clause-final in ISL
            ordered.AddRange(question);                   // wh-word is clause-final in ISL
            return ordered;
        }
    }
}
