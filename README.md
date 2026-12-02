# AniVault

<img src="src/AniVault/Resources/Icons/anivault-logo.png" alt="AniVault logo" width="96">

**English** · [简体中文](README.zh-CN.md)

An offline-first personal anime & media library for Windows. Native WPF (.NET 10),
SQLite storage, no web components, no telemetry. Startup stays offline.

> Version 2.10.0 — full local library (CRUD, episodes with a per-title hideable checklist, ratings
> with a guided questionnaire and automatic tiers, watch statuses incl. rewatching plus a
> "rating to update" list, always-editable category, searchable tags with drag-to-reorder,
> anime seasons, artwork with an explicit opt-in compression tool), paged poster grids that
> always end on a full row with jump-to-page and a collapsible filter panel (incl. tag search
> and a rating-tier filter), optional online metadata search (Bangumi / AniList / Jikan / Kitsu
> / TMDB / one custom provider) with duplicate detection and multi-select batch import, ZIP
> backup/restore (older backups are upgraded automatically), Markdown export, single-instance
> guard, portable packaging + installer, light/dark themes, and full English / 中文 localization.
> See [docs/STATUS.md](docs/STATUS.md) for the authoritative feature list and
> [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for the component conventions.

![AniVault Home showing separate Continue Watching and Rewatching carousels](docs/images/home-2.2.jpg)

AniVault shows its logo and a loading indicator while opening the library. Select
a title on its detail page to copy it. Use the rating questionnaire and full rubric
in separate windows alongside the main app.

## Download & use

Grab the latest build from the [Releases](../../releases) page — no .NET install needed:

- **`AniVault-<version>-win-x64-portable.zip`** — extract anywhere and run `AniVault.exe`.
- **`AniVault-<version>-Setup.exe`** — per-user installer (no admin prompt) that adds a
  Start-menu shortcut. It installs the same application files as the ZIP and has no uninstaller.

On first launch, choose a data folder for the database, artwork, logs and backups.
To update, close AniVault and replace the application files as a set. Keep the `libvlc`
folder and LibVLCSharp DLLs beside `AniVault.exe` for in-app playback. If you
move to another folder, select your existing data folder when prompted.

Online metadata search and artwork downloads default to enabled. Change either
in **Settings → Network / online access**. Online requests start only when you use
an online feature, such as **Search online** or **Refresh metadata**.

Use the **Online episodes** panel in a title's details to look up and play episodes using
Xifan Anime Next, girigiri, or a custom source. Choose a source before lookup or let AniVault
match one automatically. The native player groups lines by provider, shows the outcome of each
attempted line, supports always on top
and stays open when you minimize the main window. Providers that require their own web player
offer browser links. Use **Episode downloads** to check resolutions, choose a destination,
and open downloaded episodes. **Settings → Playback sources** shows and lets you update or
disable built-in sources. Save preferred sources as presets and optionally look up their
episodes when you open a title.
See [Online viewing and source configuration](docs/ONLINE_VIEWING.md).

**Removing AniVault** — delete the app folder (plus the shortcut if you used the installer)
and, if you want the library gone too, your data folder. The only other thing left on the PC is
a small runtime cache at `%TEMP%\.net\AniVault` (about 10 MB; Settings → Data folder has a
button that opens it). AniVault writes nothing to the registry.

## Requirements

- Windows 10/11 x64
- .NET 10 SDK (to build) — <https://dotnet.microsoft.com/download/dotnet/10.0>

## Build & run

```bash
dotnet build AniVault.slnx
dotnet run --project src/AniVault
```

On first launch AniVault asks you to choose a data folder (e.g. `D:\AniVaultData`).
Everything — database, artwork, logs, backups — lives there, so the app stays portable.

## Test

```bash
dotnet test AniVault.slnx
```

## Package

```powershell
pwsh build/publish.ps1          # portable ZIP              -> dist/
pwsh build/make-installer.ps1   # optional Setup.exe         -> dist/
```

`dist/` artifacts are git-ignored; attach them to a GitHub Release (a tag `v*` does this
automatically via `.github/workflows/release.yml`). See [dist/README.md](dist/README.md).

## Project layout

```
AniVault.slnx
src/AniVault/          WPF application (net10.0-windows)
  Models/              Entities + enums
  Data/                DbContext, EF configurations, migrations, initializer
  Services/            Paths, settings, media/tag CRUD, dialogs, navigation, logging,
                       single-instance guard, theme + localization services
    Backup/            ZIP backup / restore
    Export/            Markdown library export (pluggable writers)
  Metadata/            Online metadata providers (Bangumi/AniList/Jikan/
                       Kitsu/TMDB/custom), search + import + duplicate detection, gated
                       behind an explicit button and a settings switch (never automatic)
  Playback/            Online source lookup, playback queues and launchers
  Composition/         DI registration, one Add<X>Services extension method per subsystem
  ViewModels/          MVVM view models (CommunityToolkit.Mvvm)
  Views/               XAML views and dialog windows
  Controls/            Reusable UserControls (MediaCard, MediaRow, StatusBadge, RatingBadge,
                       RatingStars, EmptyState, TagChip, FilterPanel, SearchBox)
  Resources/           Light/dark themes, control styles, en/zh string tables, rating rubric
  Utilities/           Converters, enum display labels, image loading, markdown rendering
tests/AniVault.Tests/  xUnit tests for the offline business logic
build/                 Packaging scripts (publish, installer, icon)
dist/                  Build artifacts (git-ignored; go to GitHub Releases)
docs/                  Architecture & status notes
.github/workflows/     CI (build+test) and Release (tag v* -> artifacts)
```

## License

AniVault is released under the [MIT License](LICENSE). See the
[playback component notices](licenses/THIRD-PARTY-NOTICES.txt) for the included VLC libraries.
Posters shown in the screenshot belong to their respective rights holders.
