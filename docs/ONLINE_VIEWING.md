# Online viewing

Open any title and scroll to **Online episodes**, below the local checklist. Press
**Find episodes** to load a provider's episodes before selecting an episode. Local episode
placeholders show a reminder when clicked. **Auto match** checks up to two presets in order,
or up to two enabled sources if there are no usable presets. It stops at the first list of
episodes or matching titles.
The source button opens a read-only picker with icons and the order from Data sources.
Selecting a specific source limits lookup to that source. Xifan Anime Next and girigiri
provide in-app lines. Fengche, both Sakura sources, Jibi and Fanqie list episodes and try direct
HTTPS streams advertised by the site's player. The `yhdm.one` source checks the published candidates
for availability first. Failed lines offer **Open episode in browser**. Senzhiwu, Haixing, Qisefan, MuteFun and Dida
provide browser links for each episode.
Use **Refresh now** beside the source selector to check for new episodes. It bypasses the
45-second empty-result cache and the episode-list cache. Verified built-in episode lists
can be reused for 30 minutes, including after restarting AniVault. A remembered work ID
lets AniVault request its detail page directly, and provider cooldowns still apply.
Use the ↗ beside an episode to open an already known page at the selected source, even before
finding episodes in the current window. It reads saved pages locally and makes no provider API call.
If AniVault has never confirmed the address, find the episodes once or use **Open source website**.
AGE, Bahamut, Jocy, OmoFun, and Jiandan Anime provide website shortcuts. OmoFun and Jiandan Anime open a browser search using the title.
Eleven additional sources are available as browser shortcuts. They open their home pages and stay
outside automatic matching and episode lookup. AniVault uses public website addresses from the
[AnimeFlow source directory](https://github.com/openAnimeFlow/animeFlow-assets/tree/5377827d94c07df82adeacea8ff5e03e03f29a3e/plugins).
If titles are ambiguous, choose the matching title and
load its episodes. Use **Search options and manual link** to edit the query.
Use **Switch source** in the player to see the current episode's lines grouped by provider.
Each line reports its latest playback attempt. Untried lines show **Unchecked**.
Select **Find lines** in the source panel to look up that source for the current title.
AniVault adds the new lines if it can match the episode number unambiguously.
Provider API calls share cooldowns and respect HTTP 429 Retry-After. A 403 or Cloudflare
challenge pauses automatic lookups until a manual request succeeds.
If Xifan's playback URL endpoint returns HTTP 429, the player shows when you can retry
and offers the episode's original web page. Further Xifan playback URL requests are held
until the source's retry time. Xifan title and episode lookups share the cooldown.
Playback logs record remote responses and requests skipped during the cooldown.
Xifan and girigiri leave at least one second between source requests. girigiri also leaves
at least ten seconds between title searches and treats its search interval notice page as
a cooldown, even when the page arrives with HTTP 200. Opening a title only uses saved episode
lists for these two providers, including when the preset's automatic lookup is enabled.
Click the video to pause or resume. While playing, the controls hide after two seconds
of inactivity. Move the pointer over the player to show them again. Use the pin icon to
keep the window on top. The lock button hides the controls and leaves the unlock button visible.
The icon at bottom right or three quick clicks on the video toggle fullscreen. The player restores its
previous window state and remains open when you minimize the main window. Hover over the timeline to see
the time under the pointer and the current playback time. The footer shows elapsed time and full duration.

## Danmaku and playback network

Open **Danmaku** in the player. Import an episode's Bilibili-format XML file for offline use, or enter the
episode CID to fetch its public Bilibili XML. Choose Low, Medium, High or All. The first three levels show
up to 2, 5 or 10 comments per second. All removes that sampling limit and draws up to 160 visible comments
per frame. The player recalculates comments from the actual playback time when you pause or seek.
Open **Settings → Danmaku** to toggle scrolling, top and bottom comments and adjust the font size,
opacity, scrolling speed and display area. Changes appear in the preview and the current player,
and are saved in the local library settings.
The XML reader accepts scrolling, fixed-top and fixed-bottom text, with a 4 MiB input limit and up to
30,000 comments. Match the episode and cut when supplying a CID or file.
Opening an online episode can automatically load a track from a known Bilibili link or a remembered CID.
With automatic danmaku enabled, Xifan and Girigiri can also match the title and season against a
bundled [bangumi-data title catalog](https://github.com/bangumi-data/bangumi-data). AniVault checks
Bilibili season metadata for a unique episode number and remembers confirmed CIDs locally.
An uncached season uses at most two metadata requests, and the episode list is reused for two hours.
If a match is unavailable or requests are rate-limited, the manual CID field and XML import are available.
For other sources, **Settings → Danmaku** accepts optional DanDanPlay credentials to match an episode by its
title and episode number. Related comments are included when enabled and supplied by DanDanPlay for the
matched episode. AniVault uses the [DanDanPlay Open Danmaku Network](https://www.dandanplay.com/) with
locally supplied credentials. Use a Gamer JSON export or compatible XML to load Bahamut danmaku offline.
[Animeko](https://github.com/open-ani/animeko) · [DanDanPlay developer documentation](https://doc.dandanplay.com/open/)

The signal icon at the top right shows playback-cache progress and an opt-in rate in b/s, kb/s or Mb/s and samples the
active line each second. When VLC does not expose segment transfer counts for HLS, the panel
labels the reading as the media read rate, which can include buffered data. Idle and unavailable
lines have separate status messages. Monitoring sends no additional network requests.

**Playback precache mode** is an optional setting in that panel and applies when opening the next
online line. Compatible HTTPS MP4, WebM and MKV sources must support byte ranges. AniVault checks the
size and free disk space, then requests 2 MiB blocks one at a time and writes them to a temporary file
under `OnlinePlayback` in the app's disposable cache directory, shown in General settings.
The decoder reads the same file and reuses
already downloaded blocks. Background fetching pauses after the current block when playback is paused.
Seeking can fetch a missing block on demand. The process caps an episode at 768 MiB with at least
128 MiB of free space reserved and uses small reusable streaming buffers. Switching episodes, switching
lines or closing the player releases the file. Windows deletes it when the handle closes, including
after process termination. HLS, servers without byte ranges, slow initialization and disk or transfer
errors fall back to regular streaming. A source may still buffer or contain a different edit.

## Download for offline playback

Expand **Online episodes** and open **Episode downloads**. Use **Check resolutions** to load the
quality options, then select one episode or all episodes. The window shows transferred bytes, speed,
and download progress. The default destination is the library's Downloads folder. Choose **Automatic /
source quality** or a resolution advertised by the sampled lines.
Episodes that lack the selected resolution are skipped. Different resolutions use separate
folders. The download window lists episodes from the most recently used download folder.
Completed episodes appear under **Downloaded episodes** and can be played with online
viewing turned off. Downloading to the same destination again reuses completed episodes.
Closing the title page or canceling preserves completed files and stops the current download.
Select **Also create a season ZIP** to keep the individual episode folders and add one ZIP in the
chosen destination. The ZIP is created after every known episode is available and can use roughly
the same amount of storage again. It keeps HLS playlists and their segments together.
MP4, MKV, WebM, and supported unencrypted on-demand HLS are downloadable.
External website pages, live playlists and encrypted streams require their original player.
Keep HLS episode folders intact so the local playlist can find its segments.

## Manage playback sources

Open **Settings → Data sources** and select a playback card to edit its address or enable it.
Built-in sources with bundled icons display them offline. Choose a local image in the card editor
and save to override the default. Custom icons travel with library backups. Removing a custom icon
restores the bundled icon if available, or falls back to the source's name initial.
Drag a card or use its arrows to change the order shown in the picker. Click ☆ on an enabled card
to make it the global default for newly opened title pages. Click ★ to restore Auto match.
Changing sources in a title only affects the current view. Built-in cards can
be hidden and restored. Deleting a custom card removes its configuration and keeps downloaded files.
Copy shares a browser or feed configuration without stored credentials. **Create a copy** opens a
draft for editing. Copies of built-in sources use their browser address.

For episode adapters, enter the new HTTPS origin of a compatible site. The adapter keeps its existing episode routes.
Xifan and girigiri also show a separate API origin. **Restore defaults** restores both
addresses and enables the source.

Mark a source as a preset to prioritize it for automatic matching and list it in the player.
Enable automatic episode lookup separately to use that source when you open a title.
Xifan and girigiri only read a fresh list saved from a previous manual lookup.
Opening the app restores local settings. Compatible episode lookups try known title aliases and reuse
successful automatic results for five minutes. For ambiguous matches, select the work and use
**Load episodes**. AniVault remembers a loaded selection for that title and source. Updating a site's
address resets its match, and a missing playlist triggers another title lookup. You can edit or disable
failed sources in Settings. Use **Find episodes** to explicitly search again.

In **Data sources → Animeko source catalogs**, read the web or BT/RSS catalog on demand, review an
entry and add it as a browser search source. The importer reads HTTPS search templates and leaves
provider-specific playback scripts and credentials unused. BT/RSS entries are external feed links.
AniVault uses its own MuteFun and Dida adapters for episode pages.
[Web catalog](https://sub.creamycake.org/v1/css1.json) · [BT/RSS catalog](https://sub.creamycake.org/v1/bt1.json)

In **Data sources → AnimeFlow source directory**, enable online search and click **Read directory**.
Preview names and website addresses, then check the entries you want and click **Import selected**.
Known source identities and duplicate domains are marked in the preview. Imports are saved as
separate browser shortcuts, outside automatic matching and the eight manual custom source slots.
Reading the directory contacts GitHub. Import only saves the selected website addresses locally.
[AnimeFlow directory](https://github.com/openAnimeFlow/animeFlow-assets/tree/main/plugins).

Some built-in source editors show a suggested icon URL. With online search enabled, choose
**Fetch site icon**, then **Save** to keep a local copy on the card. The card and backups use
that saved copy. For AGE Anime, Moonci, akianime, and Orange Anime, **Use suggested search URL**
fills in an optional browser address. Review it before saving. The title is substituted when
you open the source in your browser.

- **Muse Asia and Ani-One Asia** can search official YouTube playlists with a YouTube Data API v3
  key. Save it in **Settings → Data sources → YouTube API key**.
  The key is encrypted for the current Windows user. Channel search and Bilibili Anime open in
  your browser and work without a key. Video availability depends on the provider and your region.
- Choose **Add website** to save an HTTPS website. Include `{title}` in its path or query if the
  site accepts searches by URL. It opens only when you press **Open source website**.
- Choose **Add episode API** to connect an HTTPS JSON endpoint you may use. The template must
  contain `{title}` in its path or query. AniVault sends only the title you enter in the panel.
  Use **Edit** to update an address if it changes.
- Click **Play in AniVault** for episodes with an HTTPS video stream. The player has an
  episode list and a line selector. Switching lines resumes from the current time when the
  streams have similar durations and the new stream supports seeking.
- Paste a direct HTTPS MP4, HLS (`.m3u8`), WebM or MKV URL in the panel for in-app playback.
  YouTube and other website pages use **Open in browser**. The built-in site shortcuts
  and the YouTube API provide pages rather than direct video streams.

## Episode API format

AniVault makes an explicit GET, URL encodes the search title, and reads this format.
`number` is optional. Give matching episodes the same unique number across sources to
make their playback lines selectable together. Supply `url` for a page or direct video,
or `streams` for one or more explicitly identified HTTPS video streams. Use an optional
numeric `height` for a fixed-resolution video if the feed knows its height in pixels.

```text
https://example.org/episodes?title={title}
```

```json
{
  "episodes": [
    {"number": 1, "title": "Episode one", "url": "https://example.org/watch/episode-1"},
    {
      "number": 2,
      "title": "Episode two",
      "streams": [
        {"name": "Main", "url": "https://example.org/video/episode-2.m3u8"},
        {"name": "Alternate", "url": "https://example.org/video/episode-2.mp4"}
      ]
    }
  ]
}
```

Sources are queried independently. AniVault displays up to 150 entries per source or playlist.
Switch to another source or update its saved URL if a site stops responding.

## 在线观看与来源配置

打开作品详情，下滑到本地剧集清单下面的「在线观看剧集」。点击「查找剧集」加载后，再选择要播放的一集。
已知集数的占位按钮会显示为灰色，点击会提示先查找。「自动匹配」按顺序最多查两个预设，没有可用预设时最多查两个已启用的来源，找到剧集或可选作品就停止。稀饭动漫 Next 和 girigiri
提供软件内播放线路。风车、两个樱花动漫来源、叽哔和番茄会尝试站点播放器公开的 HTTPS 视频直链，
其中 `yhdm.one` 会先检查候选线路的可用性。线路失败时可以打开本集网页。
森之屋、海星、七色番、2k 动漫和嘀嗒影视提供逐集网页链接。AGE、巴哈姆特、囧次元、OMO 动画共和国和简单动漫提供浏览器入口。OMO 和简单动漫会带入作品名打开网页搜索。
如果名字匹配不唯一，先选择正确的作品，再点「加载剧集」。
播放器右上角的「换源」按来源分组列出当前集的线路，「剧集」用于切换集数。
线路状态根据当前集的实际播放结果更新，未尝试的线路显示「未检测」。
如果稀饭动漫 Next 的取址接口返回 HTTP 429，播放器会提示等待时间，并提供本集网页入口。
等待期间会暂停该来源的请求。日志会分别记录服务端响应与冷却期间被本地拦截的请求。
来源按钮打开带图标的只读选择窗口，列表顺序与设置一致。「强制刷新」会跳过 45 秒的空结果缓存和剧集列表缓存。已确认的内置来源剧集列表可复用 30 分钟，重启后也能读取。已记住的作品会直接请求详情页，来源冷却仍按服务器时间执行。
剧集右侧的 ↗ 会直接打开所选来源已保存的本集网页，打开详情后即使还没查找也能用，点击不会发起片源 API 请求。首次确认本集网址仍需查找剧集，也可使用「打开来源网站」。
稀饭和 girigiri 的同源请求至少间隔 1 秒，girigiri 的两次标题搜索至少间隔 10 秒。即使网站返回 HTTP 200，识别到搜索间隔提示页也会停止该源的自动尝试并进入冷却。打开详情时，这两个来源的预设只读取本地已保存的剧集。
「查找选项和手动链接」可修改搜索词或粘贴直链。

单击播放画面可暂停或继续。播放时鼠标静止两秒，画面上的控制栏和侧栏会隐藏。
移动鼠标后可以继续操作。图钉可以置顶播放器，锁定后只保留解锁按钮。
右下角图标或快速三击视频画面可切换全屏，退出全屏会恢复原窗口状态。进度条旁显示已播和总时长，
鼠标悬停时会显示指向位置的时间和当前播放时间。最小化主窗口时，播放器继续独立运行。
详情页的「在线观看剧集」标题可以折叠整块面板。

打开「剧集下载」，点「检测画质」后选择「自动／源画质」或检测到的分辨率，再选择保存文件夹并开始下载。
缺少指定分辨率的剧集会跳过。不同分辨率使用独立文件夹。下载窗口显示最近使用的文件夹里的离线剧集，
关闭在线观看后仍可播放。
取消或离开详情页会停止下载，已完成的剧集会保留。再次选择同一保存位置时会跳过已下载的集数。
支持 MP4、WebM、MKV 及兼容的未加密 HLS 点播。普通网页、直播和加密线路请使用原平台。
HLS 播放列表和分段文件应保留在同一个剧集目录。
勾选「另存一份全集 ZIP」后，所有已知剧集下载齐全才会打包。ZIP 保存在所选目录，
各集仍可单独播放。ZIP 约需再占用一份剧集大小的磁盘空间。

开始在线播放时，可以通过已知的哔哩哔哩剧集链接或记住的 CID 自动加载弹幕。也可以在播放器「弹幕」中导入本集 XML 或巴哈姆特 JSON，或手动输入哔哩哔哩 CID。
开启自动加载后，稀饭和 girigiri 会先在内置目录核对作品名和季数，再查哔哩哔哩正片集号。确认唯一的 CID 后保存到本地。
首次匹配同一季最多查询两次哔哩哔哩元数据，集数列表可复用两小时。目录缺失、匹配不唯一或平台限流时，可以继续播放并手动输入 CID 或导入 XML。 [bangumi-data 作品目录](https://github.com/bangumi-data/bangumi-data)
少、中、多每秒最多显示 2、5、10 条。全部取消抽样，每帧最多绘制 160 条。拖动进度条后，
弹幕按视频时间重算。支持滚动、顶部和底部普通文字弹幕，单份 XML 上限 4 MiB 和 30,000 条。
其他片源可在「设置 → 弹幕」填写弹弹play签发的应用凭证，按标题和集号自动匹配。
关联弹幕以弹弹play对本集返回的数据为准。 [弹弹play开发者文档](https://doc.dandanplay.com/open/)

播放器右上角的信号图标可打开实时速率和「预缓存流畅度优化模式」。实时检测按秒采样，
以 b/s、kb/s 或 Mb/s 显示。HLS 未报告分段的网络接收量时，面板会标明「媒体读取」，
其中可能包含缓冲区数据。空闲和线路未提供数据会分别提示。检测复用现有播放数据。
预缓存默认关闭，下次打开线路时生效。它会按 2 MiB 分块下载支持字节范围的 HTTPS MP4、WebM
和 MKV 到「通用设置」所示缓存目录的 `OnlinePlayback` 子目录，播放器复用已写入的同一份文件。暂停时让当前分块
收尾并停止顺序预取，跳转可按需补取缺块。每集上限 768 MiB，并至少保留 128 MiB 空间。
内存只保留小块读写缓冲。换集、换线和退出会关闭文件句柄，由 Windows 清理临时文件。
HLS、空间不足、初始化超时或线路不支持时使用普通在线播放。

「设置 → 网络 / 在线访问」里的「允许在线观看」默认勾选。关闭后会停止应用内播放，
并禁用查找和打开链接。已打开的浏览器标签页可在浏览器里关闭。

在「设置 → 数据源管理」可查看内置来源的原始网址、修改地址或停用来源。
点击已启用卡片的 ☆ 可设为新打开作品的默认信源，再点击 ★ 恢复自动匹配。详情页临时换源只影响当前页面。
使用逐集接口的内置来源可替换 HTTPS 根地址，原有搜索和播放路径保持适用。稀饭和 girigiri 也可以单独修改 API 地址。
点「恢复默认」可还原原始地址并重新启用来源。
勾选「启动后使用此来源预设」后，来源会优先参与自动匹配，也会列在播放器的换源列表中。
再勾选自动查找，可在打开详情时加载能唯一匹配的剧集。稀饭和 girigiri 在这一步只使用之前保存的列表。手动查找会尝试作品别名，并短期复用成功结果。
作品有歧义时选中正确的作品并加载，软件会记住已确认的条目。更换来源地址后会重新匹配。
某个来源超时后可以继续尝试其他来源，也可以在设置中修改地址或停用。

「设置 → 数据源管理 → Animeko 信源订阅」可以手动读取两份订阅。选中入口后可预览搜索网址，
并添加到自定义网页来源。RSS 入口在浏览器打开，订阅脚本和请求凭证不会导入。
[CSS 订阅](https://sub.creamycake.org/v1/css1.json) · [BT/RSS 订阅](https://sub.creamycake.org/v1/bt1.json)

在「数据源管理 → AnimeFlow 信源目录」可手动读取目录。预览会标记已有信源和重复域名，
勾选后点击「导入所选」。导入的浏览器入口独立保存，不占用八个手动自建信源名额，默认不参与自动匹配。
读取目录时只联系 GitHub，导入时只在本地保存网址。
[AnimeFlow 信源目录](https://github.com/openAnimeFlow/animeFlow-assets/tree/main/plugins)。

随包附带的内置信源图标可离线显示。自行选择的图标优先显示，并随备份保存。移除自定义图标后，
卡片显示随包图标，缺少图标的信源显示名称首字。
部分内置信源的编辑页会显示参考图标地址。启用在线搜索后，点击「获取站点图标」，再保存到卡片。
卡片和备份使用保存的本地图标。AGE 动漫、月之祠、akianime 和橘子动漫可用「填入参考搜索地址」
替换编辑中的地址，确认后保存。从作品详情打开来源时，软件会把作品名填入地址，再交给浏览器。

- 哔哩哔哩番剧和 YouTube 频道可在浏览器打开。Muse Asia 和 Ani-One Asia 的应用内查询
  需要在设置中填写 YouTube Data API v3 密钥。可观看的内容受平台和地区限制。
- 「添加网站」可保存 HTTPS 页面。若网站支持 URL 搜索，可用 `{title}` 代替作品名。
- 「添加剧集接口」使用上面的 JSON 格式。网站域名或接口变化后，可在设置里选择来源并修改。
  不同来源为同一集返回相同且唯一的 `number` 时，播放器会合并该集的可选线路。
- HTTPS MP4、HLS（`.m3u8`）、WebM 和 MKV 直链可在软件内打开。播放器支持选集和手动换源。
  两条线路时长接近且新线路可以跳转时，切换后从原来的进度继续播放。
- YouTube 和普通网页来源使用默认浏览器。在线观看列表与本地观看清单独立，
  观看后可以按自己的习惯手动勾选集数。

## 番剧日历参考

主页右上角的「新番时间表」提供未来六周的排期和未来 90 天已有首播日期的预告。
用 Windows 本地时区显示日期和时间。未给出具体播出时刻的条目显示「时间待定」。

排期来自 bangumi-data 的 CC BY 4.0 数据。AniVault 随软件提供精简快照，只在开启联网元数据
并点击「更新排期」后请求数据，将结果缓存在数据目录的 `Cache/anime-schedule.json`。
周播、日播和月播后续日期是按源数据的周期推算，可能不反映临时停播。没有结尾日期时，分别
最多推算 13 次周播、31 次日播或 6 次月播。数据源尚未标注首播日期的作品暂不进入预告。
[bangumi-data](https://github.com/bangumi-data/bangumi-data) · [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)

历年番剧的任意时间段查询仍为后续功能。長門番堂保留为季度排期参考。
[長門番堂](https://yuc.wiki/)
