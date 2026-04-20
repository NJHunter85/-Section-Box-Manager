namespace SectionBoxManager.UI.ZoneMap
{
    /// <summary>
    /// How the zone-map rectangles are coloured. Map-local setting;
    /// independent of the list pane's <c>IsHeatmapMode</c> toggle.
    /// </summary>
    public enum ColorMode
    {
        /// <summary>Red gradient keyed to open-clash count relative to the preset's max. Default.</summary>
        ClashHeatmap,

        /// <summary>Use <c>StatusToBrushConverter</c>'s palette (NotStarted / InProgress / Complete / Approved).</summary>
        Status,

        /// <summary>Flat gray with a thin stroke; useful when you want to read the layout without colour noise.</summary>
        Flat,
    }
}
