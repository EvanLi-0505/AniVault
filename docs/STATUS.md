# Implementation status

## 3.1.0 · Settings and playback

- Adds a dedicated settings page with source cards, theme controls, cache management, download locations, and searchable logs.
- Source cards support local icons, reordering, editing, and selective import from the AnimeFlow directory. Imported entries open in a browser.
- Backups preserve per-title offline download folder links. Downloaded videos stay in their existing folders.
- Danmaku settings include type switches, size, opacity, scrolling speed, display area, and a live preview.
- Online playback can load matching Bilibili or configured DanDanPlay danmaku automatically. Gamer JSON files can be imported locally.
- The Home carousel shows faded poster reflections. The player has a rounded timeline and shows precache progress.
- Episode downloads support single episodes, transferred bytes, and speed. Portable builds keep disposable caches beside the application when writable.
- Timeline clicks preserve the target position, and rapid clicks merge seeks that have yet to start. Online episode lookup verifies candidates, limits concurrent requests, and stops when a source requires verification.
- In-app lookup and playback trials for new sources remain deferred.

## 3.0.3 · Playback shortcuts while locked

- Press Space to play or pause and Left or Right to seek five seconds while the player is locked. Click the lock button to unlock.

## 3.0.2 · Player keyboard controls

- Press Space to play or pause, and Left or Right to seek five seconds within the current video.
- Click the lock button with the mouse to lock or unlock the player. Playback shortcuts are inactive while locked.

## 3.0.1 · Jiandan Anime

- Select Jiandan Anime in Online episodes and open the source website to pass the title to the site's public search. The site handles verification in the browser.

## 3.0.0 · Cumulative release since 2.2.0

- Includes the 2.3.0–2.14.1 playback, offline downloads, library and Home redesign, anime schedule, and personal review changes.
- Adds Jocy and OmoFun browser shortcuts. OmoFun opens title search from the selected library entry.
- See the cumulative release report in [English](../RELEASE_3.0.0.en.md) and [Simplified Chinese](../RELEASE_3.0.0.zh-CN.md) for the complete commit history, source policies, and release verification.

## 2.14.1 · Episode shortcuts and provider limits

- Keep Settings at the bottom of the sidebar.
- Keep episode browser shortcuts active before lookup. Reuse an already confirmed webpage without a source API call. Reuse verified episode lists for 30 minutes.
- Keep Xifan and girigiri preset opening local, limit Auto match to two sources, give the two providers a shared one-second request gap, and pace girigiri title searches at least ten seconds apart. Honor HTTP 429 and recognize girigiri's HTML search-interval notice.

## 2.14.0 · Personal reviews and sidebar navigation

- Sidebar library categories open directly from Search even when the category is already highlighted.
- Open My review from the detail page to edit Markdown with a live preview, import UTF-8 TXT or Markdown, and save the review locally. Existing notes stay separate.
- Export a UTF-8 TXT or Markdown copy with the title, personal rating, favorite and liked states, and review text.

## 2.13.7 · girigiri season-name variants

- Use a short Chinese series query for written season suffixes and for numbered English titles with a matching Chinese alias. Verify the full series name and season before loading episodes.
- Verified against girigiri with the unspaced Cyberpunk season-two title. One search and one detail request returned 10 episodes with two lines each.

## 2.13.6 · Playback lookup reuse

- Reuse successful empty lookups for 45 seconds per source, query, and title aliases. The Refresh now action requests a fresh result. Provider cooldowns still apply.
- Automatically remember a built-in source ID after a unique match successfully loads episodes. Reuse that ID after restart and search by title again when its detail page is gone or has no episodes.

## 2.13.5 · girigiri seasonal titles

- For a Chinese title with season-number shorthand, query by a short keyword first. Match the full series name and season before loading episodes.
- The Cyberpunk fixture verifies that one title search and one detail request return season two without selecting season one.
- Allow 15 seconds for girigiri title search and the follow-up detail request together, within the existing manual lookup deadline.

## 2.13.4 · Page refresh, title matching, and backup staging

- Refresh the active sidebar page in place with a spinner and preserve unchanged Home cards.
- Try Traditional Chinese spellings and stored Japanese aliases for built-in anime sites. Require full-title matching for automatic episode loading.
- Retry transient failures when registering a validated backup for restore. Show a specific explanation when the staging directory still cannot be moved.

## 2.13.3 · Episode lookup and library sorting

- Center the Find episodes button and show a reminder when an unloaded episode is clicked. Loaded episode playback and episode-page links use the existing results.
- Auto match checks sources one at a time. Explicit source searches reuse recent built-in episode lists when available. Logs identify an actual server 429 and any follow-up requests skipped locally during the cooldown.
- The Library status row includes sort field, sort direction, Favorites only, and Liked only using the same controls as Search. Sorting applies within the Rating to update tab too.

## 2.13.2 · Player lists and schedule headings

- Use a native ListBoxItem template for source, episode, and subtitle rows. The 2.13.1 playback log showed successful stream-address resolution, 19 UI exceptions from the Button style on list rows, then VLC decoding and clean shutdown.
- Show a single crash prompt at a time and defer it until the dispatcher can finish layout.
- Display the weekday before the date on schedule headings in Chinese and English.

## 2.13.1 · Search and empty state polish

- Hide placeholder text when a search or new-tag field receives focus and restore it when the field is empty and unfocused.
- Center the empty-library card below the Home totals. Use a small filled triangle to show whether the Search tag filters are expanded.
- Refresh the bilingual README with a new Home screenshot, the current offline and online features, and the technical architecture and data sources.

## 2.13.0 · Anime schedule and Home refinement

- Open the anime schedule from Home. Browse this week and the following five weeks or preview
  dated premieres in the next 90 days. Show times in the Windows local time zone.
- A bundled bangumi-data snapshot works offline. The online metadata switch gates manual refreshes,
  and a failed refresh keeps the previous snapshot. Estimated recurrences are labelled.

- Move Highest Rated above Continue Watching. The overlapping layout shows up to seven posters
  at rest. Automatic slides start five seconds apart and resume five seconds after manual motion
  finishes unless the user pauses rotation.
- Home poster rows and the carousel coast after a left-button drag. The rows stop at their
  boundaries, and the carousel continues across the end of the list.
- Restore the portrait poster grid in Library. Online Search is available to the right of the
  Add button and uses the current library category.

## 2.12.0 · Home, Search, and Library

- The Windows x64 ZIP and installer passed offline startup checks. The ZIP opened an existing
  title from a copied 2.11.4 test library. An isolated installer upgrade from 2.11.4 preserved
  the library pointer and opened the same title. Release build completed with zero warnings and
  errors, and all 255 tests passed.

### Home · Layout and poster navigation

- The Continue Watching, Rewatching, and Recently Added rows scroll horizontally with a left-button
  drag over their posters. The Highest Rated carousel uses its existing poster drag gesture.
  A regular click still opens title details.
- The Anime, Movies, and TV Series summary cards are centered as a group in the Home content area.
- Verification: release build, 253 tests, startup smoke test, and card alignment passed. Interactive
  drag and click acceptance is pending.

### Navigation · Search and Library

- The sidebar lists Search, Home, Library, Favorites, Liked, Tags, Seasons, and Settings in that order.
  Library expands to All, Anime, Movies, and TV Series. Anime is the initial selection.
- Search starts with Anime and combines local keyword search, category, status, date, rating, sort,
  favorites, likes, and tags. The separate tag card can be folded with its selections active.
  Online metadata search still requires its own button press.
- Library uses status tabs and compact horizontal cards. The rating-to-update tab and the rating
  guide remain available from Library. Home provides quick access to Search and Settings.
- Theme loading explicitly addresses the AniVault assembly. Startup smoke tests passed through
  both the Windows executable and the .NET DLL entry point, including language and theme changes.

### Home · Highest rated carousel

