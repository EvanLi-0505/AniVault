# AniVault 3.0.0 release report

[简体中文](RELEASE_3.0.0.zh-CN.md) · [Project README](README.md) · [Historical status and verification](docs/STATUS.md)

AniVault 3.0.0 brings together the changes to the local library, online viewing, offline downloads, and personal records since 2.2.0. The library, ratings, favorites, tags, notes, and viewing progress live in the user-selected local data folder. The library, downloaded episodes, personal reviews, and the bundled anime schedule work offline.

## Comparison baseline and counts

- **The 2.2.0 release baseline** is `caf7ffb`. The GitHub `main` branch was at `209b2dd` when checked, with the full-resolution startup logo patch applied and the app still at 2.2.0.
- The range from `caf7ffb` through the last pre-release change at `3597a30` contains **36 change commits**. By primary purpose, **14 add features, 16 are hotfixes or reliability improvements, and 6 are maintenance**. A commit with multiple kinds of changes is counted once.
- The 3.0.0 version and report add one release commit. Relative to the checked GitHub `main` head, **36 commits are ready to push**. The version in each row is the project version at that commit.

## What changed since 2.2.0

| Area | 2.2.0 | 3.0.0 |
| --- | --- | --- |
| Library and Search | Anime, Movies, and TV Series already supported local filtering through shared lists. | Dedicated Search combines keywords, categories, watch status, ratings, favorites, likes, and collapsible tag filters. Library adds expandable categories, status tabs, sort controls, and an Online Search shortcut. |
| Home and navigation | Watching and Rewatching were separate rows. | Highest Rated leads with an overlapping carousel showing up to seven covers when space and library size allow. Rotation starts every five seconds, resumes after manual motion, and poster rows coast after dragging. Counts and the empty state are centered. Settings stays at the bottom of the sidebar. |
| Online episodes | Details could open the official site and load metadata and artwork. | Independent online viewing setting, built-in and custom sources, confirmation for ambiguous titles, single-source lookup, and episode-level website links. Saved episode pages open from local records. |
| Native playback | Watch status and episode progress were stored locally. | LibVLCSharp playback adds episode and line selection, resume on compatible line changes, volume, speed, subtitles, fullscreen, always on top, control lock, synchronized danmaku, and live rate statistics. |
| Downloads and precache | ZIP files backed up the library. | A dedicated episode download window offers quality choice, progress, cancellation, offline playback, and an optional ZIP after all episodes finish. Playback offers a size-bounded temporary precache. |
| Anime schedule | Seasons already browsed local anime entries. | Weekly schedule and premiere views show weekday, date, and time in the Windows local time zone. The bundled bangumi-data snapshot works offline. Online refresh starts from the user action. |
| Personal reviews | Rating, questionnaire, notes, and whole-library Markdown export were available. | My Review adds a separate Markdown editor with live preview and UTF-8 import and export. TXT and Markdown exports include the title, personal rating, favorite and liked states, and review text. |
| Restore and distribution | ZIP backup, portable package, and current-user setup were available. | Restore validates and migrates in staging, applies at startup, and rolls back interrupted swaps. Local packages are archived by version, and GitHub Release builds still generate checksums. |

### Major stability fixes

- VLC stop runs off the UI thread and keeps the embedded window handle attached through teardown. A stalled line can recover on a new video surface while the old hidden session retires. Fixes cover separate VLC output windows, stalled switches, native player row templates, and repeated error dialogs.
- Fixes cover frozen WPF transforms in episode completion effects, missing HLS rate data, timeline tooltip placement, persistent input placeholders, flashes during repeated navigation, and clicking an already-highlighted Library category from Search.
- Online import cancels stale previews and verifies the selected result before import. Staging and folder swaps handle recoverable backup failures. Logs distinguish search, episode lookup, stream resolution, media connection, decoding, and teardown.

## Online APIs and request design

### Network boundaries and sources

