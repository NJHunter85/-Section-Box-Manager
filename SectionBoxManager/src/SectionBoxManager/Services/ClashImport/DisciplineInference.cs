namespace SectionBoxManager.Services.ClashImport
{
    /// <summary>
    /// Maps element/category/test names to a coarse discipline bucket.
    /// Used by <see cref="ClashAssignmentService"/> to derive per-zone
    /// discipline counts from imported clash source/target strings and,
    /// when available, the enclosing Navisworks clash-test name.
    ///
    /// The rules are intentionally simple - substring matches evaluated
    /// in declaration order, first hit wins. Add keywords here as needed;
    /// if projects need full project-specific mapping this should move
    /// to a user-editable config file.
    /// </summary>
    public static class DisciplineInference
    {
        // Keywords applied to element/category names. Lower-cased.
        // Ordered more-specific-first within each bucket to avoid
        // "conduit" being swallowed by a generic "cond" in plumbing.
        private static readonly (string[] Keywords, string Discipline)[] Rules = new[]
        {
            (new[] { "duct", "air terminal", "hvac", "vav", "ahu", "diffuser" }, "Mechanical"),
            (new[] { "pipe", "plumb", "drain", "sanitary", "waste", "fixture" }, "Plumbing"),
            (new[] { "conduit", "cable tray", "elec", "panelboard", "switchgear", "lighting" }, "Electrical"),
            (new[] { "sprinkler", "fire protection", "standpipe", "fp " },                       "Fire Protection"),
            (new[] { "beam", "column", "slab", "framing", "brace", "joist", "rebar", "struct", "conc" }, "Structural"),
            (new[] { "door", "window", "ceiling", "wall", "floor", "arch" },                     "Architectural"),
        };

        // Keywords applied specifically to Navisworks clash-test names,
        // which conventionally use short abbreviations like
        // "B1 - DUCT v PIPE" or "L1 - ELEC v CONC". Substring matches
        // on the lowercased test name. A single test name can produce
        // TWO discipline tokens because it typically encodes both sides
        // of the clash ("DUCT v PIPE" -> Mechanical + Plumbing).
        private static readonly (string Keyword, string Discipline)[] TestNameTokens = new[]
        {
            ("duct",  "Mechanical"),
            ("hvac",  "Mechanical"),
            ("mech",  "Mechanical"),
            ("pipe",  "Plumbing"),
            ("plum",  "Plumbing"),
            ("dwv",   "Plumbing"),
            ("domw",  "Plumbing"),
            ("sani",  "Plumbing"),
            ("storm", "Plumbing"),
            ("elec",  "Electrical"),
            ("conduit", "Electrical"),
            ("cable", "Electrical"),
            ("light", "Electrical"),
            ("sprink", "Fire Protection"),
            ("fp",    "Fire Protection"),
            ("stand", "Fire Protection"),
            ("conc",  "Structural"),
            ("struct","Structural"),
            ("beam",  "Structural"),
            ("column","Structural"),
            ("slab",  "Structural"),
            ("arch",  "Architectural"),
            ("wall",  "Architectural"),
            ("door",  "Architectural"),
            ("window","Architectural"),
        };

        /// <summary>
        /// Returns the best-guess discipline for an element name,
        /// or "Unknown" if nothing matches.
        /// </summary>
        public static string Infer(string elementName)
        {
            if (string.IsNullOrWhiteSpace(elementName)) return "Unknown";
            var name = elementName.ToLowerInvariant();

            foreach (var rule in Rules)
            {
                foreach (var kw in rule.Keywords)
                {
                    if (name.Contains(kw)) return rule.Discipline;
                }
            }
            return "Unknown";
        }

        /// <summary>
        /// Infer the (source, target) discipline pair for a single
        /// clash. Uses the enclosing Navisworks clash-test name when
        /// available (most reliable), falls back to source/target
        /// element names. Returns ("Unknown", "Unknown") only when
        /// nothing gives a signal.
        /// </summary>
        public static (string Source, string Target) InferPair(
            string source, string target, string testName = null)
        {
            if (!string.IsNullOrWhiteSpace(testName))
            {
                var (a, b) = InferFromTestName(testName);
                if (a != "Unknown" || b != "Unknown")
                {
                    // If the test name gave at least one side, prefer
                    // it outright - the element-name fallback produces
                    // more false positives on material-based exports.
                    return (a, b);
                }
            }

            return (Infer(source), Infer(target));
        }

        /// <summary>
        /// Extract up to two disciplines from a Navisworks clash-test
        /// name like "B1 - DUCT v PIPE". Scans the name for keyword
        /// hits in <see cref="TestNameTokens"/>, dedupes by discipline,
        /// and returns the first two unique disciplines in order.
        /// </summary>
        public static (string First, string Second) InferFromTestName(string testName)
        {
            if (string.IsNullOrWhiteSpace(testName)) return ("Unknown", "Unknown");
            var name = testName.ToLowerInvariant();

            string first = null;
            string second = null;
            foreach (var (kw, disc) in TestNameTokens)
            {
                if (!name.Contains(kw)) continue;
                if (first == null) { first = disc; continue; }
                if (disc != first && second == null) { second = disc; break; }
            }

            return (first ?? "Unknown", second ?? first ?? "Unknown");
        }
    }
}