- Show the current highest-rated titles as overlapping posters with the selected title and
  score below the posters. Rotate every five seconds and allow left-button drag, keyboard
  navigation, and direct selection from the dots.
- Keep the existing local rating order and use the same poster thumbnails and detail navigation
  as the other Home sections.
- Hide the section when no rated title qualifies for Home. A single rated title uses a centered
  poster with no rotation controls. With two to four titles, show every poster in a centered
  row and move the focus between them on drag, keyboard navigation, or automatic rotation.
  The overlapping carousel is used for five or more titles.

## 2.11.4

- Validate and upgrade backup databases in staging. Apply the restore on startup before opening
  the library. An interrupted folder swap rolls back on the next launch.
- Cancel obsolete online metadata previews and require the selected result to match the import.
  Bound response time and size through body reads. Metadata API requests reject redirects.
- An explicitly selected playback source is searched alone. Automatic lookup starts with presets,
  queries at most three sources together, and stops once a batch returns a match or candidates.
  The player's source panel loads additional sources when selected.
- Share active requests and provider cooldowns. HTTP 429 respects Retry-After. A 403 or Cloudflare
  challenge pauses automatic API requests. Batch imports and downloads stop on access limits.
- Local logs time playback stages and track hidden VLC windows awaiting cleanup. Precache range
  requests and received bytes are recorded separately from provider API calls.

## 2.11.3

- When a VLC session stalls during a source or episode change, retry the requested line on a new
  embedded video surface. Reopening the player can proceed while the hidden session cleans up.
- The arrow beside each online episode opens its page at the selected source when available.

## 2.11.2

- Stop VLC on the background worker while keeping the embedded HWND attached. Switching waits
  for the previous session to release the surface, and closing hides the player while it stops.
- Xifan playback requests are serialized, honor HTTP 429 Retry-After and offer the episode page
  when the source rate-limits the player. Quality detection requests at most one Xifan ticket.
- Fixed the playback timeline preview's placement binding in the VLC overlay.

## 2.11.1

- Fixed the episode checkbox pulse and all-watched firework on WPF templates with frozen transforms.
- Fixed HLS rate monitoring when VLC reports only playlist bytes. The player labels the media read rate
  separately from received bytes and distinguishes idle playback from unavailable statistics.

## 2.11.0

- Episode downloads can also write a ZIP after all episodes are available.
- Preset lookup tries aliases, remembers a manually loaded playlist and reuses recent successful results.
- Native playback can show timeline-synced danmaku from local XML or a public Bilibili episode CID.
  The timeline shows hover and current times, and triple-click toggles fullscreen.
- Added opt-in transfer-rate monitoring and temporary, size-bounded HTTPS MP4, WebM and MKV precaching.
- The local episode checklist animates completion and an all-watched celebration.
- Added MuteFun and Dida browser episode adapters and a manual import for compatible Animeko search entries.

## 2.10.0

- Clicking a local episode without a loaded online counterpart shows a toast.
- Choose playback presets in Settings. The app restores preset preferences locally, and
  an opt-in setting looks up episodes when a title opens. Automatic lookup uses unique
  title matches, respects the online viewing switch, and gives each source its own deadline.
- The player includes matching preset lines and displays the state of other presets for
  the current episode, including website links when available.

## 2.9.0

- The player's source panel keeps its theme during slow or failed line switches.
  Providers and lines are arranged vertically. Each line shows the status of its latest
  playback attempt for the current episode.
- Settings has a Playback sources card below metadata providers. It displays the original
  website and API addresses, supports compatible HTTPS address changes, and allows built-in
  sources to be disabled or restored. Custom sources and the YouTube key live on the same card.

## 2.8.0

- The fullscreen toggle uses icons at the bottom right of the playback controls.
  Minimizing the main window leaves the player running independently, with or without
  always on top. Minimizing the player itself still hides its video overlay.
- Episode Downloads has its own window for resolution selection, destination,
  progress, cancellation and offline playback.
- Added episode lookup for Sakura (`yhdm.one`), Jibi, Senzhiwu, Fanqie, Haixing and Qisefan.
  Both Sakura sources, Windmill (Fengche), Jibi and Fanqie can pass public HTTPS
  video links to the native player. The `yhdm.one` adapter checks the published
  media candidates before starting. A failed line offers its original episode page.

## 2.7.0

- The detail page shows sources before lookup. Automatic matching favors playable
  streams, and manual selection keeps the chosen source. Sakura and Fengche offer
  episode links. AGE and Bahamut open in the browser.
- The season downloader shows resolutions advertised by compatible HLS manifests
  and episode feeds. A fixed resolution only saves matching episodes. Downloads at
  different resolutions use separate folders.
- The native player offers always on top and a control lock. Play and pause show a
  centered icon that fades in 650 ms.

## 2.6.1

- The modeless player and main window can cover each other. Minimizing the main window
  also minimizes the player and hides its transparent overlay.
- The player bounds source lookups and startup, shows the failed line and moves native
  playback commands and teardown off the UI thread.
- The player starts at 100% volume, uses play/pause icons, shows available episode titles,
  and exposes subtitle tracks in a panel that explains when a line has none.
- Verification: 208 tests, zero build warnings and errors, and a portable startup smoke test.
  Desktop checks covered independent stacking, overlay minimize/restore, HTTP 503 and
  lookup timeout recovery, selectable subtitles and cached HLS/MP4 playback.

## 2.6.0

- Click the video to pause or resume. During playback, the on-video controls, panels
  and pointer hide after two seconds of inactivity and reappear with pointer input.
- Online and offline episode choices are grouped in a collapsible section on title details.
- Download episodes to a chosen local folder with per-episode progress and cancellation.
  Completed episodes open from the detail page with or without online viewing enabled.
- Verification: zero build warnings and errors, 208 tests, and a portable startup smoke test.
  Desktop verification covered collapse/expand, click-to-pause/resume, idle hide and wake,
  and playback of downloaded MP4 and HLS samples with online viewing disabled.

## 2.5.0

- Built-in Xifan Anime Next and girigiri integrations find episodes by title and list their
  playback lines. AniVault requests the stream when an episode or line is selected.
- The detail page shows text-only episode choices using the local episode list or count
  immediately. Clicking a local episode looks it up on demand. Manual URLs are under search options.
- The player has separate episode and source side panels. Playback lines are grouped by provider.
- Verification: zero build warnings and errors, 206 tests, and a portable startup smoke test.
  A real title played from both built-in providers. The Xifan MP4-to-HLS switch resumed
  at the one-minute mark and continued playing.

## 2.4.0

- Play direct HTTPS streams inside AniVault with LibVLCSharp. The player supports timeline
  seeking, volume, speed, available subtitle tracks and fullscreen.
- Select episodes using text rows and switch between named playback lines. A line change
  resumes the previous position if the new stream is seekable and its duration is similar.
- An episode API can provide one or more streams per episode. Built-in YouTube and website
  pages still open in the browser. The local episode checklist and backup schema are unchanged.
- Win-x64 packages include the VLC components beside the executable with their license notices.
- Verification: zero build warnings and errors, 204 tests, and a portable smoke test.
  A desktop playback check verified MP4, an HLS variant playlist, line-switch resume,
  and playback from a freshly extracted portable app.

## 2.3.0

- Online episodes now appear below the local checklist. Choose a source or explicitly
  search across sources. AniVault selects the first source that returns a usable episode list.
- Muse Asia and Ani-One Asia use the YouTube Data API when configured. Bilibili Anime
  and the YouTube channels can also be opened in the default browser without a key.
- Settings holds an independent, enabled-by-default viewing switch, optional encrypted
  key, and up to eight editable HTTPS websites or JSON episode endpoints.
- Episode pages and video links open in the default browser. The WPF media control's public
  network credential policy stays enabled.
