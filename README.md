<p align="center"><img src="src/AniVault/Resources/Icons/anivault-logo.png" width="104" alt="AniVault 标志"></p>

<h1 align="center">AniVault</h1>

<p align="center">
  离线优先的 Windows 个人影视库，管理番剧、电影和剧集。<br>
  An offline-first Windows library for anime, movies, and TV.
</p>

<p align="center">
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-blue" alt="MIT License"></a>
  <img src="https://img.shields.io/badge/platform-Windows%2010%20%2F%2011-lightgrey" alt="Windows 10 / 11">
  <img src="https://img.shields.io/badge/desktop-WPF%20%2F%20.NET%2010-6957c8" alt="WPF and .NET 10">
  <img src="https://img.shields.io/badge/data-offline--first-teal" alt="Offline-first">
</p>

<p align="center"><a href="#中文">中文</a> · <a href="#english">English</a> · <a href="../../releases">GitHub Releases</a></p>

<p align="center"><img src="docs/images/home.jpg" width="1000" alt="AniVault 主页，显示媒体库统计、七张高评分海报和继续观看列表"></p>

---

## 中文

> **当前版本 3.1.0**。独立设置页新增信源卡片、缓存管理、日志查看和弹幕实时预览。播放器修复进度条点击回弹，并合并快速连点时尚未执行的跳转。3.0.0 的累计变更见 [中文发布报告](RELEASE_3.0.0.zh-CN.md)、[English release report](RELEASE_3.0.0.en.md) 和 [开发进度](docs/STATUS.md)。

### 主要功能

- **管理片库**。按番剧、电影和剧集整理作品，记录观看状态、逐集进度、二刷、个人评分、收藏和备注。评分问卷可生成分数，作品也可标记「评分待更新」。
- **搜索与浏览**。独立搜索页可以组合媒体类型、观看状态、时间、评分和标签。主页展示可拖动的高评分海报轮播、继续观看和二刷列表。
- **在线补全资料**。搜索作品、批量导入、下载海报或刷新元数据。刷新会保留本地评分、备注、标签和观看进度。
- **观看与下载**。详情页可按集查找线路，用内置 VLC 播放、切源、加载弹幕或下载可用剧集。也可以点击集数旁的图标打开来源的本集网页。在线播放取决于来源的当前可用性。 [在线观看与来源配置](docs/ONLINE_VIEWING.md)
- **新番时间表**。查看本周和接下来五周的播出排期，以及未来 90 天已有首播日期的作品。随软件提供离线快照，可手动更新。周期推算和待定时间会明确标注。
- **保存与迁移**。数据保存在自己选定的文件夹。支持 ZIP 备份与恢复、Markdown 导出，以及深浅主题和中英文切换。

### 下载与运行

从 [GitHub Releases](../../releases) 下载 Windows 10 / 11 x64 版本。发布包已捆绑 .NET 运行时。

| 版本 | 用法 |
| --- | --- |
| 便携版 | 解压 ZIP，双击 `AniVault.exe`。内置播放需要同目录下随包提供的 LibVLCSharp DLL 和 `libvlc` 文件夹。 |
| 安装版 | 运行 Setup EXE，为当前用户安装并创建开始菜单快捷方式。 |

首次运行时选择数据文件夹，用来保存数据库、海报、日志和备份。换电脑时可以复制整个数据文件夹，再在新安装中选择它，也可以通过设置里的备份与恢复迁移。元数据搜索、海报下载和在线观看可在设置中分别控制。启动和浏览本地片库可离线使用。开启预设自动查找后，进入详情可加载剧集，稀饭和 girigiri 只读取之前保存的列表。

### 技术架构与实现

| 层 | 实现 |
| --- | --- |
| 界面 | .NET 10 和原生 WPF/XAML。共用控件、主题资源和中英文字符串由界面层维护。 |
| 状态与导航 | CommunityToolkit.Mvvm 将页面状态和命令放在 ViewModel。导航通过 DataTemplate 将 ViewModel 映射到视图。 |
| 持久化 | EF Core 管理 SQLite 和迁移。媒体库使用本地组合筛选和分页，海报路径相对于数据文件夹保存。ZIP 恢复先校验数据库，再应用备份。 |
| 在线功能 | 提供方适配器将检索结果统一为内部模型。集数查找按来源返回候选线路，选中线路后再解析媒体地址。LibVLCSharp 负责原生播放。 |
| 验证与交付 | xUnit 覆盖业务逻辑。WPF 启动检查遍历页面和常用窗口。PowerShell 打包便携版，Inno Setup 构建安装程序。 |

[架构说明](docs/ARCHITECTURE.md) · [开发进度](docs/STATUS.md)

### 在线 API 与数据源