| Purpose | Data source and request behavior |
| --- | --- |
| Title metadata | Each action uses the selected provider, Bangumi, AniList GraphQL, Jikan, Kitsu, TMDB, or custom HTTPS JSON. Searches, metadata refresh, and online schedule updates are user-triggered. Artwork downloads have a separate setting. TMDB and optional custom credentials are stored locally using Windows DPAPI. |
| Xifan Anime Next | Uses the publicly used client search and title-detail endpoints to obtain episodes and lines. A temporary media address is requested for a specific episode at playback or during a bounded quality probe. |
| girigiri | Searches the JSON catalog for candidate titles and parses the original detail page for episode URLs. For supported in-app playback, it then reads the selected episode page. |
| Other built-in sources | Compatible website adapters extract episodes and some publicly advertised HTTPS media addresses. Browser-only sources and unsupported lines use their website entry points. |
| Jocy and OmoFun (Anime Republic) | Two new browser shortcuts. Jocy opens the provider’s homepage. OmoFun opens a title search on the verified OmoFun web route. If the site asks for verification, the browser shows its normal flow. Neither shortcut runs automatic matching, episode lookup, or stream resolution inside AniVault. |
| YouTube, custom sources, and subscriptions | An optional Data API key enables playlist lookup for Muse Asia or Ani-One Asia. One search returns at most five playlist candidates. A chosen playlist is read for up to three pages of 50 items. Custom sources use HTTPS websites or episode JSON. Manual import accepts supported web query templates from compatible Animeko subscriptions. |
| Schedule and danmaku | The schedule reads a bundled bangumi-data snapshot with manual refresh and local time display. Danmaku uses a local XML file or public Bilibili XML requested by a user-entered CID. |

### How an episode lookup limits traffic

1. **Choose the source first.** Explicit source selection queries that provider alone. Auto Match checks up to two usable presets in sequence, or up to two enabled queryable sources when there are no usable presets. It stops at the first episode list or result that needs confirmation. In the player, explicitly selecting another source can load it on demand. Xifan and girigiri presets only read saved lists when opening Details.
2. **Read the cache before deciding between title search and detail lookup.** Successful empty results are reused for **45 seconds**. Successful in-memory episode results are typically reused for **5 minutes**. Supported built-ins save confirmed episode-page lists locally for **30 minutes** of reuse, including after restart. A manual title selection takes priority. AniVault also remembers a uniquely matched title ID after episodes load, so refreshing an older list can start at the detail page. A saved title that has no episodes or returns 404 or 410 falls back to title search. Refresh now bypasses cached results and respects provider cooldowns.
3. **Narrow candidates before loading details.** Lookups use the title, Traditional Chinese variants, and saved original titles or aliases. General query generation is capped at four variants. girigiri can discover candidates with a short keyword and then verify the full series name and season. Ambiguous works are presented for confirmation. The ↗ button opens a known HTTPS episode webpage without sending another source API request.
4. **Share equivalent work in flight.** Searches, episode lists, and stream resolution coalesce equivalent active calls under their own keys. One caller can cancel its wait while other callers continue receiving the shared result. The catalog permits up to three source lookups concurrently, with an additional queue and pacing policy per source.

For a source with a verified episode cache, a first exact match normally takes one title search and one detail request. Reopening Details and looking up the same list within 30 minutes can use the local record. After expiry, a remembered title normally needs only one detail refresh. Playback then resolves and opens the selected stream.

### Rate limits, failures, and media traffic

- **Per-source pacing** applies to search, episode lookup, resolution, and bounded quality probes. Xifan and girigiri allow at least **one second** between source requests. girigiri title searches are at least **ten seconds** apart. Waiting for the next title search releases the source gate so eligible detail or play requests can proceed. The shared pacing and title-level episode reuse draw on Animeko’s JSON source design.
- **429 and verification pages.** AniVault honors `Retry-After` as either a delay or HTTP date. A normal 429 without usable guidance defaults to 60 seconds. A known girigiri search-interval notice also starts a cooldown when the response has a successful HTTP status, with a ten-second fallback. A 403 or Cloudflare challenge suppresses automatic access and only permits an explicit retry after the initial cooldown. Batch imports can stop on an access limit while retaining completed entries. Logs show remote responses and locally suppressed requests separately.
- **Timeouts and body limits.** At the catalog level, ordinary episode lookups, list loads, and resolution calls are bounded to nine seconds, with up to 38 seconds for a girigiri title lookup to allow spaced variants. Metadata defaults to 20 seconds through headers and body, and ordinary metadata JSON defaults to 2 MiB. The managed metadata, episode API, and download HTTP clients disable automatic redirects.
- **Media uses a separate path.** Downloads and precache traffic have accounting separate from catalog API calls. Quality detection samples a limited number of candidates and probes at most one Xifan ticket candidate. Temporary precache targets compatible range-enabled MP4, WebM, and MKV, using 2 MiB blocks and a 768 MiB per-episode cap with a 128 MiB free-space reserve. Short-lived stream addresses are resolved at use time. Saved episode pages and title IDs support subsequent lookups.

