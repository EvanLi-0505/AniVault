<p align="center"><img src="src/AniVault/Resources/Icons/anivault-logo.png" width="104" alt="AniVault"></p>

<h1 align="center">AniVault</h1>

<p align="center">
  离线优先的 Windows 个人影视库，管理番剧、电影和剧集。<br>
  An offline-first Windows library for anime, movies, and TV.
</p>

<p align="center">
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-blue" alt="MIT License"></a>
  <img src="https://img.shields.io/badge/platform-Windows%2010%20%2F%2011-lightgrey" alt="Windows 10 / 11">
  <img src="https://img.shields.io/badge/desktop-WPF%20%2F%20.NET%2010-6957c8" alt="WPF and .NET 10">
</p>

<p align="center"><a href="#中文">中文</a> · <a href="#english">English</a> · <a href="../../releases">GitHub Releases</a></p>

<p align="center"><img src="docs/images/home.jpg" width="1000" alt="AniVault 3.1.0 主页，显示《紫罗兰永恒花园》等番剧的海报轮播和水面倒影"></p>

## 中文

**3.1.0** 新增独立设置、可排序的信源卡片、默认播放源、单集下载和弹幕实时预览。完整的 [3.1.0 中英文更新说明](RELEASE_3.1.0.md)覆盖自 3.0.3 以来的变更。

### 下载和首次运行

从 [GitHub Releases](../../releases) 下载 Windows 10 / 11 x64 版本。便携版解压后运行 `AniVault.exe`，并保留同目录的 LibVLCSharp 组件和 `libvlc` 文件夹。安装版通过 Setup EXE 为当前用户安装。两种包均捆绑 .NET 运行时。

首次运行时选择用于保存 SQLite 数据库、海报、日志和备份的资料库目录。新配置默认使用中文，已保存的语言偏好会保留。迁移电脑时，可以复制资料库目录，或通过「通用设置」导入 ZIP 备份。对旧备份可直接执行恢复。新备份也保留逐作品的下载目录关联，仍在原路径的文件会被识别。移动了视频目录时，可以为作品重新选择所在位置。

### 使用 AniVault

| 功能 | 在哪里使用 |
| --- | --- |
| 建立个人片库 | 在媒体库中管理番剧、电影和剧集。记录逐集观看进度、二刷、评分、收藏、标签和备注。在详情页填写评分问卷或撰写 Markdown 评价，并导出 TXT 或 Markdown。 |
| 查找作品和排期 | 独立搜索页支持组合筛选和分页。主页可拖动高评分轮播，并显示继续观看。新番时间表随应用提供离线快照，可手动刷新，另有未来 90 天的已知首播日期。 |
| 补全元数据 | 在线搜索支持批量导入和海报下载。刷新元数据只更新提供方字段，个人评分、标签、评价和观看记录由本地资料库管理。 |
| 查集和观看 | 在详情页打开「在线观看剧集」，选择来源后点击「查找剧集」。带图标的选择窗口只提供选源。选择后可按线路使用内置播放器或在浏览器打开本集网页。 |
| 下载单集或整季 | 从「剧集下载」选择画质、集数和位置，查看已传输量、速度和进度。下载完成后可离线播放。整季齐全时可额外生成 ZIP。 |
| 调整外观与诊断 | 设置提供深色、浅色、跟随 Windows、强调色、界面字体、可选缓存清理和可按级别或关键词筛选的日志。 |

<p align="center">
  <a href="docs/images/source-settings.jpg"><img src="docs/images/source-settings.jpg" width="490" alt="数据源管理，显示带图标、默认标记及排序和编辑操作的信源卡片"></a>
  <a href="docs/images/source-picker.jpg"><img src="docs/images/source-picker.jpg" width="490" alt="《紫罗兰永恒花园》详情页中的只读播放源选择窗口"></a>
</p>