- Source settings use existing SQLite settings rows. No database migration is needed.
  Online viewing has no write path to personal watch status or episode state.
- Verification: Release build with 0 warnings and 0 errors, 197 tests, and desktop
  checks for the default switch, panel placement, and handoff of a public video URL.
  YouTube matching was tested using simulated Data API responses.

## 2.2.0

- Shows the AniVault startup logo and loading indicator while preparing the local library.
  The splash uses the 256 px logo with high-quality scaling, closes as the shell opens,
  and respects the Windows animation setting.
- Detail titles and original titles are selectable and copyable.
- Home shows Watching and Rewatching in separate rows, with up to 20 titles in each row.
- The questionnaire and full rubric can be moved while using the main window.
  An open questionnaire names the title it will rate and saves to that title if the user navigates away.
- Unset network preferences now default to allowing metadata search and artwork downloads.
  Previously saved preferences are honored. Online actions still require user interaction.
- Added English and Simplified Chinese READMEs, an app logo, a Home screenshot, and the MIT license.
- Verification: Release build with 0 warnings and 0 errors, 189 tests, and portable executable
  smoke test. Restored a 2.1.0 backup into an isolated library and checked 524 titles, 510 tags,
  and all 524 referenced posters. Desktop checks covered the separate Home rows, title copying,
  moving all three rating windows, assigning a score to the original title after navigation,
  and both network options defaulting to checked in an empty library.

The sections below record the earlier releases and their verification.

## Done — Milestone 1 (Phase 1 + Phase 2)

### Phase 1 — Project foundation
- WPF app targeting `net10.0-windows`, x64.
- Dependency injection via `Microsoft.Extensions.DependencyInjection` (`App.xaml.cs`).
- MVVM with `CommunityToolkit.Mvvm`.
- Dark theme + reusable control styles; ViewModel-first navigation with a back stack.
- Lightweight file logging to `<data>/Logs/app.log`; global exception handlers.
- Offline first-run setup (choose data folder → create layout → create DB → start).
- Portable data-directory pointer: `anivault.config.json` next to the exe, `%LOCALAPPDATA%` fallback.

### Phase 2 — SQLite + EF Core
- `AppDbContext` with `Media`, `Episode`, `Tag`, `MediaTag`, `MediaExternalId`, `AppSetting`.
- Enums stored as integers; indexes + unique constraints; cascade deletes.
- `InitialCreate` migration applied automatically on startup (idempotent, non-destructive).

## Done — Milestone 2 (Phase 3 + selected Phase 5 / Phase 12 + new requests)

### Local media management (Phase 3)
- Add / edit / delete media, fully offline, via the modal editor.
- Anime / Movies / TV Series library pages (shared `LibraryViewModel`) with local text search.
- **Media detail page**: full metadata, quick status / rating / favorite / liked changes,
  official-website launch (opens the normal browser), edit & delete.
- **Editor category override** — *requested*: the editor's "Category" field (Anime / Movie / TV
  Series) is always editable, not just set once on creation. A manual safety net for when a
  metadata provider's own type guess is wrong — Bangumi's "real" (live-action) subject type
  covers both movies and TV dramas, and `GetDetailsAsync` has no way to know which the user
  meant, so it always falls back to TV Series; an imported movie could silently land in the
  wrong library. Switching category here re-applies the same clearing rules `Save()` already had
  (e.g. leaving Anime drops the season field), it's just now reachable from the UI instead of
  only settable once at creation.

### Episodes (Phase 5, partial)
- Detail page episode checklist; "Create episode list" from the episode count.
- Watched count ("8 / 28 episodes watched"); non-automatic "All episodes watched → Mark as Completed?" prompt.
- `MediaService` episode mutators with watched timestamps.

### Backup & restore (Phase 12) — *requested*
- `BackupService`: ZIP of database + artwork + `backup-manifest.json`.
- Settings → "Back up now…" (choose any folder), "Restore from backup…" (validates, warns,
  replaces the library, prompts a restart), "Open backup folder".
- WAL checkpoint before backup; pooled connections released before restore.
- **Backup progress bar + crash safety** — *requested*: a library with many artwork files could
  take a visible moment to back up with no feedback that anything was happening.
  `IBackupService.CreateBackupAsync` now takes an `IProgress<double>` reported as each file is
  added to the archive (weighted: manifest + db snapshot + one step per artwork file, counted up
  front so the fraction is real, not a guess); Settings shows a determinate progress bar plus a
  "Creating backup… N%" status line while it runs. Crash/kill safety was mostly already in place
  (the archive is always built at `<name>.zip.tmp` and only `File.Move`d to the real `.zip` name
  after it closes successfully, so a hard kill mid-write can only ever leave an orphaned `.tmp` —
  never a truncated file masquerading as a real backup) — added the missing piece: a new backup
  now sweeps any `AniVault_Backup_*.zip.tmp` left behind by a previous interrupted run before it
  starts, so a crash doesn't accumulate stray junk in the backups folder.

### Markdown export — *requested*
- `LibraryExportService` + `MarkdownLibraryWriter` (pluggable writer).
- Settings → "Export library to Markdown…": a small summary table, then a section per media
  type (`## Anime (n)`), split into watch-status groups (`### ✓ Completed (n)`), **one compact
  line per title** — name, broadcast year/season, ★personal rating, episode progress, ❤/👍
  marks, tags — with the original title and any notes on indented follow-up lines. Items are
  ordered by personal rating within each group. Headings/labels are localized (en / 中文).
- The logs section of Settings also has **"Clear logs"** (deletes `app.log` / `app.log.1`
  under the write lock; the app keeps logging afterwards).

### Packaging (Phase 13) — *requested*
- App icon generated from code (`build/make-icon.ps1` → committed `AniVault.ico`).
- `build/publish.ps1`: self-contained, single-file, compressed **win-x64** publish →
  `dist/AniVault-<version>-win-x64-portable.zip` (one `AniVault.exe`, no .NET needed).
- `build/make-installer.ps1` + `build/installer/AniVault.iss`: optional per-user installer
  (`dist/AniVault-<version>-Setup.exe`) — no admin prompt, Start-menu shortcut, never touches the user's
  data folder. (Since 1.9.1 it ships no uninstaller — see "1.9.1" below.)
- `dist/SHA256SUMS.txt`; `dist/` git-ignored (binaries → GitHub Releases).
- `.github/workflows/ci.yml` (build+test) and `release.yml` (tag `v*` → build + attach to Release).
- Verified: portable exe and installed exe both launch offline, migrate, show UI; install→run→uninstall cycle clean.

### Library browsing polish — *requested*
- The filter dropdowns (Status / Year / Season) now use `FilterChoice<T>` wrapper items instead
  of a bare `null` entry, so the "All" / "(none)" option can be re-selected (a WPF `Selector`
  cannot re-select a null item once a real value was chosen — you were stuck until "Reset").
- Every library / status / Favorites / Liked / Search / tag page paginates at **up to 35 cards**
  (a whole number of rows for the current window width — see "2.0.0" below)
  (lowered from 60 — see the render-cost investigation below); the tag filter paginates at **30**.
  `LibraryViewModel` keeps the full result list and only builds card VMs for the visible page.
- **Jump to page** — *requested*: with many items, clicking ‹/› repeatedly to reach a distant page
  got tedious. Both the library pager (`LibraryView`, shared by Anime/Movies/TV/every status and
  filtered view) and the Tags page pager now have a small numeric box next to ‹ Page X/Y › — type
  a page number and press Enter (or the Go button); out-of-range or non-numeric input is ignored
  and the box clears either way. `LibraryViewModel.GoToPageCommand` / `TagsViewModel.GoToPageCommand`.
