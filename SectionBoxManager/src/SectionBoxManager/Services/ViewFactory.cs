using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using SectionBoxManager.Models;

namespace SectionBoxManager.Services
{
    /// <summary>
    /// Creates and configures 3D views with section boxes.
    /// All methods that modify the document must be called inside a Transaction.
    /// </summary>
    public static class ViewFactory
    {
        /// <summary>
        /// Create a new 3D isometric view with section box set to the zone's bounds.
        /// Returns the created view and updates the zone's ViewId.
        /// </summary>
        public static View3D CreateViewForZone(Document doc, Zone zone)
        {
            ViewFamilyType vft = new FilteredElementCollector(doc)
                .OfClass(typeof(ViewFamilyType))
                .Cast<ViewFamilyType>()
                .First(x => x.ViewFamily == ViewFamily.ThreeDimensional);

            View3D view = View3D.CreateIsometric(doc, vft.Id);
            view.SetSectionBox(zone.ToBoundingBox());
            view.DetailLevel = ViewDetailLevel.Fine;

            // Name: SBM_{Level}_{Column}{Row}
            string baseName = $"SBM_{zone.BottomLevelName}_{zone.Name}";
            view.Name = GetUniqueName(doc, baseName);

            // Ensure levels category is visible so detailer sees floor datums
            EnsureLevelsVisible(doc, view);

            zone.ViewId = view.Id;
            return view;
        }

        /// <summary>
        /// Update an existing view's section box to match a zone's current bounds.
        /// </summary>
        public static void UpdateViewForZone(Document doc, Zone zone)
        {
            if (zone.ViewId == null || zone.ViewId == ElementId.InvalidElementId) return;

            var view = doc.GetElement(zone.ViewId) as View3D;
            if (view == null) return;

            view.SetSectionBox(zone.ToBoundingBox());
        }

        /// <summary>
        /// Shrink-wrap a view's section box to fit the visible geometry, with padding.
        /// </summary>
        public static BoundingBoxXYZ RefitToContent(Document doc, View3D view, double padding = 2.0)
        {
            var collector = new FilteredElementCollector(doc, view.Id);
            BoundingBoxXYZ union = null;

            foreach (Element elem in collector)
            {
                BoundingBoxXYZ bb = elem.get_BoundingBox(view);
                if (bb == null) continue;

                if (union == null)
                {
                    union = new BoundingBoxXYZ { Min = bb.Min, Max = bb.Max };
                }
                else
                {
                    union.Min = new XYZ(
                        Math.Min(union.Min.X, bb.Min.X),
                        Math.Min(union.Min.Y, bb.Min.Y),
                        Math.Min(union.Min.Z, bb.Min.Z));
                    union.Max = new XYZ(
                        Math.Max(union.Max.X, bb.Max.X),
                        Math.Max(union.Max.Y, bb.Max.Y),
                        Math.Max(union.Max.Z, bb.Max.Z));
                }
            }

            if (union != null)
            {
                union.Min = new XYZ(
                    union.Min.X - padding, union.Min.Y - padding, union.Min.Z - padding);
                union.Max = new XYZ(
                    union.Max.X + padding, union.Max.Y + padding, union.Max.Z + padding);
                union.Enabled = true;
                view.SetSectionBox(union);
            }

            return union;
        }

        /// <summary>
        /// Apply a view template to a zone's view.
        /// </summary>
        public static void ApplyTemplate(Document doc, View3D view, ElementId templateId)
        {
            if (templateId != null && templateId != ElementId.InvalidElementId)
                view.ViewTemplateId = templateId;
        }

        /// <summary>
        /// Batch-create views for all zones in a preset.
        /// Must be called inside a Transaction.
        /// </summary>
        public static List<View3D> CreateViewsForPreset(Document doc, ZonePreset preset)
        {
            var views = new List<View3D>();
            foreach (var zone in preset.Zones)
            {
                views.Add(CreateViewForZone(doc, zone));
            }
            return views;
        }

        /// <summary>
        /// Ensure level datum lines are visible in the view.
        /// Critical for detailer spatial awareness.
        /// </summary>
        private static void EnsureLevelsVisible(Document doc, View3D view)
        {
            // Get the Levels category
            Category levelsCat = doc.Settings.Categories
                .get_Item(BuiltInCategory.OST_Levels);

            if (levelsCat != null)
            {
                view.SetCategoryHidden(levelsCat.Id, false);

                // Optionally override level line graphics for emphasis
                var ogs = new OverrideGraphicSettings();
                ogs.SetProjectionLineColor(new Color(0, 120, 215)); // blue emphasis
                ogs.SetProjectionLineWeight(3);

                // Apply to all level elements visible in this view
                var levels = new FilteredElementCollector(doc, view.Id)
                    .OfClass(typeof(Level))
                    .ToElementIds();

                foreach (var lvlId in levels)
                    view.SetElementOverrides(lvlId, ogs);
            }
        }

        private static string GetUniqueName(Document doc, string baseName)
        {
            var existing = new FilteredElementCollector(doc)
                .OfClass(typeof(View3D))
                .Cast<View3D>()
                .Select(v => v.Name)
                .ToHashSet();

            if (!existing.Contains(baseName)) return baseName;

            int i = 2;
            while (existing.Contains($"{baseName}_{i}")) i++;
            return $"{baseName}_{i}";
        }
    }
}
