# AniVault 3.1.0

## 简体中文

本版本包含自 3.0.3 以来的全部更新，重点是独立设置页、信源管理、在线弹幕、单集下载和更稳定的播放器。

### 设置与片库

- **独立设置页**采用左侧分类与右侧详情，提供通用、主题、数据源、下载、弹幕、错误日志和关于七个分类。窄窗口会切换到紧凑布局，键盘可切换分类。
- **外观与语言**新增深浅模式预览卡、跟随 Windows、强调色和界面字体设置。首次运行默认中文，已有语言偏好会保留。
- **缓存管理**提供动态占用环、按类别选择及清理。可写的便携目录优先保存可重建缓存，其他情况回落到资料库。清理范围包括海报缩略图、已保存排期和过期播放临时文件。
- **本地诊断**可在应用内按级别和关键词筛选日志，并导出脱敏副本。「关于」可查看内置的许可和第三方声明。
- **主页**高评分海报新增渐隐水面倒影，修复海报和倒影之间的黑色接缝。

### 信源、匹配与请求控制

- **信源卡片**支持编辑名称或地址、启用和停用、复制配置、从剪贴板导入、创建副本、隐藏和恢复内置来源。拖动时相邻卡片会平滑让位，键盘排序后焦点跟随卡片。「创建副本」菜单已适配深浅主题。
- **信源图标**随软件提供内置图标，可选本地图标，也可按需获取建议的网站图标。已保存的图标随备份恢复。部分来源提供可选搜索地址模板。
- **选源弹窗与默认信源**。详情页通过带图标的只读卡片选源。可在设置中指定默认信源，临时换源只影响当前详情页。全局默认停用或不可用时，进入详情会回到自动匹配。
- **浏览器入口**新增萌道动漫、动漫 KIKU、动漫巴士、MX 动漫、月之祠、akianime、anime7、橘子动漫、路慢慢动漫、花子动漫和动漫共和国（dmghg1）。AnimeFlow 目录支持手动读取、预览、去重与按需导入。导入的浏览器入口不参与自动匹配。
- **优先验证可信候选**。按作品和季数排序，相同置信度的候选可交给用户选择。为指定集换源时，确认季数和集号便结束查找。自动查集全局最多并行两个来源，同源一次一个，每次同源查集最多自动查询两个作品详情。
- **减少请求和识别验证页**。进行中的重复搜索、剧集列表查询和同集同线路取址可以合并。换源、切集或关闭相关页面会取消过时等待，最后一个调用方离开时取消共享请求。沿用缓存、来源间隔及 HTTP 429 冷却。HTTP 403 或验证页暂停自动尝试，保留浏览器入口。

### 播放、弹幕和下载

- **进度条**改为圆角轨道和圆形滑块。修复点击时间轴偶发回弹的问题，快速连续点击合并待执行跳转，同一条线路上的普通进度跳转不重复请求信源取址接口。
- **弹幕显示**支持滚动、顶部和底部开关，以及字号、透明度、滚动速度和显示区域的实时预览和保存。弹幕使用文字描边，去掉黑色矩形底。暂停、跳转和切集按实际播放时间更新弹幕。
- **自动弹幕**支持在识别到 B 站剧集链接或已保存 CID 时自动加载。稀饭动漫 Next 和 girigiri 可按作品、季数和集号匹配 B 站 CID 并保存复用，无需弹弹play凭证。保留手动 CID 和本地 XML。可选配置弹弹play凭证匹配弹幕，也可本地导入巴哈姆特 Gamer JSON。
- **观看时的网络信息**可显示预缓存进度及播放速率。HLS 返回的数据不足以计量分片下载速度时，会标为媒体读取速率。
- **单集和整季下载**。可查看传输量、速度和进度，清晰显示并更改下载位置。不可用的已保存目录会回落到默认位置。离线剧集继续可用。
- **迁移和备份**。保留信源排序、地址覆盖、本地图标和下载默认值。新备份另外保留逐作品离线下载目录关联，恢复后可重新识别仍在原路径的视频。视频文件留在下载目录。兼容旧备份。

### 安装与验证

- 安装冒烟测试使用隔离路径和快捷方式身份，避免测试版覆盖正式版开始菜单快捷方式或影响任务栏图标。
- 通过 Windows 便携版验收及 350 项自动化测试。

