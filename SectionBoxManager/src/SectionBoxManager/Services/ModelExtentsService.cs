using System;
using Autodesk.Revit.DB;

namespace SectionBoxManager.Services
{
    /// <summary>
    /// Computes the XYZ bounding box of the model's native geometry.
    ///
    /// Drives two things:
    ///   * The Zone Map's model-outline backdrop, which gives spatial
    ///     context to abstract zone rectangles.
    ///   * The Generate Preset disjoint check — grids can be positioned
    ///     in a coordinate frame offset from where the actual geometry
    ///     lives (linked-file origins, project-base vs survey-point
    ///     mismatches), which silently produces zones that don't clip
    ///     any elements. Comparing grid-derived zone extents against
    ///     this box makes that misalignment visible up front instead
    ///     of having the user discover it after the fact.
    ///
    /// Scope: walls, floors, roofs, columns, structural framing, and
    /// levels. That's enough to fence the building in virtually every
    /// project type and skips heavy/irrelevant categories (RVT links,
    /// loaded families, hosted elements) so the collector stays fast
    /// on large models.
    /// </summary>
    public static class ModelExtentsService
    {
        private static readonly BuiltInCategory[] _categories =
        {
            BuiltInCategory.OST_Walls,
            BuiltInCategory.OST_Floors,
            BuiltInCategory.OST_Roofs,
            BuiltInCategory.OST_StructuralColumns,
            BuiltInCategory.OST_Columns,
            BuiltInCategory.OST_StructuralFraming,
            BuiltInCategory.OST_Levels,
        };

        /// <summary>
        /// Returns the axis-aligned world-space bounding box of the
        /// model's major building elements, or null Min/Max if the
        /// document contains none of the sampled categories (empty
        /// template, placeholder project, etc.).
        /// </summary>
        public static (XYZ Min, XYZ Max) Compute(Document doc)
        {
            if (doc == null) return (null, null);

            XYZ min = null;
            XYZ max = null;

            foreach (var cat in _categories)
            {
                var col = new FilteredElementCollector(doc)
                    .OfCategory(cat)
                    .WhereElementIsNotElementType();

                foreach (Element e in col)
                {
                    var bb = e.get_BoundingBox(null);
                    if (bb == null) continue;
                    if (bb.Min == null || bb.Max == null) continue;

                    if (min == null)
                    {
                        min = bb.Min;
                        max = bb.Max;
                    }
                    else
                    {
                        min = new XYZ(
                            Math.Min(min.X, bb.Min.X),
                            Math.Min(min.Y, bb.Min.Y),
                            Math.Min(min.Z, bb.Min.Z));
                        max = new XYZ(
                            Math.Max(max.X, bb.Max.X),
                            Math.Max(max.Y, bb.Max.Y),
                            Math.Max(max.Z, bb.Max.Z));
                    }
                }
            }

            return (min, max);
        }

        /// <summary>
        /// Return true if the two boxes do NOT overlap in XY plan.
        /// Z is deliberately ignored — grids can legitimately be defined
        /// for a level range that doesn't include, say, the foundation
        /// slab, so Z disjoint-ness is not a reliable bug signal.
        /// </summary>
        public static bool IsDisjointXY(XYZ aMin, XYZ aMax, XYZ bMin, XYZ bMax)
        {
            if (aMin == null || aMax == null || bMin == null || bMax == null) return false;
            return aMax.X < bMin.X || aMin.X > bMax.X
                || aMax.Y < bMin.Y || aMin.Y > bMax.Y;
        }
    }
}