See the [playback catalog](src/AniVault/Playback/PlaybackCatalog.cs), [request policy](src/AniVault/Metadata/ProviderRequestPolicy.cs), [metadata service](src/AniVault/Metadata/MetadataService.cs), and [online viewing guide](docs/ONLINE_VIEWING.md).

## Complete commit history

| Commit | Version at commit | Type | Main changes |
| --- | --- | --- | --- |
| `209b2dd` | 2.2.0 | Maintenance | Uses the full-resolution logo on the splash screen and updates related imagery and documentation. |
| `5801e53` | 2.3.0 | Feature | Adds online episodes in Details, a source picker, custom HTTPS websites and JSON sources, and optional YouTube Data API lookup. Episodes open in the browser. |
| `62e5f98` | 2.4.0 | Feature | Adds LibVLCSharp playback, episode and line switching, subtitles, speed and position recovery. Bundles VLC with license notices. |
| `6b145e8` | 2.5.0 | Feature | Integrates Xifan Anime Next and girigiri episode lookup and stream resolution. Adds separate episode and grouped source panels. |
| `6e99884` | 2.6.0 | Feature | Adds episode downloads with progress and cancellation, offline playback with online viewing disabled, and auto-hiding controls. |
| `4aa0be8` | 2.6.1 | Fix | Fixes player stacking and minimization, bounds lookup and startup, moves VLC work off the UI thread, and improves subtitle feedback. |
| `afd0e8e` | 2.7.0 | Feature | Exposes sources before lookup, adds manual selection and Sakura and Fengche episode pages, and adds download resolution, pinning, control lock, and playback feedback. |
| `0dc8a93` | 2.8.0 | Feature | Adds a dedicated download window, expands native and browser sources, provides the original episode-page fallback, and makes the player independent of the main window. |
| `a913220` | 2.9.0 | Feature | Adds website and API origin management and source enablement. Fixes source-panel flashes and shows each line’s most recent status. |
| `e21fa02` | 2.10.0 | Feature | Adds opt-in source presets, bounded unique-match lookup from Details, and preset states and links in the player. |
| `ece8694` | 2.11.0 | Feature | Adds synchronized danmaku, ZIP after downloads complete, throughput monitoring, temporary precaching, episode completion effects, more web sources, and limited Animeko subscription import. |
| `03c1e9c` | 2.11.1 | Fix | Fixes episode effects failing on frozen WPF transforms and improves HLS monitoring when VLC byte statistics show zero. |
| `74a5916` | 2.11.2 | Fix | Keeps the embedded HWND attached during VLC stop, bounds Xifan ticket and quality probe calls, honors 429, and fixes timeline preview placement. |
| `70ed088` | 2.11.3 | Fix | Recovers stalled playback on a new embedded video surface while retiring the old session, and adds the episode-page shortcut. |
| `bc443d1` | 2.11.3 | Fix | Validates and migrates backups in staging, applies the folder swap on startup, and rolls back interrupted swaps. |
| `0889853` | 2.11.3 | Fix | Cancels obsolete metadata previews, validates the selected import result, bounds body size and read time, disables automatic API redirects, and adds shared request and cooldown plumbing. |
| `2fc32a8` | 2.11.4 | Fix | Queries a selected provider alone and loads other sources on demand, adds lookup and VLC teardown logs, and distinguishes precache bytes from API requests. |
| `76632bd` | 2.11.4 | Feature | Adds the draggable overlapping Highest Rated carousel with timed rotation, indicators, titles, and ratings. |
| `082e652` | 2.11.4 | Maintenance | Archives ZIP, Setup and previous expanded builds by version, with checks for data paths, running processes, and archive conflicts. |
| `f708e38` | 2.11.4 | Maintenance | Removes checksum files from local archives and retains SHA-256 for GitHub Release builds. |
| `912ade4` | 2.12.0 | Feature | Introduces dedicated Search, collapsible tags, Library categories and status tabs. Centers Home totals, adds poster dragging, and fixes theme resource lookup. |
| `6dfb008` | 2.12.0 | Maintenance | Records portable startup, existing library loading, and setup upgrade verification. |
| `20c8fa5` | 2.13.0 | Feature | Adds the offline-first anime schedule and premiere view. Moves Highest Rated to the top, adds seven-poster layout and drag inertia, and restores portrait Library cards and the Online Search shortcut. |
| `bae7ac8` | 2.13.1 | Fix | Fixes placeholders persisting on focus, centers the empty-library card, and updates Search tag disclosure arrows. |
| `54efbcf` | 2.13.1 | Maintenance | Refreshes the bilingual README and Home screenshot with posters, current features, architecture, and data sources. |
| `a8868f7` | 2.13.2 | Fix | Fixes blank player rows and repeated dialogs caused by row styling, limits concurrent crash prompts, and puts weekdays first in schedule headings. |
| `d017de8` | 2.13.3 | Fix | Requires episode lookup before playback, centers Find episodes, checks automatic sources sequentially, and adds sort and favorite/liked filters to the Library. |
| `3c5f1f8` | 2.13.4 | Fix | Refreshes the active page in place with a spinner, tries Traditional Chinese and original-title aliases, and retries transient restore-staging failures. |
| `29612f8` | 2.13.5 | Fix | Uses short keywords to discover girigiri candidates, matches the full series and season, and adjusts the provider lookup deadline. |
| `4451a2b` | 2.13.6 | Fix | Caches successful empty responses for 45 seconds, persists verified title IDs, falls back to title search when needed, and adds explicit refresh. |
| `50a40fd` | 2.13.7 | Fix | Handles unspaced written season suffixes, numeric seasons, and matching Chinese and English aliases without confusing season one with season two. |
| `4555700` | 2.13.7 | Fix | Fixes navigation from Search when the selected Library category is already highlighted. |
| `b018ba0` | 2.14.0 | Feature | Adds the local My Review window, Markdown preview, UTF-8 import, TXT/MD export, and an independent review column. |
| `edeca58` | 2.14.0 | Maintenance | Pins Settings to the bottom of the sidebar. |
| `b3f80fa` | 2.14.1 | Fix | Persists confirmed episode pages, opens saved episode links before lookup, caps automatic source checks, paces requests, and detects girigiri’s HTML rate-limit notice. |
| `3597a30` | 2.14.1 | Feature | Adds Jocy and OmoFun browser shortcuts and verifies that handing off to the browser sends no provider API requests from the app. |
| `v3.0.0` | 3.0.0 | Release | Updates the product version and adds the cumulative reports in English and Simplified Chinese. The tag identifies this release commit. |

## Verification and upgrade

- The Release build passed with zero warnings and zero errors. All **284** tests passed. The historical 2.2.0 verification recorded **189** tests.
- The upgrade check uses an isolated SQLite library created at the 2.2.0 migration level. It checks the new review column and the preservation of notes, ratings, watch status, favorites, likes, watched episodes, tags, and relative artwork paths.
- The Windows x64 release has a portable build and current-user installer with bundled playback components. Select your existing data folder to continue using your library. You can also restore a ZIP backup from Settings, then restart to apply the staged restore.
- The 3.0.0 build is verified with offline startup and simulated provider responses. Third-party site structure, availability, and quotas remain controlled by each provider. The 429 tests do not establish that a live provider has lifted a limit.