- **"← Back" from a detail page now resumes the same library page** — *fixed*: previously
  clicking into an item on page 3 and then hitting back always landed you on page 1.
  `NavigationService.GoBack()` reuses the same `LibraryViewModel` instance it pushed before
  navigating to the detail page (rather than creating a fresh one), so `CurrentPage` was already
  preserved on the object — the bug was that `LoadAsync()` → `ReloadAsync()` unconditionally reset
  `CurrentPage = 1` on every call, including this resume. `ReloadAsync` now takes a `resetPage`
  flag: `true` (the existing behavior) when a filter/sort/search change legitimately invalidates
  the old page number, `false` when `LoadAsync()` calls it directly (covers both a brand-new page,
  where `CurrentPage` is already 1 by construction, and a `GoBack()` resume, where it now stays
  wherever the user left it — `ApplyPage()`'s own clamp still handles a page number that's become
  out of range because items were added/removed while the detail page was open).
- The **My Rating** page shows a one-paragraph summary of the bundled 10-point rating rubric
  (`Resources/rating-guide.md`, embedded) with an "Open the full rubric" button →
  `RatingGuideWindow` (a resizable, scrollable window; `IRatingGuideService`, `Utilities/MarkdownFlow`
  renders the Markdown to a `FlowDocument`).
- **Rating questionnaire**: a "📋 Questionnaire" button next to the rating box on the detail
  page opens `RatingCalculatorWindow` — pick five facet scores 0–10 (ComboBoxes), tick two
  bonuses; final = min(sum ÷ 5 + bonus, 10.0); "Assign rating" writes it back. The window also
  links to the full rubric. `IRatingCalculatorService` launcher, `RatingCalculatorViewModel`.

### Resilience — *requested*
- **Single instance.** `SingleInstanceGuard` (named mutex + event): a second launch signals the
  running instance to come to the front, then exits. No more stacked processes fighting over the
  SQLite file. (Skipped under `ANIVAULT_SMOKE`.)
- The dispatcher exception handler now rate-limits its "kept running" dialog (once / 5 s) and,
  after 5 unhandled UI exceptions within 2 minutes, offers a clean **restart**.

### Tags & search (Phase 6) — *requested*
- `TagService`: create / rename / delete / delete-unused, case-insensitive de-dup, assign to media.
- Tag editor component (`TagPickerViewModel`) in the media editor; clickable tag chips on the detail page.
- **Tags page**: every tag with usage count; rename, delete, remove unused, open as a filtered view.
  The "new tag" box was a nearly-invisible sliver (a `*`-width column inside an
  `HorizontalAlignment="Left"` Grid collapses to ~0 width — a WPF star-sizing gotcha); it's now a
  full-height 🏷-prefixed input with a visible watermark.
- `MediaQueryService` + `MediaFilter` / `MediaSortOption`: one place translates combined filters
  (type, text incl. tag names, status, year, season, **month**, favorite, liked, min rating, tags
  any/all) + sort (title, my rating, broadcast/added/updated/completed date, episode count, asc/desc).
- Shared `FilterPanel` control on every browse surface. The Month box is an editable combo:
  quarterly-premiere presets (1/4/7/10) plus free-typed text ("3", "12月", …) — any 1-12 value
  works, not just the four preset months. Backed by `Media.AirMonth` (`int?`, migration
  `AddAirMonth`), settable in the editor and set from a provider's `StartDate` on import/refresh
  (provider-owned, like `AirYear`/`AirSeason`).
- Sidebar wired up: each **status**, **Favorites**, **Liked**, **My Rating** and **Search** are now
  real filtered library views (were placeholders).

