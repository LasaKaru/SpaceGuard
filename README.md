# SpaceGuard

**Safe. Smart. Beautiful disk cleaning for Windows.**

SpaceGuard is a disk cleaning and optimization app for Windows 10 and 11, built with .NET 8 and WPF.
It is designed around one rule: **nothing is ever removed without a preview and your confirmation**,
and developer folders (`node_modules`, `.git`, `.nuget`, `bin`/`obj`, SDK caches…) are protected by default.

---

## Features

### Smart Clean
- **Quick Safe Scan** (low-risk categories only) and **Deep Scan** (everything, including items to review), or a custom set of categories.
- Multi-drive scanning with live progress, the current path, a running total and cancel at any time.
- Categories:

  | Group | Categories |
  |---|---|
  | System | User temp, Windows temp, thumbnail cache, Prefetch, Windows Update leftovers, Delivery Optimization, Windows.old, chkdsk fragments, driver store leftovers |
  | Logs & dumps | Log files, crash dumps & WER reports |
  | Browsers | Edge, Chrome, Brave, Firefox caches (each can be switched off; cookies, history and passwords are never touched) |
  | Apps | GPU shader caches, residual folders of uninstalled apps |
  | Other | Recycle Bin, empty folders |
  | Advanced | Hibernation file (safely disabled via `powercfg`), old System Restore points (with strong warning) |

- Results are expandable category cards sorted by size, with risk badges (Safe / Review / Advanced), search, "select recommended", per-item **Open location** and **Never clean this**.
- A big **Clean Selected** button that is only enabled when something is selected, and a confirmation dialog with the **exact size impact** per category.
- A completion summary (freed space, items, duration, anything left in place and why) with subtle confetti, plus HTML/CSV reports.

### Duplicate Finder
- Groups by size → fast partial hash (XxHash64 of head and tail) → full XxHash128. Name is never used to decide.
- Image previews, filters (type, minimum size, hidden files), search, auto-select strategies (keep newest / oldest / shortest path).
- Always keeps at least one copy per group. Selected copies can be **moved to a review folder** instead of deleted.
- OneDrive/cloud placeholders are skipped so nothing gets downloaded.

### Large Files
- Top-N biggest files with size, age and type filters, size bars, sortable virtualized grid.
- Open location, copy path, **add folder to protected**, delete with confirmation (Recycle Bin by default).

### Space Map
- "What's taking space?": drill into any drive or folder with proportional bars, breadcrumbs and Backspace to go up.

### Optimize
- **Startup manager** using the same reversible *StartupApproved* flags as Task Manager, with impact estimates.
- **Safe service recommendations** (Fax, Retail Demo, Remote Registry…). The original start type is backed up so every change can be reverted.
- **Safe Optimize**: applies only recommended, low-risk tweaks after confirmation.
- Storage Sense shortcut and a **disk health** overview (Windows Storage reliability data).

### Safety Center
- Editable **protected folders**, **folder-name rules** (e.g. `node_modules` anywhere) and **file patterns** (`*.pfx`, `*.kdbx`, `*.vhdx`…).
- **Never-clean list**, a "Is this path protected?" tester, **dry-run mode**, Recycle Bin options and an optional **password lock** (PBKDF2-SHA256).
- System-critical locations (Windows, Program Files, the user profile root, drive roots…) are hard-blocked and cannot be overridden.

### Everywhere
- Dashboard with free space, last scan, protection status, history and a "what's taking space" breakdown.
- System tray icon whose ring shows how full the system drive is, with a quick scan menu and low-space warnings.
- Scheduled cleaning (daily/weekly/monthly): *scan & notify* or *clean safe categories*, in-app or via Windows Task Scheduler.
- Dark / Light / System theme with smooth colour transitions, accent colour picker, animation intensity (Full / Reduced / Off).
- Settings export/import (password never exported), keyboard shortcuts, Per-Monitor-V2 high DPI, long path support, automation names for screen readers.

### Keyboard shortcuts

| Keys | Action |
|---|---|
| `Ctrl+1` … `Ctrl+7` | Dashboard, Smart Clean, Duplicates, Large Files, Space Map, Optimize, Safety Center |
| `Ctrl+8` | Settings |
| `F5` | Refresh the current page |
| `Ctrl+F` | Focus the page's search box |
| `Esc` | Close the open dialog |
| `Backspace` | Up one folder (Space Map) |