在「设置 → 数据源管理」点击卡片可编辑，支持复制配置、创建副本、隐藏内置信源、拖动和键盘排序。点 **☆** 将已启用的信源设为默认，点 **★** 恢复进入详情时的自动匹配。支持本地图标和按需保存网站图标。AnimeFlow 目录可以预览、去重、按需导入为浏览器入口。

<p align="center"><img src="docs/images/danmaku-settings.jpg" width="850" alt="弹幕设置，显示实时预览、字幕类型开关及显示参数"></p>

「设置 → 弹幕」可预览滚动、顶部和底部弹幕，并保存字号、透明度、速度和显示区域。播放器支持本地 XML 和巴哈姆特 Gamer JSON。开播后可用已知 B 站链接、已保存的 CID，或在稀饭和 girigiri 播放时按作品和季数匹配 B 站正片集号。匹配失败时仍可手动输入 CID 或导入文件。弹弹play匹配需用户自行配置应用凭证。 [观看、下载与弹幕指南](docs/ONLINE_VIEWING.md)

### 技术架构

| 模块 | 实现与数据流 |
| --- | --- |
| 界面 | 原生 WPF/XAML 和 .NET 10。主题、语言、样式和共用控件由界面层统一提供。 |
| 应用状态 | CommunityToolkit.Mvvm 维护页面状态和命令。ViewModel-first 导航通过 WPF DataTemplate 选择视图，服务由依赖注入提供。 |
| 数据与备份 | EF Core 管理 SQLite 迁移。海报路径相对于资料库目录保存。恢复先验证备份数据库。备份涵盖应用配置、海报和逐作品的离线目录关联。已下载的视频留在其文件夹。 |
| 播放与下载 | 适配器把作品、线路和集数归一化。选中要播放的线路后再解析媒体地址，由 LibVLCSharp 播放。支持直链及兼容的未加密 HLS 点播下载。 |
| 存储与诊断 | 可选缓存清理涵盖缩略图、新番排期缓存和过期播放临时文件。可写便携目录优先保存可重建缓存，其他情况使用资料库缓存。日志保存在本机，可导出经脱敏的副本。 |
| 元数据与排期 | Bangumi v0、AniList GraphQL、Jikan v4、Kitsu JSON:API、TMDB v3 和自定义 REST 提供元数据。TMDB 使用自备密钥。排期快照来自 bangumi-data。 |

[架构说明](docs/ARCHITECTURE.md) · [元数据适配器](src/AniVault/Metadata/Providers) · [开发状态](docs/STATUS.md)

### 请求策略与限流处理

AniVault 通过减少重复查询和尊重站点冷却来降低触发限流或 IP 限制的概率。远端服务自行决定何时恢复访问。日志会记录来源响应及被本地策略拦下的后续请求。

| 阶段 | 策略 |
| --- | --- |
| 选择查询范围 | 选定信源时只查该源。「自动匹配」最多检查两个合格信源，获得可用结果后停止。稀饭和 girigiri 即使设为自动查集，打开详情时也只读已保存的列表。 |
| 精确匹配 | 标题和已知别名经过归一化，综合作品名与季数给候选排序。同一播放源一次查集最多自动请求两个作品详情，已记住的候选也使用这两个名额。为指定集换源时，确认季数和集号后停止。候选不唯一时提供手选。 |
| 缓存 | 符合条件的成功查集结果在内存复用 5 分钟，确定的无结果复用 45 秒。已验证的内置剧集列表可跨重启复用 30 分钟。已知的逐集网页入口直接读本地记录。强制刷新跳过查集缓存，仍受限频和冷却约束。 |
| 合并和取消 | 相同的搜索、剧集列表及线路取址可共用进行中的操作。查集最多全局两个、同一来源一个。切源或关闭窗口撤销当前调用方的等待，最后一个订阅方离开时取消底层共享请求。拖进度条只发送播放器跳转，快速连续点击合并待执行目标。 |
| 节流和退避 | 稀饭和 girigiri 同源请求至少间隔 1 秒，girigiri 的标题搜索至少间隔 10 秒。HTTP 429 尊重 `Retry-After`，缺少时采用本地冷却。girigiri 的 HTTP 200 搜索间隔提示也会进入冷却。遇到 HTTP 403 或验证页会暂停自动尝试，并提供已有的浏览器入口。 |
| 弹幕匹配 | 稀饭和 girigiri 先用内置标题目录筛选 B 站季数。同一未缓存的季度查询最多使用两次元数据请求，季内集数列表复用 2 小时，确认的 CID 可跨会话复用。 |