## English

This release includes all changes since 3.0.3. It introduces a dedicated settings workspace, richer source management, online danmaku, single-episode downloads, and more reliable playback.

### Settings and library

- **Dedicated settings** with sidebar categories for General, Appearance, Data Sources, Downloads, Danmaku, Error Logs, and About. The layout adapts to narrow windows and supports keyboard category navigation.
- **Appearance and language.** Preview light and dark modes, follow Windows, and choose an accent color and UI font. New configurations start in Simplified Chinese. Existing language preferences are preserved.
- **Cache management.** View a dynamic storage ring and select which caches to clear. Writable portable installs store disposable caches beside the application, with the library cache as fallback. Cleanup covers poster thumbnails, saved schedules, and expired playback files.
- **Local diagnostics.** Browse logs in the app, filter by severity or keyword, and export a redacted copy. About includes the embedded license and third-party notices.
- **Home.** The highest-rated poster carousel has a fading water reflection. The dark seam between each poster and its reflection has been fixed.

### Sources, matching, and request control

- **Source cards** support editing, enabling, disabling, copying configurations, clipboard import, duplication, and hiding or restoring built-ins. Neighboring cards slide during drag reorder, and keyboard reorder retains focus. The duplicate menu respects both light and dark themes.
- **Offline icons.** Built-in icons ship with the app. Custom icons can be picked locally or fetched from suggested site URLs on demand and are included in backups. Selected sources also offer optional search templates.
- **Read-only picker and default source.** Select sources from icon cards in the title’s Online episodes section. Settings controls the global default, while temporary selections apply to the current title view. If the saved default is unavailable, the view opens with Auto match.
- **Optional browser entries** for Mengdao Anime, Anime KIKU, Anime Bus, MX Anime, Moonci, akianime, anime7, Orange Anime, Lumanman Anime, Huazi Anime, and Anime Republic (dmghg1). Preview and deduplicate the AnimeFlow directory, then import selected browser shortcuts on demand. Imported browser shortcuts stay outside auto matching.
- **More selective lookups.** Rank candidates by title and season, surface ambiguous matches for manual selection, and stop episode-specific searches once the season and episode are confirmed. At most two sources are searched concurrently, with one lookup and up to two automatic work-detail requests per source per lookup.
- **Fewer repeat requests.** Identical in-flight searches, episode lists, and resolutions for the same episode and line share work. Switching source or episode or closing the relevant view cancels obsolete waits. The last caller leaving cancels the shared request. Existing cache, pacing, and HTTP 429 cooldowns still apply. HTTP 403 and verification pages stop automatic attempts and offer a browser route.

### Player, danmaku, and downloads

- **Playback timeline.** Rounded track and thumb, a fix for clicks that used to snap back, and coalescing of pending seeks during rapid clicks. Seeking within the active stream avoids repeating source address resolution.
- **Danmaku display.** Preview and save scrolling, top, and bottom switches, text size, opacity, speed, and display area. Comments use outlines instead of black rectangles. Their timing follows the active episode and playback position through pauses and seeks.
- **Automatic danmaku.** Reuse known Bilibili links or saved CIDs. During Xifan Anime Next or Girigiri playback, AniVault can match the title, season, and episode to a Bilibili CID and remember it without DanDanPlay credentials. Manual CID and local XML remain available, along with optional DanDanPlay matching and local Bahamut Gamer JSON import.
- **Playback network information.** Show precache progress and playback rate. For HLS, the panel labels media read rate when segment transfer counters are unavailable.
- **Episode and season downloads.** Download an individual episode or a season and see bytes transferred, speed, and progress. View and change the destination, with fallback when a saved folder is unavailable. Completed episodes remain playable offline.
- **Backup and migration.** Restore source order, address overrides, local icons, and download defaults. New backups also restore per-title offline folder references and rediscover files that still exist at their original locations. Video files stay in their download folders. Existing backups remain compatible.

### Installation and verification

- Installer smoke tests use an isolated install location and shortcut identity to protect production Start menu shortcuts and taskbar icons.
- The Windows portable build passed acceptance testing. All 350 automated tests passed.