---

## Safety model

1. **Scan is read-only.** Providers only enumerate. Reparse points (junctions/symlinks) are never followed, and protected directories are pruned during enumeration.
2. **Preview & confirm.** Every destructive action goes through a confirmation that lists the exact items and bytes. Advanced items need an explicit acknowledgement checkbox.
3. **Re-validated at delete time.** Right before each file is removed, `CleaningService` checks it again against the system-critical list, protection rules and the never-clean list. A rule added after the scan still applies.
4. **File-by-file directory removal.** A selected folder is emptied file by file, so a protected child inside it survives and the folder is kept.
5. **Conservative defaults.** Temp files younger than 24 h are skipped, freshly created empty folders are left alone, user files go to the Recycle Bin, `pnputil` is never run with `/force`, and services are changed with their original start type saved.
6. **Dry-run mode** simulates everything and produces the full report without deleting anything.

---

## Architecture

```
SpaceGuard.sln
├─ src/
│  ├─ SpaceGuard.Core         Engine: scanning providers, cleaning, protection, duplicates, large files,
│  │                          analyzer, startup/services, scheduling, settings, reports (no UI)
│  ├─ SpaceGuard.ViewModels   MVVM layer (CommunityToolkit.Mvvm): pages, dialogs, toasts, messaging (no WPF)
│  └─ SpaceGuard.App          WPF shell: custom Fluent styles, views, animations, tray icon, theme service
└─ tests/
   └─ SpaceGuard.Core.Tests   xUnit tests for the engine, parsers, protection, view models and DI composition
```

- **MVVM** with CommunityToolkit.Mvvm source generators (`[ObservableProperty]`, `[RelayCommand]`, cancellable async commands) and `WeakReferenceMessenger` between pages.
- **Dependency injection** via `Microsoft.Extensions.DependencyInjection` (`AddSpaceGuardCore()` + `AddSpaceGuardViewModels()`), validated at build time.
- **Async everywhere.** Scanning uses `FileSystemEnumerable` with pruning, providers run in parallel with failure isolation, and progress is throttled. The UI thread never does I/O.
- **Pluggable scanners.** Each category is an `IScanProvider`. Adding one is a single class registered in `ProviderCatalog`.
- **Styling without third-party XAML libraries.** Theme brushes are created in code and their colours animated on theme change. Every control template uses `DynamicResource`.
- **Virtualized lists** (Recycling, pixel scrolling) for results, duplicates, large files and the space map.

Settings, history and logs live in `%LocalAppData%\SpaceGuard`.

---

## Building

Requirements: Windows 10 1809+ and the **.NET 8 SDK**.

```bash
dotnet build SpaceGuard.sln -c Release
```

```bash
dotnet test tests/SpaceGuard.Core.Tests
```

```bash
dotnet run --project src/SpaceGuard.App
```

Self-contained single-file publish:

```bash
dotnet publish src/SpaceGuard.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o publish
```

Command-line switches used by the app itself:

| Switch | Meaning |
|---|---|
| `--minimized` | Start in the tray (used by "Start with Windows") |
| `--scheduled` | Headless scheduled run (used by the Windows Task Scheduler task), then exit |

Some categories (Windows Update, system logs, driver store, hibernation, restore points, services) need administrator rights. SpaceGuard runs as a standard user and offers **Run as administrator** when needed.

> **Note on this version:** `SpaceGuard.Core`, `SpaceGuard.ViewModels` and the test project were built and tested (81 passing tests) on Linux with `EnableWindowsTargeting`. The WPF project (`SpaceGuard.App`) could not be compiled in that environment because it lacks the Windows Desktop SDK. Build it on Windows with the command above. Please report any XAML build errors.

---

## Roadmap

- **v1.1:** Sinhala localization, more browsers (Opera, Vivaldi), per-app cache cleaners (Teams, Discord, Spotify), treemap view in Space Map, toast notifications via the Windows App SDK.
- **Later:** CLI (`spaceguard scan --quick`), plugin API for community scan providers, MSIX packaging and winget, signed releases with auto-update.

## Free vs Pro (planned)

All features in this repository are free and ungated. A possible future Pro tier would add conveniences, never safety. For example: multiple schedules and profiles, network/NAS duplicate search, a detailed reporting history, and priority support. Safety features (protection rules, previews, dry-run, Recycle Bin) will always remain free.