[请求限流实现](src/AniVault/Metadata/ProviderRequestPolicy.cs) · [查集与同集取址](src/AniVault/Playback/PlaybackCatalog.cs) · [取消语义](src/AniVault/Metadata/SharedProviderOperation.cs)

### 构建、测试和打包

需要 Windows x64 与 .NET 10 SDK。构建安装包还需要 Inno Setup。测试涵盖业务逻辑，WPF 冒烟检查遍历主要页面、双语主题与常用窗口。

```powershell
dotnet build AniVault.slnx -c Release
dotnet test AniVault.slnx -c Release
dotnet run --project src/AniVault
pwsh build/publish.ps1
pwsh build/make-installer.ps1
```

本地解压版保存在 [dist/](dist/README.md)，ZIP 和 Setup EXE 默认归档到 `../AniVault-Backup/V<版本>/`。 [打包与隔离安装测试](build/README.md)

---

## English

**3.1.0** adds dedicated settings, sortable source cards, a default playback source, single-episode downloads, and a live danmaku preview. See the [bilingual 3.1.0 release notes](RELEASE_3.1.0.md) for the changes since 3.0.3.

### Install and get started

Download the Windows 10 / 11 x64 build from [GitHub Releases](../../releases). Extract the portable ZIP and run `AniVault.exe` with the bundled LibVLCSharp files and `libvlc` folder beside it. The Setup EXE installs for the current user. Both packages include the .NET runtime.

Choose a library folder for your SQLite database, posters, logs, and backups. New configurations start in Simplified Chinese, and saved language preferences are preserved. To migrate, copy the library folder or restore a ZIP in General settings. Older backups still work. New backups also remember per-title download folders, so AniVault can find videos that still exist at their original paths.

### Features

- **Library and search.** Track anime, movies, TV, episode progress, rewatches, ratings, favorites, tags, and personal notes. Write Markdown reviews with live preview and export TXT or Markdown. Combine filters in Search or use the Home carousel to browse your highest-rated titles.
- **Metadata and schedule.** Search and batch-import titles, download artwork, or refresh provider-owned fields. Your ratings, notes, tags, and viewing history stay local. The offline schedule snapshot is manually refreshable and includes known premieres over the next 90 days.
- **Playback and downloads.** Pick a source from the icon cards, look up episodes, and choose a line in the built-in player or open its page in your browser. Download a single episode or a season, see progress and transfer speed, and play completed episodes offline.
- **Source management.** Edit, duplicate, reorder, hide, or restore cards. Choose a local icon or save a suggested site icon on demand. Set an enabled source as your default with **☆**. The read-only playback picker supports temporary overrides. Preview, deduplicate, and selectively import AnimeFlow entries as browser shortcuts.
- **Danmaku and settings.** Import local XML or Gamer JSON, use a Bilibili CID, or let AniVault match a Bilibili episode during Xifan or Girigiri playback. DanDanPlay matching uses user-supplied app credentials. Preview scrolling, top and bottom comments, size, opacity, speed, and display area in Settings. The settings workspace also covers appearance, downloads, disposable caches, and local log filtering and export. [Online viewing guide](docs/ONLINE_VIEWING.md)

### Architecture