在线弹幕可选接入[弹弹play开放弹幕网络](https://www.dandanplay.com/)，使用用户在本机配置的应用凭证。

| 提供方 | AniVault 如何使用 |
| --- | --- |
| Bangumi v0、AniList GraphQL | 检索番剧资料，按各提供方可用字段导入标题、简介和海报。 [Bangumi API](https://bangumi.github.io/api/) · [AniList 适配器](src/AniVault/Metadata/Providers/AniListProvider.cs) |
| Jikan v4、Kitsu JSON:API | 补充番剧资料检索。Jikan 是 MyAnimeList 的非官方只读接口。 [Jikan API](https://docs.api.jikan.moe/) · [Kitsu API](https://kitsu.docs.apiary.io/) |
| TMDB v3 | 检索电影、剧集及海报，需要用户自己的 API Key。 [TMDB API](https://developer.themoviedb.org/reference/intro/getting-started) |
| 自定义 REST | 在设置中配置一个元数据提供方及其字段映射。 [架构说明](docs/ARCHITECTURE.md) |
| bangumi-data | 从公开 JSON 读取播出排期，随软件附带精简快照。 [数据集与 CC BY 4.0 授权](https://github.com/bangumi-data/bangumi-data) |
| 剧集来源与弹幕 | 来源适配器使用对应站点的接口或网页查找剧集。弹幕可读取本地 XML，也可通过公开的 Bilibili CID 加载。 [来源说明](docs/ONLINE_VIEWING.md) |

### 从源码构建

需要 Windows x64 和 .NET 10 SDK。构建安装包时还需要 Inno Setup。

```powershell
dotnet build AniVault.slnx -c Release
dotnet test AniVault.slnx -c Release
dotnet run --project src/AniVault
pwsh build/publish.ps1
pwsh build/make-installer.ps1
```

本地打包后，[dist/](dist/README.md) 保留当前解压版，ZIP 和 Setup EXE 归档到 `../AniVault-Backup/V<版本>/`。

---

## English

> **Current version 3.1.0**. The dedicated settings page adds source cards, cache management, log browsing, and a live danmaku preview. The player honors timeline clicks and merges pending seeks during rapid clicks. For the cumulative 3.0.0 changes, see the [English release report](RELEASE_3.0.0.en.md), [中文发布报告](RELEASE_3.0.0.zh-CN.md), and [development status](docs/STATUS.md).

### Features

- **Organize your library.** Track anime, movies, and TV with per-episode progress, rewatching, ratings, favorites, and notes. Use the rating questionnaire or mark titles for a later rating.
- **Search and browse.** Combine media type, watch status, dates, ratings, and tags. Drag the poster rows on Home to browse highest-rated titles, continue watching, or find rewatches.
- **Import metadata.** Search online, import several titles at once, and optionally download artwork. Metadata updates preserve personal ratings, notes, tags, and watch progress.
- **Watch and download.** Look up episodes, switch sources, load danmaku, or use the native VLC player. When an episode page is available, open it directly on the source’s website. Playback and downloads depend on source availability. [Online viewing guide](docs/ONLINE_VIEWING.md)
- **Browse the anime schedule.** The bundled snapshot covers the current and next five weeks of airings and shows dated premieres in the next 90 days. A manual refresh updates the snapshot.
- **Keep your data local.** Choose where to store your SQLite library, artwork, logs, and backups. Export to Markdown or restore a ZIP backup. Light and dark themes and English and Chinese are available.

### Download and run

Get a Windows 10 / 11 x64 build from [GitHub Releases](../../releases). Both packages bundle the .NET runtime.

| Edition | How to run |
| --- | --- |
| Portable ZIP | Extract the archive and run `AniVault.exe`. Keep the bundled LibVLCSharp DLLs and `libvlc` folder beside it for playback. |
| Setup EXE | Install for the current user and add a Start menu shortcut. |

Choose a data folder on first launch. To move your library, copy the folder to the new location or use ZIP backup and restore in Settings. Startup and local browsing work offline. Settings control online metadata, artwork downloads, and online viewing. Opening a title can load episodes through its preset. Xifan and girigiri only read previously saved lists in that step.

### Architecture and data sources

Online danmaku can use the [DanDanPlay Open Danmaku Network](https://www.dandanplay.com/) with app credentials configured on this device.

AniVault uses native WPF on .NET 10, CommunityToolkit.Mvvm for page state and commands, and EF Core with SQLite for persistence and migrations. Provider adapters normalize search results. Episode lookups return source lines and resolve the media address when a line is selected. LibVLCSharp handles native playback. ZIP restore validates the SQLite backup before applying it. [Architecture](docs/ARCHITECTURE.md)

Metadata comes from Bangumi v0, AniList GraphQL, Jikan v4, Kitsu JSON:API, TMDB v3, or a configured REST provider. TMDB uses your own API key. The schedule uses a bundled and manually refreshable bangumi-data snapshot. The player can load local XML danmaku or fetch it for a public Bilibili CID. [Metadata adapters](src/AniVault/Metadata/Providers) · [Schedule data](https://github.com/bangumi-data/bangumi-data) · [Playback sources](docs/ONLINE_VIEWING.md)

### Build from source

Use Windows x64 and the .NET 10 SDK, plus Inno Setup to build an installer.

```powershell
dotnet build AniVault.slnx -c Release
dotnet test AniVault.slnx -c Release
dotnet run --project src/AniVault
pwsh build/publish.ps1
pwsh build/make-installer.ps1
```

The expanded local build goes to [dist/](dist/README.md). Local ZIP and Setup files go to `../AniVault-Backup/V<version>/`.

### 许可证 / License

AniVault 使用 [MIT 许可证](LICENSE)。排期数据和播放器组件的授权见 [第三方声明](licenses/THIRD-PARTY-NOTICES.txt)。截图中的海报归各自权利人所有。

AniVault is licensed under the [MIT License](LICENSE). See [third-party notices](licenses/THIRD-PARTY-NOTICES.txt) for the schedule data and playback components. Poster artwork belongs to the respective rights holders.
