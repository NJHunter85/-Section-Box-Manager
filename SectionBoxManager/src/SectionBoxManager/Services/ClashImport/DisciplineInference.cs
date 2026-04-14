namespace SectionBoxManager.Services.ClashImport
{
    /// <summary>
    /// Maps element/category names to a coarse discipline bucket. Used by
    /// <see cref="ClashAssignmentService"/> to derive per-zone discipline
    /// counts from imported clash source/target strings.
    ///
    /// The rules are intentionally simple — they are substring matches,
    /// evaluated in declaration order. Add keywords here as needed; if
    /// projects need full project-specific mapping this should be moved to
    /// a user-editable config file.
    /// </summary>
    public static class DisciplineInference
    {
        private static readonly (string[] Keywords, string Discipline)[] Rules = new[]
        {
            (new[] { "duct", "air terminal", "hvac", "vav", "ahu", "diffuser" }, "Mechanical"),
            (new[] { "pipe", "plumb", "drain", "sanitary", "waste", "fixture" }, "Plumbing"),
            (new[] { "conduit", "cable tray", "elec", "panelboard", "switchgear", "lighting" }, "Electrical"),
            (new[] { "sprinkler", "fire protection", "standpipe", "fp " },                       "Fire Protection"),
            (new[] { "beam", "column", "slab", "framing", "brace", "joist", "rebar", "struct" }, "Structural"),
            (new[] { "door", "window", "ceiling", "wall", "floor", "arch" },                     "Architectural"),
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
        /// Convenience helper for the (source, target) element pair on a
        /// single clash.
        /// </summary>
        public static (string Source, string Target) InferPair(string source, string target)
            => (Infer(source), Infer(target));
    }
}
