using Autodesk.Revit.DB;

namespace SectionBoxManager.Compat
{
    /// <summary>
    /// Revit version abstraction layer.
    ///
    /// This project multi-targets Revit 2024, 2025, and 2026 via the
    /// <c>REVIT2024</c>, <c>REVIT2025</c>, and <c>REVIT2026</c> preprocessor
    /// symbols (set from the MSBuild configuration — see the .csproj).
    ///
    /// Route every Revit API call whose shape differs between those versions
    /// through this file, not through the rest of the codebase, so that
    /// version-specific logic stays in one place.
    ///
    /// Today the only divergence is the .NET runtime itself (2024 = .NET
    /// Framework 4.8; 2025/2026 = .NET 8); the DB / UI API surface we
    /// currently touch is stable across all three. When Autodesk breaks
    /// an API in a future release, add the shim here rather than scattering
    /// <c>#if</c> blocks through service code.
    /// </summary>
    public static class VersionCompat
    {
        /// <summary>
        /// The Revit major version this build targets (2024 / 2025 / 2026).
        /// </summary>
        public static int RevitVersion =>
#if REVIT2024
            2024;
#elif REVIT2025
            2025;
#elif REVIT2026
            2026;
#else
            0;
#endif

        /// <summary>
        /// Short tag for the current build ("R24" / "R25" / "R26").
        /// Useful for diagnostics and user-facing dialogs.
        /// </summary>
        public static string BuildTag =>
#if REVIT2024
            "R24";
#elif REVIT2025
            "R25";
#elif REVIT2026
            "R26";
#else
            "Unknown";
#endif
    }

    /// <summary>
    /// <see cref="ElementId"/> value accessors.
    ///
    /// Revit 2024 widened <c>ElementId</c> to 64 bits and deprecated
    /// <c>IntegerValue</c> (removed outright in 2025+). All three supported
    /// targets (2024/2025/2026) expose <c>.Value</c> (long) and the
    /// <c>ElementId(long)</c> constructor, so these wrappers are effectively
    /// pass-through today — but routing every ElementId conversion through
    /// here means one edit point if the shape changes again.
    /// </summary>
    public static class ElementIdCompat
    {
        /// <summary>Underlying 64-bit value of the ElementId.</summary>
        public static long ToLong(this ElementId id) => id.Value;

        /// <summary>Creates an ElementId from a 64-bit raw value.</summary>
        public static ElementId FromLong(long raw) => new ElementId(raw);
    }
}
