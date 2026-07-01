# Section Box Manager (SBM)

**Spatial zone management and clash coordination for Autodesk Revit 2024, 2025, and 2026.**

SBM partitions your building model into a grid of named zones — one per grid bay per floor — and gives you a dockable panel to navigate, track detailing progress, assign ownership, and land Navisworks clash data per zone. Think of it as a spatial index for your `.rvt`, stored inside the file itself via Revit's Extensible Storage.

## The Problem

Revit's built-in section-box workflow (`BX`) is ad-hoc: boxes are created one at a time, none of them are tracked, context on "what's been reviewed vs. what hasn't" lives in people's heads, and there's no connection between section boxes and coordination data (clash reports, progress, ownership).

On large projects — data centers, hospitals, multi-tower campuses — this means dozens of unnamed 3D views and no systematic way to prove coverage, track who's working on what, or reconcile a Navisworks clash report back into the model.

## The Solution

SBM introduces a **zone preset**: a persistent, named partitioning of your model volume, generated from your grids and levels (or defined manually), stored inside the `.rvt` via Extensible Storage. The preset drives everything:

- **Navigation** — dockable panel listing every zone. Double-click a zone and your active 3D view retargets to that bay × level, section box tight, camera reframed.
- **One shared view, no Project Browser clutter** — no `View3D` element is created per zone. Zones are pure metadata; navigation retargets the view you're already in (or a single `SBM - Zone Navigator` fallback view). A 1,000-zone preset costs one Extensible Storage entity, not 1,000 `View3D` elements.
- **Clash import** — point at a Navisworks XML report. Clashes are spatially assigned to every zone whose bounding box contains them. Discipline counts (`M`/`E`/`P`/etc.) derived from clashtest names.
- **Per-clash progress** — bottom pane shows every clash in the selected zone with a Done checkbox, editable notes, Navisworks grid location, and resolution audit trail. Double-click a clash row to jump the view to a 10-ft focus box around that exact XYZ.
- **Re-import preservation** — clash resolution marks and notes survive re-importing an updated XML from the coordinator, keyed by the stable Navisworks clash GUID.
- **Heatmap mode** — toggle to shade zone rows by open-clash count. Hot spots jump out.
- **Status + ownership** — per-zone status (Not started / In progress / Complete / Approved) and free-form "Assigned to" field, editable inline.
- **Progress snapshot** — export/import a portable JSON file with all user-mutable state. Belt-and-suspenders backup against Extensible Storage loss; also handy for handing progress off to another workstation.
- **ACC Datum bridge** — export the active preset as a `zone-manifest.json` file matching the [ACC Datum](https://github.com/NJHunter85/ACCDatum) schema. Drop it into the ACC project's `/coordination/` folder and the ACC Datum desktop app reads your zones to render a live spatial risk heatmap over ACC clash/issue/RFI data. The JSON file is the entire contract between the two tools.

## Quick Start

### Requirements

- Revit 2024, 2025, or 2026 (any or all)
- .NET SDK 8.0+ on Windows
- .NET Framework 4.8 targeting pack (required for Revit 2024 build only)
- Revit API DLLs at their default install paths:
  - `C:\Program Files\Autodesk\Revit 2024\` (for R24 build)
  - `C:\Program Files\Autodesk\Revit 2025\` (for R25 build)
  - `C:\Program Files\Autodesk\Revit 2026\` (for R26 build)
  - Override with `dotnet build ... /p:RevitApiDir="D:\Revit 2026"` if installed elsewhere

### Build

Six configurations drive both the .NET runtime and the Revit API references:

```powershell
# Revit 2024 (net48)
dotnet build SectionBoxManager\src\SectionBoxManager\SectionBoxManager.csproj -c "Release R24"

# Revit 2025 (net8.0-windows)
dotnet build SectionBoxManager\src\SectionBoxManager\SectionBoxManager.csproj -c "Release R25"

# Revit 2026 (net8.0-windows)
dotnet build SectionBoxManager\src\SectionBoxManager\SectionBoxManager.csproj -c "Release R26"
```

Outputs land at `bin\R{year}\Release\` — `SectionBoxManager.dll` plus the bundled `Newtonsoft.Json.dll`.

### Install

Use the provided PowerShell script — it handles the per-version Addins folder, the manifest, and the DLL + dependency copy in one call:

```powershell
# Install to a single version
.\scripts\install.ps1 -Version 2024

# Install to all three (only the versions with build output are deployed)
.\scripts\install.ps1 -Version All

# Uninstall
.\scripts\install.ps1 -Version 2024 -Uninstall
```

Files are deployed to `%AppData%\Autodesk\Revit\Addins\<version>\`:

```
SectionBoxManager.dll
SectionBoxManager.addin
Newtonsoft.Json.dll
```

Restart Revit. Look for the **SBM** tab in the ribbon.

### First run

1. Open a model with grid lines and at least 2 levels
2. **SBM → Generate → Generate Preset** — creates zones from every grid bay × every level pair. Zones are saved to Extensible Storage; no 3D views are created.
3. **SBM → Navigate → Zone Navigator** — opens the dockable panel
4. Double-click any zone row — your active 3D view (or a fallback `SBM - Zone Navigator` view) retargets to that zone
5. Optional: **SBM → Coordinate → Import Clashes** — pick a Navisworks XML report. Clashes land in zones by spatial containment.

## Using SBM

### Ribbon layout

| Panel | Command | Use |
|---|---|---|
| Generate | Generate Preset | One-shot zone creation from grids × levels |
| Generate | Import Existing | Register pre-existing 3D views (with section boxes) as zones |
| Navigate | Pick Zone from Plan | Draw a rectangle in a plan view to create an ad-hoc zone |
| Navigate | Zone Navigator | Open the dockable panel |
| Coordinate | Import Clashes | Load a Navisworks CSV/XML clash report |
| Coordinate | Export Progress | Dump user-mutable state (resolution marks, notes, status, ownership) to a JSON file |
| Coordinate | Import Progress | Restore from a previously-exported progress JSON |
| Coordinate | Export Manifest | Export the preset as `zone-manifest.json` for the ACC Datum desktop app (prompts for ACC project id / model URN) |
| Edit | Split Zone | Halve the current 3D view's section box; register the other half as a new zone |
| Edit | Cleanup Views | One-time migration: delete legacy `SBM_*` auto-generated views (from pre-v0.3 presets) |

### Navigator panel

- **Top grid** — every zone in the active preset. Columns: Zone, Level, Status, Owner, Clashes (open), Disciplines (compact per-discipline counts: `M3 E2 P1`).
- **Bottom grid** — clashes in the currently-selected zone. Columns: Done, Test (Navisworks clashtest name), Clash (source vs. target), Grid (Navisworks grid location), Notes, Resolved (timestamp).
- **Double-click a zone row** → view retargets to that zone's bounds
- **Double-click a clash row** → view retargets to a 10-ft focus box around that clash's XYZ
- **Right-click a zone** → Open View, Mark All Clashes Resolved / Unmark All, Status submenu
- **Heatmap toggle** — colors rows by open clash count
- **Footer** — live two-line coverage summary (zone status + per-clash resolution %)

### Clash → zone matching

Clashes are assigned purely by spatial containment: a Navisworks `<pos3f>` XYZ that falls inside a zone's bounding box lands in that zone. Overlapping zone margins (1 ft by default) mean boundary clashes show up for both neighbours. Three things have to line up:

1. **Coordinate system alignment** — the Navisworks model must be in the same frame as the Revit model. If you appended the Revit model to Navisworks with "Shared Coordinates," they match.
2. **Units** — the XML importer auto-detects `units="ft"`/`"mm"`/`"m"`/`"inch"` from the root element; override via `ImportOptions.SourceUnit` if missing.
3. **Zone coverage** — clashes outside every zone bound (e.g. in a basement below the preset's lowest level) are counted as `UnassignedClashes` in the post-import dialog.

### Discipline inference

Populated in two layers, with the more-reliable one winning:

1. **Navisworks clashtest name** (e.g. `B1 - DUCT v PIPE`) — parsed into the pair (`Mechanical`, `Plumbing`). Works reliably when coordinators follow any naming convention with discipline abbreviations.
2. **Element name keywords** — fallback parser for source/target element strings. Handles "duct", "pipe", "conduit", "cable tray", "conc", "beam", "wall" and friends.

Both are substring-matched and case-insensitive; edit `DisciplineInference.Rules` / `TestNameTokens` for project-specific conventions.

## Project Structure

```
SectionBoxManager/
├── SectionBoxManager.sln
└── src/
    └── SectionBoxManager/
        ├── SectionBoxManager.csproj               # Six-configuration multi-target
        ├── App.cs                                 # IExternalApplication, ribbon
        ├── Compat/
        │   └── VersionCompat.cs                   # REVIT2024/25/26 shim layer
        ├── Commands/
        │   └── Commands.cs                        # Every IExternalCommand
        ├── Models/
        │   └── Zone.cs                            # Zone, ZonePreset, ClashRecord, DisciplineStatus, enums
        ├── Services/
        │   ├── GridService.cs                     # Grid analysis → bay generation
        │   ├── LevelService.cs                    # Level pairing / elevation queries
        │   ├── PresetGenerator.cs                 # FromGridsAndLevels, FromManualGrid, FromExistingViews
        │   ├── ViewFactory.cs                     # Working view, section-box retargeting, camera orient
        │   ├── ZoneRegistry.cs                    # Extensible Storage persistence, coverage stats
        │   ├── RevitJsonConverters.cs             # XYZ / ElementId Newtonsoft converters
        │   ├── RevitEventHandler.cs               # IExternalEventHandler for modeless -> API-thread hops
        │   ├── ProgressSnapshotService.cs         # Portable JSON export/import of user state
        │   ├── ManifestExporter.cs                # ZonePreset → ACC Datum zone-manifest.json
        │   └── ClashImport/
        │       ├── IClashImporter.cs
        │       ├── ClashCsvImporter.cs
        │       ├── ClashNavisworksXmlImporter.cs
        │       ├── ClashAssignmentService.cs      # Spatial assignment + state preservation
        │       ├── DisciplineInference.cs
        │       └── ImportOptions.cs
        └── UI/
            └── ZoneNavigator/
                ├── ZoneNavigatorControl.xaml(.cs) # Dockable panel
                ├── ZoneNavigatorPaneProvider.cs   # IDockablePaneProvider
                ├── NavigatorViewModel.cs          # Main VM: presets, zones, clashes, commands
                ├── ZoneRowViewModel.cs
                ├── ClashRowViewModel.cs
                ├── RelayCommand.cs
                ├── StatusToBrushConverter.cs
                └── ClashHeatmapBrushConverter.cs

deploy/
└── addin/
    ├── Revit2024/SectionBoxManager.addin          # One manifest per target version
    ├── Revit2025/SectionBoxManager.addin
    └── Revit2026/SectionBoxManager.addin

scripts/
└── install.ps1                                    # Copy DLL + deps + manifest to Addins folder
```

## Architecture

**Multi-version targeting** — one codebase, three MSBuild configurations driving the TFM (`net48` for R24, `net8.0-windows` for R25/R26), the API reference path, and a preprocessor symbol (`REVIT2024`/`REVIT2025`/`REVIT2026`). Output segregated per version under `bin/R{year}/`. Version-specific divergence belongs in `Compat/VersionCompat.cs`, not scattered through service code.

**Models** — pure data. `Zone` is the core unit. `ZonePreset` collects zones plus the grid/level metadata that generated them. `ClashRecord` carries clash data plus user-mutable progress fields (`UserResolved`, `Notes`, `ResolvedAt`, `ResolvedBy`). Stable `NavisGuid` from the Navisworks report is the key that survives re-imports.

**Services** — stateless. Every method takes a `Document` parameter. Makes them testable and reusable from Dynamo / CLI / APS Design Automation.

**Working-view model** — zones have no owning `View3D`. Navigation retargets the user's active 3D view in place (respects their template, camera, visibility) or falls back to a single `SBM - Zone Navigator` view. This avoids both the Project Browser clutter and the multi-thousand-views-in-one-transaction freeze that a view-per-zone approach hits on large presets.

**Extensible Storage** — Revit's built-in mechanism for storing custom typed data inside the `.rvt`. SBM serializes a preset to JSON (via Newtonsoft) and persists it to a single `DataStorage` element per preset. Data travels with the model via worksharing, save-as, and copy. Schema lookup is by GUID.

**UI thread handling** — Revit is an MFC host; `System.Windows.Application.Current` is null. `NavigatorViewModel.UiDispatcher` is seeded from the hosting control's dispatcher in `App.OnStartup`, and a dedicated `RevitEventHandler` (`IExternalEventHandler`) is used for modeless → API-thread hops.

## Roadmap

### v0.1 — MVP (shipped)
- [x] Zone model + preset data structure
- [x] Grid analysis → zone generation
- [x] Level-bounded view creation with level visibility
- [x] Import existing 3D views into preset
- [x] Pick-from-plan zone creation
- [x] Split zone along axis
- [x] Extensible Storage persistence
- [x] WPF dockable navigator panel
- [x] Zone status editing (right-click → set status)

### v0.2 — Coordination (shipped)
- [x] Navisworks XML clash report import
- [x] CSV clash report import
- [x] Clash → zone spatial assignment
- [x] Heatmap view mode (color by clash count)
- [x] Discipline breakdown per zone
- [x] Owner assignment + active detailer display

### v0.3 — Multi-version + progress tracking (shipped)
- [x] Multi-target Revit 2024 / 2025 / 2026
- [x] Working-view model (no per-zone View3D)
- [x] Zone-retargets-active-view navigation with camera reframe
- [x] Per-clash user-resolution marks, preserved across re-imports via Navisworks GUID
- [x] Per-clash detail grid with editable notes and jump-to-point
- [x] Clashtest-name-based discipline inference
- [x] Progress snapshot export/import to portable JSON
- [x] Install / uninstall PowerShell script

### v0.4 — ACC Datum bridge (in progress)
- [x] Export preset as `zone-manifest.json` matching the ACC Datum schema (grid, levels, zones, bounds, status, clash summaries)
- [ ] Direct upload to ACC `/coordination/` via APS (currently a file export the user uploads manually)

### Future ideas (not scheduled)
- [ ] Shop-drawing auto-generation: plan + section views + sheets per zone
- [ ] Clash delta reports between re-imports (new / fixed / still-open counts)
- [ ] Time-series progress (resolution timestamps → burndown charts)
- [ ] Zone-scoped RFI / punch list / inspection issue imports (reuse clash infrastructure)
- [ ] Refit / shrink-wrap section box to visible geometry
- [ ] View template auto-assignment by discipline
- [ ] Dynamo node wrappers / APS Design Automation support

## Contributing

If you're working on similar problems in Revit (MEP coordination, large-scale detailing, BIM management, clash-to-zone workflows), open an issue or PR.

## License

MIT
