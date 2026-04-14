# Section Box Manager (SBM)

**Voxelized spatial navigation and zone management for Revit 2026.**

SBM partitions your building model into a grid of named zones — one per grid bay per floor — and gives you a dashboard to navigate, track detailing progress, assign ownership, and aggregate clash data per zone. Think of it as a spatial table of contents for your model.

## The Problem

Revit's built-in section box workflow (`BX`) is ad-hoc: you create boxes one at a time, they aren't tracked, you lose context on what's been detailed vs. what hasn't, and there's no connection between section boxes and coordination data (clashes, discipline status, team assignments).

On large projects — data centers, hospitals, campuses — you end up with dozens of unnamed 3D views and no systematic way to ensure full coverage.

## The Solution

SBM introduces a **zone preset**: a persistent definition of how your model volume is partitioned. The preset is generated from your Revit grids and levels (or defined manually), stored in the `.rvt` file via Extensible Storage, and drives everything:

- **View generation** — one 3D view per zone, section box auto-set, levels visible
- **Navigation** — dockable panel with a clickable grid; pick a cell, open the view
- **Tracking** — status per zone (not started / in progress / complete / approved)
- **Clashes** — aggregate ACC/Navisworks clashes by zone bounding box; heatmap view
- **Discipline** — per-zone MEP breakdown bars
- **Ownership** — assign detailers to zones, see who's working where

## Quick Start

### Requirements
- Revit 2026
- Visual Studio 2022 (or Rider)
- .NET 8.0 SDK

### Build
```bash
git clone https://github.com/YOUR_USERNAME/SectionBoxManager.git
cd SectionBoxManager
dotnet build src/SectionBoxManager/SectionBoxManager.csproj
```

### Install
1. Copy `SectionBoxManager.dll` from `bin/Debug/` to a permanent location
2. Edit `src/SectionBoxManager/SectionBoxManager.addin`:
   - Replace `PATH_TO_YOUR_BUILD` with the actual path to the DLL
3. Copy the `.addin` file to `%appdata%\Autodesk\Revit\Addins\2026\`
4. Launch Revit — look for the **SBM** tab in the ribbon

### First Run
1. Open a model with grid lines and at least 2 levels
2. Click **SBM → Generate → Generate Preset**
3. Confirm the zone count → views are created
4. Use the Zone Navigator panel to click into any zone

## Project Structure

```
SectionBoxManager/
├── SectionBoxManager.sln
├── src/
│   └── SectionBoxManager/
│       ├── SectionBoxManager.csproj
│       ├── SectionBoxManager.addin
│       ├── App.cs                          # Ribbon setup (IExternalApplication)
│       ├── Commands/
│       │   └── Commands.cs                 # All IExternalCommand implementations
│       ├── Models/
│       │   └── Zone.cs                     # Zone, ZonePreset, ClashRecord, etc.
│       ├── Services/
│       │   ├── LevelService.cs             # Level queries
│       │   ├── GridService.cs              # Grid analysis + bay generation
│       │   ├── ViewFactory.cs              # 3D view creation + level visibility
│       │   ├── PresetGenerator.cs          # Builds presets from grids/levels/manual
│       │   └── ZoneRegistry.cs             # Extensible Storage persistence + queries
│       └── UI/                             # WPF dockable panel (TODO)
├── docs/
├── assets/
├── .gitignore
└── README.md
```

## Architecture

**Models** — `Zone` is the core data unit. A `ZonePreset` is a collection of zones plus the grid/level metadata that generated them. All Revit-specific types (`ElementId`, `XYZ`) live on the model so services don't need to re-query.

**Services** — Stateless. Every method takes a `Document` parameter. No service holds state between calls. This makes them testable (mock the Document) and reusable from Dynamo, CLI, or APS Design Automation.

**Commands** — Thin wrappers that validate context, call services, manage transactions, and update the UI. Business logic stays in services.

**Registry** — Uses Revit's Extensible Storage to persist preset data inside the `.rvt` file. Data survives save/close/reopen. JSON serialization for the zone list (via Newtonsoft.Json).

## Roadmap

### v0.1 — MVP
- [x] Zone model + preset data structure
- [x] Grid analysis → zone generation
- [x] Level-bounded view creation with level visibility
- [x] Import existing 3D views into preset
- [x] Pick-from-plan zone creation
- [x] Split zone along axis
- [x] Extensible Storage persistence
- [ ] WPF dockable navigator panel
- [ ] Zone status editing (right-click → set status)

### v0.2 — Coordination
- [ ] ACC clash report import (CSV/JSON)
- [ ] Clash → zone spatial assignment
- [ ] Heatmap view mode (color by clash count)
- [ ] Discipline breakdown per zone
- [ ] Owner assignment + active detailer display

### v0.3 — Smart Features
- [ ] Refit/shrink-wrap section box to visible geometry
- [ ] Snap zone edges to nearest grid lines
- [ ] Zone groups (all mechanical, all electrical, etc.)
- [ ] View template auto-assignment by discipline

### v0.4 — Automation
- [ ] JSON export/import of preset definitions
- [ ] Dynamo node wrappers
- [ ] APS Design Automation support
- [ ] Cross-model zone coordination (shared coordinates)

## Contributing

This project is early stage. If you're working on similar problems in Revit (MEP coordination, large-scale detailing, BIM management), open an issue or PR.

## License

MIT
