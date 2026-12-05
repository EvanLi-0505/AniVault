# AniVault

<img src="src/AniVault/Resources/Icons/anivault-logo.png" alt="AniVault logo" width="96">

[English](#english) · [简体中文](#简体中文)

## English

An offline-first personal anime & media library for Windows. Native WPF (.NET 10),
SQLite storage, no web components, no telemetry. Startup stays offline.

> Version 2.13.0 — full local library (CRUD, episodes with a per-title hideable checklist, ratings
> with a guided questionnaire and automatic tiers, watch statuses incl. rewatching plus a
> "rating to update" list, always-editable category, searchable tags with drag-to-reorder,
> anime seasons, artwork with an explicit opt-in compression tool), paged poster grids that
> always end on a full row with jump-to-page and a dedicated Search page (incl. collapsible tag search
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

Library groups Anime, Movies, and TV Series and shows watch statuses as tabs. Home poster rows
can be dragged horizontally, and the highest-rated carousel adapts to the number of rated titles.

Open **Anime schedule** from Home for weekly airings and upcoming premieres in local time. The
bundled bangumi-data snapshot works offline and can be refreshed when online metadata is enabled.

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
episodes when you open a title. The ↗ next to an episode opens its page at the selected source
when available.

![AniVault streaming the Sintel trailer with sample danmaku and the source panel](docs/images/online-player.jpg)

The native player shows the full duration and a timeline hover preview. Triple-click the
video to toggle fullscreen. Load a local danmaku XML file or enter a public Bilibili episode
CID, and choose a density. The source-network panel offers transfer-rate monitoring and
optional playback precaching for supported video files. Episode downloads can also create a
single season ZIP after every episode is available.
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
pwsh build/publish.ps1          # expanded into dist/, ZIP into the version archive
pwsh build/make-installer.ps1   # Setup.exe into the version archive
```

Local ZIPs and installers are archived in `../AniVault-Backup/V<version>/` beside the
repository. `dist/` keeps the current expanded build. The tag-triggered workflow collects
release packages in its own `dist/` and attaches them to the release.
See [dist/README.md](dist/README.md).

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
The playback screenshot uses the [Sintel trailer](https://studio.blender.org/projects/sintel/),
© Blender Foundation, Creative Commons Attribution.

## 简体中文

面向 Windows 的离线优先个人影视库，用于管理番剧、电影和剧集。采用原生 WPF（.NET 10）和 SQLite，
片库保存在本机。

![AniVault 在线播放《Sintel》预告片，显示弹幕和换源面板](docs/images/online-player.jpg)

### 主要功能

- 按标题、标签、观看状态、评级和播出季度浏览个人片库。
- 记录每集观看进度、收藏和备注。使用评分问卷生成个人评分，也可标记「评分待更新」。
- 主页分别展示「继续观看」和「二刷中」。作品详情里的标题和原名可以选中复制。
- 评分问卷和完整评分标准可以与主窗口并排使用。启动时会显示 AniVault 标志及加载提示。
- 可从 Bangumi、AniList、Jikan、Kitsu、TMDB 或自定义提供方查找作品，支持多选导入和可选的海报下载。
- 支持 ZIP 备份与恢复、Markdown 导出、深浅主题及中英文切换。
- 2.5.0 内置稀饭动漫 Next 和 girigiri。详情页可直接点集数查找并播放，播放器按来源分组显示可切换的线路。
- 2.6.0 可折叠在线观看列表、下载剧集离线观看。单击播放画面可暂停，播放时控制栏会在鼠标静止两秒后隐藏。
- 2.7.0 支持查找前选源、按片源提供的分辨率下载、播放器置顶和锁定。樱花动漫和风车动漫提供逐集网页入口，AGE 和巴哈姆特可在浏览器中打开。
- 2.8.0 增加独立的剧集下载窗口和右下角全屏图标。最小化主窗口时播放器继续播放。新增樱花动漫（yhdm.one）、叽哔、森之屋、番茄、海星和七色番的剧集查找。
- 2.9.0 修复切源时列表闪白，纵向显示来源与线路状态。设置里的「播放源管理」支持查看原地址、换域名、停用和恢复内置来源。
- 2.10.0 支持保存来源预设和在打开详情时自动查找剧集。播放器「换源」显示预设线路和当前可用状态。
- 2.11.0 支持弹幕、进度条悬停预览、三击全屏、可选全集 ZIP、实时接收速率和播放预缓存。新增 2k 动漫、嘀嗒影视，以及手动导入的 Animeko 搜索入口。
- 2.11.1 修复勾选特效报错，区分 HLS 媒体读取速率和实际网络接收速率。
- 2.11.2 修复切换或关闭播放器时 VLC 视频可能另开窗口的问题。稀饭取址接口限流时会提示等待时间，并提供本集网页入口。
- 2.11.3 修复旧线路卡住后无法换源或重新打开剧集的问题。详情页每集旁的 ↗ 可打开当前信源的本集网页。
- 2.11.4 增加备份恢复回滚，修复在线预览可能串条目，收紧 API 凭据和超时处理。查找剧集支持单源查询与按需加载，并记录分阶段播放日志。
- 2.12.0 新增独立搜索页和媒体库观看状态标签，主页海报支持左键拖动，高评分轮播会适配作品数量，并修复主题资源导致的启动错误。
- 2.13.0 新增「新番时间表」与新番预告，带离线排期快照和手动更新。主页轮播扩展至七张海报，支持松手后的惯性滑动，媒体库恢复竖版海报。

### 下载与使用

在 [GitHub Releases](../../releases) 下载，支持 Windows 10/11 x64，无需另装 .NET。

- **便携 ZIP** `AniVault-<版本>-win-x64-portable.zip`，解压后运行 `AniVault.exe`。
- **安装程序** `AniVault-<版本>-Setup.exe`，为当前用户安装并创建开始菜单快捷方式，无需管理员权限。

首次启动时选择数据文件夹，数据库、海报、日志和备份均保存在其中。升级时先关闭 AniVault，
再一起替换程序文件。请把 `libvlc` 文件夹和 LibVLCSharp DLL 与 `AniVault.exe` 放在同一目录，
以便使用内置播放器。如果换了程序位置，在提示时选回原数据文件夹。

在线检索和海报下载默认开启，可在 **设置 → 网络 / 在线访问** 中独立关闭。
只有在使用「在线搜索」或「刷新元数据」等在线功能时，软件才会发出相应请求。

「允许在线观看」默认勾选。作品详情页可自动查找各剧集接口、切换来源，也可添加自己使用的网站。
详见 [在线观看与来源配置](docs/ONLINE_VIEWING.md#在线观看与来源配置)。

移除软件时可删除程序文件夹和安装时创建的快捷方式。在 **设置 → 数据文件夹** 中可以打开数据文件夹
和运行时缓存目录 `%TEMP%\.net\AniVault`，便于定位需要保留或清理的文件。

### 从源码构建

使用 Windows x64 和 .NET 10 SDK。

```powershell
dotnet build AniVault.slnx -c Release
dotnet test AniVault.slnx -c Release
pwsh build/publish.ps1
pwsh build/make-installer.ps1
```

本地打包后，[dist/](dist/README.md) 保留当前解压版，ZIP 和安装包归档到
`../AniVault-Backup/V<版本>/`。安装包构建需要 Inno Setup。模块约定和版本记录分别见
[架构说明](docs/ARCHITECTURE.md) 和 [实施状态](docs/STATUS.md)。

### 许可证

AniVault 采用 [MIT 许可证](LICENSE)。随包 VLC 库的许可见[播放组件声明](licenses/THIRD-PARTY-NOTICES.txt)。
主页截图中的作品海报归各自权利人所有。播放截图使用 [《Sintel》预告片](https://studio.blender.org/projects/sintel/)，版权归 Blender Foundation，采用 CC BY 许可。
