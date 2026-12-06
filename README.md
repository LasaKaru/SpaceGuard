# SpaceGuard

**Safe. Smart. Beautiful disk cleaning for Windows.**

[![Build](https://github.com/LasaKaru/SpaceGuard/actions/workflows/build.yml/badge.svg)](https://github.com/LasaKaru/SpaceGuard/actions/workflows/build.yml)

<sub>A product by **[HelaO2](https://helao2.com/)** · support: [support@helao2.com](mailto:support@helao2.com)</sub>

SpaceGuard is a disk cleaning and optimization app for Windows 10 and 11, built with .NET 8 and WPF.
It cleans junk files, invalid Windows registry entries, large and duplicate files, and browser traces.
It is designed around one rule: **nothing is ever removed without a preview and your confirmation**,
and developer folders (`node_modules`, `.git`, `.nuget`, `bin`/`obj`, SDK caches…) are protected by default.

---

## Screenshots

Captured automatically by the CI smoke test on a fresh Windows runner (default light theme, first run).

| | |
|---|---|
| ![Dashboard](docs/screenshots/dashboard.png) | ![Smart Clean](docs/screenshots/smart-clean.png) |
| **Dashboard** | **Smart Clean** |
| ![Installed Apps](docs/screenshots/installed-apps.png) | ![Optimize](docs/screenshots/optimize.png) |
| **Installed Apps** | **Optimize** |
| ![Safety Center](docs/screenshots/safety-center.png) | ![Settings](docs/screenshots/settings.png) |
| **Safety Center** | **Settings** |
| ![Duplicates](docs/screenshots/duplicates.png) | ![Large Files](docs/screenshots/large-files.png) |
| **Duplicate Finder** | **Large Files** |
| ![Space Map](docs/screenshots/space-map.png) | ![Welcome tour](docs/screenshots/welcome-tour.png) |
| **Space Map** | **First-run welcome tour** |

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
  | Browsers | Edge, Chrome, Brave, Firefox, Vivaldi, Opera caches (each can be switched off; cookies, history and passwords are never touched) |
  | App caches | Microsoft Teams, Discord, Slack, VS Code, Spotify, Steam, WhatsApp. Only their cache folders, never chats, settings or downloads |
  | Apps | GPU shader caches, residual folders of uninstalled apps |
  | Other | Recycle Bin, empty folders |
  | Advanced | Hibernation file (safely disabled via `powercfg`), old System Restore points (with strong warning) |
  | Privacy (opt-in) | Browsing history, cookies, and saved tabs and sessions for Edge, Chrome, Brave, Vivaldi, Opera and Firefox. Never pre-selected; passwords, bookmarks and autofill are never touched |

- Results are expandable category cards sorted by size, with risk badges (Safe / Review / Advanced), search, "select recommended", per-item **Open location** and **Never clean this**.
- A big **Clean Selected** button that is only enabled when something is selected, and a confirmation dialog with the **exact size impact** per category.
- A completion summary (freed space, items, duration, anything left in place and why) with subtle confetti, plus HTML/CSV reports.

### Duplicate Finder
- Groups by size → fast partial hash (XxHash64 of head and tail) → full XxHash128. Name is never used to decide.
- Image previews, filters (type, minimum size, hidden files), search, auto-select strategies (keep newest / oldest / shortest path).
- Always keeps at least one copy per group. Selected copies can be **moved to a review folder** instead of deleted.
- OneDrive/cloud placeholders are skipped so nothing gets downloaded.
- **Hash cache.** Hashes are remembered by path, size and modification time, so repeat scans skip unchanged files. Changed files are always re-hashed. It can be cleared in Settings.

### Large Files
- Top-N biggest files with size, age and type filters, size bars, sortable virtualized grid.
- Open location, copy path, **add folder to protected**, delete with confirmation (Recycle Bin by default).

### Space Map
- "What's taking space?": drill into any drive or folder with breadcrumbs and Backspace to go up.
- **Treemap view** (squarified layout, click to drill in, hover for details) or a **list view** with proportional bars (keyboard and screen-reader friendly).

### Installed Apps
- Every installed program (per machine, per user, 32- and 64-bit) with size, publisher, version and install date. Hidden components and Windows updates are filtered out.
- Search, sort by size, name, install date or publisher, and measure the install folder of apps that don't report a size.
- **Uninstall** starts the app's own uninstaller after a confirmation. SpaceGuard never deletes program files itself.
- **Leftover cleanup right after an uninstall.** When the uninstaller finishes, SpaceGuard looks for folders and settings keys named exactly after the app (or *Publisher\App*) in Program Files, AppData, LocalAppData and ProgramData. Anything shared with an app that is still installed, protected, or outside those places is never suggested. You untick what you want to keep; folders go to the Recycle Bin and registry keys are backed up first.

### Optimize
- **Startup manager** using the same reversible *StartupApproved* flags as Task Manager, with impact estimates.
- **Safe service recommendations** (Fax, Retail Demo, Remote Registry…). The original start type is backed up so every change can be reverted.
- **Safe Optimize**: applies only recommended, low-risk tweaks after confirmation.
- **Registry cleaner** for entries that point at files or folders that are definitely gone: obsolete uninstall entries, App Paths, startup commands, shared DLL counts, the program-name cache, installer folders and help files. It only looks in those places, skips unplugged drives, network paths and MSI-managed entries, writes a **.reg backup before every fix** (one-click restore from the same tab), re-checks each entry right before removing it, and supports an ignore list.
- Storage Sense shortcut and a **disk health** overview (Windows Storage reliability data).

### Safety Center
- Editable **protected folders**, **folder-name rules** (e.g. `node_modules` anywhere) and **file patterns** (`*.pfx`, `*.kdbx`, `*.vhdx`…).
- **Never-clean list**, a "Is this path protected?" tester, **dry-run mode**, Recycle Bin options and an optional **password lock** (PBKDF2-SHA256).
- System-critical locations (Windows, Program Files, the user profile root, drive roots…) are hard-blocked and cannot be overridden.

### Everywhere
- Dashboard with free space, last scan, protection status, history and a "what's taking space" breakdown.
- **Free-space trend and forecast.** One reading per drive per day is kept, and a linear fit estimates when the drive will be full.
- **Smart suggestions** on the dashboard: a large Recycle Bin, Windows.old, a big hibernation file, old Downloads, many startup apps, a scan that is overdue, no schedule set… Each has a one-click action and can be dismissed.
- System tray icon whose ring shows how full the system drive is, with a quick scan menu and low-space warnings.
- Scheduled cleaning (daily/weekly/monthly): *scan & notify* or *clean safe categories*, in-app or via Windows Task Scheduler.
- **Windows 11-style notifications** in the notification center, with buttons such as *Quick scan* and *Review*. They fall back to classic tray balloons if you turn them off or Windows blocks them.
- **Welcome tour** on first run: a short look around plus quick choices (start with Windows, low-space warnings, notifications, update checks). Replay it from *Settings → About*.
- **Check for updates** against this repository's GitHub Releases: on demand from *Settings → About*, or quietly once a day with one notification per new version. It shows the release notes and opens the download in your browser; nothing is installed automatically.
- Dark / Light / System theme with smooth colour transitions, accent colour picker, animation intensity (Full / Reduced / Off).
- Settings export/import (password never exported), keyboard shortcuts, Per-Monitor-V2 high DPI, long path support, automation names for screen readers.

### Keyboard shortcuts

| Keys | Action |
|---|---|
| `Ctrl+1` … `Ctrl+8` | Dashboard, Smart Clean, Duplicates, Large Files, Space Map, Installed Apps, Optimize, Safety Center |
| `Ctrl+9` | Settings |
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
5. **Registry changes are backed up.** Registry cleaning works from a short allow-list of keys, always writes a `.reg` backup first, and stops without changing anything if the backup fails.
6. **Conservative defaults.** Temp files younger than 24 h are skipped, freshly created empty folders are left alone, user files go to the Recycle Bin, `pnputil` is never run with `/force`, and services are changed with their original start type saved.
7. **Dry-run mode** simulates everything and produces the full report without deleting anything.

---

## Architecture

```
SpaceGuard.sln
├─ src/
│  ├─ SpaceGuard.Core         Engine: scanning providers, cleaning, protection, duplicates, large files,
│  │                          analyzer, startup/services, scheduling, settings, reports (no UI)
│  ├─ SpaceGuard.ViewModels   MVVM layer (CommunityToolkit.Mvvm): pages, dialogs, toasts, messaging (no WPF)
│  ├─ SpaceGuard.App          WPF shell: custom Fluent styles, views, animations, tray icon, theme service
│  └─ SpaceGuard.Cli          `spaceguard` command line built on the same engine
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

### Publishing a release (for the in-app update check)

Releases are built by GitHub Actions (`.github/workflows/release.yml`). Push a version tag and the workflow tests, builds self-contained win-x64 zips of the app and the CLI, adds SHA-256 sums and creates the GitHub release:

```bash
git tag v1.1.0
```

```bash
git push origin v1.1.0
```

Each release also carries `winget-manifests-<version>.zip`, ready to submit to the Windows Package Manager; see [docs/winget.md](docs/winget.md).

The app's *Check for updates* reads `https://api.github.com/repos/LasaKaru/SpaceGuard/releases/latest`, which only returns normal releases (a tag such as `v1.2.0-beta.1` becomes a pre-release and is not offered). The version is taken from the tag, so `Directory.Build.props` doesn't need editing for a release. Every push also runs `.github/workflows/build.yml`, which builds and tests on Windows and keeps the latest build as a downloadable artifact.

Self-contained single-file publish:

```bash
dotnet publish src/SpaceGuard.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o publish
```

Command-line switches used by the app itself:

| Switch | Meaning |
|---|---|
| `--minimized` | Start in the tray (used by "Start with Windows") |
| `--scheduled` | Headless scheduled run (used by the Windows Task Scheduler task), then exit |

### Command line

`spaceguard.exe` shares settings, protection rules and history with the app:

```bash
dotnet run --project src/SpaceGuard.Cli -- scan --deep
```

| Command | What it does |
|---|---|
| `drives` | Drive usage overview |
| `categories` | Cleanup categories and their risk level |
| `scan [--deep] [-d C:] [--category id,...] [--report file.html]` | Read-only scan |
| `clean [-d C:] [--dry-run] [--yes]` | Cleans **Safe categories only**, after showing the plan and asking. `--yes` is required when input is redirected. Dry-run mode and the password lock apply |
| `large [-p folder] [--min 500MB] [--older-than 365] [-n 20]` | Largest files |
| `duplicates [-p folder] [--min 1MB]` | Exact duplicates (read-only) |
| `apps`, `insights`, `history` | Installed programs, suggestions, past cleanups |
| `registry` | Invalid registry entries (read-only; fix them in the app) |
| `protect check <path>` / `protect list` | Is a path protected? (exit code 0 = protected) |

Every command accepts `--json`. Exit codes: 0 success, 1 failure, 2 usage error, 130 cancelled.

Some categories (Windows Update, system logs, driver store, hibernation, restore points, services) need administrator rights. SpaceGuard runs as a standard user and offers **Run as administrator** when needed.

> **Continuous integration:** every push is built on Windows by GitHub Actions (all projects, warnings treated as errors), runs the 225 unit tests, publishes the app, launches it and visits every page as a smoke test (screenshots are kept as a build artifact).

---

## Roadmap

- **Next:** Sinhala localization, the first tagged release (so the update check has something to offer) and its winget submission.
- **Later:** plugin API for community scan providers, MSIX packaging, signed releases.

## Support, development & credits

<a href="https://helao2.com/"><img src="docs/images/helao2-logo.png" alt="HelaO2" height="56"></a>

SpaceGuard is designed and developed by **[HelaO2](https://helao2.com/)**.

- **Support:** questions, bug reports and ideas go to [support@helao2.com](mailto:support@helao2.com). In the app, *Settings → About & support → Email support* fills in your SpaceGuard and Windows versions for you.
- **Development & freelancing:** need a custom app, a tool like this one, or help on a project? Write to [support@helao2.com](mailto:support@helao2.com) or visit [helao2.com](https://helao2.com/).

You can reach HelaO2 from the app's sidebar footer (*Product by HelaO2*), *Settings → About & support*, the tray menu, the footer of HTML reports, and `spaceguard --version`.

Open-source components (all MIT): CommunityToolkit.Mvvm, Microsoft.Extensions.DependencyInjection, Microsoft.Toolkit.Uwp.Notifications, System.IO.Hashing, System.Management, .NET 8 and WPF.

## Free vs Pro (planned)

All features in this repository are free and ungated. A possible future Pro tier would add conveniences, never safety. For example: multiple schedules and profiles, network/NAS duplicate search, a detailed reporting history, and priority support. Safety features (protection rules, previews, dry-run, Recycle Bin) will always remain free.