| Layer | Implementation |
| --- | --- |
| Desktop UI | Native WPF/XAML on .NET 10 with shared controls, localizable resources, and theme dictionaries. |
| Application state | CommunityToolkit.Mvvm for view-model state and commands. WPF DataTemplates map view models to views. Dependencies are provided by service registration. |
| Persistence | EF Core and SQLite store the library and settings. Artwork paths are relative to the library. Restore validates the SQLite database. Per-title download-folder references travel with backups, and video files stay in their download folders. |
| Playback | Adapters normalize titles, episodes, and source lines. AniVault resolves the selected stream when needed, then LibVLCSharp plays it. Offline downloads accept direct video and supported unencrypted HLS. |
| Storage and diagnostics | Rebuildable thumbnails, schedule data, and expired playback files can be cleared by category. Writable portable installs store disposable caches beside the executable. Local logs support filtering and redacted export. |
| Metadata | Bangumi v0, AniList GraphQL, Jikan v4, Kitsu JSON:API, TMDB v3, and a configurable REST provider. TMDB uses your own key. The bundled schedule snapshot comes from bangumi-data. |

[Architecture guide](docs/ARCHITECTURE.md) · [Metadata adapters](src/AniVault/Metadata/Providers) · [Development status](docs/STATUS.md)

### Provider requests and rate limits

AniVault limits request volume to reduce the chance of throttling or IP restrictions. Providers control access and recovery. Local logs distinguish provider responses from requests skipped during cooldown.

| Mechanism | Behavior |
| --- | --- |
| Limit lookup scope | Explicit selection queries one source. Auto match checks up to two eligible sources and stops on a usable result. Opening a title with Xifan or Girigiri configured for preset lookup only reads its saved episode list. |
| Rank and verify | Normalize title variants and rank candidates by work and season. Each lookup automatically fetches at most two work-detail pages per source, including remembered candidates. An episode-specific request stops when the season and episode are confirmed. Ambiguous results can be selected manually. |
| Prefer local results | Eligible successful lookups are cached in memory for five minutes, and confirmed empty results for 45 seconds. Verified built-in episode lists can be reused for 30 minutes across restarts. Known episode pages can be opened from local records. Refresh bypasses lookup caches while honoring rate limits. |
| Share and cancel work | Identical in-flight searches, playlist fetches, and stream resolutions share work. There are two concurrent lookups overall and one per source. Switching source or closing the relevant window cancels that caller's wait. Shared work is cancelled when the last caller leaves. Repeated timeline clicks merge pending seeks without resolving the stream again. |
| Pace and back off | Requests to Xifan and Girigiri are at least one second apart, and Girigiri title searches are ten seconds apart. HTTP 429 honors `Retry-After` and otherwise uses a local cooldown. Girigiri's HTTP 200 interval notice also triggers cooldown. HTTP 403 or a verification page suspends automatic attempts and keeps a browser option available. |
| Match danmaku locally first | Xifan and Girigiri use a bundled title catalog to select the Bilibili season. An uncached season needs at most two metadata requests. Its episode list is cached for two hours, and confirmed CIDs are saved across sessions. |

[Rate-limit policy](src/AniVault/Metadata/ProviderRequestPolicy.cs) · [Episode lookup and resolution](src/AniVault/Playback/PlaybackCatalog.cs) · [Shared-operation cancellation](src/AniVault/Metadata/SharedProviderOperation.cs)

### Build and test

Use Windows x64 and the .NET 10 SDK. Inno Setup is needed for the installer. The build, test, and package commands above run from the repository root. The WPF smoke test walks the main pages, language and theme changes, and common dialogs. [Packaging and isolated installer tests](build/README.md)

### 许可证 / License

AniVault 使用 [MIT 许可证](LICENSE)。排期数据、信源图标和播放器组件见 [第三方声明](licenses/THIRD-PARTY-NOTICES.txt)。截图中的番剧海报归各自权利人所有，评分为界面演示数据。

AniVault is licensed under the [MIT License](LICENSE). See the [third-party notices](licenses/THIRD-PARTY-NOTICES.txt) for schedule data, source icons, and player components. Anime posters in the screenshots belong to their respective rights holders. The ratings are example data.