### Tags page: pagination + drag-to-reorder — *requested*
- The Tags page now paginates at **20 per page** (same ‹ / › pager pattern as the library and the
  filter panel's tag list). `TagsViewModel` keeps the full `Tags` list plus a windowed
  `VisibleTags` for the current page.
- Every row has a ⠿ drag handle; dragging it to another row (same page or a different one)
  reorders the tag and persists immediately. The order is fully user-controlled — not
  alphabetical — and new tags are always appended at the end. Backed by `Tag.SortOrder`
  (migration `AddTagSortOrder`; existing installs are backfilled in the same alphabetical order
  they already had, so upgrading doesn't visibly reshuffle anything until a tag is actually
  dragged) and `ITagService.ReorderAsync`.
- **Cross-page dragging**: hovering a dragged tag over the ‹ / › pager button for ~0.6s turns the
  page without ending the drag (OLE drag-drop still pumps window messages, so a `DispatcherTimer`
  keeps ticking during the drag), so a tag can be dragged from page 2 onto page 1 and back.
  `TagsView.xaml.cs` implements this with the standard WPF click-vs-drag threshold pattern
  (`PreviewMouseLeftButtonDown`/`PreviewMouseMove` + `DragDrop.DoDragDrop`), so the row's own
  Open/Rename/Delete buttons remain clickable.
- The same order is used everywhere tags are listed — `FilterPanelViewModel` (the library's tag
  filter chips) and `TagPickerViewModel` (the editor's tag suggestions) both read
  `ITagService.GetAllWithUsageAsync()`, which now orders by `SortOrder` — so arranging tags on the
  Tags page is immediately reflected in the library filter panel, with no separate wiring needed.
- **Drag scrolling + continuous page-flip** — *requested* (two rough edges found while actually
  dragging tags): (1) hovering a dragged tag over ‹ / › used to flip exactly one page and then
  stop — now `TagsView`'s pager-hover `DispatcherTimer` keeps ticking (an initial 650ms delay,
  then every 350ms) instead of stopping itself after the first tick, so holding position over ›
  walks all the way to the last page. (2) the mouse wheel doesn't raise normal routed events
  during an OLE drag (`DragDrop.DoDragDrop` captures input for its own modal loop — a genuine WPF
  limitation, not a bug in this app's code), so scrolling the tag list while holding a tag near
  the top/bottom edge needed its own mechanism: `TagListScrollViewer`'s `PreviewDragOver` nudges
  `ScrollToVerticalOffset` on a timer whenever the drag is within 44px of the top or bottom, the
  same "auto-scroll near the edge" pattern Explorer uses for drag-and-drop lists.

### Online metadata search — discoverability
- The library header "🌐 Search online" button is now always shown on the Anime / Movies /
  TV Series pages (it was hidden entirely until `network.onlineSearchEnabled` was on, so users
  couldn't find it). If online search is off, pressing it asks to turn it on first (one Yes),
  then continues — still no network until the user explicitly enables it *and* runs a search.

### Online search: multi-select + batch import — *requested*
- `OnlineSearchWindow`'s results list is now `SelectionMode="Extended"` (`ListBoxItem.IsSelected`
  two-way bound to a per-row `OnlineResultViewModel.IsSelected`, the same pattern already used by
  `TagFilterOption`), so Ctrl/Shift-click selects several rows without disturbing the existing
  layout — a hint line above the list explains the gesture, everything else in the window
  (search bar, provider picker, preview pane, checkboxes, footer) is unchanged.
- With 2+ rows selected, **Add to Library** relabels itself ("Add *n* to Library") and imports
  every selected result in one pass: fetch details → duplicate-check → import, one row at a time.
  A possible duplicate is **skipped silently** (prompting per-row would defeat a batch add) and
  counted; a closing summary dialog reports added / skipped / failed. The window only closes if
  at least one item was actually imported. The existing single-result flow (duplicate prompt,
  open-existing / add-anyway / cancel) is untouched when 0–1 rows are selected.
- Fixed a `ComboBox` bug surfaced while testing this: `ProviderChoice` (a record) was leaking its
  auto-generated `ToString()` ("ProviderChoice { Source = ... }") into the closed selection box —
  same class of bug as `FilterChoice<T>`, same fix (`override ToString() => DisplayName`).
- "同时下载背景图" (download backdrop) now defaults to **checked**, matching the poster-download
  checkbox, instead of always starting unchecked.
- `OnlineSearchViewModelTests`: selection-count/button-label updates, `CanExecute` with multiple
  rows selected and no loaded preview, batch import counting (imported/skipped-duplicate/failed),
  window-stays-open when nothing imports, and the `ProviderChoice.ToString()` fix.

### Metadata providers (Phase 10) — *done*
- `Metadata/IMetadataProvider` + isolated providers, **user-selectable in Settings**:
  - **Bangumi** (default) — anime & live-action, Chinese titles, no key; may need a VPN in mainland China.
  - **AniList** — anime, no key; often works without a VPN but the API is sometimes down.
  - **Jikan (MyAnimeList)** — anime, no key; MAL data, English/Japanese titles, usually no VPN needed.
  - **Kitsu** — anime, no key; English/romaji titles (uses JSON:API).
  - **TMDB** — movies & TV; needs a free API key (entered in Settings, stored DPAPI-encrypted).
  - **Custom** — one user-defined REST provider. "Edit custom provider…" in Settings takes a
    search URL with `{query}`, an optional details URL with `{id}`, an optional API-key header
    (key stored DPAPI-encrypted), and dotted JSON field paths (`data.results[0].title`).
    Config JSON lives in `SettingKeys.CustomProvider`; `CustomProviderStore` loads it at startup.
    `JsonPath` is the tiny path selector; `IMetadataProvider.IsConfigured` (default `true`)
    keeps an un-set-up custom provider out of the "ready" set.
- `MetadataService`: picks the active provider, isolates API keys, and **refuses every network
  call unless "online metadata search" is enabled** in Settings.
- `ProviderHttp`: one configured `HttpClient` (20s timeout, cancellation), friendly errors for
  offline / rate-limit / refused.
- Online workflow (`OnlineSearchWindow`): "🌐 Search online" on each library → pick provider →
  query → results → preview → **Add to Library** (with duplicate detection: open existing / add
  anyway / cancel). Optional poster+backdrop download, gated by the separate Settings switch.
- Detail page **"↻ Refresh metadata"**: re-fetches provider-owned fields only; rating, tags,
  notes, favorite/liked, status and watched episodes are never touched (spec §60).
- `SecureSettingsService` (DPAPI) for API keys; `ImageDownloadService` (size-capped, image-only).
- **No automatic or background network access anywhere** — verified: a full page tour on launch
  makes zero HTTP requests.
- Season derivation refined: Winter = Dec–Feb, Spring = Mar–May, Summer = Jun–Aug, Fall = Sep–Nov
  (so a late-September premiere is Fall); December rolls into the next year's Winter.

### Startup robustness — *fixed*
- First run on a machine with no config used to crash ("could not start"): resolving
  `FirstRunViewModel` forced the EF `DbContextOptions` to build, which read the not-yet-set
  data path. Replaced `AddDbContextFactory` with `RuntimeDbContextFactory` that reads the
  path lazily on the first `CreateDbContext()`.
- Fatal startup errors now write `AniVault-startup-error.txt` (next to the exe, else `%TEMP%`)
  so a pre-data-folder crash is diagnosable.
- The smoke test now performs a **genuine first run** (no pre-seeded config).

### Themes — *done*
- `Resources/Themes/{Dark,Light}Theme.xaml` — same key set, swapped at runtime by `ThemeService`.
- Settings → Appearance → Theme (Dark / Light); choice persisted, applied on startup.
- Every View/Control uses `DynamicResource Brush.*`, so the swap is instant with no restart.
- Retemplated `ComboBox` / `ComboBoxItem` and `DatePickerTextBox` / `Calendar` / `CalendarItem` /
  `CalendarDayButton` / `CalendarButton` (`Resources/Styles/Controls.xaml`): themed popup /
  drop-down (`Brush.Surface`), readable text, hover / selected states — the stock templates
  rendered near-invisible text (and a hard-coded dark-grey day-of-week header) on the dark surface.
- Fixed a first-run crash ("Something went wrong, but AniVault will keep running"): the shell's
  `PageHost` page-transition used a `Binding.TargetUpdated` `ControlTemplate` trigger whose
  `Storyboard.TargetName` failed to resolve during the first layout pass
  (`'P' name cannot be found in the name scope`). The fade/lift is now driven from
  `MainWindow.OnPageChanged` code-behind (animating the `ContentControl` by reference).
- The smoke test now also load-and-closes the Add-media editor, Online-search, First-run and a
  bare themed `Calendar` (in all three display modes) — the page tour never opened these.

### Localization (English / 中文) — *done*
- `LocalizationService` + `Resources/Strings/{en,zh}.json` (embedded, ~305 keys each, identical
  key sets, `{0}`-style placeholders). `en` is the fallback for any missing key.
- XAML uses the `{loc:Loc Key}` markup extension (binds to an `INotifyPropertyChanged` indexer);
  C# uses `_loc.Text(key)` / `_loc.Format(key, args)` or the non-DI `LocalizationService.Instance`.
- Settings → Appearance → Language (English / 中文); persisted (`language` setting), applied on
  startup. Switching re-raises the string indexer and fires `LanguageChanged`, so open pages and
  the sidebar update live with no restart; transient VMs rebuild on navigation.
- `EnumDisplay` resolves `WatchStatus` / `MediaType` / `AnimeSeason` / `MediaSortField` labels
  through the string table.
- Smoke test re-visits every page in Chinese, then restores the previous language.

### UI polish (Phase 9) — *done*
- Page transitions: content fades + rises when navigating (`PageHost` style).
- Slim dark scrollbars; sidebar selected item gets a left accent bar.
- Thin indeterminate busy bar at the top of the content area, bound to the page's `IsBusy`.
- `MediaCard` lifts slightly on hover; `RatingStars` control (five stars + exact number).
- Detail page: status badge + star rating under the title; Favorite/Liked/**🏠 Show on Home** are
  stateful toggle buttons; **Esc** goes back.
- Home page rebuilt with horizontally-scrolling rows (`MediaRow` control), in this order:
  **Continue watching → Highest rated → Recently added**; uses the shared `EmptyState`.
  Each row caps at 20 cards. `Media.ShowOnHome` (personal data, default true, never touched by a
  metadata refresh) lets the user exclude one item from every row via the detail-page toggle;
  `MediaFilter.ShowOnHome` / `GetRecentlyAddedAsync` enforce it.
- `MediaRow` fixes: the inner horizontal `ScrollViewer` used to swallow the page's vertical mouse
  wheel whenever the cursor was over a row (a classic nested-`ScrollViewer` bug — scrolling would
  "randomly" stop working depending on mouse position); it now forwards every wheel tick to its
  parent instead. Its `MediaCard.OpenCommand` binding used `ElementName` from inside the row's own
  `DataTemplate`, which — unlike every other `MediaCard` host in the app — didn't reliably resolve;
  switched to the same `RelativeSource AncestorType` pattern `LibraryView`/`SeasonsView` use, so
  clicking a Home card now opens its detail page.
- Multi-collection `Include` queries switched to split queries (removes the EF perf warning).

### Artwork (Phase 8) — *done*
- `ArtworkService` owns all local image files: import poster/backdrop into `<data>/<Type>/<id>/`,
  swap file extensions cleanly, delete on clear or media-delete.
- On-disk poster **thumbnails** in `<data>/Cache/thumbnails/poster-<id>.jpg` (regenerated if stale);
  grid cards load the thumbnail, the detail page loads the full poster (500px) and backdrop (1280px).
- `ImageLoading` gained a bounded in-memory decode cache (160 entries, LRU) so re-visiting a page
  doesn't re-read files; decoding happens on a background thread.
- Editor: side-by-side poster + backdrop pickers with live preview.
- Detail page: backdrop shown as a gradient-scrimmed banner when present.
- Missing / corrupt / unsupported images fail gracefully ("No poster", warning on bad type).
- `MediaCardFactory` centralises card creation across Home / library / seasons pages.
- **Compress oversized artwork (manual, opt-in only)** — *requested* (perf): investigating a
  reported ~0.5s pause on some detail pages found the real original artwork (e.g. one real
  Bangumi "large" cover was 2898×4096, over 1 MB) being re-read/re-decoded from disk unshrunk
  every time, though nothing in the app ever displays a poster wider than ~500px or a backdrop
  wider than ~1280px. An earlier pass auto-capped every import to 900px/1600px, but the user
  asked for downloaded/imported artwork to always keep its original resolution — compression must
  only ever happen when they explicitly open the tool and pick which files. `ArtworkService`
  import (`SetPosterAsync`/`SetBackdropAsync`) now **never** shrinks anything; the cap logic moved
  entirely into two explicit, opt-in operations: `FindOversizedArtworkAsync` (read-only scan for
  anything wider than the display cap) and `CompressArtworkAsync(selection)` (re-encodes exactly
  the given poster/backdrop selections, in place, only replacing a file when the result is
  verifiably smaller). Settings → Data folder → **"Compress oversized artwork"** opens
  `CompressArtworkWindow`/`CompressArtworkViewModel` — a checklist of every oversized item (title,
  poster/backdrop, current width, file size), pre-checked but freely toggleable, with Select
  all/none and a "Compress selected (N)" button; nothing on disk changes just from opening it.
- **Category-switch artwork relocation** — *fixed*: a side effect found while investigating the
  above — the editor's category override (Milestone: editor category field) changed
  `Media.MediaType` but left the poster/backdrop files sitting in the *old* type's asset folder
  (e.g. `TV/52/poster.jpg` for an item now typed `Movie`). Reads still worked (the stored path is
  used directly, not re-derived from the type), but `DeleteAllArtworkAsync` computes the folder
  *from the current type*, so those files would silently become impossible to clean up on delete.
  `IArtworkService.RelocateArtworkAsync` now moves the asset folder and rewrites the stored paths;
  `MediaEditorViewModel.Save()` calls it whenever an existing item's category actually changes.
- **"Entering 番剧 pauses but 电影/剧集 don't" — root cause found, redundant reload fixed**: the
  new render-complete log (`DispatcherPriority.Render` continuation, added while chasing this)
  gave the real numbers: `Rendered 47 card(s) for '番剧库'` consistently cost **150–270ms**
  against `~20–45ms` for a 5-card Movies/TV page — proportional to card count, confirming the
  non-virtualized `WrapPanel`'s layout/render pass genuinely is the cost, not something the
  earlier "Built N card(s)" (container-creation-only) number could see. The log also showed
  **every single library navigation rendering the page twice** — `Built`/`Rendered` appearing in
  pairs a consistent ~200–275ms apart. Root cause: `LibraryViewModel.Configure()` (and the
  tag-preset branch in `LoadAsync()`) called `Filters.EndUpdate()`, which unconditionally fires
  `FilterPanelViewModel.Changed` → `LibraryViewModel`'s subscription schedules a **debounced
  200ms** reload — but `LoadAsync()` (always called immediately after `Configure()` by
  `NavigationService.Resolve`/`SetCurrent`, confirmed for every navigation path including
  `GoBack`) already does its own full, immediate reload right after, making the debounced one
  entirely redundant — so every navigation paid the ~150–270ms render cost **twice**, roughly
  doubling the reported pause. Fixed by adding `FilterPanelViewModel.EndUpdateSilently()` (resumes
  updates without firing `Changed`, for a caller — both sites in `LibraryViewModel` qualify — that
  is about to reload explicitly right after anyway) and switching both call sites to it. Verified
  in the smoke-test log: each library page now shows exactly one
  `Loaded filter options` → `Built` → `Rendered` triple instead of two. The user confirmed this
  cut the felt pause noticeably but it was still perceptible for a still-unpaginated 47-item
  library — so `LibraryViewModel.PageSize` was lowered **60 → 35** (the user's choice, after
  seeing the measured ~20–45ms-for-5-cards vs ~150–270ms-for-47-cards numbers): bounds the
  per-page render cost for any library size, and a 47-item Anime library now pages into two (35 +
  12) instead of rendering all 47 at once. A hand-written virtualizing wrap panel (WPF ships none
  built in) remains the fuller fix if 35 cards is still noticeable, but can't be verified visually
  from here, so it isn't attempted without a clearer signal that pagination alone isn't enough.

### Anime seasons (Phase 7) — *done*
- `SeasonsViewModel` + `SeasonsView`: left year list, four season tabs with per-year counts,
  poster grid for the selected `2026 Summer`-style broadcast season.
- `SeasonHelper` maps months → Winter/Spring/Summer/Fall; the page opens on the current season.
- `MediaQueryService.GetAnimeSeasonBucketsAsync` powers the year/season counts.
- "📅 Browse by season" button on the Anime library header.

### Componentization
- `Controls/`: `MediaCard`, `MediaRow`, `StatusBadge`, `RatingBadge`, `RatingStars`, `EmptyState`, `TagChip`, `FilterPanel`.
- `Utilities/ImageLoading` shared by card + detail poster loading.
- Child ViewModels (`BackupExportViewModel`, `FilterPanelViewModel`, `TagPickerViewModel`).
- `LibraryViewModel` is preset-driven (`LibraryPreset`) — one class backs libraries, status views,
  Favorites, Liked, by-rating, Search and tag views.
- `ANIVAULT_SMOKE=1` visits every page on launch then exits (CI smoke test); WPF binding errors
  are forwarded to the log.
- Conventions in `docs/ARCHITECTURE.md`.

### Composition-root modularization — *requested*
`App.xaml.cs`'s DI registration had grown into one 85-line flat method, and startup, the
`ANIVAULT_SMOKE` test harness, and global exception handling were all tangled together in one
520-line file. Split, pure code motion, no behaviour change:
- `Composition/ServiceCollectionExtensions.cs`: `AddCoreInfrastructure` / `AddDatabase` /
  `AddDomainServices` / `AddMetadataServices` / `AddFeatureServices` / `AddViewModels` — one
  extension method per subsystem. `BuildServiceProvider` is now ~15 lines calling each.
- `App.Smoke.cs` (partial `App`): the `ANIVAULT_SMOKE` page tour + modal-window smoke checks.
- `App.CrashHandling.cs` (partial `App`): global exception handlers, the rate-limited crash
  dialog / restart offer, single-instance activation, the binding-error listener.
- `App.xaml.cs` itself is now ~230 lines: just `OnStartup` / `StartAsync` / `ShowFirstRun` /
  `BuildServiceProvider` / `OnExit`.

The intent (the user asked for this explicitly, with a future **online-watching** feature in
mind): adding a new self-contained subsystem is now "one folder + one `Add<X>Services` method +
one line in `BuildServiceProvider`", not more lines threaded into an already-long method. See
docs/ARCHITECTURE.md → "Adding a pluggable subsystem" for the pattern and for what a future
network-touching feature would specifically need to respect (its own settings switch, its own
explicit button, never automatic — same rule `Metadata/` already follows).

### 1.9.0 — browsing polish, old-backup guarantee, dead-code sweep — *requested*
- **Poster-card hover flicker fixed.** The card lifted itself 3px on hover, which moved the
  card's own bottom edge out from under a pointer resting near a bottom corner → MouseLeave →
  drop back → MouseEnter → … `MediaCard` is now a static transparent hit target (never moves)
  wrapping an inner `CardBody` that takes the lift; the border highlight keys off the
  UserControl's `IsMouseOver` instead of the Button's.
- **Tooltips are themed.** The app-wide implicit `TextBlock` style (light text) leaked into the
  stock light-yellow tooltip → near-invisible white-on-white titles. `Controls.xaml` now has an
  implicit `ToolTip` style (`Brush.SurfaceAlt` / `Brush.TextPrimary` / `Brush.Border`, wraps at
  420px), so every tooltip follows the light/dark theme.
- **Collapsible filter panel.** A "▲ Hide filters / ▼ Show filters" button sits bottom-left of the
  panel in an always-visible footer row (it is never hidden itself). Collapsing only hides the
  inputs — the filters stay applied, and a "Filters are still applied" hint shows next to the
  button when any are active. The choice is one app-wide setting (`ui.filterPanelCollapsed`), so
  it survives page changes and restarts.
- **Hideable episode list.** The detail page's Episodes header has a "Hide list / Show list"
  toggle; the choice is stored per title in the new `Media.EpisodeListHidden` column (migration
  `AddEpisodeListHidden`, default false). It is personal data: provider refresh never touches it,
  and toggling it does not bump `UpdatedAt` (it must not reshuffle "recently updated" sorting).
  The watched-progress label stays visible while the list is hidden.
- **Poster skeleton.** `MediaCardViewModel.IsPosterLoading` drives a pulsing placeholder on the
  poster area only (opacity animation, 30fps, stopped the moment the image lands, then a 180ms
  fade-in). A poster already in the in-memory image cache completes synchronously, so revisiting
  a page shows no skeleton at all; a title without a poster goes straight to "No poster".
- **Old backups keep working.** `BackupServiceTests` now builds a database at the 1.8.0 schema
  with raw SQL, zips it as a backup, restores it and runs the startup migration — every personal
  field, episode, tag and artwork file survives and `EpisodeListHidden` defaults to false. The
  same path was also run once against a real 1.8.0 backup (482 titles / 489 tags / 190 episodes /
  482 poster files: all present after restore + migrate). Backups are whole-database copies and
  `DatabaseInitializer` migrates on every start, so any older backup is upgraded on first launch.
- **Dead-code sweep** (cross-checked with a reference scan and an IDE0051/52/59/60 analyzer pass,
  which came back clean afterwards): removed the never-navigated `PlaceholderViewModel` /
  `PlaceholderView`; `IMediaService.GetLibraryAsync` (superseded by `MediaQueryService`; only its
  own two tests called it); the temporary `Loaded filter options` / `Built` / `Rendered` /
  `Regenerated thumbnail` timing logs left from the 1.6.x perf investigation (which also removes
  the `Dispatcher` reference from `LibraryViewModel`); five unused `MediaCardViewModel` members;
  `EmptyCollectionToVisibilityConverter`; `MediaFilter.HasAnyCondition`;
  `BackupExportViewModel.DefaultBackupFolder`; `SettingKeys.SchemaNote`; eight unreferenced string
  keys. Also fixed along the way: the API-key status line in Settings and the card's Edit/Delete
  quick buttons were hard-coded English (now localized), and the editor / online-search image
  bindings no longer log an `ImageSourceConverter` warning for a missing image — the smoke log is
  now completely warning-free.
- Redundant explicit `using System…;` lines (implicit usings are on) were deliberately left: they
  are the file convention everywhere and cost nothing at runtime.

### 1.9.1 — taskbar icon for the portable build, uninstaller-free installer — *requested*
- **Taskbar icon.** Reported: the unzipped portable exe showed a generic icon on the taskbar,
  the installed copy showed the right one — same exe. Measured on the user's machine: the
  Windows 11 taskbar does not use a window's own icon unless the process has an explicit
  AppUserModelID; it resolves the icon from the shortcut that launched the app, or else from the
  shell icon cache for the exe path (a window given AniVault's icon inside `powershell.exe` still
  showed the PowerShell icon; with an explicit id it showed AniVault's). So the installed copy
  was fine because of its shortcut, and the portable copy depended on whatever the icon cache
  held for that path. `App.TaskbarIdentity.cs` now sets the AppUserModelID `AniVault.AniVault`
  before any window exists and gives every window its icon from an assembly resource, so the
  taskbar icon no longer depends on the launch method or the icon cache. The installer's
  shortcuts carry the same id (otherwise a pinned shortcut and the running window would be two
  separate taskbar buttons). Before/after check: launched through a shortcut that deliberately
  carries a wrong (star) icon, 1.9.0 shows the star on the taskbar and 1.9.1 shows AniVault's
  icon. The user's exact generic-icon state could not be reproduced from a fresh extraction, so
  the fix is verified as a mechanism rather than against their folder.
- **Installer without an uninstaller** (the user's choice: the install folder should look like
  the ZIP). `Uninstallable=no`: no `unins000.*`, no "Installed apps" entry, no uninstall shortcut;
  the folder holds `AniVault.exe` + `README.txt` (plus the `anivault.config.json` pointer the app
  writes on first run). `README.txt` is now one shared file for ZIP and installer and explains
  removal: delete the folder and shortcuts; the data folder is never deleted automatically.
  Upgrading over a pre-1.9.1 install removes the old uninstaller files, its Start-menu shortcut
  and its registry entry (checked with a renamed test build installed silently into a scratch
  folder seeded with stand-in `unins000.*` files and a stand-in registry key).

### 1.9.2 — centred layouts — *requested*
- **Settings**: the 720px card column was pinned to the left edge; it is now centred in a wide
  window (`MaxWidth` with the default Stretch alignment).
- **Poster grids** (`LibraryView` — every library / status / favourites / search page — and
  `SeasonsView`): the `WrapPanel` was left-aligned, so whatever width the fixed-size cards could
  not fill piled up as a gap on the right. The panel is now `HorizontalAlignment="Center"` with
  symmetric card margins (`7,0,7,14`), so that gap is split evenly; a page with a single short
  row (e.g. 5 movies) is centred as a whole, and a short last row stays left-aligned under the
  full rows above it.
- **"No poster" text no longer shows through a poster that is fading in** (found in the
  verification screenshots; introduced with the 1.9.0 skeleton): it is now shown only when the
  card is not loading *and* has no image.
- Verified from `PrintWindow` screenshots of the Debug build during the smoke tour, on a copy of
  a real 482-title library at 2400x1400: Settings, Movies (5 cards), Liked (14 cards), Seasons.

### 2.0.0 — whole-row pages, no leftovers in the temp folder — *requested*
- **Pages always end on a full row.** The page size was a fixed 35, which is only a whole number
  of rows at 7 (or 5) cards per row; at any other window width the page ended in a short row
  with a gap. The page size is now the largest whole number of rows within 35 for the current
  row width — 7 per row → 35, 6 → 30, 5 → 35, 4 → 32, 3 → 33 (`LibraryLayout.PageSizeFor`); 35
  stays the upper bound, so the per-page render cost is unchanged.
  - `LibraryView` code-behind measures the card area, fixes the grid at a whole number of
    186px columns (`CardGrid.MaxWidth`) and reports the count via `LibraryViewModel.SetColumns`.
    The vertical scrollbar's width is always reserved, so the scrollbar appearing or
    disappearing can never change the column count (which would change the page, which could
    toggle the scrollbar again).
  - Resizing keeps the user's place: the page number is recomputed so the card that was first
    on screen is still on the page shown.
  - `LibraryLayout` is one shared instance, so a newly opened library page starts with the row
    width the last one measured and loads the right page size straight away — navigation still
    renders a page once, not twice (the 1.6.0 fix is preserved).
  - Verified on a copy of a real 472-anime library through UI Automation + window captures:
    6 per row → "page 1 / 16" and a full last row of 30; 4 per row → "1 / 15" and a full last
    row of 32; 7 per row → "1 / 14".
- **No leftovers in `%TEMP%`.** The single-file exe makes the .NET host unpack its native
  libraries into `%TEMP%\.net\AniVault\<build id>\` once per build and never remove them, so
  every update left the previous build's copy behind (the only thing AniVault left on the system
  drive outside its own folders; it writes nothing to the registry). On a normal start the app
  now deletes the folders of other builds in the background (`ExtractionCacheCleaner`, called
  from `App.StartAsync`): only when it is itself running from such a folder, never the folder it
  is using, and a folder another running copy has libraries loaded from is left whole (rename
  first — which fails as a unit while any file inside is open — then delete). Skipped under
  `ANIVAULT_SMOKE`, which bypasses the single-instance guard.
- **Settings shows where that folder is.** The running build's own folder (about 10 MB) is the
  one thing the app cannot delete for the user, so the Data folder card now has a "Temporary
  runtime files" section: what the folder is, that older copies are cleaned automatically, that
  it holds no library data, its path, and an "Open temp folder" button
  (`ExtractionCacheCleaner.GetCacheRoot`). With the data folder and the config path already
  listed on that card, every place AniVault leaves files is now visible from Settings.
- Final review before release: analyzer pass (unused members / values / parameters) clean, string
  tables in parity with no unreferenced or missing keys, no hard-coded colours in views.
  `ProviderHttp.SendAsync` now disposes the request it is handed.

### 2.1.0 — tag search, rating tiers, rewatching, "rating to update" — *requested*
- **Tag search** (Tags page): a search box under the create box filters the list by name as you
  type (case-insensitive, substring), pages the matches, shows "N matching tag(s)" / "No tag
  matches …", and clears with ✕ or Esc. Drag-to-reorder keeps working on a filtered page: a drop
  moves the tag next to its target in the full order (`TagsViewModel.Matching`).
- **Rating tiers** (the user's scale): 10 神作 · ≥9 佳作 · ≥8 优秀 · ≥7 良好 · ≥6 合格 · ≥5 一般 ·
  ≥3 较差 · below 3 烂作 (`RatingTier` + `Utilities/RatingTiers`). Derived from `MyRating`, never
  stored. The score is rounded to one decimal first — exactly as it is displayed — so a card that
  reads "★ 9.0" is never labelled with the tier below (8.96 → 佳作). 0 / unrated has no tier.
  Shown on the card rating badge ("★ 10.0 神作"), next to the stars on the detail page, under the
  rating field in the editor, and in the Markdown export ("★9.5 佳作").
- **二刷中 (Rewatching)** is a new watch status (`WatchStatus.Rewatching = 5`, appended so stored
  values never shift; stored as an int, so no migration). It has its own sidebar page, purple
  status colour in both themes, filter/dropdown entry, export group and summary column, and
  appears in Home's "Continue watching" next to Watching. Switching to it keeps `CompletedAt`.
  The "all episodes watched — mark completed?" suggestion is not shown while rewatching (the
  episodes are usually still ticked from the first watch). UI order everywhere:
  `WatchStatusOrder.All` (计划观看 · 观看中 · 已看完 · 二刷中 · 搁置 · 弃番).
- **评分待更新 (rating to update)**: a per-title flag the user sets with a toggle on the detail
  page (only shown once the title is rated); new column `Media.RatingOutdated` (migration
  `AddRatingOutdated`, default false), personal data. A sidebar page under the status section
  lists flagged titles (sorted by rating; the filter panel's Reset cannot widen it). Rating the
  title again clears the flag automatically — the detail rating box, the questionnaire (even when
  it lands on the same score) or a changed score saved from the editor; saving the editor with
  the same score keeps it. Toggling it does not bump `UpdatedAt`.
- **Filter panel — tag search + tier filter** (every browse page): a small search box in the tag
  row narrows the chips (and their pages) by bare tag name; it is not a filter itself — typing
  never changes `BuildFilter`, tags already picked stay picked while hidden, and Reset clears it.
  A new 评级 dropdown keeps only titles in one tier (`MediaFilter.Tier`): a coarse score range in
  SQL, then the exact `RatingTiers.For` rule, so the filter can never disagree with a card's label.
  The search box is now a shared `Controls/SearchBox` (🔍, placeholder, ✕ / Esc) used by the
  Tags page and the filter panel.
- Empty-state fix: on pages that cannot add a title (status pages, favourites, the new list…)
  the empty state no longer shows a "+ Add" button that did nothing (`EmptyActionText`).
- Backups: `BackupServiceTests` now restores-and-upgrades from both earlier schemas (1.8.0 and
  1.9.0–2.0.0). Also checked on a copy of the user's real 2.0.0 backup (512 titles / 504 tags):
  migrated on first start, counts match the manifest, hidden episode lists kept.
- Verified end to end through UI Automation on that copy: tag search + no-match message (Tags page and
  filter panel), tier badges, the 神作 / 佳作 filters (12 / 18 titles, matching the database), flagging a rating from the detail page → it shows in 评分待更新, switching to 二刷中 →
  it shows on its page and in Continue watching, smoke log warning-free.

## Verified
- `dotnet build AniVault.slnx -c Release` — 0 warnings, 0 errors.
- `dotnet test AniVault.slnx` — 189 passing (schema/migrations, cascade delete, unique
  constraints, media CRUD, editor category override + save + Anime-field clearing on switch +
  artwork relocation on category switch, `ShowOnHome` default/persist/recently-added-exclusion, episode
  sync/watched/rating clamp/completed-stamp, backup round-trip + progress reporting +
  stale-tmp cleanup + restore-and-upgrade of a previous-schema backup, filter-panel collapse
  persistence, episode-list-hidden persistence, poster-skeleton state,
  Markdown export, combined query filters + sort incl. month + show-on-home, filter-panel choice
  round-trip + month free-text parsing + tag paging + silent-vs-firing bulk update, rating-calculator maths, single-instance
  guard, tag service incl. `SortOrder` ordering + reorder + append-at-end, tags-page pagination +
  drag-reorder across pages + jump-to-page, library pagination + jump-to-page +
  page-preserved-on-filter-vs-resume, season mapping + buckets,
  artwork import always keeps original resolution + oversized-artwork scan/selective-compress +
  folder relocation +
  compress-existing-artwork pass, AniList/Bangumi/Jikan/Kitsu JSON→DTO mapping,
  `JsonPath` selector, custom-provider search/details/api-key + config round-trip,
  metadata import + duplicate detection + refresh-preserves-personal-data, online-search gate,
  encrypted API keys, theme persistence, online-search multi-select + batch import).
- Navigation smoke test: all 16 sidebar pages + a media detail page + a runtime theme swap +
  a full second page tour in Chinese + load-and-close of the editor / online-search / first-run /
  custom-provider / rating-questionnaire / rating-rubric windows and a themed `Calendar`, with
  zero exceptions, zero binding errors, and **zero network requests**.
- Manually verified: a second `AniVault.exe` launch exits in ~1 s and the first stays running.
- Manually verified: a data folder on the previous schema (`InitialCreate` only) upgrades
  cleanly on next launch — only `AddAirMonth` applies, the pre-existing row survives with
  `AirMonth = NULL`, no data loss.
- Manually verified: a data folder on the pre-`ShowOnHome` schema upgrades with the new column
  **defaulted to `1` (true)** for every existing row — an upgrade never silently drops existing
  items off the Home page. (The EF-generated migration defaulted the column to `false`, which
  would have done exactly that; caught and corrected before shipping.)
- Published single-file exe + installed exe: launch offline, migrate, show the dark UI.

## Not implemented yet
- More built-in providers are drop-in (`IMetadataProvider` + one DI line + an `ExternalSource` value).
- The custom provider supports exactly **one** configuration and a fixed set of fields; it has no
  "test" button and no non-JSON response support.
- Localization covers English + 中文; adding a third language is a new `Resources/Strings/<code>.json`
  plus an `AppLanguage` enum value.
- A few OS file-dialog filter captions ("Images (*.jpg…)", "Markdown (*.md)") are still English-only.
- The metadata providers' descriptions in Settings and their network-error messages
  (`MetadataProviderException`) are English-only too.
- Editing a media item's episode count later does not auto-resync the episode list (use the detail-page button).
- Live network tests are not in the automated suite (provider mapping is covered with canned responses).
